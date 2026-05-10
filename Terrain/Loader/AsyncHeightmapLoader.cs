using Common;
using Model3d;
using OpenGL;
using System;
using System.Collections.Generic;
using System.IO;

namespace Terrain
{
    /// <summary>
    /// 서브타일 기반 하이트맵 로더
    /// 프레임당 서브타일(256×256) 1개씩 IO → 변환 → GPU 업로드 완결
    /// </summary>
    public class AsyncHeightmapLoader
    {
        // ── 서브타일 상수 ──
        private const int SubTileSize = 256;
        private const int SubTilesPerAxis = 4;       // 1024 / 256

        private readonly TileFormat _format;
        private readonly int _maxCacheSize;
        private readonly string _tileFileSuffix;
        private readonly bool _keepCpuData;

        // ── LRU 캐시 ──
        private readonly Dictionary<(int, int), CachedTile> _tileCache = new Dictionary<(int, int), CachedTile>();
        private readonly LinkedList<(int, int)> _lruList = new LinkedList<(int, int)>();

        // ── 서브타일 로딩 진행 큐 ──
        private readonly Queue<TileLoadState> _activeTiles = new Queue<TileLoadState>();

        // ── 완료 감지 ──
        private bool _uploadJustCompleted = false;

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
            public int NextSubTileX;             // 0~3
            public int NextSubTileY;             // 0~3
            public string TileDir;
            public float[] CpuBuffer;               // keepCpuData=true 일 때만
            public bool IsComplete => NextSubTileY >= SubTilesPerAxis;
        }

        private class CachedTile
        {
            public uint TextureId;
            public int TileX, TileY;
            public DateTime LastAccess;
            public float[] CpuData;
            public AABB3f AABB;
            public int TotalSubTiles;      // 전체 서브타일 수
            public int UploadedSubTiles;   // 업로드 완료된 서브타일 수
            public bool IsFullyUploaded => UploadedSubTiles >= TotalSubTiles && TotalSubTiles > 0;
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
            int maxCacheSize = 128,
            int maxUploadsPerFrame = 1,      // 하위 호환용, 현재 미사용
            bool keepCpuData = false)
        {
            _format = format;
            _maxCacheSize = maxCacheSize;
            _tileFileSuffix = tileFileSuffix;
            _keepCpuData = keepCpuData;
        }

        public bool IsTileUploadComplete(int tileX, int tileY)
        {
            if (!_tileCache.TryGetValue((tileX, tileY), out var entry)) return false;
            return entry.IsFullyUploaded;
        }

        // ────────────────────────────────────────────────
        // 공개 인터페이스
        // ────────────────────────────────────────────────

        /// <summary>
        /// 타일 로드 요청
        /// filePath: 기존 전체 타일 경로 (서브타일 경로 조립에 디렉토리만 사용)
        /// </summary>
        public void RequestLoad(string filePath, int tileX, int tileY, int priority = 0)
        {
            var key = (tileX, tileY);

            lock (_tileCache)
            {
                if (_tileCache.ContainsKey(key))
                {
                    _stats.CacheHits++;
                    _tileCache[key].LastAccess = DateTime.Now;
                    UpdateLRU(key);
                    return;
                }
            }

            // 이미 진행 중인 타일인지 확인
            foreach (var active in _activeTiles)
            {
                if (active.TileX == tileX && active.TileY == tileY) return;
            }

            _stats.CacheMisses++;

            string tileDir = Path.GetDirectoryName(filePath);
            // ← 메타 파일은 elev_low 전용, 나머지는 DefaultAABB
            AABB3f aabb = (_tileFileSuffix == "_rgb3u8_elev_low")
                ? LoadAABB(filePath, tileX, tileY)
                : LoadDefaultAABB(tileX, tileY);


            uint textureId = CreateEmptyTexture();

            _activeTiles.Enqueue(new TileLoadState
            {
                TextureId = textureId,
                TileX = tileX,
                TileY = tileY,
                AABB = aabb,
                NextSubTileX = 0,
                NextSubTileY = 0,
                TileDir = tileDir,
                CpuBuffer = _keepCpuData && IsHighRes()
                    ? new float[(int)(_format.TileSize * _format.TileSize)]
                    : null
            });
        }

        /// <summary>
        /// 타일 언로드
        /// </summary>
        public void UnloadTile(int tileX, int tileY)
        {
            var key = (tileX, tileY);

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

            // 진행 중인 서브타일 로딩도 취소
            // Queue는 임의 제거가 안 되므로 완료 플래그로 처리
            foreach (var active in _activeTiles)
            {
                if (active.TileX == tileX && active.TileY == tileY)
                {
                    // NextSubTileY를 최대값으로 올려 IsComplete = true → Dequeue 시 버려짐
                    active.NextSubTileY = SubTilesPerAxis;
                    Gl.DeleteTextures(active.TextureId);
                    active.TextureId = 0;
                    break;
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
            {
                return _tileCache.ContainsKey((tileX, tileY));
            }
        }

        /// <summary>
        /// 업로드 완료 여부 (한 번 true 반환 후 리셋)
        /// </summary>
        public bool CheckUploadCompleted()
        {
            bool result = _uploadJustCompleted;
            if (result) _uploadJustCompleted = false;
            return result;
        }

        // ────────────────────────────────────────────────
        // ProcessUploads : 메인 스레드, 매 프레임 호출
        // ────────────────────────────────────────────────

        public void ProcessUploads()
        {
            if (IsHighRes())
                ProcessHighRes();
            else
                ProcessLowRes();
        }

        /// <summary>
        /// 고해상도 (1024): 서브타일 1개씩 처리
        /// </summary>
        private void ProcessHighRes()
        {
            if (_activeTiles.Count == 0) return;

            TileLoadState state = _activeTiles.Peek();

            // 취소된 타일 (UnloadTile 호출로 TextureId=0 인 경우)
            if (state.TextureId == 0)
            {
                _activeTiles.Dequeue();
                return;
            }

            var key = (state.TileX, state.TileY);

            // 이미 캐시에 등록된 경우 (중복 방지)
            lock (_tileCache)
            {
                if (_tileCache.ContainsKey(key))
                {
                    Gl.DeleteTextures(state.TextureId);
                    _activeTiles.Dequeue();
                    return;
                }
            }

            int sx = state.NextSubTileX;
            int sy = state.NextSubTileY;

            // ── IO ──
            string path = BuildSubTilePath(state.TileDir, state.TileX, state.TileY, sx, sy);
            if (!File.Exists(path))
            {
                Console.WriteLine($"[Loader] 서브타일 없음: {path}");
                _activeTiles.Dequeue();
                Gl.DeleteTextures(state.TextureId);
                return;
            }

            byte[] raw = File.ReadAllBytes(path);   // ~128KB

            // ── 변환 + GPU 업로드 ──
            UploadSubTile(state, sx, sy, raw);

            // ── CPU 버퍼 누적 (keepCpuData) ──
            if (state.CpuBuffer != null)
                AccumulateCpuBuffer(state.CpuBuffer, raw, sx, sy);

            // ── 다음 서브타일로 ──
            state.NextSubTileX++;
            if (state.NextSubTileX >= SubTilesPerAxis)
            {
                state.NextSubTileX = 0;
                state.NextSubTileY++;
            }

            // ── 완료 ──
            if (state.IsComplete)
            {
                _activeTiles.Dequeue();
                RegisterToCache(state);
                _uploadJustCompleted = true;
            }
        }

        /// <summary>
        /// 저해상도 (128): 파일 전체를 한 번에 처리
        /// </summary>
        private void ProcessLowRes()
        {
            if (_activeTiles.Count == 0) return;

            TileLoadState state = _activeTiles.Dequeue();

            if (state.TextureId == 0) return;   // 취소된 타일

            var key = (state.TileX, state.TileY);
            lock (_tileCache)
            {
                if (_tileCache.ContainsKey(key))
                {
                    Gl.DeleteTextures(state.TextureId);
                    return;
                }
            }

            string path = BuildLowResTilePath(state.TileDir, state.TileX, state.TileY);
            if (!File.Exists(path))
            {
                Console.WriteLine($"[Loader] 저해상도 타일 없음: {path}");
                Gl.DeleteTextures(state.TextureId);
                return;
            }

            byte[] raw = File.ReadAllBytes(path);

            // 변환 → 텍스처 전체 업로드
            UploadFullTile(state.TextureId, raw);

            // CPU 버퍼 (저해상도도 keepCpuData 지원)
            float[] cpuData = null;
            if (_keepCpuData)
                cpuData = DecodeLowResToCpu(raw);

            RegisterToCache(state, cpuData);
            _uploadJustCompleted = true;
        }

        // ────────────────────────────────────────────────
        // GPU 업로드
        // ────────────────────────────────────────────────

        /// <summary>
        /// 서브타일 1개를 TexSubImage2D로 업로드
        /// </summary>
        private void UploadSubTile(TileLoadState state, int sx, int sy, byte[] raw)
        {
            int tileSize = (int)_format.TileSize;
            int xOffset = sx * SubTileSize;
            int yOffset = sy * SubTileSize;

            Gl.BindTexture(TextureTarget.Texture2d, state.TextureId);

            if (_tileFileSuffix == "_rgb3u8_elev")
            {
                // Mapbox RGB → R16F
                ushort[] half = DecodeMapboxRGBToHalf(raw);
                Gl.TexSubImage2D(
                    TextureTarget.Texture2d, 0,
                    xOffset, yOffset,
                    SubTileSize, SubTileSize,
                    PixelFormat.Red, PixelType.HalfFloat,
                    half);
            }
            else if (_tileFileSuffix == "_rgb3u8_normal")
            {
                // RGB byte 그대로 → Rgb8
                Gl.TexSubImage2D(
                    TextureTarget.Texture2d, 0,
                    xOffset, yOffset,
                    SubTileSize, SubTileSize,
                    PixelFormat.Rgb, PixelType.UnsignedByte,
                    raw);
            }
            else if (_tileFileSuffix == "_feature")
            {
                // byte 그대로 → R8
                Gl.TexSubImage2D(
                    TextureTarget.Texture2d, 0,
                    xOffset, yOffset,
                    SubTileSize, SubTileSize,
                    PixelFormat.Red, PixelType.UnsignedByte,
                    raw);
            }

            Gl.BindTexture(TextureTarget.Texture2d, 0);
        }

        /// <summary>
        /// 저해상도 타일 전체를 TexImage2D로 업로드
        /// </summary>
        private void UploadFullTile(uint textureId, byte[] raw)
        {
            int size = (int)_format.TileSize;

            Gl.BindTexture(TextureTarget.Texture2d, textureId);

            if (_tileFileSuffix == "_rgb3u8_elev_low")
            {
                ushort[] half = DecodeMapboxRGBToHalf(raw);
                Gl.TexImage2D(
                    TextureTarget.Texture2d, 0,
                    InternalFormat.R16f,
                    size, size, 0,
                    PixelFormat.Red, PixelType.HalfFloat,
                    half);
            }
            else if (_tileFileSuffix == "_rgb3u8_normal_low")
            {
                Gl.TexImage2D(
                    TextureTarget.Texture2d, 0,
                    InternalFormat.Rgb8,
                    size, size, 0,
                    PixelFormat.Rgb, PixelType.UnsignedByte,
                    raw);
            }

            Gl.BindTexture(TextureTarget.Texture2d, 0);
        }

        // ────────────────────────────────────────────────
        // 텍스처 생성
        // ────────────────────────────────────────────────

        /// <summary>
        /// 빈 텍스처 생성 (GPU 메모리 선점)
        /// </summary>
        private uint CreateEmptyTexture()
        {
            int size = (int)_format.TileSize;

            uint texId = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2d, texId);

            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, Gl.CLAMP_TO_EDGE);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, Gl.CLAMP_TO_EDGE);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter, Gl.LINEAR);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter, Gl.LINEAR);

            if (IsHighRes())
            {
                // 서브타일 방식: InternalFormat 결정
                InternalFormat internalFmt = _tileFileSuffix == "_rgb3u8_normal"
                    ? InternalFormat.Rgb8
                    : _tileFileSuffix == "_feature"
                        ? InternalFormat.R8
                        : InternalFormat.R16f;   // _rgb3u8_elev

                PixelFormat pixFmt = _tileFileSuffix == "_rgb3u8_normal"
                    ? PixelFormat.Rgb
                    : PixelFormat.Red;

                Gl.TexImage2D(
                    TextureTarget.Texture2d, 0,
                    internalFmt,
                    size, size, 0,
                    pixFmt, PixelType.UnsignedByte,
                    IntPtr.Zero);
            }
            else
            {
                // 저해상도: 포맷 그대로
                Gl.TexImage2D(
                    TextureTarget.Texture2d, 0,
                    _format.InternalFormat,
                    size, size, 0,
                    _format.PixelFormat, PixelType.UnsignedByte,
                    IntPtr.Zero);
            }

            Gl.BindTexture(TextureTarget.Texture2d, 0);
            return texId;
        }

        // ────────────────────────────────────────────────
        // 변환 유틸
        // ────────────────────────────────────────────────

        /// <summary>
        /// Mapbox RGB → R16F (ushort half-float)
        /// height = -10000 + (R*65536 + G*256 + B) * 0.1
        /// </summary>
        private static ushort[] DecodeMapboxRGBToHalf(byte[] rgb)
        {
            int count = rgb.Length / 3;
            var result = new ushort[count];

            for (int i = 0; i < count; i++)
            {
                byte r = rgb[i * 3 + 0];
                byte g = rgb[i * 3 + 1];
                byte b = rgb[i * 3 + 2];
                float h = -10000f + (r * 65536 + g * 256 + b) * 0.1f;
                result[i] = FloatToHalf(h);
            }
            return result;
        }

        /// <summary>
        /// float → half (ushort) 비트 변환 (.NET Framework 4.7.2 호환)
        /// </summary>
        private static ushort FloatToHalf(float value)
        {
            int bits = BitConverter.ToInt32(BitConverter.GetBytes(value), 0);

            int sign = (bits >> 31) & 0x1;
            int exponent = (bits >> 23) & 0xFF;
            int mantissa = bits & 0x7FFFFF;

            // 특수값 처리 (NaN, Inf)
            if (exponent == 0xFF)
                return (ushort)((sign << 15) | 0x7C00 | (mantissa != 0 ? 0x200 : 0));

            // float 지수 → half 지수 (bias: 127 → 15)
            int halfExp = exponent - 127 + 15;

            if (halfExp >= 31)   // 오버플로 → Inf
                return (ushort)((sign << 15) | 0x7C00);

            if (halfExp <= 0)    // 언더플로 → 0 또는 서브노멀
            {
                if (halfExp < -10) return (ushort)(sign << 15);
                mantissa = (mantissa | 0x800000) >> (1 - halfExp);
                return (ushort)((sign << 15) | (mantissa >> 13));
            }

            return (ushort)((sign << 15) | (halfExp << 10) | (mantissa >> 13));
        }

        /// <summary>
        /// 서브타일 raw → CpuBuffer 누적 (float, 실제 높이값)
        /// </summary>
        private static void AccumulateCpuBuffer(float[] cpuBuffer, byte[] raw, int sx, int sy)
        {
            int tileSize = 1024;

            for (int row = 0; row < SubTileSize; row++)
            {
                for (int col = 0; col < SubTileSize; col++)
                {
                    int srcIdx = (row * SubTileSize + col) * 3;
                    byte r = raw[srcIdx];
                    byte g = raw[srcIdx + 1];
                    byte b = raw[srcIdx + 2];
                    float h = -10000f + (r * 65536 + g * 256 + b) * 0.1f;

                    int dstIdx = (sy * SubTileSize + row) * tileSize
                               + (sx * SubTileSize + col);
                    cpuBuffer[dstIdx] = h;
                }
            }
        }

        /// <summary>
        /// 저해상도 전체 raw → float[] CPU 데이터
        /// </summary>
        private static float[] DecodeLowResToCpu(byte[] rgb)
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

        // ────────────────────────────────────────────────
        // 캐시 관리
        // ────────────────────────────────────────────────

        private void RegisterToCache(TileLoadState state, float[] cpuData = null)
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
                    AABB = state.AABB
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

        // ────────────────────────────────────────────────
        // 높이 샘플링 (CPU)
        // ────────────────────────────────────────────────

        public float? SampleHeightByUV(int tileX, int tileY, float u, float v)
        {
            lock (_tileCache)
            {
                if (!_tileCache.TryGetValue((tileX, tileY), out CachedTile tile)) return null;
                if (tile.CpuData == null) return null;

                int size = (int)_format.TileSize;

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

        public float? SampleHeight(int tileX, int tileY, float localX, float localY)
        {
            lock (_tileCache)
            {
                if (!_tileCache.TryGetValue((tileX, tileY), out CachedTile tile)) return null;
                if (tile.CpuData == null) return null;

                int size = (int)_format.TileSize;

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
            int tileSize = 1024;
            float worldX = tileX * tileSize;
            float worldY = tileY * tileSize;
            return new AABB3f(
                new Vertex3f(worldX, worldY, float.MinValue),
                new Vertex3f(worldX + tileSize, worldY + tileSize, float.MinValue + 1));
        }

        private AABB3f LoadAABB(string rawFilePath, int tileX, int tileY)
        {
            int tileSize = 1024;
            float worldX = tileX * tileSize;
            float worldY = tileY * tileSize;

            // _rgb3u8_elev_low.raw → _meta.txt
            string metaPath = rawFilePath.Replace("_rgb3u8_elev_low.raw", "_meta.txt");
            float minHeight = 0f;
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
                new Vertex3f(worldX + tileSize, worldY + tileSize, maxHeight));
        }

        // ────────────────────────────────────────────────
        // 경로 유틸
        // ────────────────────────────────────────────────

        /// <summary>
        /// 서브타일 파일 경로
        /// 예) tile_3_5_0x0_rgb3u8_elev.raw
        /// </summary>
        private string BuildSubTilePath(string tileDir, int tileX, int tileY, int sx, int sy)
        {
            return Path.Combine(tileDir,
                $"tile_{tileX}_{tileY}_{sx}x{sy}{_tileFileSuffix}.raw");
        }

        /// <summary>
        /// 저해상도 타일 파일 경로 (서브타일 없음)
        /// 예) tile_3_5_rgb3u8_elev_low.raw
        /// </summary>
        private string BuildLowResTilePath(string tileDir, int tileX, int tileY)
        {
            return Path.Combine(tileDir,
                $"tile_{tileX}_{tileY}{_tileFileSuffix}.raw");
        }

        /// <summary>
        /// 고해상도(1024) 여부 판단
        /// </summary>
        private bool IsHighRes() => _format.TileSize >= 1024;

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
            Console.WriteLine($"대기 중 타일:    {_activeTiles.Count}");
            Console.WriteLine("═══════════════════════════════════");
        }

        public void Cleanup()
        {
            lock (_tileCache)
            {
                foreach (var tile in _tileCache.Values)
                    Gl.DeleteTextures(tile.TextureId);
                _tileCache.Clear();
                _lruList.Clear();
            }

            _activeTiles.Clear();
            Console.WriteLine("[Loader] 정리 완료");
        }
    }
}