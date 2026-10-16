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
    /// Mid 타일(1024m 커버, 257×257px)을 FeatureStreamer와 동일한 패턴으로
    /// 비동기 스트리밍한다. AsyncTileStreamerBase 를 상속하여 캐시/은퇴 생명주기와
    /// 페이드인을 공통으로 처리한다.
    ///
    ///   우선  (High)   : 반경 1 →        3×3 =  9개   (페이드 빠름)
    ///   일반  (Normal) : 반경 3 링 → 7×7-3×3 = 40개   (페이드 느림)
    ///   합계 활성 타일 : 49개 (7×7)
    ///
    /// 새 타일이 GPU에 올라올 때마다 인접 4방향 타일과 즉시 엣지 스티칭을 수행한다.
    ///
    /// ┌ 스레드 모델 ───────────────────────────────────────────┐
    /// │ 백그라운드 : 파일 읽기 → _uploadQueueHigh/Normal 적재 │
    /// │ 메인스레드 : DrainUploadQueue() → GPU 업로드           │
    /// └────────────────────────────────────────────────────────┘
    /// </summary>
    public sealed class MidTerrainStreamer : AsyncTileStreamerBase<MidTerrainStreamer.MidTileEntry>
    {
        // ── 상수 ─────────────────────────────────────────────────
        private const int TILE_PX = 257;
        private const int RADIUS_HIGH = 1;                                            // 내부 3×3
        private const int RADIUS_LOW = 3;                                            // 전체 7×7

        private const int ELEV_BYTES = TILE_PX * TILE_PX * 4;                       // R32f
        private const int NORMAL_BYTES = TILE_PX * TILE_PX * 4;                       // RGBA8

        private const int COUNT_HIGH = (2 * RADIUS_HIGH + 1) * (2 * RADIUS_HIGH + 1); //  9
        private const int COUNT_ALL = (2 * RADIUS_LOW + 1) * (2 * RADIUS_LOW + 1); // 49
        private const int TEX_POOL_SIZE = COUNT_ALL + COUNT_HIGH;                    // 58
        private const int MAX_RETIRED_CNT = TEX_POOL_SIZE - COUNT_ALL;                 //  9

        private const int UPLOAD_PER_FRAME_HIGH = 2;
        private const int UPLOAD_PER_FRAME_NORMAL = 1;

        private const float FADE_HIGH = 3.0f;
        private const float FADE_NORMAL = 1.0f;

        // ── 기반 클래스 설정 ─────────────────────────────────────
        protected override int MaxRadius => RADIUS_LOW;
        protected override float RetireTtl => 3.0f;
        protected override float RetireMinAge => 0.5f;
        protected override int MaxRetiredCount => MAX_RETIRED_CNT;

        // ── 텍스처 풀 ─────────────────────────────────────────────
        private readonly Queue<uint> _elevTexPool = new Queue<uint>(TEX_POOL_SIZE);
        private readonly Queue<uint> _normalTexPool = new Queue<uint>(TEX_POOL_SIZE);

        // ── 요청 큐 (메인 → 백그라운드) ─────────────────────────
        private readonly ConcurrentQueue<(int Tx, int Ty)> _requestQueueHigh = new ConcurrentQueue<(int Tx, int Ty)>();
        private readonly ConcurrentQueue<(int Tx, int Ty)> _requestQueueNormal = new ConcurrentQueue<(int Tx, int Ty)>();

        // ── 업로드 큐 (백그라운드 → 메인) ───────────────────────
        private readonly ConcurrentQueue<MidLoadPayload> _uploadQueueHigh = new ConcurrentQueue<MidLoadPayload>();
        private readonly ConcurrentQueue<MidLoadPayload> _uploadQueueNormal = new ConcurrentQueue<MidLoadPayload>();

        private int _gpuReadyCount = 0;

        // ── 속성 ─────────────────────────────────────────────────
        /// <summary>
        /// 백그라운드 IO를 시작할 준비가 됐는지 여부.
        /// 외부(예: ZoneStreamer가 준비된 뒤)에서 true로 설정한다.
        /// </summary>
        public bool ReadyToLoad { get; set; } = false;

        public int RequestQueueHighCount => _requestQueueHigh.Count;
        public int RequestQueueNormalCount => _requestQueueNormal.Count;
        public int UploadQueueHighCount => _uploadQueueHigh.Count;
        public int UploadQueueNormalCount => _uploadQueueNormal.Count;
        public int UploadQueueCount => _uploadQueueHigh.Count + _uploadQueueNormal.Count;
        public bool IsInnerReady => _gpuReadyCount >= COUNT_HIGH;  // 내부 3×3 완료
        public bool IsGpuReady => _gpuReadyCount >= COUNT_ALL;   // 전체 7×7 완료

        // ── 공개 API ─────────────────────────────────────────────
        public ulong GetElevHandle(int tx, int ty) => TryGetTile((tx, ty), out var t) ? t.ElevHandle : 0UL;
        public ulong GetNormalHandle(int tx, int ty) => TryGetTile((tx, ty), out var t) ? t.NormalHandle : 0UL;
        public uint GetElevTexture(int tx, int ty) => TryGetTile((tx, ty), out var t) ? t.ElevTexId : 0;
        public uint GetNormalTexture(int tx, int ty) => TryGetTile((tx, ty), out var t) ? t.NormalTexId : 0;

        // ── 생성자 ───────────────────────────────────────────────
        public MidTerrainStreamer(string basePath, int worldMidTileSize, HashSet<string> existingFiles)
            : base(basePath, worldMidTileSize, existingFiles)
        {
            for (int i = 0; i < TEX_POOL_SIZE; i++)
            {
                _elevTexPool.Enqueue(CreateElevTexture());
                _normalTexPool.Enqueue(CreateNormalTexture());
            }

            StartBackgroundThread();
        }

        // ── FlushRequestQueues (기반 클래스 추상 구현) ───────────
        protected override void FlushRequestQueues()
        {
            while (_requestQueueHigh.TryDequeue(out _)) { }
            while (_requestQueueNormal.TryDequeue(out _)) { }
            _pendingLoads.Clear();
        }

        // ── RefreshVisibleTiles (기반 클래스 추상 구현) ──────────
        /// <summary>
        /// 현재 중심 기준, 반경 0(중심)부터 바깥 방향으로 타일을 요청 큐에 적재한다.
        /// </summary>
        protected override void RefreshVisibleTiles()
        {
            for (int radius = 0; radius <= RADIUS_LOW; radius++)
            {
                for (int dy = -radius; dy <= radius; dy++)
                    for (int dx = -radius; dx <= radius; dx++)
                    {
                        // 정확히 이 반경의 링(외곽)만 처리
                        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != radius) continue;

                        var key = (_currentTileX + dx, _currentTileY + dy);
                        bool isHigh = radius <= RADIUS_HIGH;

                        // 기존 캐시 유효 → 스킵
                        if (_cache.TryGetValue(key, out var cached))
                        {
                            if (cached.ElevHandle != 0) continue;
                            Console.WriteLine($"[MidStreamer] 불량 캐시 엔트리 재로드: tile={key}");
                            ReleaseGpu(cached);
                            _cache.Remove(key);
                        }

                        // 은퇴 목록 복귀
                        if (_retiring.TryGetValue(key, out var retired))
                        {
                            _retiring.Remove(key);
                            if (retired.Tile.ElevHandle != 0)
                            {
                                _cache[key] = retired.Tile;
                                continue;
                            }
                            Console.WriteLine($"[MidStreamer] 불량 은퇴 엔트리 폐기: tile={key}");
                            ReleaseGpu(retired.Tile);
                        }

                        // 이미 요청 중
                        if (_pendingLoads.Contains(key)) continue;

                        // elev 파일이 없으면 스킵
                        if (!FileExists(GetElevPath(key.Item1, key.Item2))) continue;

                        if (isHigh) _requestQueueHigh.Enqueue((key.Item1, key.Item2));
                        else _requestQueueNormal.Enqueue((key.Item1, key.Item2));

                        _pendingLoads.Add(key);
                    }
            }
        }

        // ── DrainUploadQueue (기반 클래스 추상 구현) ────────────
        protected override void DrainUploadQueue()
        {
            for (int i = 0; i < UPLOAD_PER_FRAME_HIGH; i++)
            {
                if (!_uploadQueueHigh.TryDequeue(out var p)) break;
                UploadPayload(p);
            }
            for (int i = 0; i < UPLOAD_PER_FRAME_NORMAL; i++)
            {
                if (!_uploadQueueNormal.TryDequeue(out var p)) break;
                UploadPayload(p);
            }
        }

        private void UploadPayload(MidLoadPayload payload)
        {
            var key = (payload.Tx, payload.Ty);

            // payload가 실패(null)이거나, 범위 밖이거나, 이미 캐시에 있으면 버퍼만 반납
            if (payload.ElevBuf == null || !IsInRange(key) || _cache.ContainsKey(key))
            {
                ReturnPayloadBuffers(payload);
                _pendingLoads.Remove(key);
                return;
            }

            // ── elev GPU 업로드 ──────────────────────────────────
            uint elevTexId = _elevTexPool.Count > 0 ? _elevTexPool.Dequeue() : CreateElevTexture();
            UploadElevToGpu(elevTexId, payload.ElevBuf);
            ArrayPool<byte>.Shared.Return(payload.ElevBuf);
            payload.ElevBuf = null;

            ulong elevHandle = MakeResident(elevTexId);
            if (elevHandle == 0)
            {
                Console.WriteLine($"[MidStreamer] elev 핸들 생성 실패: tile={key}");
                _elevTexPool.Enqueue(elevTexId);
                ReturnPayloadBuffers(payload);
                _pendingLoads.Remove(key);
                return;
            }

            // ── normal GPU 업로드 (파일이 없으면 0) ─────────────
            uint normalTexId = 0;
            ulong normalHandle = 0UL;
            if (payload.NormalBuf != null)
            {
                normalTexId = _normalTexPool.Count > 0 ? _normalTexPool.Dequeue() : CreateNormalTexture();
                UploadNormalToGpu(normalTexId, payload.NormalBuf);
                ArrayPool<byte>.Shared.Return(payload.NormalBuf);
                payload.NormalBuf = null;
                normalHandle = MakeResident(normalTexId);
            }

            // ── 캐시 등록 ────────────────────────────────────────
            var entry = new MidTileEntry
            {
                ElevTexId = elevTexId,
                ElevHandle = elevHandle,
                NormalTexId = normalTexId,
                NormalHandle = normalHandle,
                FadeSpeedValue = payload.IsHigh ? FADE_HIGH : FADE_NORMAL,
            };

            _cache[key] = entry;
            _gpuReadyCount++;
            _pendingLoads.Remove(key);

            // ── 인접 타일과 즉시 엣지 스티칭 ────────────────────
            StitchWithNeighbors(payload.Tx, payload.Ty);
        }

        // ── ReleaseGpu (기반 클래스 추상 구현) ──────────────────
        protected override void ReleaseGpu(MidTileEntry tile)
        {
            if (tile.ElevHandle != 0)
            {
                Gl.MakeTextureHandleNonResidentARB(tile.ElevHandle);
                _gpuReadyCount--;
            }

            if (tile.NormalHandle != 0) Gl.MakeTextureHandleNonResidentARB(tile.NormalHandle);

            ReturnOrDelete(_elevTexPool, tile.ElevTexId);
            ReturnOrDelete(_normalTexPool, tile.NormalTexId);

            tile.ElevTexId = 0;
            tile.NormalTexId = 0;
            tile.ElevHandle = 0UL;
            tile.NormalHandle = 0UL;
        }

        private void ReturnOrDelete(Queue<uint> pool, uint texId)
        {
            if (texId == 0) return;
            if (pool.Count < TEX_POOL_SIZE) pool.Enqueue(texId);
            else Gl.DeleteTextures(texId);
        }

        // ── 엣지 스티칭 ──────────────────────────────────────────
        /// <summary>
        /// 새로 올라온 타일(tx, ty)을 인접 4방향 이웃과 스티칭한다.
        /// 이웃이 캐시에 없으면 해당 방향 스티칭은 생략한다.
        /// (이웃이 나중에 올라오면, 그쪽 UploadPayload에서 이 타일과 스티칭한다.)
        /// </summary>
        private void StitchWithNeighbors(int tx, int ty)
        {
            if (!_cache.TryGetValue((tx, ty), out var self)) return;

            if (_cache.TryGetValue((tx - 1, ty), out var left))
                StitchH(src: left, dst: self);   // 왼쪽 오른쪽 열 → 이 타일 왼쪽 열

            if (_cache.TryGetValue((tx + 1, ty), out var right))
                StitchH(src: self, dst: right);   // 이 타일 오른쪽 열 → 오른쪽 왼쪽 열

            if (_cache.TryGetValue((tx, ty - 1), out var above))
                StitchV(src: above, dst: self);   // 위쪽 아랫 행 → 이 타일 윗 행

            if (_cache.TryGetValue((tx, ty + 1), out var below))
                StitchV(src: self, dst: below);   // 이 타일 아랫 행 → 아래쪽 윗 행
        }

        /// <summary>src 오른쪽 열(x = N-1) → dst 왼쪽 열(x = 0)</summary>
        private static void StitchH(MidTileEntry src, MidTileEntry dst)
        {
            const int N = TILE_PX;
            var t2d = (BufferTarget)Gl.TEXTURE_2D;
            Gl.CopyImageSubData(src.ElevTexId, t2d, 0, N - 1, 0, 0,
                                dst.ElevTexId, t2d, 0, 0, 0, 0, 1, N, 1);
            if (src.NormalTexId != 0 && dst.NormalTexId != 0)
                Gl.CopyImageSubData(src.NormalTexId, t2d, 0, N - 1, 0, 0,
                                    dst.NormalTexId, t2d, 0, 0, 0, 0, 1, N, 1);
        }

        /// <summary>src 아랫 행(y = N-1) → dst 윗 행(y = 0)</summary>
        private static void StitchV(MidTileEntry src, MidTileEntry dst)
        {
            const int N = TILE_PX;
            var t2d = (BufferTarget)Gl.TEXTURE_2D;
            Gl.CopyImageSubData(src.ElevTexId, t2d, 0, 0, N - 1, 0,
                                dst.ElevTexId, t2d, 0, 0, 0, 0, N, 1, 1);
            if (src.NormalTexId != 0 && dst.NormalTexId != 0)
                Gl.CopyImageSubData(src.NormalTexId, t2d, 0, 0, N - 1, 0,
                                    dst.NormalTexId, t2d, 0, 0, 0, 0, N, 1, 1);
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
                        // ReadyToLoad 플래그가 false이면 대기 (ZoneStreamer 준비 전 IO 방지)
                        if (!ReadyToLoad)
                        {
                            Thread.Sleep(50);
                            continue;
                        }

                        if (_requestQueueHigh.TryDequeue(out var h))
                        {
                            ProcessRequest(h.Tx, h.Ty, isHigh: true);
                            continue;
                        }
                        if (_requestQueueNormal.TryDequeue(out var n))
                        {
                            ProcessRequest(n.Tx, n.Ty, isHigh: false);
                            continue;
                        }
                        Thread.Sleep(5);
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[MidStreamer] 백그라운드 예외: {ex.Message}");
                    }
                }
            })
            {
                IsBackground = true,
                Name = "MidTerrainIO",
            };
            thread.Start();
        }

        private void ProcessRequest(int tx, int ty, bool isHigh)
        {
            string elevPath = GetElevPath(tx, ty);
            if (!FileExists(elevPath))
            {
                // 파일 없음 → null 페이로드로 pending 정리
                EnqueuePayload(new MidLoadPayload { Tx = tx, Ty = ty, IsHigh = isHigh }, isHigh);
                return;
            }

            byte[] elevBuf = ArrayPool<byte>.Shared.Rent(ELEV_BYTES);
            byte[] normalBuf = null;

            try
            {
                using (var fs = new FileStream(elevPath, FileMode.Open, FileAccess.Read,
                                               FileShare.Read, 4096, FileOptions.SequentialScan))
                {
                    int read = fs.Read(elevBuf, 0, ELEV_BYTES);
                    if (read != ELEV_BYTES)
                    {
                        Console.WriteLine($"[MidStreamer] elev 크기 불일치 ({tx},{ty}): {read}/{ELEV_BYTES}");
                        ArrayPool<byte>.Shared.Return(elevBuf);
                        EnqueuePayload(new MidLoadPayload { Tx = tx, Ty = ty, IsHigh = isHigh }, isHigh);
                        return;
                    }
                }

                string normalPath = GetNormalPath(tx, ty);
                if (FileExists(normalPath))
                {
                    normalBuf = ArrayPool<byte>.Shared.Rent(NORMAL_BYTES);
                    using (var fs = new FileStream(normalPath, FileMode.Open, FileAccess.Read,
                                                   FileShare.Read, 4096, FileOptions.SequentialScan))
                        fs.Read(normalBuf, 0, NORMAL_BYTES);
                }

                EnqueuePayload(new MidLoadPayload
                {
                    Tx = tx,
                    Ty = ty,
                    IsHigh = isHigh,
                    ElevBuf = elevBuf,
                    NormalBuf = normalBuf,
                }, isHigh);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[MidStreamer] IO 실패 ({tx},{ty}): {ex.Message}");
                ArrayPool<byte>.Shared.Return(elevBuf);
                if (normalBuf != null) ArrayPool<byte>.Shared.Return(normalBuf);
                EnqueuePayload(new MidLoadPayload { Tx = tx, Ty = ty, IsHigh = isHigh }, isHigh);
            }
        }

        private void EnqueuePayload(MidLoadPayload p, bool isHigh)
        {
            if (isHigh) _uploadQueueHigh.Enqueue(p);
            else _uploadQueueNormal.Enqueue(p);
        }

        private static void ReturnPayloadBuffers(MidLoadPayload p)
        {
            if (p.ElevBuf != null) { ArrayPool<byte>.Shared.Return(p.ElevBuf); p.ElevBuf = null; }
            if (p.NormalBuf != null) { ArrayPool<byte>.Shared.Return(p.NormalBuf); p.NormalBuf = null; }
        }

        // ── GPU 헬퍼 ─────────────────────────────────────────────
        private static uint CreateElevTexture()
        {
            uint texId = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2d, texId);
            SetLinearParams();
            Gl.TexStorage2D(TextureTarget.Texture2d, 1, InternalFormat.R32f, TILE_PX, TILE_PX);
            Gl.BindTexture(TextureTarget.Texture2d, 0);
            return texId;
        }

        private static uint CreateNormalTexture()
        {
            uint texId = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2d, texId);
            SetLinearParams();
            Gl.TexStorage2D(TextureTarget.Texture2d, 1, InternalFormat.Rgba8, TILE_PX, TILE_PX);
            Gl.BindTexture(TextureTarget.Texture2d, 0);
            return texId;
        }

        private static void SetLinearParams()
        {
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter, Gl.LINEAR);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter, Gl.LINEAR);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, Gl.CLAMP_TO_EDGE);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, Gl.CLAMP_TO_EDGE);
        }

        private static void UploadElevToGpu(uint texId, byte[] buf)
        {
            Gl.BindTexture(TextureTarget.Texture2d, texId);
            var h = GCHandle.Alloc(buf, GCHandleType.Pinned);
            try
            {
                Gl.TexSubImage2D(TextureTarget.Texture2d, 0, 0, 0, TILE_PX, TILE_PX,
                    PixelFormat.Red, PixelType.Float, h.AddrOfPinnedObject());
            }
            finally { h.Free(); }
            Gl.BindTexture(TextureTarget.Texture2d, 0);
        }

        private static void UploadNormalToGpu(uint texId, byte[] buf)
        {
            Gl.BindTexture(TextureTarget.Texture2d, texId);
            var h = GCHandle.Alloc(buf, GCHandleType.Pinned);
            try
            {
                Gl.TexSubImage2D(TextureTarget.Texture2d, 0, 0, 0, TILE_PX, TILE_PX,
                    PixelFormat.Rgba, PixelType.UnsignedByte, h.AddrOfPinnedObject());
            }
            finally { h.Free(); }
            Gl.BindTexture(TextureTarget.Texture2d, 0);
        }

        private static ulong MakeResident(uint texId)
        {
            ulong handle = Gl.GetTextureHandleARB(texId);
            Gl.MakeTextureHandleResidentARB(handle);
            return handle;
        }

        // ── 경로 ─────────────────────────────────────────────────
        private string GetElevPath(int tx, int ty)
            => Path.Combine(_basePath, $"tile_{tx}_{ty}_elev_mid.raw");

        private string GetNormalPath(int tx, int ty)
            => Path.Combine(_basePath, $"tile_{tx}_{ty}_normal_mid.raw");

        // ── Dispose ──────────────────────────────────────────────
        public override void Dispose()
        {
            base.Dispose();   // _cache, _retiring의 ReleaseGpu + Clear

            // 업로드 큐에 남은 버퍼 반납
            while (_uploadQueueHigh.TryDequeue(out var p)) ReturnPayloadBuffers(p);
            while (_uploadQueueNormal.TryDequeue(out var p)) ReturnPayloadBuffers(p);

            // 텍스처 풀 삭제
            while (_elevTexPool.Count > 0) Gl.DeleteTextures(_elevTexPool.Dequeue());
            while (_normalTexPool.Count > 0) Gl.DeleteTextures(_normalTexPool.Dequeue());
        }

        // ── 내부 타입 ─────────────────────────────────────────────
        /// <summary>캐시/은퇴 딕셔너리에 보관되는 Mid 타일 엔트리.</summary>
        public class MidTileEntry : IFadableTile
        {
            public uint ElevTexId;
            public uint NormalTexId;
            public ulong ElevHandle;
            public ulong NormalHandle;

            // IFadableTile
            public float BlendFactor { get; set; } = 0f;
            public float FadeSpeed => FadeSpeedValue;
            internal float FadeSpeedValue;
        }

        private class MidLoadPayload
        {
            public int Tx, Ty;
            public bool IsHigh;
            public byte[] ElevBuf;    // null = 실패 (pending 정리용 더미)
            public byte[] NormalBuf;  // null = normal 파일 없음 (정상)
        }
    }
}