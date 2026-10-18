using Common;
using Microsoft.SqlServer.Server;
using OpenGL;
using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace Terrain.Streamer
{
    /// <summary>
    /// SDF 로우타일(513×513, RGBA16 RAW) 전용 스트리머.
    ///
    ///   lowtile_{gx}_{gy}.raw
    ///     R : 수계 (강줄기 river/stream + 강 면적 water polygon)
    ///     G : 고속도로 (motorway / trunk)
    ///     B : 대로 (primary / secondary / *_link)
    ///     A : 소로 (tertiary / residential / path / track 등)
    ///
    /// 포맷 : 헤더 없음, 513×513×4ch×2B = 2,105,352 bytes
    /// 인코딩: dist_m / 160.0 * 65535  (0=지형지물 위, 65535=160m 이상)
    /// GPU   : GL_RGBA16, GL_LINEAR 필터, Bindless 핸들
    ///
    ///   Critical : 반경 0 →  1×1 =  1개  (전량 소진)
    ///   High     : 반경 1 링 → 3×3 − 1 =  8개  (3/frame)
    ///   Normal   : 반경 2 링 → 5×5 − 9 = 16개  (2/frame)
    ///   Low      : 반경 3 링 → 7×7 − 25= 24개  (1/frame)
    ///   활성 타일: 49개 (7×7)
    ///
    /// ── 텍스처 수명 정책 ────────────────────────────────────────
    /// 타일 하나당 텍스처를 새로 만들고, 은퇴 시 삭제한다.
    ///
    /// ARB_bindless_texture 는 핸들이 발급된 텍스처를 불변으로 만든다.
    /// 순서를 반드시 지킬 것:
    ///   GenTexture → TexImage2D(데이터) → GetTextureHandleARB → MakeResident
    ///
    /// 데이터 없는 텍스처에는 절대 핸들을 발급하지 않는다.
    /// </summary>
    public class FeatureSdfStreamer : AsyncTileStreamerBase<FeatureSdfStreamer.CachedTile>
    {
        // ── 타일 포맷 상수 ─────────────────────────────────────────
        public const int TILE_PIXEL_SIZE = 513;           // 경계 공유 픽셀 포함
        public const int TILE_WORLD_SIZE = 1024;          // 월드 커버리지(m) — 오버랩 제외
        public const float SDF_RANGE = 160.0f;        // 셰이더에 넘길 복원 계수

        private const int CHANNELS = 4;
        private const int BYTES_PER_CH = 2;             // UInt16
        private const int BYTES_PER_PX = CHANNELS * BYTES_PER_CH;  // 8

        public const int RAW_FILE_BYTES =
            TILE_PIXEL_SIZE * TILE_PIXEL_SIZE * BYTES_PER_PX;        // 2,105,352

        // ── 반경 / 업로드 상수 ────────────────────────────────────
        public const int RADIUS_CRITICAL = 0;
        public const int RADIUS_HIGH = 1;
        public const int RADIUS_NORMAL = 2;
        public const int RADIUS_LOW = 3;

        private const int COUNT_ACTIVE = 49;   // 7×7
        private const int MAX_RETIRED_CNT = 9;

        private const int UPLOAD_PER_FRAME_HIGH = 3;
        private const int UPLOAD_PER_FRAME_NORMAL = 2;
        private const int UPLOAD_PER_FRAME_LOW = 1;

        // ── 기반 클래스 설정 ──────────────────────────────────────
        protected override int MaxRadius => RADIUS_LOW;
        protected override float RetireTtl => 3.0f;
        protected override float RetireMinAge => 0.5f;
        protected override int MaxRetiredCount => MAX_RETIRED_CNT;

        // ── 요청 큐 (메인 → 백그라운드) ──────────────────────────
        private readonly ConcurrentQueue<(int Gx, int Gy)> _reqCritical = new ConcurrentQueue<(int, int)>();
        private readonly ConcurrentQueue<(int Gx, int Gy)> _reqHigh = new ConcurrentQueue<(int, int)>();
        private readonly ConcurrentQueue<(int Gx, int Gy)> _reqNormal = new ConcurrentQueue<(int, int)>();
        private readonly ConcurrentQueue<(int Gx, int Gy)> _reqLow = new ConcurrentQueue<(int, int)>();

        // ── 업로드 큐 (백그라운드 → 메인) ────────────────────────
        private readonly ConcurrentQueue<LoadPayload> _upCritical = new ConcurrentQueue<LoadPayload>();
        private readonly ConcurrentQueue<LoadPayload> _upHigh = new ConcurrentQueue<LoadPayload>();
        private readonly ConcurrentQueue<LoadPayload> _upNormal = new ConcurrentQueue<LoadPayload>();
        private readonly ConcurrentQueue<LoadPayload> _upLow = new ConcurrentQueue<LoadPayload>();

        // ── 진단 카운터 ────────────────────────────────────────────
        private int _gpuReadyCount = 0;
        private int _skippedNoData = 0;
        private int _failedUpload = 0;

        // ── 속성 ──────────────────────────────────────────────────
        public bool IsGpuReady => _gpuReadyCount >= COUNT_ACTIVE;

        public int ReqCriticalCount => _reqCritical.Count;
        public int ReqHighCount => _reqHigh.Count;
        public int ReqNormalCount => _reqNormal.Count;
        public int ReqLowCount => _reqLow.Count;
        public int UploadQueueCount => _upCritical.Count + _upHigh.Count
                                     + _upNormal.Count + _upLow.Count;

        // ── 공개 API ──────────────────────────────────────────────
        /// <summary>SDF Bindless 핸들. 미로드면 0.</summary>
        public ulong GetSdfHandle(int gx, int gy)
            => TryGetTile((gx, gy), out var t) ? t.SdfHandle : 0UL;

        public float GetBlendFactor(int gx, int gy)
            => TryGetTile((gx, gy), out var t) ? t.BlendFactor : 0f;


        private string _tileName = "";
        private string _suffix = "";


        // ── 생성자 ────────────────────────────────────────────────
        public FeatureSdfStreamer(string basePath,
                string tileName,
                string suffix,
                HashSet<string> existingFiles = null)
            : base(basePath, worldTileSize: TILE_WORLD_SIZE, existingFiles)
        {
            _tileName = tileName;
            _suffix = suffix;            
            StartBackgroundThread();
        }


        // ── FlushRequestQueues ─────────────────────────────────────
        protected override void FlushRequestQueues()
        {
            while (_reqCritical.TryDequeue(out _)) { }
            while (_reqHigh.TryDequeue(out _)) { }
            while (_reqNormal.TryDequeue(out _)) { }
            while (_reqLow.TryDequeue(out _)) { }
            _pendingLoads.Clear();
        }

        // ── RefreshVisibleTiles ────────────────────────────────────
        protected override void RefreshVisibleTiles()
        {
            for (int radius = 0; radius <= RADIUS_LOW; radius++)
            {
                for (int dy = -radius; dy <= radius; dy++)
                    for (int dx = -radius; dx <= radius; dx++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != radius) continue;

                        var key = (_currentTileX + dx, _currentTileY + dy);
                        var priority = GetPriority(key);

                        if (_cache.TryGetValue(key, out var cached))
                        {
                            if (cached.SdfHandle != 0) continue;   // 정상 캐시 — 스킵

                            Console.WriteLine($"[FeatureSdf] 불량 엔트리 재로드: tile={key}");
                            ReleaseGpu(cached);
                            _cache.Remove(key);
                        }

                        if (_retiring.TryGetValue(key, out var revived))
                        {
                            _retiring.Remove(key);
                            if (revived.Tile.SdfHandle != 0)
                            {
                                _cache[key] = revived.Tile;   // 부활
                                continue;
                            }
                            Console.WriteLine($"[FeatureSdf] 불량 은퇴 엔트리 폐기 후 재로드: tile={key}");
                            ReleaseGpu(revived.Tile);
                        }

                        if (_pendingLoads.Contains(key)) continue;

                        EnqueueRequest(key, priority);
                    }
            }
        }

        // ── DrainUploadQueue ──────────────────────────────────────
        protected override void DrainUploadQueue()
        {
            // Critical: 전량 소진
            while (_upCritical.TryDequeue(out var p))
                UploadPayload(p);

            for (int i = 0; i < UPLOAD_PER_FRAME_HIGH; i++)
                if (!_upHigh.TryDequeue(out var p)) break; else UploadPayload(p);

            for (int i = 0; i < UPLOAD_PER_FRAME_NORMAL; i++)
                if (!_upNormal.TryDequeue(out var p)) break; else UploadPayload(p);

            for (int i = 0; i < UPLOAD_PER_FRAME_LOW; i++)
                if (!_upLow.TryDequeue(out var p)) break; else UploadPayload(p);
        }

        // ── UploadPayload ─────────────────────────────────────────
        /// <summary>
        /// RAW 픽셀 데이터를 GL_RGBA16 텍스처로 올리고 캐시에 등록한다.
        /// 실패 시 ArrayPool 버퍼를 반드시 반환한다.
        /// </summary>
        private void UploadPayload(LoadPayload payload)
        {
            var key = (payload.Gx, payload.Gy);

            try
            {
                if (!IsInRange(key) || _cache.ContainsKey(key))
                    return;

                if (payload.RawBuf == null)
                {
                    _skippedNoData++;
                    return;
                }

                uint texId = CreateAndUpload(payload.RawBuf);
                if (texId == 0) { _failedUpload++; return; }

                ulong handle = MakeResident(texId);
                if (handle == 0)
                {
                    Gl.DeleteTextures(texId);
                    _failedUpload++;
                    return;
                }

                _cache[key] = new CachedTile(FadeSpeedOf(payload.Priority))
                {
                    SdfTexId = texId,
                    SdfHandle = handle,
                };
                _gpuReadyCount++;
            }
            finally
            {
                ReturnBuf(payload.RawBuf);
                _pendingLoads.Remove(key);
            }
        }

        private static float FadeSpeedOf(FeaturePriority p)
        {
            switch (p)
            {
                case FeaturePriority.Critical: return 6.0f;
                case FeaturePriority.High: return 3.0f;
                case FeaturePriority.Normal: return 1.5f;
                default: return 0.8f;
            }
        }

        // ── ReleaseGpu ─────────────────────────────────────────────
        protected override void ReleaseGpu(CachedTile tile)
        {
            if (tile.SdfHandle != 0)
            {
                Gl.MakeTextureHandleNonResidentARB(tile.SdfHandle);
                _gpuReadyCount--;
                tile.SdfHandle = 0UL;
            }

            if (tile.SdfTexId != 0)
            {
                Gl.DeleteTextures(tile.SdfTexId);
                tile.SdfTexId = 0;
            }
        }

        // ── 우선순위 / 요청 큐 헬퍼 ──────────────────────────────
        private FeaturePriority GetPriority((int, int) key)
        {
            int d = GetChebyshevDist(key);
            if (d <= RADIUS_CRITICAL) return FeaturePriority.Critical;
            if (d <= RADIUS_HIGH) return FeaturePriority.High;
            if (d <= RADIUS_NORMAL) return FeaturePriority.Normal;
            if (d <= RADIUS_LOW) return FeaturePriority.Low;
            return FeaturePriority.OutOfRange;
        }

        private void EnqueueRequest((int, int) key, FeaturePriority priority)
        {
            switch (priority)
            {
                case FeaturePriority.Critical: _reqCritical.Enqueue((key.Item1, key.Item2)); break;
                case FeaturePriority.High: _reqHigh.Enqueue((key.Item1, key.Item2)); break;
                case FeaturePriority.Normal: _reqNormal.Enqueue((key.Item1, key.Item2)); break;
                case FeaturePriority.Low: _reqLow.Enqueue((key.Item1, key.Item2)); break;
                default: return;
            }
            _pendingLoads.Add(key);
        }

        // ── 백그라운드 스레드 ─────────────────────────────────────
        private void StartBackgroundThread()
        {
            var thread = new Thread(() =>
            {
                while (!_disposed)
                {
                    try
                    {
                        if (_reqCritical.TryDequeue(out var c)) { ProcessRequest(c.Gx, c.Gy, FeaturePriority.Critical); continue; }
                        else if (_reqHigh.TryDequeue(out var h)) { ProcessRequest(h.Gx, h.Gy, FeaturePriority.High); continue; }
                        else if (_reqNormal.TryDequeue(out var n)) { ProcessRequest(n.Gx, n.Gy, FeaturePriority.Normal); continue; }
                        else if (_reqLow.TryDequeue(out var l)) { ProcessRequest(l.Gx, l.Gy, FeaturePriority.Low); continue; }

                        Thread.Sleep(1);
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[FeatureSdf] 백그라운드 예외: {ex.Message}");
                    }
                }
            })
            {
                IsBackground = true,
                Name = "FeatureSdfStreamer.BG",
            };
            thread.Start();
        }

        private void ProcessRequest(int gx, int gy, FeaturePriority priority)
        {
            string path = GetRawPath(gx, gy);
            byte[] rawBuf = FileExists(path) ? ReadRaw(path) : null;

            EnqueueUpload(new LoadPayload
            {
                Gx = gx,
                Gy = gy,
                Priority = priority,
                RawBuf = rawBuf,
            });
        }

        private void EnqueueUpload(LoadPayload p)
        {
            switch (p.Priority)
            {
                case FeaturePriority.Critical: _upCritical.Enqueue(p); break;
                case FeaturePriority.High: _upHigh.Enqueue(p); break;
                case FeaturePriority.Normal: _upNormal.Enqueue(p); break;
                default: _upLow.Enqueue(p); break;
            }
        }

        // ══════════════════════════════════════════════════════════
        //  GPU 헬퍼
        // ══════════════════════════════════════════════════════════

        /// <summary>
        /// RAW 픽셀 데이터(UInt16 RGBA)를 GL_RGBA16 텍스처로 올린다.
        /// 실패 시 0 반환, 텍스처는 내부에서 삭제된다.
        ///
        /// TexStorage2D + TexSubImage2D 대신 TexImage2D 단일 호출을 쓴다.
        /// TexStorage2D 는 압축 포맷에서 구현마다 지원 여부가 달라
        /// 조용히 실패할 수 있으나, GL_RGBA16 비압축은 TexImage2D가 더 단순하고 안전하다.
        /// </summary>
        private static uint CreateAndUpload(byte[] buf)
        {
            uint texId = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2d, texId);

            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, Gl.CLAMP_TO_EDGE);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, Gl.CLAMP_TO_EDGE);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter, Gl.LINEAR);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter, Gl.LINEAR);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureBaseLevel, 0);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMaxLevel, 0);

            ClearGlErrors();

            var h = GCHandle.Alloc(buf, GCHandleType.Pinned);
            try
            {
                Gl.TexImage2D(
                    TextureTarget.Texture2d,
                    0,                                     // mip level
                    (InternalFormat)Gl.RGBA16,             // GL_RGBA16
                    TILE_PIXEL_SIZE, TILE_PIXEL_SIZE,
                    0,
                    PixelFormat.Rgba,                      // GL_RGBA
                    PixelType.UnsignedShort,               // GL_UNSIGNED_SHORT (UInt16 LE)
                    h.AddrOfPinnedObject());
            }
            finally { h.Free(); }

            ErrorCode err = Gl.GetError();
            Gl.BindTexture(TextureTarget.Texture2d, 0);

            if (err != ErrorCode.NoError)
            {
                Console.WriteLine($"[FeatureSdf] TexImage2D 실패: {err}  texId={texId}");
                Gl.DeleteTextures(texId);
                return 0;
            }

            return texId;
        }

        /// <summary>
        /// Bindless 핸들을 발급하고 상주시킨다. 실패 시 0 반환.
        /// </summary>
        private static ulong MakeResident(uint texId)
        {
            ClearGlErrors();

            ulong handle = Gl.GetTextureHandleARB(texId);
            ErrorCode err = Gl.GetError();

            if (handle == 0 || err != ErrorCode.NoError)
            {
                Console.WriteLine($"[FeatureSdf] 핸들 발급 실패: {err}  texId={texId}");
                return 0;
            }

            Gl.MakeTextureHandleResidentARB(handle);
            err = Gl.GetError();

            if (err != ErrorCode.NoError)
            {
                Console.WriteLine($"[FeatureSdf] 핸들 상주 실패: {err}  handle=0x{handle:X16}");
                return 0;
            }

            return handle;
        }

        private static void ClearGlErrors()
        {
            int guard = 0;
            while (Gl.GetError() != ErrorCode.NoError && ++guard < 64) { }
        }

        // ── 파일 IO ───────────────────────────────────────────────
        /// <summary>
        /// RAW 파일을 통째로 읽는다.
        /// 크기 불일치 / IO 오류 시 null 반환 (ArrayPool 버퍼 자동 반환).
        /// </summary>
        private byte[] ReadRaw(string path)
        {
            byte[] buf = ArrayPool<byte>.Shared.Rent(RAW_FILE_BYTES);
            try
            {
                using (var fs = new FileStream(
                    path, FileMode.Open, FileAccess.Read,
                    FileShare.Read, bufferSize: 65536,
                    FileOptions.SequentialScan))
                {
                    if (fs.Length != RAW_FILE_BYTES)
                    {
                        Console.WriteLine(
                            $"[FeatureSdf] 파일 크기 불일치: {Path.GetFileName(path)}" +
                            $"  expected={RAW_FILE_BYTES}  actual={fs.Length}");
                        ArrayPool<byte>.Shared.Return(buf);
                        return null;
                    }

                    int read = 0;
                    while (read < RAW_FILE_BYTES)
                    {
                        int n = fs.Read(buf, read, RAW_FILE_BYTES - read);
                        if (n <= 0) break;
                        read += n;
                    }

                    if (read != RAW_FILE_BYTES)
                    {
                        Console.WriteLine(
                            $"[FeatureSdf] 부분 읽기: {Path.GetFileName(path)}" +
                            $"  {read}/{RAW_FILE_BYTES}");
                        ArrayPool<byte>.Shared.Return(buf);
                        return null;
                    }
                }

                return buf;
            }
            catch (IOException ex)
            {
                Console.WriteLine($"[FeatureSdf] IO 예외: {Path.GetFileName(path)}  {ex.Message}");
                ArrayPool<byte>.Shared.Return(buf);
                return null;
            }
        }

        private static void ReturnBuf(byte[] buf)
        {
            if (buf != null) ArrayPool<byte>.Shared.Return(buf);
        }

        private string GetRawPath(int gx, int gy)
            => Path.Combine(_basePath, $"{_tileName}_{gx}_{gy}{_suffix}.raw");

        // ── Dispose ───────────────────────────────────────────────
        public override void Dispose()
        {
            base.Dispose();

            while (_upCritical.TryDequeue(out var p)) ReturnBuf(p.RawBuf);
            while (_upHigh.TryDequeue(out var p)) ReturnBuf(p.RawBuf);
            while (_upNormal.TryDequeue(out var p)) ReturnBuf(p.RawBuf);
            while (_upLow.TryDequeue(out var p)) ReturnBuf(p.RawBuf);
        }

        // ── 디버그 ────────────────────────────────────────────────
        public void DumpDebugState(int gx, int gy)
        {
            Console.WriteLine("=== FeatureSdfStreamer Debug ===");
            Console.WriteLine($"현재 타일   : ({_currentTileX}, {_currentTileY})");
            Console.WriteLine($"캐시        : {CacheCount}  은퇴: {RetiringCount}");
            Console.WriteLine($"GPU 준비    : {_gpuReadyCount}/{COUNT_ACTIVE}  대기 로드: {PendingLoadsCount}");
            Console.WriteLine($"건너뜀(NoData): {_skippedNoData}  업로드 실패: {_failedUpload}");
            Console.WriteLine(
                $"요청 큐 — C:{_reqCritical.Count}" +
                $" H:{_reqHigh.Count} N:{_reqNormal.Count} L:{_reqLow.Count}");
            Console.WriteLine(
                $"업로드 큐 — C:{_upCritical.Count}" +
                $" H:{_upHigh.Count} N:{_upNormal.Count} L:{_upLow.Count}");

            var key = (gx, gy);
            if (_cache.TryGetValue(key, out var tile))
                Console.WriteLine(
                    $"타일({gx},{gy}): 캐시 IN" +
                    $"  handle=0x{tile.SdfHandle:X16}  blend={tile.BlendFactor:F2}");
            else if (_retiring.TryGetValue(key, out var retired))
                Console.WriteLine(
                    $"타일({gx},{gy}): 은퇴 중" +
                    $"  handle=0x{retired.Tile.SdfHandle:X16}");
            else if (IsPending(gx, gy))
                Console.WriteLine($"타일({gx},{gy}): 로드 대기 중");
            else
                Console.WriteLine($"타일({gx},{gy}): 미등록");
        }

        // ── 내부 타입 ─────────────────────────────────────────────
        public class CachedTile : IFadableTile
        {
            public uint SdfTexId;
            public ulong SdfHandle;

            // IFadableTile
            public float BlendFactor { get; set; } = 0f;
            public float FadeSpeed { get; }

            public CachedTile(float fadeSpeed) { FadeSpeed = fadeSpeed; }
        }

        private class LoadPayload
        {
            public int Gx, Gy;
            public FeaturePriority Priority;
            public byte[] RawBuf;   // null = 파일 없음 또는 읽기 실패
        }
    }
}