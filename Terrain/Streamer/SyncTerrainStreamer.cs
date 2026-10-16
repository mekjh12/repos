using Common;
using OpenGL;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Terrain.Loader2;

namespace Terrain.Streamer
{
    /// <summary>
    /// 동기 타일 전용 스트리머.
    /// Update() : IO → GPU 업로드를 1프레임 내 메인스레드에서 즉시 처리한다.
    /// LoadIo() : IO만 수행한다. GPU 텍스처가 불필요한 경우 사용 (ex: curvatureStreamer).
    /// 비동기 없음, 큐 없음, 취소 없음.
    /// </summary>
    public class SyncTerrainStreamer : BaseStreamer, IDisposable, IHeightmapLoader
    {
        private readonly string _basePath;                  // 로딩할 기본 폴더
        private readonly string _tileName;                  // 타일 이름 (tile_0_0.raw) 
        private readonly string _suffix;                    // 확장자
        private readonly int _tileRadius;                   // 상하좌우로 로딩할 좌표 수
        private readonly bool _keepCpuData;                 // Cpu 데이터 보관유무

        private int _currentTileX = int.MinValue;                      // 현재 타일 X 좌표
        private int _currentTileY = int.MinValue;                      // 현재 타일 Y 좌표
        private readonly HashSet<string> _existingFiles;    // 참조만 하므로 생성자 없음

        /// <summary>창 밖으로 나갔지만 페이드아웃 동안 GPU 리소스를 유지하는 타일</summary>
        private readonly Dictionary<(int, int), CachedTile> _retiring = new Dictionary<(int, int), CachedTile>();
        /// <summary>GC를 위해 재활용</summary>
        private HashSet<(int, int)> _nextVisible = new HashSet<(int, int)>();

        // ── 속성 ─────────────────────────────────
        public int CurrentTileX => _currentTileX;
        public int CurrentTileY => _currentTileY;
        public int TileSize => (int)_format.TileSize;
        public int TileRadius => _tileRadius;

        // ── 생성자 ───────────────────────────────
        public SyncTerrainStreamer(
            string basePath,
            string tileName,
            string tileFileSuffix,
            TileFormat format,
            int tileRadius,
            int worldTileSize,
            bool keepCpuData = false,
            HashSet<string> existingFiles = null): base(format, worldTileSize)
        {
            _basePath = basePath;
            _tileName = tileName;
            _suffix = tileFileSuffix;
            _tileRadius = tileRadius;
            _keepCpuData = keepCpuData;
            _existingFiles = existingFiles;
        }

        // ── 매 프레임 ────────────────────────────────────────────────
        /// <summary>
        /// 타일 좌표를 계산하여 업데이트하고, 필요 시 IO → GPU 업로드를 수행한다.
        /// <para>* 중심 좌표가 바뀌었으면 타일을 갱신한다.</para>
        /// <para>* 중심 좌표가 바뀌지 않으면 다음 프레임까지 갱신하지 않는다.</para>
        /// </summary>
        /// <param name="worldX"></param>
        /// <param name="worldY"></param>
        public void Update(float worldX, float worldY)
        {
            GetTileCoord(worldX, worldY, out int tx, out int ty);

            if (tx == _currentTileX && ty == _currentTileY) return;

            // 중심 좌표가 바뀌었으므로 타일을 갱신한다.
            _currentTileX = tx;
            _currentTileY = ty;

            // 현재 중심에서 주변 타일을 cache에 로드한다.[동기]
            RefreshVisibleTiles(gpuUpload: true);
        }

        /// <summary>
        /// IO만 수행한다. GPU 텍스처 업로드 없이 CpuDataBytes만 보관한다.
        /// GPU 텍스처가 불필요한 스트리머(curvatureStreamer 등)에서 사용.
        /// </summary>
        public void LoadIO(float worldX, float worldY)
        {
            GetTileCoord(worldX, worldY, out int tx, out int ty);

            if (tx == _currentTileX && ty == _currentTileY) return;

            _currentTileX = tx;
            _currentTileY = ty;

            RefreshVisibleTiles(gpuUpload: false);
        }

        /// <summary>
        /// 페이드아웃이 끝난 뒤 렌더러가 호출. 은퇴 타일의 GPU 리소스를 해제한다.
        /// </summary>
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


        private void RefreshVisibleTiles(bool gpuUpload = true)
        {
            _nextVisible.Clear();

            // 현재 중심 타일 좌표를 기준으로 반경만큼의 타일을 로드한다.
            for (int dy = -_tileRadius; dy <= _tileRadius; dy++)
                for (int dx = -_tileRadius; dx <= _tileRadius; dx++)
                {
                    // 현재 중심 좌표에서 상대 좌표를 더해 타일 키를 생성한다.
                    var key = (_currentTileX + dx, _currentTileY + dy);
                    _nextVisible.Add(key);

                    // 이미 캐시에 존재하면 로드하지 않는다.
                    if (_cache.ContainsKey(key)) continue;

                    // 캐시에 없으면 은퇴 타일에서 재활용하거나 새로 로드한다.
                    if (_retiring.TryGetValue(key, out var revived))
                    {
                        _retiring.Remove(key);
                        _cache[key] = revived;
                    }
                    else
                    {
                        LoadTile(key.Item1, key.Item2, gpuUpload);
                    }
                }

            // 현재 보이는 타일(윈도우 창)이 아닌 캐시 타일은 은퇴 목록으로 이동한다.
            foreach (var key in _cache.Keys.Where(k => !_nextVisible.Contains(k)).ToList())
            {
                _retiring[key] = _cache[key];
                _cache.Remove(key);
            }
        }

        // ── 타일 로드 (IO → GPU 즉시) ────────────────────────────────
        private void LoadTile(int tileX, int tileY, bool gpuUpload = true)
        {
            string path = GetTilePath(tileX, tileY);
            string fullPath = Path.GetFullPath(path);

            bool exists = _existingFiles != null
                ? _existingFiles.Contains(fullPath)
                : File.Exists(path);

            if (!exists) return;

            int expected = _format.GetExpectedFileSize();

            // IO Only일 때는 항상 raw를 tile이 소유 (new)
            // GPU 업로드 시에는 keepCpuData+byte 케이스만 new, 나머지는 풀
            bool keepRawAsBytes = !gpuUpload
                               || (_keepCpuData && _format.InternalFormat != InternalFormat.R32f);

            byte[] raw = keepRawAsBytes
                ? new byte[expected]
                : ArrayPool<byte>.Shared.Rent(expected);

            try
            {
                int bytesRead;
                try
                {
                    using (var fs = new FileStream(path, FileMode.Open,
                                       FileAccess.Read, FileShare.Read,
                                       bufferSize: 4096, useAsync: false))
                    {
                        bytesRead = fs.Read(raw, 0, expected);
                    }
                }
                catch { return; }

                if (bytesRead != expected)
                {
                    Console.WriteLine($"[SyncTerrainStreamer] 크기 불일치 {path} ({bytesRead} != {expected})");
                    return;
                }

                var tile = new CachedTile
                {
                    AABB = LoadAABB(path, tileX, tileY)
                };

                if (gpuUpload)
                {
                    uint texId = CreateTexture(_format);
                    UploadToGpu(texId, raw);
                    tile.TextureId = texId;
                    tile.Handle = Gl.GetTextureHandleARB(texId);
                    Gl.MakeTextureHandleResidentARB(tile.Handle);

                    if (_keepCpuData)
                    {
                        if (_format.InternalFormat == InternalFormat.R32f)
                        {
                            float[] f32 = new float[expected / 4];
                            System.Buffer.BlockCopy(raw, 0, f32, 0, expected);
                            tile.CpuData = f32;
                            // raw는 풀 버퍼 → finally에서 반납
                        }
                        else
                        {
                            tile.CpuDataBytes = raw;
                            raw = null;     // tile이 소유 → 풀 반납 스킵
                        }
                    }
                }
                else
                {
                    // IO Only: raw는 이미 new → tile에 그대로 넘김
                    tile.CpuDataBytes = raw;
                    raw = null;
                }

                _cache[(tileX, tileY)] = tile;
            }
            finally
            {
                if (raw != null && !keepRawAsBytes)
                    ArrayPool<byte>.Shared.Return(raw);
            }
        }

        private void UnloadTile((int, int) key)
        {
            if (!_cache.TryGetValue(key, out var tile)) return;
            Gl.MakeTextureHandleNonResidentARB(tile.Handle);
            Gl.DeleteTextures(tile.TextureId);
            _cache.Remove(key);
        }

        // ── AABB ─────────────────────────────────────────────────────
        private AABB3f LoadAABB(string rawPath, int tileX, int tileY)
        {
            string dir = Path.GetDirectoryName(rawPath);
            string meta = Path.Combine(dir, $"{_tileName}_{tileX}_{tileY}_meta.txt");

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

        private string GetTilePath(int tx, int ty)
            => Path.Combine(_basePath, $"{_tileName}_{tx}_{ty}{_suffix}.raw");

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