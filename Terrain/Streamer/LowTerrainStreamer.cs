using Common;
using OpenGL;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace Terrain.Loader2
{
    /// <summary>
    /// 저해상도 타일 전용 스트리머.
    /// Update() : IO → GPU 업로드를 1프레임 내 메인스레드에서 즉시 처리한다.
    /// LoadIo() : IO만 수행한다. GPU 텍스처가 불필요한 경우 사용 (ex: curvatureStreamer).
    /// 비동기 없음, 큐 없음, 취소 없음.
    /// </summary>
    public class LowTerrainStreamer : IDisposable, IHeightmapLoader
    {
        private readonly string _basePath;      // 로딩할 기본 폴더
        private readonly string _suffix;        // 확장자
        private readonly TileFormat _format;    // 타일 포맷
        private readonly int _tileRadius;       // 상하좌우로 로딩할 좌표 수
        private readonly int _worldTileSize;    // 타일의 크기 
        private readonly bool _keepCpuData;     // Cpu 데이터 보관유무

        private int _currentTileX = 0;          // 현재 타일 X 좌표
        private int _currentTileY = 0;          // 현재 타일 Y 좌표
        private bool _isAllTilesReady = false;  // 타일 로딩 완료 유무

        /// <summary>
        /// 현재 좌표에서의 타일 캐시
        /// </summary>
        private readonly Dictionary<(int, int), CachedTile> _cache = new Dictionary<(int, int), CachedTile>();

        /// <summary>
        /// 창 밖으로 나갔지만 페이드아웃 동안 GPU 리소스를 유지하는 타일
        /// </summary>
        private readonly Dictionary<(int, int), CachedTile> _retiring = new Dictionary<(int, int), CachedTile>();

        private readonly HashSet<string> _existingFiles;    // 참조만 하므로 생성자 없음
        private HashSet<(int, int)> _nextVisible = new HashSet<(int, int)>();   // GC를 위해 재활용

        private class CachedTile
        {
            public uint TextureId;          // [필수] 텍스처 ID
            public ulong Handle;            // [필수] 텍스처 핸들
            public AABB3f AABB;             // [필수] 타일의 AABB
            public float[] CpuData;         // [선택] 텍스처 실수형 배열, 포맷에 따라 사용하는 배열이 다름
            public byte[] CpuDataBytes;     // [선택] 텍스처 바이트형 배열
        }

        // ── 속성 ─────────────────────────────────────────────────────
        public int CurrentTileX => _currentTileX;
        public int CurrentTileY => _currentTileY;
        public bool IsAllTilesReady => _isAllTilesReady;
        public int TileSize => (int)_format.TileSize;
        public int TileRadius => _tileRadius;

        // ── 생성자 ───────────────────────────────────────────────────
        public LowTerrainStreamer(
            string basePath,
            string tileFileSuffix,
            TileFormat format,
            int tileRadius,
            int worldTileSize,
            bool keepCpuData = false,
            HashSet<string> existingFiles = null)
        {
            _basePath = basePath;
            _suffix = tileFileSuffix;
            _format = format;
            _tileRadius = tileRadius;
            _worldTileSize = worldTileSize;
            _keepCpuData = keepCpuData;
            _existingFiles = existingFiles;
        }

        // ── 매 프레임 ────────────────────────────────────────────────
        public void Update(float worldX, float worldY)
        {
            GetTileCoord(worldX, worldY, out int tx, out int ty);

            if (tx == _currentTileX && ty == _currentTileY) return;

            // 중심 좌표가 바뀌었으므로 타일을 갱신한다.
            _currentTileX = tx;
            _currentTileY = ty;
            _isAllTilesReady = false;



            // 현재 중심에서 주변 타일을 cache에 로드한다.[동기]
            RefreshVisibleTiles();

            _isAllTilesReady = true;
        }

        /// <summary>
        /// IO만 수행한다. GPU 텍스처 업로드 없이 CpuDataBytes만 보관한다.
        /// GPU 텍스처가 불필요한 스트리머(curvatureStreamer 등)에서 사용.
        /// </summary>
        public void LoadIo(float worldX, float worldY)
        {
            GetTileCoord(worldX, worldY, out int tx, out int ty);

            if (tx == _currentTileX && ty == _currentTileY) return;

            _currentTileX = tx;
            _currentTileY = ty;
            _isAllTilesReady = false;

            RefreshVisibleTilesIoOnly();

            _isAllTilesReady = true;
        }

        private void RefreshVisibleTiles()
        {
            _nextVisible.Clear();

            // 기본은 3으로 7*7 타일을 로드한다.
            for (int dy = -_tileRadius; dy <= _tileRadius; dy++)
                for (int dx = -_tileRadius; dx <= _tileRadius; dx++)
                {
                    var key = (_currentTileX + dx, _currentTileY + dy);
                    _nextVisible.Add(key);

                    // 이미 로드되었으면 넘어간다.
                    if (_cache.ContainsKey(key)) continue;

                    // 은퇴 중이던 타일이 다시 창에 들어오면 재로딩 없이 복귀
                    if (_retiring.TryGetValue(key, out var revived))
                    {
                        _retiring.Remove(key);
                        _cache[key] = revived;
                    }
                    else
                    {
                        LoadTile(key.Item1, key.Item2);
                    }
                }

            // 즉시 삭제하지 않고 은퇴 목록으로 이동
            foreach (var key in _cache.Keys.Where(k => !_nextVisible.Contains(k)).ToList())
            {
                _retiring[key] = _cache[key];
                _cache.Remove(key);
            }
        }

        private void RefreshVisibleTilesIoOnly()
        {
            _nextVisible.Clear();

            for (int dy = -_tileRadius; dy <= _tileRadius; dy++)
                for (int dx = -_tileRadius; dx <= _tileRadius; dx++)
                {
                    var key = (_currentTileX + dx, _currentTileY + dy);
                    _nextVisible.Add(key);

                    if (_cache.ContainsKey(key)) continue;

                    if (_retiring.TryGetValue(key, out var revived))
                    {
                        _retiring.Remove(key);
                        _cache[key] = revived;
                    }
                    else
                    {
                        LoadTileIoOnly(key.Item1, key.Item2);
                    }
                }

            foreach (var key in _cache.Keys.Where(k => !_nextVisible.Contains(k)).ToList())
            {
                _retiring[key] = _cache[key];
                _cache.Remove(key);
            }
        }

        /// <summary>페이드아웃이 끝난 뒤 렌더러가 호출. 은퇴 타일의 GPU 리소스를 해제한다.</summary>
        public void ReleaseRetiredTiles()
        {
            foreach (var tile in _retiring.Values)
            {
                if (tile.Handle != 0)
                {
                    Gl.MakeTextureHandleNonResidentARB(tile.Handle);
                    Gl.DeleteTextures(tile.TextureId);
                }
            }
            _retiring.Clear();
        }

        // ── 타일 로드 (IO → GPU 즉시) ────────────────────────────────
        private void LoadTile(int tileX, int tileY)
        {
            string path = GetTilePath(tileX, tileY);
            string fullPath = Path.GetFullPath(path);

            bool exists = _existingFiles != null
                ? _existingFiles.Contains(fullPath)
                : File.Exists(path);

            if (!exists) return;

            byte[] raw;
            try { raw = File.ReadAllBytes(path); }
            catch { return; }

            int expected = _format.GetExpectedFileSize();
            if (raw.Length != expected)
            {
                Console.WriteLine($"[LowStreamer] 크기 불일치 {path} ({raw.Length} != {expected})");
                return;
            }

            uint texId = CreateTexture();
            UploadToGpu(texId, raw);  // 내부에서 풀 사용, 즉시 반납
            ulong handle = Gl.GetTextureHandleARB(texId);
            Gl.MakeTextureHandleResidentARB(handle);

            var tile = new CachedTile { TextureId = texId, Handle = handle, AABB = LoadAABB(path, tileX, tileY) };

            if (_keepCpuData)
            {
                if (_format.InternalFormat == InternalFormat.R32f)
                {
                    // CpuData는 타일 생존 동안 유지해야 하므로 풀 반납 불가 → 그대로 new
                    // 단, UploadToGpu와 중복 변환은 제거
                    float[] f32 = new float[raw.Length / 4];
                    System.Buffer.BlockCopy(raw, 0, f32, 0, raw.Length);
                    tile.CpuData = f32;
                }
                else
                {
                    tile.CpuDataBytes = raw;
                }
            }

            _cache[(tileX, tileY)] = tile;
        }

        // ── 타일 로드 (IO만) ─────────────────────────────────────────
        private void LoadTileIoOnly(int tileX, int tileY)
        {
            string path = GetTilePath(tileX, tileY);
            string fullPath = Path.GetFullPath(path);

            bool exists = _existingFiles != null
                ? _existingFiles.Contains(fullPath)
                : File.Exists(path);

            if (!exists) return;

            byte[] raw;
            try { raw = File.ReadAllBytes(path); }
            catch { return; }

            int expected = _format.GetExpectedFileSize();
            if (raw.Length != expected)
            {
                Console.WriteLine($"[LowStreamer] 크기 불일치 {path} ({raw.Length} != {expected})");
                return;
            }

            // GPU 업로드 없이 CPU 데이터만 보관
            var tile = new CachedTile
            {
                AABB = LoadAABB(path, tileX, tileY),
                CpuDataBytes = raw
            };

            _cache[(tileX, tileY)] = tile;
        }

        private void UnloadTile((int, int) key)
        {
            if (!_cache.TryGetValue(key, out var tile)) return;
            Gl.MakeTextureHandleNonResidentARB(tile.Handle);
            Gl.DeleteTextures(tile.TextureId);
            _cache.Remove(key);
        }

        private uint CreateTexture()
        {
            uint texId = Gl.GenTexture();
            int tileSize = (int)_format.TileSize;

            Gl.BindTexture(TextureTarget.Texture2d, texId);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, Gl.CLAMP_TO_EDGE);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, Gl.CLAMP_TO_EDGE);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter, Gl.LINEAR);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter, Gl.LINEAR);
            Gl.TexStorage2D(TextureTarget.Texture2d, 1, _format.InternalFormat, tileSize, tileSize);
            Gl.BindTexture(TextureTarget.Texture2d, 0);

            return texId;
        }

        private void UploadToGpu(uint texId, byte[] raw)
        {
            int tileSize = (int)_format.TileSize;
            bool isFloat32 = _format.InternalFormat == InternalFormat.R32f;

            Gl.BindTexture(TextureTarget.Texture2d, texId);

            if (isFloat32)
            {
                int count = raw.Length / 4;
                float[] f32 = ArrayPool<float>.Shared.Rent(count);  // 풀에서 빌림
                try
                {
                    System.Buffer.BlockCopy(raw, 0, f32, 0, raw.Length);
                    var h = GCHandle.Alloc(f32, GCHandleType.Pinned);
                    try
                    {
                        Gl.TexSubImage2D(TextureTarget.Texture2d, 0,
                            0, 0, tileSize, tileSize,
                            _format.PixelFormat, PixelType.Float,
                            h.AddrOfPinnedObject());
                    }
                    finally { h.Free(); }
                }
                finally
                {
                    ArrayPool<float>.Shared.Return(f32);  // GPU 업로드 후 즉시 반납
                }
            }
            else
            {
                Gl.PixelStore(PixelStoreParameter.UnpackAlignment, 1);
                var h = GCHandle.Alloc(raw, GCHandleType.Pinned);
                try
                {
                    Gl.TexSubImage2D(TextureTarget.Texture2d, 0,
                        0, 0, tileSize, tileSize,
                        _format.PixelFormat, PixelType.UnsignedByte,
                        h.AddrOfPinnedObject());
                }
                finally { h.Free(); }
                Gl.PixelStore(PixelStoreParameter.UnpackAlignment, 4);
            }

            Gl.BindTexture(TextureTarget.Texture2d, 0);
        }

        // ── AABB ─────────────────────────────────────────────────────
        private AABB3f LoadAABB(string rawPath, int tileX, int tileY)
        {
            string dir = Path.GetDirectoryName(rawPath);
            string meta = Path.Combine(dir, $"tile_{tileX}_{tileY}_meta.txt");

            float minH = 0f, maxH = 1f;
            if (File.Exists(meta))
            {
                foreach (var line in File.ReadAllLines(meta))
                {
                    if (line.StartsWith("minHeight="))
                        float.TryParse(line.Substring(10), out minH);
                    else if (line.StartsWith("maxHeight="))
                        float.TryParse(line.Substring(10), out maxH);
                }
            }

            float wx = tileX * _worldTileSize;
            float wy = tileY * _worldTileSize;
            return new AABB3f(
                new Vertex3f(wx, wy, minH),
                new Vertex3f(wx + _worldTileSize, wy + _worldTileSize, maxH));
        }

        // ── 공개 API ─────────────────────────────────────────────────
        public float? SampleHeight(int tileX, int tileY, float localX, float localY)
        {
            if (!_cache.TryGetValue((tileX, tileY), out var tile)
                || tile.CpuData == null) return null;

            int size = (int)_format.TileSize;
            float texelX = localX - 0.5f;
            float texelY = localY - 0.5f;
            if (texelX < 0 || texelY < 0 || texelX >= size - 1 || texelY >= size - 1)
                return null;

            int ix = (int)Math.Floor(texelX);
            int iy = (int)Math.Floor(texelY);
            float s = texelX - ix;
            float t = texelY - iy;

            float h00 = tile.CpuData[iy * size + ix];
            float h10 = tile.CpuData[iy * size + ix + 1];
            float h01 = tile.CpuData[(iy + 1) * size + ix];
            float h11 = tile.CpuData[(iy + 1) * size + ix + 1];

            return (h00 * (1 - s) + h10 * s) * (1 - t)
                 + (h01 * (1 - s) + h11 * s) * t;
        }

        private bool TryGetTile((int, int) key, out CachedTile tile)
            => _cache.TryGetValue(key, out tile) || _retiring.TryGetValue(key, out tile);

        public uint GetTileTexture(int tileX, int tileY)
            => TryGetTile((tileX, tileY), out var t) ? t.TextureId : 0;

        public ulong GetTileHandle(int tileX, int tileY)
            => TryGetTile((tileX, tileY), out var t) ? t.Handle : 0UL;

        public AABB3f GetTileAABB(int tileX, int tileY)
            => TryGetTile((tileX, tileY), out var t)
               ? t.AABB
               : new AABB3f(new Vertex3f(0, 0, 0), new Vertex3f(1, 1, 1));

        public void GetTileCoord(float worldX, float worldY, out int tileX, out int tileY)
        {
            tileX = (int)Math.Floor(worldX / _worldTileSize);
            tileY = (int)Math.Floor(worldY / _worldTileSize);
        }

        private string GetTilePath(int tx, int ty)
            => Path.Combine(_basePath, $"tile_{tx}_{ty}{_suffix}.raw");

        // ── Dispose ──────────────────────────────────────────────────
        public void Dispose()
        {
            // 타일 캐시의 텍스처와 높이맵 핸들을 해제한다.
            foreach (var tile in _cache.Values)
            {
                if (tile.Handle != 0)
                {
                    Gl.MakeTextureHandleNonResidentARB(tile.Handle);
                    Gl.DeleteTextures(tile.TextureId);
                }
            }
            _cache.Clear();

            ReleaseRetiredTiles();
        }

        public byte[] GetCpuDataBytes(int x, int y)
        {
            if (!TryGetTile((x, y), out var tile)) return null;
            return tile.CpuDataBytes;
        }

        public float[] GetCpuData(int x, int y)
        {
            if (!TryGetTile((x, y), out var tile)) return null;

            // CpuData(float[])가 있으면 그대로 반환
            if (tile.CpuData != null) return tile.CpuData;

            // CpuDataBytes(byte[])가 있으면 float[]로 변환해서 반환
            if (tile.CpuDataBytes != null)
            {
                float[] f32 = new float[tile.CpuDataBytes.Length / 4];
                System.Buffer.BlockCopy(tile.CpuDataBytes, 0, f32, 0, tile.CpuDataBytes.Length);
                return f32;
            }

            return null;
        }

        public bool IsTileMissing(int x, int y)
        {
            // 캐시·은퇴 목록 모두에 없으면 → 미존재
            if (TryGetTile((x, y), out _)) return false;

            // 파일 자체가 존재하는지 확인
            string path = GetTilePath(x, y);
            string fullPath = Path.GetFullPath(path);

            return _existingFiles != null
                ? !_existingFiles.Contains(fullPath)
                : !File.Exists(path);
        }
    }
}