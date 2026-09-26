using Common;
using Model3d;
using OpenGL;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using static Terrain.Loader.AsyncHeightmapLoader;

namespace Terrain.Loader
{
    /// <summary>
    /// 하이트맵 로더
    /// 타일 전체를 한 번에 IO → 변환 → GPU 업로드
    /// </summary>
    public class AsyncHeightmapLoader
    {
        private const int MaxUploadsPerFrame = 1; // 튜닝 가능

        private readonly InterpolateMethod _interpolateMethod;
        private readonly uint TileSize = 0;
        private readonly TileFormat _format;
        private readonly int _maxCacheSize;
        private readonly string _tileFileSuffix;
        private readonly bool _keepCpuData;

        // ── LRU 캐시 ──
        private readonly Dictionary<(int, int), CachedTile> _tileCache = new Dictionary<(int, int), CachedTile>();
        private readonly LinkedList<(int, int)> _lruList = new LinkedList<(int, int)>();

        // 변경 후
        private readonly ConcurrentQueue<TileUploadReady> _uploadQueue = new ConcurrentQueue<TileUploadReady>(); //백그라운드 완료 → GPU 업로드 대기 큐
        private readonly Dictionary<(int, int), (CancellationTokenSource Cts, TileUploadReady Ready)> _activeTasks
            = new Dictionary<(int, int), (CancellationTokenSource, TileUploadReady)>(); // 타일별 취소 토큰 (Task 취소 + IsCancelled 플래그 접근용)

        // ── 완료 감지 ──
        private int _generation = 0;
        private int _expectedTileCount = 0;
        private int _uploadedTileCount = 0;
        private bool _uploadJustCompleted = false;
        private int _pendingTaskCount = 0;  // 진행 중인 Task 수 (CheckUploadCompleted 판단용)
        private readonly HashSet<(int, int)> _missingTiles = new HashSet<(int, int)>();  // 파일이 없는 타일

        // ── 통계 ──
        private readonly LoaderStatistics _stats = new LoaderStatistics();

        // ────────────────────────────────────────────────
        // Nested Types
        // ────────────────────────────────────────────────

        private class TileLoadState
        {
            public uint TextureId;
            public int TileX, TileY;
            public AABB3f AABB;
            public string TileDir;
            public float[] CpuBuffer;
            public bool IsComplete;   // 단순 플래그로 변경
        }

        /// <summary>
        /// 백그라운드 완료 후 GPU 업로드 대기 데이터
        /// </summary>
        private class TileUploadReady
        {
            public int TileX, TileY;
            public AABB3f AABB;
            public float[] FloatData;   // R32f 높이맵 (heightmap용)
            public byte[] ByteData;    // raw bytes (normalmap용)
            public float[] CpuBuffer;   // CPU 높이 데이터 (keepCpuData용)
            public byte[] CpuBufferBytes;
            public volatile bool IsCancelled;   // UnloadTile()이 오면 true
            public int Generation;              // 로드 요청 순서 추적용
        }

        private class CachedTile
        {
            public uint TextureId;
            public int TileX, TileY;
            public DateTime LastAccess;
            public float[] CpuData;
            public byte[] CpuDataBytes;
            public AABB3f AABB;
        }

        public class LoaderStatistics
        {
            public int LoadedCount;
            public int CacheHits;
            public int CacheMisses;

            public void Reset()
            {
                LoadedCount = 0;
                CacheHits = 0;
                CacheMisses = 0;
            }
        }

        // ────────────────────────────────────────────────
        // 생성자
        // ────────────────────────────────────────────────

        public AsyncHeightmapLoader(
            string tileFileSuffix,
            TileFormat format,
            InterpolateMethod method,
            int maxCacheSize = 128,
            int maxUploadsPerFrame = 1,     // 하위 호환용, 현재 미사용
            bool keepCpuData = false)
        {
            _interpolateMethod = method;
            _format = format;
            _maxCacheSize = maxCacheSize;
            _tileFileSuffix = tileFileSuffix;
            _keepCpuData = keepCpuData;
            TileSize = _format.TileSize;
        }

        public bool IsTileUploadComplete(int tileX, int tileY)
        {
            lock (_tileCache)
            {
                return _tileCache.ContainsKey((tileX, tileY));
            }
        }

        // ────────────────────────────────────────────────
        // 공개 인터페이스
        // ────────────────────────────────────────────────
        /// <summary>
        /// 타일 세트 변경 시 세대 증가 및 카운터 리셋
        /// </summary>
        public void ResetForNewTileSet()
        {
            Interlocked.Increment(ref _generation);
            Interlocked.Exchange(ref _expectedTileCount, 0);
            Interlocked.Exchange(ref _uploadedTileCount, 0);
            _uploadJustCompleted = false;
        }

        /// <summary>
        /// 타일 로드 요청
        /// filePath: 타일 경로 (디렉토리 추출에만 사용)
        /// </summary>
        public void RequestLoad(string filePath, int tileX, int tileY, int priority = 0)
        {
            var key = (tileX, tileY);

            Interlocked.Increment(ref _expectedTileCount);  // ← 항상 카운트 (맨 위로 이동)

            // 캐시 히트
            lock (_tileCache)
            {
                if (_tileCache.ContainsKey(key))
                {
                    _stats.CacheHits++;
                    _tileCache[key].LastAccess = DateTime.Now;
                    UpdateLRU(key);
                    Interlocked.Increment(ref _uploadedTileCount);  // 즉시 완료
                    return;
                }
            }

            // 이미 진행 중
            lock (_activeTasks)
            {
                if (_activeTasks.ContainsKey(key))
                {
                    Interlocked.Increment(ref _uploadedTileCount);  // ← 추가
                    return;
                }
            }

            _stats.CacheMisses++;

            // 파일 없으면 즉시 완료 처리
            if (!File.Exists(filePath))
            {
                _missingTiles.Add(key);                          // ← 추가
                Interlocked.Increment(ref _uploadedTileCount);
                return;
            }

            // 이하 기존 Task.Run 로직 동일
            string tileDir = Path.GetDirectoryName(filePath);
            AABB3f aabb = (_tileFileSuffix == "_rgb3u8_elev_low")
                ? LoadAABB(filePath, tileX, tileY)
                : LoadDefaultAABB(tileX, tileY);

            int capturedGen = _generation;

            var ready = new TileUploadReady
            {
                TileX = tileX,
                TileY = tileY,
                AABB = aabb,
                Generation = capturedGen,
            };

            var cts = new CancellationTokenSource();

            lock (_activeTasks)
                _activeTasks[key] = (cts, ready);

            Interlocked.Increment(ref _pendingTaskCount);

            Task.Run(() =>
            {
                try
                {
                    if (cts.Token.IsCancellationRequested) return;

                    string path = BuildTilePath(tileDir, tileX, tileY);
                    byte[] raw = File.ReadAllBytes(path);

                    if (cts.Token.IsCancellationRequested) return;

                    if (_tileFileSuffix == "_r32f_elev" || _tileFileSuffix == "_rgb3u8_elev_low")
                    {
                        float[] f32 = new float[raw.Length / 4];
                        System.Buffer.BlockCopy(raw, 0, f32, 0, raw.Length);
                        ready.FloatData = f32;

                        if (_keepCpuData && IsHighRes())
                        {
                            ready.CpuBuffer = new float[f32.Length];
                            Array.Copy(f32, ready.CpuBuffer, f32.Length);
                        }
                        else if (_keepCpuData)
                        {
                            ready.CpuBuffer = f32;
                        }
                    }
                    else if (_tileFileSuffix == "_rgb3u8_elev")
                    {
                        ready.FloatData = DecodeMapboxRGBToR32F(raw);
                    }
                    else
                    {
                        ready.ByteData = raw;
                        if (_keepCpuData)
                            ready.CpuBufferBytes = raw;
                    }

                    if (cts.Token.IsCancellationRequested) return;

                    _uploadQueue.Enqueue(ready);
                }
                finally
                {
                    Interlocked.Decrement(ref _pendingTaskCount);
                }
            }, cts.Token);
        }

        /// <summary>
        /// 파일이 존재하지 않아 로딩을 건너뛴 타일인지 여부
        /// </summary>
        public bool IsTileMissing(int tileX, int tileY)
            => _missingTiles.Contains((tileX, tileY));

        /// <summary>
        /// 타일 언로드
        /// </summary>
        public void UnloadTile(int tileX, int tileY)
        {
            var key = (tileX, tileY);

            // 캐시에서 삭제 (기존 그대로)
            lock (_tileCache)
            {
                if (_tileCache.TryGetValue(key, out CachedTile tile))
                {
                    Gl.DeleteTextures(tile.TextureId);
                    tile.CpuData = null;
                    _tileCache.Remove(key);
                    _lruList.Remove(key);
                }
            }

            // Task 취소 + 큐에 들어간 것도 플래그 처리
            lock (_activeTasks)
            {
                if (_activeTasks.TryGetValue(key, out var entry))
                {
                    entry.Cts.Cancel();        // Task 취소 신호
                    entry.Ready.IsCancelled = true; // 큐에 이미 있어도 Update()에서 버려짐
                    entry.Cts.Dispose();
                    _activeTasks.Remove(key);
                }
            }
        }

        /// <summary>
        /// 타일 텍스처 ID 조회
        /// </summary>
        public uint? GetTileTexture(int tileX, int tileY)
        {
            var key = (tileX, tileY);
            lock (_tileCache)
            {
                if (_tileCache.TryGetValue(key, out CachedTile tile))
                {
                    tile.LastAccess = DateTime.Now;
                    UpdateLRU(key);
                    return tile.TextureId;
                }
            }
            return null;
        }

        public bool HasCachedTile(int tileX, int tileY)
        {
            lock (_tileCache)
                return _tileCache.ContainsKey((tileX, tileY));
        }

        /// <summary>
        /// 업로드 완료 여부 (한 번 true 반환 후 리셋)
        /// </summary>
        public bool CheckUploadCompleted()
        {
            if (_expectedTileCount == 0) return false;  // 아직 세팅 전

            if (_uploadedTileCount >= _expectedTileCount
                && _uploadQueue.IsEmpty
                && _pendingTaskCount == 0)
            {
                _uploadJustCompleted = false;
                return true;
            }
            return false;
        }

        // ────────────────────────────────────────────────
        // Update : 메인 스레드, 매 프레임 호출
        // ────────────────────────────────────────────────

        public void Update()
        {
            int uploaded = 0;

            while (uploaded < MaxUploadsPerFrame && _uploadQueue.TryDequeue(out TileUploadReady ready))
            {
                // 취소되거나 세대가 다르면 버림  ← 수정
                if (ready.IsCancelled || ready.Generation != _generation)
                {
                    ready.FloatData = null;
                    ready.ByteData = null;
                    continue;
                }

                var key = (ready.TileX, ready.TileY);

                lock (_tileCache)
                {
                    if (_tileCache.ContainsKey(key)) continue;
                }

                uint texId = CreateEmptyTexture();

                if (ready.FloatData != null)
                    UploadFloatData(texId, ready.FloatData);
                else if (ready.ByteData != null)
                    UploadByteData(texId, ready.ByteData);

                ready.FloatData = null;
                ready.ByteData = null;

                lock (_activeTasks)
                {
                    if (_activeTasks.TryGetValue(key, out var entry))
                    {
                        entry.Cts.Dispose();
                        _activeTasks.Remove(key);
                    }
                }

                var state = new TileLoadState
                {
                    TextureId = texId,
                    TileX = ready.TileX,
                    TileY = ready.TileY,
                    AABB = ready.AABB,
                    CpuBuffer = ready.CpuBuffer,
                };
                byte[] cpuBytes = ready.CpuBufferBytes;
                ready.CpuBufferBytes = null;
                RegisterToCache(state, cpuBytes: cpuBytes);

                Interlocked.Increment(ref _uploadedTileCount);  // ← 추가
                uploaded++;
                _uploadJustCompleted = true;
            }
        }

        /// <summary>
        /// float[] 데이터를 GPU에 업로드 (R32f)
        /// heightmap 계열 전용 — 백그라운드에서 이미 디코딩 완료된 데이터
        /// </summary>
        private void UploadFloatData(uint textureId, float[] f32)
        {
            int tileSize = (int)_format.TileSize;

            Gl.BindTexture(TextureTarget.Texture2d, textureId);

            var handle = GCHandle.Alloc(f32, GCHandleType.Pinned);
            try
            {
                Gl.TexSubImage2D(
                    TextureTarget.Texture2d, 0,
                    0, 0, tileSize, tileSize,
                    PixelFormat.Red, PixelType.Float,
                    handle.AddrOfPinnedObject());
            }
            finally
            {
                handle.Free();
            }

            Gl.BindTexture(TextureTarget.Texture2d, 0);
        }

        /// <summary>
        /// byte[] 데이터를 GPU에 업로드 (RGB8)
        /// normalmap 계열 전용 — raw bytes 그대로 업로드
        /// </summary>
        private void UploadByteData(uint textureId, byte[] raw)
        {
            int tileSize = (int)_format.TileSize;

            // 정수 포맷(R8ui 등)은 PixelStore 정렬을 1로 명시해야 AMD에서 안전
            Gl.PixelStore(PixelStoreParameter.UnpackAlignment, 1);

            Gl.BindTexture(TextureTarget.Texture2d, textureId);
            
            var handle = GCHandle.Alloc(raw, GCHandleType.Pinned);
            try
            {
                Gl.TexSubImage2D(
                    TextureTarget.Texture2d, 0,
                    0, 0, tileSize, tileSize,
                    _format.PixelFormat,
                    PixelType.UnsignedByte,
                    handle.AddrOfPinnedObject());
            }
            finally { handle.Free(); }

            Gl.PixelStore(PixelStoreParameter.UnpackAlignment, 4);

            Gl.BindTexture(TextureTarget.Texture2d, 0);
        }

        /// <summary>
        /// float32 RAW → CpuBuffer 직독 (변환 없음)
        /// JS Float32Array와 동일한 리틀엔디언, Buffer.BlockCopy 1회
        /// </summary>
        private static void LoadFloat32ToCpuBuffer(float[] cpuBuffer, byte[] raw)
        {
            System.Buffer.BlockCopy(raw, 0, cpuBuffer, 0, raw.Length);
        }

        // ────────────────────────────────────────────────
        // GPU 업로드
        // ────────────────────────────────────────────────

        /// <summary>
        /// 고해상도 타일 전체를 업로드 (1025×1025)
        /// </summary>
        private void UploadFullHighResTile(uint textureId, byte[] raw)
        {
            Gl.BindTexture(TextureTarget.Texture2d, textureId);
            int tileSize = (int)_format.TileSize;

            if (_tileFileSuffix == "_r32f_elev")
            {
                // Float32 직독 → R32F (변환 없음)
                float[] f32 = new float[raw.Length / 4];
                System.Buffer.BlockCopy(raw, 0, f32, 0, raw.Length);
                var handle = GCHandle.Alloc(f32, GCHandleType.Pinned);
                try
                {
                    Gl.TexSubImage2D(
                        TextureTarget.Texture2d, 0,
                        0, 0, tileSize, tileSize,
                        PixelFormat.Red, PixelType.Float,
                        handle.AddrOfPinnedObject());
                }
                finally { handle.Free(); }
            }
            else if (_tileFileSuffix == "_rgb3u8_elev")
            {
                // 기존 Mapbox RGB → R32F (레거시 호환)
                float[] f32 = DecodeMapboxRGBToR32F(raw);
                var handle = GCHandle.Alloc(f32, GCHandleType.Pinned);
                try
                {
                    Gl.TexSubImage2D(
                        TextureTarget.Texture2d, 0,
                        0, 0, tileSize, tileSize,
                        PixelFormat.Red, PixelType.Float,
                        handle.AddrOfPinnedObject());
                }
                finally { handle.Free(); }
            }
            else if (_tileFileSuffix == "_rgb3u8_normal")
            {
                var handle = GCHandle.Alloc(raw, GCHandleType.Pinned);
                try
                {
                    Gl.TexSubImage2D(
                        TextureTarget.Texture2d, 0,
                        0, 0, tileSize, tileSize,
                        PixelFormat.Rgb, 
                        PixelType.UnsignedByte,
                        handle.AddrOfPinnedObject());
                }
                finally { handle.Free(); }
            }
            else if (_tileFileSuffix == "_feature")
            {
                /*
                var handle = GCHandle.Alloc(raw, GCHandleType.Pinned);
                try
                {
                    Gl.TexSubImage2D(
                        TextureTarget.Texture2d, 0,
                        0, 0, tileSize, tileSize,
                        PixelFormat.Red, PixelType.UnsignedByte,
                        handle.AddrOfPinnedObject());
                }
                finally { handle.Free(); }
                */
            }

            Gl.BindTexture(TextureTarget.Texture2d, 0);
        }

        /// <summary>
        /// 저해상도 타일 전체를 업로드 (129×129)
        /// </summary>
        private void UploadFullTile(uint textureId, byte[] raw)
        {
            Gl.BindTexture(TextureTarget.Texture2d, textureId);

            int tileSize = (int)_format.TileSize;

            if (_tileFileSuffix == "_rgb3u8_elev_low")
            {
                float[] f32 = new float[raw.Length / 4];
                System.Buffer.BlockCopy(raw, 0, f32, 0, raw.Length);
                
                var handle = GCHandle.Alloc(f32, GCHandleType.Pinned);
                try
                {
                    Gl.TexSubImage2D(
                        TextureTarget.Texture2d, 0,
                        0, 0, tileSize, tileSize,
                        PixelFormat.Red, PixelType.Float,   // ← HalfFloat → Float
                        handle.AddrOfPinnedObject());
                }
                finally { handle.Free(); }
            }
            else if (_tileFileSuffix == "_rgb3u8_normal_low")
            {
                var handle = GCHandle.Alloc(raw, GCHandleType.Pinned);
                try
                {
                    Gl.TexSubImage2D(
                        TextureTarget.Texture2d, 0,
                        0, 0, tileSize, tileSize,
                        PixelFormat.Rgb, PixelType.UnsignedByte,
                        handle.AddrOfPinnedObject());
                }
                finally { handle.Free(); }
            }

            Gl.BindTexture(TextureTarget.Texture2d, 0);
        }

        // ────────────────────────────────────────────────
        // 텍스처 생성
        // ────────────────────────────────────────────────

        /// <summary>
        /// 빈 텍스처 생성 (GPU 메모리 선점)
        /// TexStorage2D: 불변 스토리지 할당 — AMD 드라이버에서 안정적
        /// 고해상도: 1025×1025, 저해상도: 129×129
        /// </summary>
        private uint CreateEmptyTexture()
        {
            uint texId = Gl.GenTexture();
            int tileSize = (int)_format.TileSize;
            Gl.BindTexture(TextureTarget.Texture2d, texId);

            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, Gl.CLAMP_TO_EDGE);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, Gl.CLAMP_TO_EDGE);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter, (int)_interpolateMethod);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter, (int)_interpolateMethod);

            Gl.TexStorage2D(TextureTarget.Texture2d, 1, _format.InternalFormat, tileSize, tileSize);

            Gl.BindTexture(TextureTarget.Texture2d, 0);
            return texId;
        }

        // ────────────────────────────────────────────────
        // 변환 유틸
        // ────────────────────────────────────────────────

        /// <summary>
        /// Mapbox RGB → float[] (R32F)
        /// height = -10000 + (R*65536 + G*256 + B) * 0.1
        /// </summary>
        private static float[] DecodeMapboxRGBToR32F(byte[] rgb)
        {
            int count = rgb.Length / 3;
            var result = new float[count];
            for (int i = 0; i < count; i++)
            {
                byte r = rgb[i * 3];
                byte g = rgb[i * 3 + 1];
                byte b = rgb[i * 3 + 2];
                result[i] = -10000f + (r * 65536 + g * 256 + b) * 0.1f;
            }
            return result;
        }

        /// <summary>
        /// 고해상도 raw → CpuBuffer 디코딩 (float, 실제 높이값)
        /// 1025×1025 전체를 한 번에 디코딩
        /// </summary>
        private static void DecodeToCpuBuffer(float[] cpuBuffer, byte[] raw, int tileSize)
        {
            int total = tileSize * tileSize;
            for (int i = 0; i < total; i++)
            {
                byte r = raw[i * 3];
                byte g = raw[i * 3 + 1];
                byte b = raw[i * 3 + 2];
                cpuBuffer[i] = -10000f + (r * 65536 + g * 256 + b) * 0.1f;
            }
        }

        /// <summary>
        /// 저해상도 전체 raw → float[] CPU 데이터
        /// </summary>
        private static float[] DecodeLowResToCpu(byte[] raw)
        {
            float[] result = new float[raw.Length / 4];
            System.Buffer.BlockCopy(raw, 0, result, 0, raw.Length);
            return result;
        }

        // ────────────────────────────────────────────────
        // 캐시 관리
        // ────────────────────────────────────────────────

        private void RegisterToCache(TileLoadState state, float[] cpuData = null, byte[] cpuBytes = null)
        {
            var key = (state.TileX, state.TileY);

            lock (_tileCache)
            {
                if (_tileCache.ContainsKey(key))
                {
                    Gl.DeleteTextures(state.TextureId);
                    return;
                }

                if (_tileCache.Count >= _maxCacheSize)
                    EvictOldestTile();

                _tileCache[key] = new CachedTile
                {
                    TextureId = state.TextureId,
                    TileX = state.TileX,
                    TileY = state.TileY,
                    LastAccess = DateTime.Now,
                    CpuData = cpuData ?? state.CpuBuffer,
                    CpuDataBytes = cpuBytes,
                    AABB = state.AABB,
                };
                _lruList.AddFirst(key);
                _stats.LoadedCount++;
            }
        }

        private void UpdateLRU((int, int) key)
        {
            _lruList.Remove(key);
            _lruList.AddFirst(key);
        }

        private void EvictOldestTile()
        {
            if (_lruList.Count == 0) return;

            var oldestKey = _lruList.Last.Value;
            _lruList.RemoveLast();

            if (_tileCache.TryGetValue(oldestKey, out CachedTile tile))
            {
                Gl.DeleteTextures(tile.TextureId);
                tile.CpuData = null;
                _tileCache.Remove(oldestKey);
            }
        }

        public float[] GetCpuData(int tileX, int tileY)
        {
            lock (_tileCache)
            {
                if (_tileCache.TryGetValue((tileX, tileY), out CachedTile tile))
                    return tile.CpuData;
                return null;
            }
        }

        public byte[] GetCpuDataBytes(int tileX, int tileY)
        {
            lock (_tileCache)
            {
                if (_tileCache.TryGetValue((tileX, tileY), out CachedTile tile))
                    return tile.CpuDataBytes;
                return null;
            }
        }

        // ────────────────────────────────────────────────
        // 높이 샘플링 (CPU)
        // ────────────────────────────────────────────────

        /// <summary>
        /// UV 기반 높이 샘플링 (bilinear)
        /// u, v: 0~1 범위, 타일 내 정규화 좌표
        /// </summary>
        public float? SampleHeightByUV(int tileX, int tileY, float u, float v)
        {
            lock (_tileCache)
            {
                if (!_tileCache.TryGetValue((tileX, tileY), out CachedTile tile)) return null;
                if (tile.CpuData == null) return null;

                int size = (int)_format.TileSize;// IsHighRes() ? TileSize : LowTileSize;

                float texelX = u * size - 0.5f;
                float texelY = v * size - 0.5f;

                int ix = (int)Math.Floor(texelX);
                int iy = (int)Math.Floor(texelY);
                float s = texelX - ix;
                float t = texelY - iy;

                ix = Math.Max(0, Math.Min(ix, size - 2));
                iy = Math.Max(0, Math.Min(iy, size - 2));

                float h00 = tile.CpuData[iy * size + ix];
                float h10 = tile.CpuData[iy * size + (ix + 1)];
                float h01 = tile.CpuData[(iy + 1) * size + ix];
                float h11 = tile.CpuData[(iy + 1) * size + (ix + 1)];

                float h0 = h00 * (1f - s) + h10 * s;
                float h1 = h01 * (1f - s) + h11 * s;
                return h0 * (1f - t) + h1 * t;
            }
        }

        /// <summary>
        /// 로컬 픽셀 좌표 기반 높이 샘플링 (bilinear)
        /// localX, localY: 타일 내 픽셀 좌표 (0 ~ TileSize-1)
        /// </summary>
        public float? SampleHeight(int tileX, int tileY, float localX, float localY)
        {
            lock (_tileCache)
            {
                if (!_tileCache.TryGetValue((tileX, tileY), out CachedTile tile)) return null;
                if (tile.CpuData == null) return null;

                int size = (int)_format.TileSize; // IsHighRes() ? TileSize : LowTileSize;

                float texelX = localX - 0.5f;
                float texelY = localY - 0.5f;

                int ix = (int)Math.Floor(texelX);
                int iy = (int)Math.Floor(texelY);
                float s = texelX - ix;
                float t = texelY - iy;

                if (ix < 0 || iy < 0 || ix >= size - 1 || iy >= size - 1)
                    return null;

                float h00 = tile.CpuData[iy * size + ix];
                float h10 = tile.CpuData[iy * size + (ix + 1)];
                float h01 = tile.CpuData[(iy + 1) * size + ix];
                float h11 = tile.CpuData[(iy + 1) * size + (ix + 1)];

                float h0 = h00 * (1.0f - s) + h10 * s;
                float h1 = h01 * (1.0f - s) + h11 * s;
                return h0 * (1.0f - t) + h1 * t;
            }
        }

        // ────────────────────────────────────────────────
        // 경로 유틸
        // ────────────────────────────────────────────────

        /// <summary>
        /// 고해상도 타일 파일 경로
        /// 예) tile_3_5_rgb3u8_elev.raw
        /// </summary>
        private string BuildTilePath(string tileDir, int tileX, int tileY)
        {
            return Path.Combine(tileDir,
                $"tile_{tileX}_{tileY}{_tileFileSuffix}.raw");
        }

        /// <summary>
        /// 저해상도 타일 파일 경로
        /// 예) tile_3_5_rgb3u8_elev_low.raw
        /// </summary>
        private string BuildLowResTilePath(string tileDir, int tileX, int tileY)
        {
            return Path.Combine(tileDir,
                $"tile_{tileX}_{tileY}{_tileFileSuffix}.raw");
        }

        /// <summary>
        /// 고해상도(1025) 여부 판단
        /// </summary>
        private bool IsHighRes() => _format.TileSize >= 1025;

        // ────────────────────────────────────────────────
        // AABB
        // ────────────────────────────────────────────────

        public AABB3f GetTileAABB(int tileX, int tileY)
        {
            lock (_tileCache)
            {
                if (_tileCache.TryGetValue((tileX, tileY), out CachedTile tile))
                    return tile.AABB;
                return new AABB3f(new Vertex3f(0, 0, 0), new Vertex3f(100, 100, 100));
            }
        }

        public void SetTileAABBColor(int tileX, int tileY, Vertex4f color)
        {
            lock (_tileCache)
            {
                if (_tileCache.TryGetValue((tileX, tileY), out CachedTile tile))
                {
                    tile.AABB.Color = color;
                    _tileCache[(tileX, tileY)] = tile;
                }
            }
        }

        private AABB3f LoadDefaultAABB(int tileX, int tileY)
        {
            // 월드 커버리지는 타일당 1024m (경계 공유 픽셀은 월드 크기에 영향 없음)
            const int worldTileSize = 1024;
            float worldX = tileX * worldTileSize;
            float worldY = tileY * worldTileSize;
            return new AABB3f(
                new Vertex3f(worldX, worldY, float.MinValue),
                new Vertex3f(worldX + worldTileSize, worldY + worldTileSize, float.MinValue + 1));
        }

        private AABB3f[] LoadCellAABBs(int tileX, int tileY, string tileDir, int n)
        {
            string path = Path.Combine(tileDir,
                $"tile_{tileX}_{tileY}_aabb_{n}x{n}.raw");

            if (!File.Exists(path)) return null;

            byte[] bytes = File.ReadAllBytes(path);
            int count = n * n;
            var result = new AABB3f[count];

            for (int i = 0; i < count; i++)
            {
                int o = i * 6 * 4;
                float minX = BitConverter.ToSingle(bytes, o);
                float minY = BitConverter.ToSingle(bytes, o + 4);
                float minZ = BitConverter.ToSingle(bytes, o + 8);
                float maxX = BitConverter.ToSingle(bytes, o + 12);
                float maxY = BitConverter.ToSingle(bytes, o + 16);
                float maxZ = BitConverter.ToSingle(bytes, o + 20);
                result[i] = new AABB3f(
                    new Vertex3f(minX, minY, minZ),
                    new Vertex3f(maxX, maxY, maxZ));
            }
            return result;
        }

        private AABB3f LoadAABB(string rawFilePath, int tileX, int tileY)
        {
            const int worldTileSize = 1024;
            float worldX = tileX * worldTileSize;
            float worldY = tileY * worldTileSize;

            string metaPath = rawFilePath
                .Replace("_rgb3u8_elev_low.raw", "_meta.txt")
                .Replace("_height.raw", "_meta.txt"); float minHeight = 0f;
            float maxHeight = 1f;

            if (File.Exists(metaPath))
            {
                string[] lines = File.ReadAllLines(metaPath);
                if (lines.Length >= 3)
                {
                    minHeight = float.Parse(lines[1].Replace("minHeight=", ""));
                    maxHeight = float.Parse(lines[2].Replace("maxHeight=", ""));
                }
                else
                {
                    Console.WriteLine($"[Loader] 메타 파일 형식 오류: {metaPath}");
                }
            }

            return new AABB3f(
                new Vertex3f(worldX, worldY, minHeight),
                new Vertex3f(worldX + worldTileSize, worldY + worldTileSize, maxHeight));
        }

        // ────────────────────────────────────────────────
        // 통계 / 정리
        // ────────────────────────────────────────────────
        public LoaderStatistics GetStatistics() => _stats;

        public void PrintStats()
        {
            Console.WriteLine("═══════════════════════════════════");
            Console.WriteLine($"로드된 타일:     {_stats.LoadedCount}");
            Console.WriteLine($"캐시 크기:       {_tileCache.Count}/{_maxCacheSize}");
            Console.WriteLine($"캐시 히트:       {_stats.CacheHits}");
            Console.WriteLine($"캐시 미스:       {_stats.CacheMisses}");
            Console.WriteLine($"IO 진행 중:      {_pendingTaskCount}");        // Task.Run 중인 것
            Console.WriteLine($"업로드 대기:     {_uploadQueue.Count}");       // IO 끝, GL 대기
            Console.WriteLine($"전체 대기:       {_pendingTaskCount + _uploadQueue.Count}");
            Console.WriteLine("═══════════════════════════════════");
        }

        public void Cleanup()
        {
            // 진행 중인 Task 전부 취소
            lock (_activeTasks)
            {
                foreach (var entry in _activeTasks.Values)
                {
                    entry.Cts.Cancel();
                    entry.Cts.Dispose();
                }
                _activeTasks.Clear();
            }

            // 큐 비우기
            while (_uploadQueue.TryDequeue(out _)) { }

            // 캐시 정리 (기존 그대로)
            lock (_tileCache)
            {
                foreach (var tile in _tileCache.Values)
                    Gl.DeleteTextures(tile.TextureId);
                _tileCache.Clear();
                _lruList.Clear();
            }

            Console.WriteLine("[Loader] 정리 완료");
        }
    }
}