using Common;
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
    /// Feature 우선순위 등급.
    /// </summary>
    public enum FeaturePriority
    {
        OutOfRange = -1,
        Critical = 0,   // 최우선 — 반경 0 (현재 Tile 1개)
        High = 1,   // 우선   — 반경 1 링 (3×3 − 1 = 8개)
        Normal = 2,   // 일반   — 반경 2 링 (5×5 − 3×3 = 16개)
        Low = 3,   // 그다음 — 반경 3 링 (7×7 − 5×5 = 24개)
    }

    /// <summary>
    /// Feature 타일(512×512 픽셀, 월드 1024 단위, 1픽셀=1바이트, R8ui) 전용 스트리머.
    /// AsyncTileStreamerBase 를 상속하여 캐시/은퇴 생명주기와 페이드인을 공통으로 처리한다.
    ///
    ///   최우선 (Critical) : 반경 0 →  1×1 =  1개  (전량 소진)
    ///   우선   (High)     : 반경 1 링 → 3×3 − 1×1 =  8개  (3/frame)
    ///   일반   (Normal)   : 반경 2 링 → 5×5 − 3×3 = 16개  (2/frame)
    ///   그다음 (Low)      : 반경 3 링 → 7×7 − 5×5 = 24개  (1/frame)
    ///   합계 활성 타일   : 49개 (7×7)
    /// </summary>
    public class FeatureStreamer : AsyncTileStreamerBase<FeatureStreamer.CachedTile>
    {
        // ── 타일 포맷 상수 ────────────────────────────────────────
        public const int TILE_PIXEL_SIZE = 512;
        public const int TILE_WORLD_SIZE = 1024;
        public const int BYTES_PER_PIXEL = 1;
        public const int TILE_BYTES = TILE_PIXEL_SIZE * TILE_PIXEL_SIZE * BYTES_PER_PIXEL;

        // ── 반경 상수 ─────────────────────────────────────────────
        public const int RADIUS_CRITICAL = 0;
        public const int RADIUS_HIGH = 1;
        public const int RADIUS_NORMAL = 2;
        public const int RADIUS_LOW = 3;

        private const int COUNT_LOW = 49;   // 7×7
        private const int TEX_POOL_SIZE = COUNT_LOW + 9;  // 58
        private const int MAX_RETIRED_CNT = TEX_POOL_SIZE - COUNT_LOW; // 9

        // ── 프레임당 업로드 상한 ──────────────────────────────────
        private const int UPLOAD_PER_FRAME_HIGH = 3;
        private const int UPLOAD_PER_FRAME_NORMAL = 2;
        private const int UPLOAD_PER_FRAME_LOW = 1;

        // ── 기반 클래스 설정 ─────────────────────────────────────
        protected override int MaxRadius => RADIUS_LOW;
        protected override float RetireTtl => 3.0f;
        protected override float RetireMinAge => 0.5f;
        protected override int MaxRetiredCount => MAX_RETIRED_CNT;

        // ── 텍스처 풀 ─────────────────────────────────────────────
        private readonly Queue<uint> _texPool = new Queue<uint>(TEX_POOL_SIZE);

        // ── 요청 큐 (메인 → 백그라운드) ─────────────────────────
        private readonly ConcurrentQueue<(int Tx, int Ty)> _requestQueueCritical = new ConcurrentQueue<(int Tx, int Ty)>();
        private readonly ConcurrentQueue<(int Tx, int Ty)> _requestQueueHigh = new ConcurrentQueue<(int Tx, int Ty)>();
        private readonly ConcurrentQueue<(int Tx, int Ty)> _requestQueueNormal = new ConcurrentQueue<(int Tx, int Ty)>();
        private readonly ConcurrentQueue<(int Tx, int Ty)> _requestQueueLow = new ConcurrentQueue<(int Tx, int Ty)>();

        // ── 업로드 큐 (백그라운드 → 메인) ───────────────────────
        private readonly ConcurrentQueue<LoadPayload> _uploadQueueCritical = new ConcurrentQueue<LoadPayload>();
        private readonly ConcurrentQueue<LoadPayload> _uploadQueueHigh = new ConcurrentQueue<LoadPayload>();
        private readonly ConcurrentQueue<LoadPayload> _uploadQueueNormal = new ConcurrentQueue<LoadPayload>();
        private readonly ConcurrentQueue<LoadPayload> _uploadQueueLow = new ConcurrentQueue<LoadPayload>();

        // ── GPU 준비 카운터 ───────────────────────────────────────
        private int _gpuReadyCount = 0;

        // ── 속성 ─────────────────────────────────────────────────
        public bool IsGpuReady => _gpuReadyCount >= COUNT_LOW;   // 49개 이상

        public int RequestQueueCriticalCount => _requestQueueCritical.Count;
        public int RequestQueueHighCount => _requestQueueHigh.Count;
        public int RequestQueueNormalCount => _requestQueueNormal.Count;
        public int RequestQueueLowCount => _requestQueueLow.Count;
        public int UploadQueueCriticalCount => _uploadQueueCritical.Count;
        public int UploadQueueHighCount => _uploadQueueHigh.Count;
        public int UploadQueueNormalCount => _uploadQueueNormal.Count;
        public int UploadQueueLowCount => _uploadQueueLow.Count;
        public int UploadQueueCount => _uploadQueueCritical.Count + _uploadQueueHigh.Count
                                             + _uploadQueueNormal.Count + _uploadQueueLow.Count;

        // ── 공개 API ─────────────────────────────────────────────
        public uint GetTexture(int tx, int ty) => TryGetTile((tx, ty), out var t) ? t.TexId : 0;
        public ulong GetHandle(int tx, int ty) => TryGetTile((tx, ty), out var t) ? t.Handle : 0UL;
        public float GetBlendFactor(int tx, int ty) => TryGetTile((tx, ty), out var t) ? t.BlendFactor : 0f;

        // ── 생성자 ───────────────────────────────────────────────
        public FeatureStreamer(string basePath, HashSet<string> existingFiles = null)
            : base(basePath, worldTileSize: TILE_WORLD_SIZE, existingFiles)
        {
            for (int i = 0; i < TEX_POOL_SIZE; i++)
                _texPool.Enqueue(CreateTexture());

            StartBackgroundThread();
        }

        // ── FlushRequestQueues ────────────────────────────────────
        protected override void FlushRequestQueues()
        {
            while (_requestQueueLow.TryDequeue(out _)) { }
            while (_requestQueueNormal.TryDequeue(out _)) { }
            while (_requestQueueHigh.TryDequeue(out _)) { }
            while (_requestQueueCritical.TryDequeue(out _)) { }
            _pendingLoads.Clear();
        }

        // ── RefreshVisibleTiles ───────────────────────────────────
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
                            if (cached.Handle != 0) continue;
                            Console.WriteLine($"[FeatureStreamer] 불량 엔트리 재로드: tile={key}");
                            ReleaseGpu(cached);
                            _cache.Remove(key);
                        }

                        if (_retiring.TryGetValue(key, out var revived))
                        {
                            _retiring.Remove(key);
                            if (revived.Tile.Handle != 0)
                            {
                                _cache[key] = revived.Tile;
                                continue;
                            }
                            Console.WriteLine($"[FeatureStreamer] 불량 은퇴 엔트리 폐기 후 재로드: tile={key}");
                            ReleaseGpu(revived.Tile);
                        }

                        if (_pendingLoads.Contains(key)) continue;

                        EnqueueRequest(key, priority);
                    }
            }
        }

        // ── DrainUploadQueue ─────────────────────────────────────
        protected override void DrainUploadQueue()
        {
            while (_uploadQueueCritical.TryDequeue(out var p))
                UploadPayload(p);

            for (int i = 0; i < UPLOAD_PER_FRAME_HIGH; i++)
                if (!_uploadQueueHigh.TryDequeue(out var p)) break;
                else UploadPayload(p);

            for (int i = 0; i < UPLOAD_PER_FRAME_NORMAL; i++)
                if (!_uploadQueueNormal.TryDequeue(out var p)) break;
                else UploadPayload(p);

            for (int i = 0; i < UPLOAD_PER_FRAME_LOW; i++)
                if (!_uploadQueueLow.TryDequeue(out var p)) break;
                else UploadPayload(p);
        }

        private void UploadPayload(LoadPayload payload)
        {
            var key = (payload.Tx, payload.Ty);

            if (payload.Buf == null || !IsInRange(key) || _cache.ContainsKey(key))
            {
                ReturnBuf(payload.Buf);
                _pendingLoads.Remove(key);
                return;
            }

            uint texId = _texPool.Count > 0 ? _texPool.Dequeue() : CreateTexture();
            UploadToGpu(texId, payload.Buf);
            ReturnBuf(payload.Buf);

            ulong handle = MakeResident(texId);
            if (handle == 0)
            {
                _texPool.Enqueue(texId);
                _pendingLoads.Remove(key);
                return;
            }

            float fadeSpeed;
            if (payload.Priority == FeaturePriority.Critical) fadeSpeed = 6.0f;
            else if (payload.Priority == FeaturePriority.High) fadeSpeed = 3.0f;
            else if (payload.Priority == FeaturePriority.Normal) fadeSpeed = 1.5f;
            else fadeSpeed = 0.8f;

            _cache[key] = new CachedTile(fadeSpeed)
            {
                TexId = texId,
                Handle = handle,
            };
            _gpuReadyCount++;
            _pendingLoads.Remove(key);
        }

        // ── ReleaseGpu ────────────────────────────────────────────
        protected override void ReleaseGpu(CachedTile tile)
        {
            if (tile.Handle != 0)
            {
                Gl.MakeTextureHandleNonResidentARB(tile.Handle);
                _gpuReadyCount--;
            }
            ReturnOrDelete(tile.TexId);
            tile.TexId = 0;
            tile.Handle = 0UL;
        }

        private void ReturnOrDelete(uint texId)
        {
            if (texId == 0) return;
            if (_texPool.Count < TEX_POOL_SIZE) _texPool.Enqueue(texId);
            else Gl.DeleteTextures(texId);
        }

        // ── 우선순위 판정 ─────────────────────────────────────────
        private FeaturePriority GetPriority((int x, int y) key)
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
                case FeaturePriority.Critical: _requestQueueCritical.Enqueue((key.Item1, key.Item2)); break;
                case FeaturePriority.High: _requestQueueHigh.Enqueue((key.Item1, key.Item2)); break;
                case FeaturePriority.Normal: _requestQueueNormal.Enqueue((key.Item1, key.Item2)); break;
                case FeaturePriority.Low: _requestQueueLow.Enqueue((key.Item1, key.Item2)); break;
            }
            _pendingLoads.Add(key);
        }

        // ── 백그라운드 스레드 ────────────────────────────────────
        private void StartBackgroundThread()
        {
            var thread = new Thread(() =>
            {
                while (!_disposed)
                {
                    try
                    {
                        if (_requestQueueCritical.TryDequeue(out var c))
                        { ProcessRequest(c.Tx, c.Ty, FeaturePriority.Critical); continue; }
                        if (_requestQueueHigh.TryDequeue(out var h))
                        { ProcessRequest(h.Tx, h.Ty, FeaturePriority.High); continue; }
                        if (_requestQueueNormal.TryDequeue(out var n))
                        { ProcessRequest(n.Tx, n.Ty, FeaturePriority.Normal); continue; }
                        if (_requestQueueLow.TryDequeue(out var l))
                        { ProcessRequest(l.Tx, l.Ty, FeaturePriority.Low); continue; }
                        Thread.Sleep(1);
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[FeatureStreamer] 백그라운드 예외: {ex.Message}");
                    }
                }
            })
            {
                IsBackground = true,
                Name = "FeatureStreamer.BG",
            };
            thread.Start();
        }

        private void ProcessRequest(int tx, int ty, FeaturePriority priority)
        {
            string path = GetFeaturePath(tx, ty);
            if (!FileExists(path))
            {
                EnqueueUpload(new LoadPayload { Tx = tx, Ty = ty, Priority = priority, Buf = null });
                return;
            }

            byte[] buf = ReadRaw(path);
            EnqueueUpload(new LoadPayload { Tx = tx, Ty = ty, Priority = priority, Buf = buf });
        }

        private void EnqueueUpload(LoadPayload p)
        {
            switch (p.Priority)
            {
                case FeaturePriority.Critical: _uploadQueueCritical.Enqueue(p); break;
                case FeaturePriority.High: _uploadQueueHigh.Enqueue(p); break;
                case FeaturePriority.Normal: _uploadQueueNormal.Enqueue(p); break;
                default: _uploadQueueLow.Enqueue(p); break;
            }
        }

        // ── GPU 헬퍼 ─────────────────────────────────────────────
        private static uint CreateTexture()
        {
            uint texId = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2d, texId);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, Gl.CLAMP_TO_EDGE);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, Gl.CLAMP_TO_EDGE);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter, Gl.NEAREST);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter, Gl.NEAREST);
            Gl.TexStorage2D(TextureTarget.Texture2d, 1, InternalFormat.R8ui,
                TILE_PIXEL_SIZE, TILE_PIXEL_SIZE);
            Gl.BindTexture(TextureTarget.Texture2d, 0);
            return texId;
        }

        private static void UploadToGpu(uint texId, byte[] buf)
        {
            Gl.BindBuffer(BufferTarget.PixelUnpackBuffer, 0);
            Gl.PixelStore((PixelStoreParameter)Gl.UNPACK_ALIGNMENT, 1);
            Gl.BindTexture(TextureTarget.Texture2d, texId);
            var h = GCHandle.Alloc(buf, GCHandleType.Pinned);
            try
            {
                Gl.TexSubImage2D(TextureTarget.Texture2d, 0,
                    0, 0, TILE_PIXEL_SIZE, TILE_PIXEL_SIZE,
                    PixelFormat.RedInteger, PixelType.UnsignedByte,
                    h.AddrOfPinnedObject());
            }
            finally { h.Free(); }
            Gl.BindTexture(TextureTarget.Texture2d, 0);
            Gl.PixelStore((PixelStoreParameter)Gl.UNPACK_ALIGNMENT, 4);
        }

        private static ulong MakeResident(uint texId)
        {
            ulong handle = Gl.GetTextureHandleARB(texId);
            Gl.MakeTextureHandleResidentARB(handle);
            return handle;
        }

        // ── 파일 IO ──────────────────────────────────────────────
        private byte[] ReadRaw(string path)
        {
            byte[] buf = ArrayPool<byte>.Shared.Rent(TILE_BYTES);
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read,
                                               FileShare.Read, 4096, FileOptions.SequentialScan))
                {
                    if (fs.Length != TILE_BYTES)
                    {
                        Console.WriteLine(
                            $"[FeatureStreamer] 파일 크기 불일치: {Path.GetFileName(path)}" +
                            $"  expected={TILE_BYTES}  actual={fs.Length}");
                        ArrayPool<byte>.Shared.Return(buf);
                        return null;
                    }

                    int read = 0;
                    while (read < TILE_BYTES)
                    {
                        int n = fs.Read(buf, read, TILE_BYTES - read);
                        if (n <= 0) break;
                        read += n;
                    }

                    if (read != TILE_BYTES)
                    {
                        Console.WriteLine($"[FeatureStreamer] 부분 읽기: {Path.GetFileName(path)}  {read}/{TILE_BYTES}");
                        ArrayPool<byte>.Shared.Return(buf);
                        return null;
                    }
                }
                return buf;
            }
            catch (IOException ex)
            {
                Console.WriteLine($"[FeatureStreamer] IO 예외: {Path.GetFileName(path)}  {ex.Message}");
                ArrayPool<byte>.Shared.Return(buf);
                return null;
            }
        }

        private static void ReturnBuf(byte[] buf)
        {
            if (buf != null) ArrayPool<byte>.Shared.Return(buf);
        }

        private string GetFeaturePath(int tx, int ty)
            => Path.Combine(_basePath, $"lowtile_{tx}_{ty}_feature.raw");

        // ── Dispose ──────────────────────────────────────────────
        public override void Dispose()
        {
            base.Dispose();   // _cache, _retiring ReleaseGpu + Clear

            while (_uploadQueueCritical.TryDequeue(out var p)) ReturnBuf(p.Buf);
            while (_uploadQueueHigh.TryDequeue(out var p)) ReturnBuf(p.Buf);
            while (_uploadQueueNormal.TryDequeue(out var p)) ReturnBuf(p.Buf);
            while (_uploadQueueLow.TryDequeue(out var p)) ReturnBuf(p.Buf);

            while (_texPool.Count > 0) Gl.DeleteTextures(_texPool.Dequeue());
        }

        // ── 디버그 ───────────────────────────────────────────────
        public void DumpDebugState(int tx, int ty)
        {
            Console.WriteLine("=== FeatureStreamer Debug ===");
            Console.WriteLine($"현재 타일: ({_currentTileX}, {_currentTileY})");
            Console.WriteLine($"캐시: {CacheCount}  은퇴 중: {RetiringCount}  풀: {_texPool.Count}/{TEX_POOL_SIZE}");
            Console.WriteLine($"대기 요청: {PendingLoadsCount}");
            Console.WriteLine(
                $"요청 큐 — Critical:{_requestQueueCritical.Count}" +
                $" High:{_requestQueueHigh.Count} Normal:{_requestQueueNormal.Count}" +
                $" Low:{_requestQueueLow.Count}");
            Console.WriteLine(
                $"업로드 큐 — Critical:{_uploadQueueCritical.Count}" +
                $" High:{_uploadQueueHigh.Count} Normal:{_uploadQueueNormal.Count}" +
                $" Low:{_uploadQueueLow.Count}");

            var key = (tx, ty);
            if (_cache.TryGetValue(key, out var tile))
                Console.WriteLine($"타일({tx},{ty}): 캐시 IN  texId={tile.TexId} handle={tile.Handle} blend={tile.BlendFactor:F2}");
            else if (_retiring.TryGetValue(key, out var retired))
                Console.WriteLine($"타일({tx},{ty}): 은퇴 중  texId={retired.Tile.TexId} handle={retired.Tile.Handle}");
            else if (IsPending(tx, ty))
                Console.WriteLine($"타일({tx},{ty}): 로드 대기 중");
            else
                Console.WriteLine($"타일({tx},{ty}): 미등록");
        }

        // ── 내부 타입 ─────────────────────────────────────────────
        public class CachedTile : IFadableTile
        {
            public uint TexId;
            public ulong Handle;

            // IFadableTile
            public float BlendFactor { get; set; } = 0f;
            public float FadeSpeed { get; }

            public CachedTile(float fadeSpeed) { FadeSpeed = fadeSpeed; }
        }

        private class LoadPayload
        {
            public int Tx, Ty;
            public FeaturePriority Priority;
            public byte[] Buf;   // null = 실패
        }
    }
}