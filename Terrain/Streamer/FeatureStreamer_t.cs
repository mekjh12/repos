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
    ///
    ///   최우선 (Critical) : 반경 0 →  1×1 =  1개 (현재 Tile)
    ///   우선   (High)     : 반경 1 링 → 3×3 − 1×1 =  8개
    ///   일반   (Normal)   : 반경 2 링 → 5×5 − 3×3 = 16개
    ///   그다음 (Low)      : 반경 3 링 → 7×7 − 5×5 = 24개
    ///   합계 활성 타일 : 49개 (7×7)
    ///
    /// Tile 변경 시 중심부터 바깥 순서로 큐에 적재하며,
    /// 이전 Tile의 잔여 요청을 플러시한 후 새 요청을 넣는다.
    /// DrainUploadQueue() 로 완성된 타일을 매 프레임 메인스레드에서 GPU 에 올린다.
    /// </summary>
    public class FeatureStreamer2 : IDisposable
    {
        // ────────────────────────────────────────────────────────────
        //  타일 포맷 / 월드 크기
        // ────────────────────────────────────────────────────────────
        public const int TILE_PIXEL_SIZE = 512;                                         // 텍스처 해상도
        public const int TILE_WORLD_SIZE = 1024;                                        // 월드 단위 타일 크기
        public const int BYTES_PER_PIXEL = 1;
        public const int TILE_BYTES = TILE_PIXEL_SIZE * TILE_PIXEL_SIZE * BYTES_PER_PIXEL; // 262 144

        // ────────────────────────────────────────────────────────────
        //  반경 상수
        // ────────────────────────────────────────────────────────────
        public const int RADIUS_CRITICAL = 0;
        public const int RADIUS_HIGH = 1;
        public const int RADIUS_NORMAL = 2;
        public const int RADIUS_LOW = 3;

        private const int COUNT_CRITICAL = 1;   // 1×1
        private const int COUNT_HIGH = 9;   // 3×3
        private const int COUNT_NORMAL = 25;  // 5×5
        private const int COUNT_LOW = 49;  // 7×7  ← ACTIVE_COUNT
        private const int ACTIVE_COUNT = COUNT_LOW;

        // ────────────────────────────────────────────────────────────
        //  텍스처 풀
        // ────────────────────────────────────────────────────────────
        private const int TEX_POOL_SIZE = ACTIVE_COUNT + COUNT_HIGH; // 58
        private const int MAX_RETIRED = TEX_POOL_SIZE - ACTIVE_COUNT; // 9

        // ────────────────────────────────────────────────────────────
        // 내부 상태
        // ────────────────────────────────────────────────────────────
        private int _gpuReadyCount = 0;

        private readonly Queue<uint> _texPool = new Queue<uint>(TEX_POOL_SIZE);

        // ────────────────────────────────────────────────────────────
        //  내부 데이터 클래스
        // ────────────────────────────────────────────────────────────

        private class CachedTile
        {
            public uint TexId;
            public ulong Handle;
            public float BlendFactor;
            public float FadeSpeed;
        }

        private class RetiredEntry
        {
            public CachedTile Tile;
            public float RetiredAt;
        }

        /// <summary>백그라운드 → 메인스레드로 전달되는 데이터 묶음.</summary>
        private class LoadPayload
        {
            public int Tx;       // Tile 좌표 X
            public int Ty;       // Tile 좌표 Y
            public FeaturePriority Priority;
            public byte[] Buf;      // ArrayPool 반납 필요
        }

        // ────────────────────────────────────────────────────────────
        //  큐 / 상태
        // ────────────────────────────────────────────────────────────

        // 프레임당 업로드 한도
        private const int UPLOAD_PER_FRAME_HIGH = 3;
        private const int UPLOAD_PER_FRAME_NORMAL = 2;
        private const int UPLOAD_PER_FRAME_LOW = 1;
        // Critical 은 전량 소진

        // 메인 → 백그라운드
        private readonly ConcurrentQueue<(int Tx, int Ty)> _requestQueueCritical = new ConcurrentQueue<(int, int)>();
        private readonly ConcurrentQueue<(int Tx, int Ty)> _requestQueueHigh = new ConcurrentQueue<(int, int)>();
        private readonly ConcurrentQueue<(int Tx, int Ty)> _requestQueueNormal = new ConcurrentQueue<(int, int)>();
        private readonly ConcurrentQueue<(int Tx, int Ty)> _requestQueueLow = new ConcurrentQueue<(int, int)>();

        // 백그라운드 → 메인
        private readonly ConcurrentQueue<LoadPayload> _uploadQueueCritical = new ConcurrentQueue<LoadPayload>();
        private readonly ConcurrentQueue<LoadPayload> _uploadQueueHigh = new ConcurrentQueue<LoadPayload>();
        private readonly ConcurrentQueue<LoadPayload> _uploadQueueNormal = new ConcurrentQueue<LoadPayload>();
        private readonly ConcurrentQueue<LoadPayload> _uploadQueueLow = new ConcurrentQueue<LoadPayload>();

        // 중복 요청 방지 (메인스레드 전용)
        private readonly HashSet<(int, int)> _pendingLoads = new HashSet<(int, int)>();

        // 캐시 / 은퇴
        private readonly Dictionary<(int, int), CachedTile> _cache = new Dictionary<(int, int), CachedTile>();
        private readonly Dictionary<(int, int), RetiredEntry> _retiring = new Dictionary<(int, int), RetiredEntry>();

        // GC 절약용 임시 리스트
        private readonly List<(int, int)> _tmpKeys = new List<(int, int)>(64);

        // ────────────────────────────────────────────────────────────
        //  경로 / 파일 인덱스
        // ────────────────────────────────────────────────────────────
        private readonly string _basePath;
        private readonly HashSet<string> _existingFiles;

        // ────────────────────────────────────────────────────────────
        //  현재 Tile 좌표
        // ────────────────────────────────────────────────────────────
        private int _currentTileX = int.MinValue;
        private int _currentTileY = int.MinValue;

        // ────────────────────────────────────────────────────────────
        //  타이밍
        // ────────────────────────────────────────────────────────────
        private const float RETIRE_TTL = 3.0f;
        private const float RETIRE_MIN_AGE = 0.5f;

        // ────────────────────────────────────────────────────────────
        //  속성
        // ────────────────────────────────────────────────────────────
        public int CurrentTileX => _currentTileX;
        public int CurrentTileY => _currentTileY;
        public int CacheCount => _cache.Count;
        public int RetiringCount => _retiring.Count;
        public int PendingLoadsCount => _pendingLoads.Count;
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
        public bool IsGpuReady => _gpuReadyCount >= ACTIVE_COUNT; // 49
        public bool IsPending(int tx, int ty) => _pendingLoads.Contains((tx, ty));

        // ────────────────────────────────────────────────────────────
        //  생성자
        // ────────────────────────────────────────────────────────────
        public FeatureStreamer2(string basePath, HashSet<string> existingFiles = null)
        {
            _basePath = basePath;
            _existingFiles = existingFiles;

            for (int i = 0; i < TEX_POOL_SIZE; i++)
                _texPool.Enqueue(CreateTexture());

            StartBackgroundThread();
        }

        // ────────────────────────────────────────────────────────────
        //  매 프레임
        // ────────────────────────────────────────────────────────────
        /// <summary>
        /// 매 프레임 호출. 업로드 소비 → 페이드인 → 만료 은퇴 정리 순으로 처리하고,
        /// <para>타일 좌표가 변경된 경우에만 요청 큐 플러시 → 범위 밖 은퇴 → 재요청을 수행한다.</para>
        /// </summary>
        public void Update(float currentTime, float deltaTime, float worldX, float worldY)
        {
            DrainUploadQueue();

            // 페이드인
            foreach (var tile in _cache.Values)
            {
                if (tile.BlendFactor >= 1.0f) continue;
                tile.BlendFactor = Math.Min(tile.BlendFactor + tile.FadeSpeed * deltaTime, 1.0f);
            }

            ReleaseExpiredRetired(currentTime);

            GetTileCoord(worldX, worldY, out int tx, out int ty);
            if (tx == _currentTileX && ty == _currentTileY) return;

            _currentTileX = tx;
            _currentTileY = ty;

            // Tile 변경 시: 기존 요청 플러시 → 은퇴 처리 → 중심부터 재요청
            FlushRequestQueues();
            RetireOutOfRange(currentTime);
            TrimRetired(currentTime);
            RefreshVisibleTiles();
        }

        // ────────────────────────────────────────────────────────────
        //  공개 API
        // ────────────────────────────────────────────────────────────
        public uint GetTexture(int tx, int ty) => TryGetTile((tx, ty), out var t) ? t.TexId : 0;
        public ulong GetHandle(int tx, int ty) => TryGetTile((tx, ty), out var t) ? t.Handle : 0UL;
        public float GetBlendFactor(int tx, int ty) => TryGetTile((tx, ty), out var t) ? t.BlendFactor : 0f;

        /// <summary>월드 좌표 → 타일 좌표 변환 (타일 1개 = 월드 1024 단위)</summary>
        public void GetTileCoord(float worldX, float worldY, out int tileX, out int tileY)
        {
            tileX = (int)Math.Floor(worldX / TILE_WORLD_SIZE);
            tileY = (int)Math.Floor(worldY / TILE_WORLD_SIZE);
        }

        // ────────────────────────────────────────────────────────────
        //  내부: 요청 큐 플러시 (Tile 변경 시)
        // ────────────────────────────────────────────────────────────
        private void FlushRequestQueues()
        {
            while (_requestQueueLow.TryDequeue(out _)) { }
            while (_requestQueueNormal.TryDequeue(out _)) { }
            while (_requestQueueHigh.TryDequeue(out _)) { }
            while (_requestQueueCritical.TryDequeue(out _)) { }

            _pendingLoads.Clear();

            //Console.WriteLine($"[FeatureStreamer] FLUSH: 요청 큐 초기화 → tile=({_currentTileX},{_currentTileY})");
        }

        // ────────────────────────────────────────────────────────────
        //  내부: 우선순위 판정
        // ────────────────────────────────────────────────────────────
        private FeaturePriority GetPriority((int x, int y) key)
        {
            int d = Math.Max(Math.Abs(key.x - _currentTileX), Math.Abs(key.y - _currentTileY));
            if (d <= RADIUS_CRITICAL) return FeaturePriority.Critical;
            if (d <= RADIUS_HIGH) return FeaturePriority.High;
            if (d <= RADIUS_NORMAL) return FeaturePriority.Normal;
            if (d <= RADIUS_LOW) return FeaturePriority.Low;
            return FeaturePriority.OutOfRange;
        }

        private bool IsInRange((int x, int y) key) => GetPriority(key) != FeaturePriority.OutOfRange;

        // ────────────────────────────────────────────────────────────
        //  내부: 범위 밖 → 은퇴
        // ────────────────────────────────────────────────────────────
        private void RetireOutOfRange(float currentTime)
        {
            _tmpKeys.Clear();
            foreach (var key in _cache.Keys)
                if (!IsInRange(key)) _tmpKeys.Add(key);

            foreach (var key in _tmpKeys)
            {
                if (_retiring.ContainsKey(key)) { _cache.Remove(key); continue; }
                //Console.WriteLine($"[FeatureStreamer] RETIRE: tile={key}  retiring={_retiring.Count + 1}");
                _retiring[key] = new RetiredEntry { Tile = _cache[key], RetiredAt = currentTime };
                _cache.Remove(key);
            }
        }

        private void TrimRetired(float currentTime)
        {
            while (_retiring.Count > MAX_RETIRED)
            {
                (int, int) oldest = default;
                float oldestTime = float.MaxValue;
                bool found = false;

                foreach (var kv in _retiring)
                {
                    if (IsInRange(kv.Key)) continue;
                    if (currentTime - kv.Value.RetiredAt < RETIRE_MIN_AGE) continue;
                    if (kv.Value.RetiredAt < oldestTime)
                    {
                        oldestTime = kv.Value.RetiredAt;
                        oldest = kv.Key;
                        found = true;
                    }
                }

                if (!found) break;

                ReleaseGpu(_retiring[oldest].Tile);
                _retiring.Remove(oldest);
            }
        }

        private void ReleaseExpiredRetired(float currentTime)
        {
            if (_retiring.Count == 0) return;

            _tmpKeys.Clear();
            foreach (var kv in _retiring)
            {
                if (IsInRange(kv.Key)) continue;
                if (currentTime - kv.Value.RetiredAt >= RETIRE_TTL)
                    _tmpKeys.Add(kv.Key);
            }

            foreach (var key in _tmpKeys)
            {
                ReleaseGpu(_retiring[key].Tile);
                _retiring.Remove(key);
            }
        }

        // ────────────────────────────────────────────────────────────
        //  내부: 보이는 Tile 갱신 — 중심(반경 0)부터 바깥(반경 3) 순으로 적재
        // ────────────────────────────────────────────────────────────
        private void RefreshVisibleTiles()
        {
            for (int radius = 0; radius <= RADIUS_LOW; radius++)
            {
                for (int dy = -radius; dy <= radius; dy++)
                    for (int dx = -radius; dx <= radius; dx++)
                    {
                        // 정확히 이 반경의 링(외곽)만 처리
                        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != radius) continue;

                        var key = (_currentTileX + dx, _currentTileY + dy);
                        var priority = GetPriority(key);

                        // 기존 캐시에 유효한 항목 있으면 스킵
                        if (_cache.TryGetValue(key, out var cached))
                        {
                            if (cached.Handle != 0) continue;

                            Console.WriteLine($"[FeatureStreamer] 불량 엔트리 재로드: tile={key}");
                            ReleaseGpu(cached);
                            _cache.Remove(key);
                        }

                        // 은퇴 목록에서 복귀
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

                        // 이미 요청 중
                        if (_pendingLoads.Contains(key)) continue;

                        EnqueueRequest(key, priority);
                    }
            }
        }

        private void EnqueueRequest((int, int) key, FeaturePriority priority)
        {
            switch (priority)
            {
                case FeaturePriority.Critical:
                    _requestQueueCritical.Enqueue((key.Item1, key.Item2));
                    break;
                case FeaturePriority.High:
                    _requestQueueHigh.Enqueue((key.Item1, key.Item2));
                    break;
                case FeaturePriority.Normal:
                    _requestQueueNormal.Enqueue((key.Item1, key.Item2));
                    break;
                case FeaturePriority.Low:
                    _requestQueueLow.Enqueue((key.Item1, key.Item2));
                    break;
            }
            _pendingLoads.Add(key);
        }

        // ────────────────────────────────────────────────────────────
        //  업로드 큐 소비 (메인스레드)
        //  Critical: 전량 / High: 3 / Normal: 2 / Low: 1 (프레임당)
        // ────────────────────────────────────────────────────────────
        private void DrainUploadQueue()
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

            if (payload.Buf == null)
            {
                //Console.WriteLine($"[FeatureStreamer] UPLOAD SKIP (null buf): tile={key}");
                _pendingLoads.Remove(key);
                return;
            }

            if (!IsInRange(key) || _cache.ContainsKey(key))
            {
                //Console.WriteLine($"[FeatureStreamer] UPLOAD DISCARD (out of range or already cached): tile={key}");
                ReturnBuf(payload.Buf);
                _pendingLoads.Remove(key);
                return;
            }

            uint texId = _texPool.Count > 0 ? _texPool.Dequeue() : CreateTexture();
            //Console.WriteLine($"[FeatureStreamer] UPLOAD GPU: tile={key} texId={texId} pool={_texPool.Count}");
            UploadToGpu(texId, payload.Buf);
            ReturnBuf(payload.Buf);

            ulong handle = MakeResident(texId);
            if (handle == 0)
            {
                //Console.WriteLine($"[FeatureStreamer] UPLOAD FAIL (handle=0): tile={key}");
                _texPool.Enqueue(texId);
                _pendingLoads.Remove(key);
                return;
            }

            float fadeSpeed;
            if (payload.Priority == FeaturePriority.Critical) fadeSpeed = 6.0f;
            else if (payload.Priority == FeaturePriority.High) fadeSpeed = 3.0f;
            else if (payload.Priority == FeaturePriority.Normal) fadeSpeed = 1.5f;
            else fadeSpeed = 0.8f;

            _cache[key] = new CachedTile
            {
                TexId = texId,
                Handle = handle,
                BlendFactor = 0f,
                FadeSpeed = fadeSpeed,
            };
            _gpuReadyCount++;

            //Console.WriteLine($"[FeatureStreamer] UPLOAD OK: tile={key} pri={payload.Priority} handle={handle} cache={_cache.Count}");
            _pendingLoads.Remove(key);
        }

        // ────────────────────────────────────────────────────────────
        //  백그라운드 스레드 — Critical → High → Normal → Low 순 처리
        // ────────────────────────────────────────────────────────────
        private volatile bool _disposed = false;

        private void StartBackgroundThread()
        {
            var thread = new Thread(() =>
            {
                while (!_disposed)
                {
                    try
                    {
                        if (_requestQueueCritical.TryDequeue(out var c))
                        {
                            ProcessRequest(c.Tx, c.Ty, FeaturePriority.Critical);
                            continue;
                        }
                        if (_requestQueueHigh.TryDequeue(out var h))
                        {
                            ProcessRequest(h.Tx, h.Ty, FeaturePriority.High);
                            continue;
                        }
                        if (_requestQueueNormal.TryDequeue(out var n))
                        {
                            ProcessRequest(n.Tx, n.Ty, FeaturePriority.Normal);
                            continue;
                        }
                        if (_requestQueueLow.TryDequeue(out var l))
                        {
                            ProcessRequest(l.Tx, l.Ty, FeaturePriority.Low);
                            continue;
                        }
                        Thread.Sleep(1);
                    }
                    catch (Exception ex)
                    {
                        //Console.WriteLine($"[FeatureStreamer] 백그라운드 예외: {ex.Message}");
                    }
                }
            })
            {
                IsBackground = true,
                Name = "FeatureStreamer.BG"
            };
            thread.Start();
        }

        private void ProcessRequest(int tx, int ty, FeaturePriority priority)
        {
            string path = GetFeaturePath(tx, ty);
            if (!FileExists(path))
            {
                //Console.WriteLine($"[FeatureStreamer] LOAD SKIP (no file): tile=({tx},{ty}) pri={priority}");
                EnqueueFailPayload(tx, ty, priority);
                return;
            }

            //Console.WriteLine($"[FeatureStreamer] LOAD START: tile=({tx},{ty}) pri={priority}");
            byte[] buf = ReadRaw(path);
            if (buf == null)
            {
                //Console.WriteLine($"[FeatureStreamer] LOAD FAIL (read): tile=({tx},{ty}) pri={priority}");
                EnqueueFailPayload(tx, ty, priority);
                return;
            }

            //Console.WriteLine($"[FeatureStreamer] LOAD OK → queue: tile=({tx},{ty}) pri={priority}");
            var payload = new LoadPayload { Tx = tx, Ty = ty, Priority = priority, Buf = buf };
            EnqueueUpload(payload);
        }

        private void EnqueueFailPayload(int tx, int ty, FeaturePriority priority)
        {
            var payload = new LoadPayload { Tx = tx, Ty = ty, Priority = priority, Buf = null };
            EnqueueUpload(payload);
        }

        private void EnqueueUpload(LoadPayload payload)
        {
            switch (payload.Priority)
            {
                case FeaturePriority.Critical: _uploadQueueCritical.Enqueue(payload); break;
                case FeaturePriority.High: _uploadQueueHigh.Enqueue(payload); break;
                case FeaturePriority.Normal: _uploadQueueNormal.Enqueue(payload); break;
                default: _uploadQueueLow.Enqueue(payload); break;
            }
        }

        // ────────────────────────────────────────────────────────────
        //  GPU 헬퍼
        // ────────────────────────────────────────────────────────────
        private static uint CreateTexture()
        {
            uint texId = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2d, texId);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, Gl.CLAMP_TO_EDGE);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, Gl.CLAMP_TO_EDGE);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter, Gl.NEAREST);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter, Gl.NEAREST);
            Gl.TexStorage2D(TextureTarget.Texture2d, 1, InternalFormat.R8ui, TILE_PIXEL_SIZE, TILE_PIXEL_SIZE);
            Gl.BindTexture(TextureTarget.Texture2d, 0);
            return texId;
        }

        private static void UploadToGpu(uint texId, byte[] buf)
        {
            Gl.BindBuffer(BufferTarget.PixelUnpackBuffer, 0);
            Gl.PixelStore((PixelStoreParameter)Gl.UNPACK_ROW_LENGTH, 0);
            Gl.PixelStore((PixelStoreParameter)Gl.UNPACK_SKIP_ROWS, 0);
            Gl.PixelStore((PixelStoreParameter)Gl.UNPACK_SKIP_PIXELS, 0);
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

        private void ReleaseGpu(CachedTile tile)
        {
            if (tile.Handle != 0)
            {
                //Console.WriteLine($"[FeatureStreamer] RELEASE GPU: texId={tile.TexId} handle={tile.Handle} pool={_texPool.Count}");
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

        // ────────────────────────────────────────────────────────────
        //  파일 IO
        // ────────────────────────────────────────────────────────────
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
                        Console.WriteLine(
                            $"[FeatureStreamer] 부분 읽기: {Path.GetFileName(path)}" +
                            $"  read={read}/{TILE_BYTES}");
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

        private bool FileExists(string path)
        {
            string full = Path.GetFullPath(path);
            return _existingFiles != null ? _existingFiles.Contains(full) : File.Exists(path);
        }

        // ────────────────────────────────────────────────────────────
        //  TryGetTile
        // ────────────────────────────────────────────────────────────
        private bool TryGetTile((int, int) key, out CachedTile tile)
        {
            if (_cache.TryGetValue(key, out tile)) return true;
            if (_retiring.TryGetValue(key, out var r) && r.Tile != null)
            {
                tile = r.Tile;
                return true;
            }
            tile = null;
            return false;
        }

        // ────────────────────────────────────────────────────────────
        //  Dispose
        // ────────────────────────────────────────────────────────────
        public void Dispose()
        {
            _disposed = true;

            while (_uploadQueueCritical.TryDequeue(out var p)) ReturnBuf(p.Buf);
            while (_uploadQueueHigh.TryDequeue(out var p)) ReturnBuf(p.Buf);
            while (_uploadQueueNormal.TryDequeue(out var p)) ReturnBuf(p.Buf);
            while (_uploadQueueLow.TryDequeue(out var p)) ReturnBuf(p.Buf);

            foreach (var tile in _cache.Values) ReleaseGpu(tile);
            foreach (var entry in _retiring.Values) ReleaseGpu(entry.Tile);
            _cache.Clear();
            _retiring.Clear();

            while (_texPool.Count > 0) Gl.DeleteTextures(_texPool.Dequeue());
        }

        public void DumpDebugState(int tx, int ty)
        {
            Console.WriteLine("=== FeatureStreamer Debug ===");
            Console.WriteLine($"현재 타일: ({_currentTileX}, {_currentTileY})");
            Console.WriteLine($"캐시 수: {_cache.Count}, 은퇴 중: {_retiring.Count}");
            Console.WriteLine($"텍스처 풀 잔여: {_texPool.Count}/{TEX_POOL_SIZE}");
            Console.WriteLine($"대기 요청: {_pendingLoads.Count}");

            Console.WriteLine($"요청 큐 — Critical:{_requestQueueCritical.Count}" +
                              $" High:{_requestQueueHigh.Count}" +
                              $" Normal:{_requestQueueNormal.Count}" +
                              $" Low:{_requestQueueLow.Count}");

            Console.WriteLine($"업로드 큐 — Critical:{_uploadQueueCritical.Count}" +
                              $" High:{_uploadQueueHigh.Count}" +
                              $" Normal:{_uploadQueueNormal.Count}" +
                              $" Low:{_uploadQueueLow.Count}");

            // 특정 타일 상태 조회
            var key = (tx, ty);
            if (_cache.TryGetValue(key, out var tile))
            {
                Console.WriteLine($"타일({tx},{ty}): 캐시 IN  texId={tile.TexId}" +
                                  $" handle={tile.Handle} blend={tile.BlendFactor:F2}");
            }
            else if (_retiring.TryGetValue(key, out var retired))
            {
                Console.WriteLine($"타일({tx},{ty}): 은퇴 중  texId={retired.Tile.TexId}" +
                                  $" handle={retired.Tile.Handle}");
            }
            else if (_pendingLoads.Contains(key))
            {
                Console.WriteLine($"타일({tx},{ty}): 로드 대기 중");
            }
            else
            {
                Console.WriteLine($"타일({tx},{ty}): 미등록 (요청도 안 된 상태)");
            }
        }
    }
}