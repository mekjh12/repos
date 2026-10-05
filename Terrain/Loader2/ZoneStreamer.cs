using Common;
using OpenGL;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using ZetaExt;

namespace Terrain.Loader2
{
    /// <summary>
    /// Zone(256m 단위, 257×257px) 전용 스트리머.
    /// 현재 위치 기준 3×3 Zone 을 동기로 로드/유지한다.
    /// IO → GPU 업로드를 메인스레드에서 즉시 처리한다.
    /// 비동기 없음, 큐 없음, 취소 없음.
    /// </summary>
    public class ZoneStreamer : IDisposable
    {
        // ── 상수 ──────────────────────────────────────────────────────
        private const int ZONE_RADIUS = 1;
        private const int ACTIVE_COUNT = (2 * ZONE_RADIUS + 1) * (2 * ZONE_RADIUS + 1); // 9
        private const float RETIRE_TTL = 0.5f;   // 은퇴 Zone GPU 유지 시간 (초)
        private const float RETIRE_MIN_AGE = 0.25f;  // 상한 정리 대상에서 제외할 최소 은퇴 경과 시간

        // ── 텍스처 풀 ─────────────────────────────────────────────────
        private const int TEX_POOL_SIZE = 49;
        private const int MAX_RETIRED = TEX_POOL_SIZE - ACTIVE_COUNT; // 40
        private readonly Queue<uint> _elevTexPool = new Queue<uint>(TEX_POOL_SIZE);
        private readonly Queue<uint> _normalTexPool = new Queue<uint>(TEX_POOL_SIZE);
        private readonly Queue<uint> _featureTexPool = new Queue<uint>(TEX_POOL_SIZE);

        // ── 포맷 ──────────────────────────────────────────────────────
        private static readonly ZoneFormat _elevFormat = ZoneFormat.HeightmapZoneFloat();
        private static readonly ZoneFormat _normalFormat = ZoneFormat.NormalMapZone();
        private static readonly ZoneFormat _featureFormat = ZoneFormat.FeatureMapZone();

        // ── 경로 / 파일 인덱스 ────────────────────────────────────────
        private readonly string _basePath;
        private readonly HashSet<string> _existingFiles;
        private readonly int _worldZoneSize;

        // ── Zone 캐시 ─────────────────────────────────────────────────
        private readonly Dictionary<(int, int), ZoneCachedTile> _cache = new Dictionary<(int, int), ZoneCachedTile>();
        private readonly Dictionary<(int, int), ZoneRetiredEntry> _retiring = new Dictionary<(int, int), ZoneRetiredEntry>();

        // ── GC 절약용 임시 리스트 ─────────────────────────────────────
        private readonly List<(int, int)> _tmpKeys = new List<(int, int)>(16);

        // ── 현재 Zone 좌표 ────────────────────────────────────────────
        private int _currentZoneX = int.MinValue;
        private int _currentZoneY = int.MinValue;
        private bool _isReady;

        // ── 속성 ──────────────────────────────────────────────────────
        public int CurrentZoneX => _currentZoneX;
        public int CurrentZoneY => _currentZoneY;
        public bool IsReady => _isReady;

        // ── 생성자 ────────────────────────────────────────────────────
        public ZoneStreamer(string basePath, int worldZoneSize, HashSet<string> existingFiles = null)
        {
            _basePath = basePath;
            _worldZoneSize = worldZoneSize;
            _existingFiles = existingFiles;

            for (int i = 0; i < TEX_POOL_SIZE; i++)
            {
                _elevTexPool.Enqueue(CreateTexture(_elevFormat));
                _normalTexPool.Enqueue(CreateTexture(_normalFormat));
                _featureTexPool.Enqueue(CreateTexture(_featureFormat));
            }
        }

        // ── 매 프레임 ─────────────────────────────────────────────────
        public void Update(float currentTime, float worldX, float worldY)
        {
            ReleaseExpiredRetired(currentTime);

            GetZoneCoord(worldX, worldY, out int zx, out int zy);
            if (zx == _currentZoneX && zy == _currentZoneY) return;

            _currentZoneX = zx;
            _currentZoneY = zy;
            _isReady = false;

            RetireOutOfRange(currentTime);
            TrimRetired(currentTime);
            RefreshVisibleZones();

            _isReady = true;

            Console.WriteLine(
                $"[ZoneStreamer] zone=({zx},{zy})" +
                $"  cache={_cache.Count}  retiring={_retiring.Count}" +
                $"  pool(e/n/f)={_elevTexPool.Count}/{_normalTexPool.Count}/{_featureTexPool.Count}");
        }

        // ── 내부: 범위 판정 ───────────────────────────────────────────
        private bool IsInRange((int x, int y) key)
            => Math.Abs(key.x - _currentZoneX) <= ZONE_RADIUS &&
               Math.Abs(key.y - _currentZoneY) <= ZONE_RADIUS;

        // ── 내부: 범위 밖 → 은퇴 ─────────────────────────────────────
        private void RetireOutOfRange(float currentTime)
        {
            _tmpKeys.Clear();
            foreach (var key in _cache.Keys)
                if (!IsInRange(key)) _tmpKeys.Add(key);

            foreach (var key in _tmpKeys)
            {
                _retiring[key] = new ZoneRetiredEntry { Tile = _cache[key], RetiredAt = currentTime };
                _cache.Remove(key);
            }
        }

        // ── 내부: 은퇴 상한 초과 시 오래된 것 1개 해제 ───────────────
        private void TrimRetired(float currentTime)
        {
            if (_retiring.Count <= MAX_RETIRED) return;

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

            if (!found) return;
            ReleaseGpu(_retiring[oldest].Tile);
            _retiring.Remove(oldest);
        }

        // ── 내부: TTL 만료 은퇴 Zone 해제 ────────────────────────────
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

        // 외부 호출용 (TerrainStreamingManager2 호환)
        public void ReleaseRetiredZones(float currentTime) => ReleaseExpiredRetired(currentTime);

        // ── 내부: 3×3 순회 로드/부활 ─────────────────────────────────
        private void RefreshVisibleZones()
        {
            for (int dy = -ZONE_RADIUS; dy <= ZONE_RADIUS; dy++)
            {
                for (int dx = -ZONE_RADIUS; dx <= ZONE_RADIUS; dx++)
                {
                    var key = (_currentZoneX + dx, _currentZoneY + dy);

                    // 캐시에 있어도 elev 핸들이 없으면 불량 → 재로드
                    if (_cache.TryGetValue(key, out var cached))
                    {
                        if (cached.ElevHandle != 0) continue;
                        Console.WriteLine($"[ZoneStreamer] 불량 엔트리 재로드: zone={key}");
                        ReleaseGpu(cached);
                        _cache.Remove(key);
                    }

                    // 은퇴 중이던 Zone 복귀 — elev 핸들이 유효할 때만
                    if (_retiring.TryGetValue(key, out var revived))
                    {
                        _retiring.Remove(key);
                        if (revived.Tile.ElevHandle != 0)
                        {
                            _cache[key] = revived.Tile;
                            continue;
                        }
                        Console.WriteLine($"[ZoneStreamer] 불량 은퇴 엔트리 폐기 후 재로드: zone={key}");
                        ReleaseGpu(revived.Tile);
                    }

                    LoadZoneSync(key.Item1, key.Item2);
                }
            }
        }

        // ── 동기 로드 ─────────────────────────────────────────────────
        private void LoadZoneSync(int zx, int zy)
        {
            string elevPath = GetElevPath(zx, zy);
            if (!FileExists(elevPath)) return;

            int elevSize = _elevFormat.GetExpectedFileSize();
            byte[] elevBuf = ReadRaw(elevPath, elevSize);
            if (elevBuf == null)
            {
                Console.WriteLine($"[ZoneStreamer] elev 읽기 실패: zone=({zx},{zy})");
                return;
            }

            uint elevTexId = _elevTexPool.Count > 0 ? _elevTexPool.Dequeue() : CreateTexture(_elevFormat);
            UploadToGpu(elevTexId, elevBuf, elevSize, _elevFormat);

            var elevCpuData = new float[elevSize / 4];
            System.Buffer.BlockCopy(elevBuf, 0, elevCpuData, 0, elevSize);
            ArrayPool<byte>.Shared.Return(elevBuf);

            ulong elevHandle = MakeResident(elevTexId);
            if (elevHandle == 0)
            {
                Console.WriteLine($"[ZoneStreamer] elev 핸들 생성 실패: zone=({zx},{zy})");
                _elevTexPool.Enqueue(elevTexId);
                return;
            }

            uint normalTexId = LoadOptionalTex(GetNormalPath(zx, zy), _normalFormat, _normalTexPool);
            ulong normalHandle = normalTexId != 0 ? MakeResident(normalTexId) : 0UL;

            uint featureTexId = LoadOptionalTex(GetFeaturePath(zx, zy), _featureFormat, _featureTexPool);
            ulong featureHandle = featureTexId != 0 ? MakeResident(featureTexId) : 0UL;

            _cache[(zx, zy)] = new ZoneCachedTile
            {
                ElevTexId = elevTexId,
                ElevHandle = elevHandle,
                NormalTexId = normalTexId,
                NormalHandle = normalHandle,
                FeatureTexId = featureTexId,
                FeatureHandle = featureHandle,
                ElevCpuData = elevCpuData,
                AABB = LoadAABB(elevPath, zx, zy),
            };
        }

        private uint LoadOptionalTex(string path, ZoneFormat fmt, Queue<uint> pool)
        {
            if (!FileExists(path)) return 0;
            int size = fmt.GetExpectedFileSize();
            byte[] buf = ReadRaw(path, size);
            if (buf == null) return 0;
            uint texId = pool.Count > 0 ? pool.Dequeue() : CreateTexture(fmt);
            UploadToGpu(texId, buf, size, fmt);
            ArrayPool<byte>.Shared.Return(buf);
            return texId;
        }

        // ── GPU 헬퍼 ──────────────────────────────────────────────────
        private uint CreateTexture(ZoneFormat fmt)
        {
            uint texId = Gl.GenTexture();
            int tileSize = (int)fmt.TileSize;
            bool isInt = fmt.InternalFormat == InternalFormat.R8ui;
            int filter = isInt ? Gl.NEAREST : Gl.LINEAR;

            Gl.BindTexture(TextureTarget.Texture2d, texId);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, Gl.CLAMP_TO_EDGE);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, Gl.CLAMP_TO_EDGE);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter, filter);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter, filter);
            Gl.TexStorage2D(TextureTarget.Texture2d, 1, fmt.InternalFormat, tileSize, tileSize);
            Gl.BindTexture(TextureTarget.Texture2d, 0);
            return texId;
        }

        private void UploadToGpu(uint texId, byte[] buf, int validLength, ZoneFormat fmt)
        {
            int tileSize = (int)fmt.TileSize;

            // 언팩 상태를 명시적으로 고정 (다른 코드가 남긴 상태 오염 방지)
            Gl.BindBuffer(BufferTarget.PixelUnpackBuffer, 0);
            Gl.PixelStore((PixelStoreParameter)Gl.UNPACK_ROW_LENGTH, 0);
            Gl.PixelStore((PixelStoreParameter)Gl.UNPACK_SKIP_ROWS, 0);
            Gl.PixelStore((PixelStoreParameter)Gl.UNPACK_SKIP_PIXELS, 0);
            Gl.PixelStore((PixelStoreParameter)Gl.UNPACK_ALIGNMENT, 1);

            PixelType type = fmt.InternalFormat == InternalFormat.R32f
                ? PixelType.Float
                : PixelType.UnsignedByte;

            Gl.BindTexture(TextureTarget.Texture2d, texId);
            var h = GCHandle.Alloc(buf, GCHandleType.Pinned);
            try
            {
                Gl.TexSubImage2D(TextureTarget.Texture2d, 0,
                    0, 0, tileSize, tileSize,
                    fmt.PixelFormat, type,
                    h.AddrOfPinnedObject());
            }
            finally { h.Free(); }
            Gl.BindTexture(TextureTarget.Texture2d, 0);

            Gl.PixelStore((PixelStoreParameter)Gl.UNPACK_ALIGNMENT, 4);
        }

        /// <returns>성공 시 ArrayPool 버퍼, 실패 시 null</returns>
        private byte[] ReadRaw(string path, int size)
        {
            byte[] buf = ArrayPool<byte>.Shared.Rent(size);
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read,
                                               FileShare.Read, 4096, FileOptions.SequentialScan))
                {
                    if (fs.Length != size)
                    {
                        Console.WriteLine(
                            $"[ZoneStreamer] 파일 크기 불일치: {Path.GetFileName(path)}" +
                            $"  expected={size}  actual={fs.Length}");
                        ArrayPool<byte>.Shared.Return(buf);
                        return null;
                    }

                    int read = 0;
                    while (read < size)
                    {
                        int n = fs.Read(buf, read, size - read);
                        if (n <= 0) break;
                        read += n;
                    }

                    if (read != size)
                    {
                        Console.WriteLine(
                            $"[ZoneStreamer] 부분 읽기: {Path.GetFileName(path)}" +
                            $"  read={read}/{size}");
                        ArrayPool<byte>.Shared.Return(buf);
                        return null;
                    }
                }
                return buf;
            }
            catch (IOException ex)
            {
                Console.WriteLine(
                    $"[ZoneStreamer] IO 예외: {Path.GetFileName(path)}  {ex.Message}");
                ArrayPool<byte>.Shared.Return(buf);
                return null;
            }
        }

        private static ulong MakeResident(uint texId)
        {
            ulong handle = Gl.GetTextureHandleARB(texId);
            Gl.MakeTextureHandleResidentARB(handle);
            return handle;
        }

        private void ReleaseGpu(ZoneCachedTile tile)
        {
            if (tile.ElevHandle != 0) Gl.MakeTextureHandleNonResidentARB(tile.ElevHandle);
            if (tile.NormalHandle != 0) Gl.MakeTextureHandleNonResidentARB(tile.NormalHandle);
            if (tile.FeatureHandle != 0) Gl.MakeTextureHandleNonResidentARB(tile.FeatureHandle);

            ReturnOrDelete(_elevTexPool, tile.ElevTexId);
            ReturnOrDelete(_normalTexPool, tile.NormalTexId);
            ReturnOrDelete(_featureTexPool, tile.FeatureTexId);

            tile.ElevTexId = tile.NormalTexId = tile.FeatureTexId = 0;
            tile.ElevHandle = tile.NormalHandle = tile.FeatureHandle = 0UL;
            tile.ElevCpuData = null;
        }

        private static void ReturnOrDelete(Queue<uint> pool, uint texId)
        {
            if (texId == 0) return;
            if (pool.Count < TEX_POOL_SIZE) pool.Enqueue(texId);
            else Gl.DeleteTextures(texId);
        }

        // ── AABB ──────────────────────────────────────────────────────
        private AABB3f LoadAABB(string rawPath, int zx, int zy)
        {
            string dir = Path.GetDirectoryName(rawPath);
            string meta = Path.Combine(dir, $"tile_{zx}_{zy}_meta.txt");

            float minH = 0f, maxH = 1f;
            if (FileExists(meta))
            {
                foreach (var line in File.ReadAllLines(meta))
                {
                    if (line.StartsWith("minHeight="))
                        float.TryParse(line.Substring(10),
                            System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out minH);
                    else if (line.StartsWith("maxHeight="))
                        float.TryParse(line.Substring(10),
                            System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out maxH);
                }
            }

            float wx = zx * _worldZoneSize;
            float wy = zy * _worldZoneSize;
            return new AABB3f(
                new Vertex3f(wx, wy, minH),
                new Vertex3f(wx + _worldZoneSize, wy + _worldZoneSize, maxH));
        }

        // ── 공개 API ──────────────────────────────────────────────────
        private bool TryGetZone((int, int) key, out ZoneCachedTile tile)
            => _cache.TryGetValue(key, out tile) ||
               (_retiring.TryGetValue(key, out var r) && (tile = r.Tile) != null);

        public uint GetElevTexture(int zx, int zy) => TryGetZone((zx, zy), out var t) ? t.ElevTexId : 0;
        public ulong GetElevHandle(int zx, int zy) => TryGetZone((zx, zy), out var t) ? t.ElevHandle : 0UL;
        public uint GetNormalTexture(int zx, int zy) => TryGetZone((zx, zy), out var t) ? t.NormalTexId : 0;
        public ulong GetNormalHandle(int zx, int zy) => TryGetZone((zx, zy), out var t) ? t.NormalHandle : 0UL;
        public uint GetFeatureTexture(int zx, int zy) => TryGetZone((zx, zy), out var t) ? t.FeatureTexId : 0;
        public ulong GetFeatureHandle(int zx, int zy) => TryGetZone((zx, zy), out var t) ? t.FeatureHandle : 0UL;
        public AABB3f GetZoneAABB(int zx, int zy) => TryGetZone((zx, zy), out var t) ? t.AABB
            : new AABB3f(new Vertex3f(0, 0, 0), new Vertex3f(1, 1, 1));

        public float? SampleHeight(float worldX, float worldY)
        {
            GetZoneCoord(worldX, worldY, out int zx, out int zy);
            if (!TryGetZone((zx, zy), out var tile) || tile.ElevCpuData == null) return null;

            int size = (int)_elevFormat.TileSize;
            float localX = (worldX - zx * _worldZoneSize) / _worldZoneSize * size;
            float localY = (worldY - zy * _worldZoneSize) / _worldZoneSize * size;

            float texelX = localX - 0.5f;
            float texelY = localY - 0.5f;
            if (texelX < 0 || texelY < 0 || texelX >= size - 1 || texelY >= size - 1) return null;

            int ix = (int)Math.Floor(texelX);
            int iy = (int)Math.Floor(texelY);
            float s = texelX - ix;
            float t = texelY - iy;

            float h00 = tile.ElevCpuData[iy * size + ix];
            float h10 = tile.ElevCpuData[iy * size + ix + 1];
            float h01 = tile.ElevCpuData[(iy + 1) * size + ix];
            float h11 = tile.ElevCpuData[(iy + 1) * size + ix + 1];

            return (h00 * (1 - s) + h10 * s) * (1 - t)
                 + (h01 * (1 - s) + h11 * s) * t;
        }

        public void GetZoneCoord(float worldX, float worldY, out int zoneX, out int zoneY)
        {
            zoneX = (int)Math.Floor(worldX / _worldZoneSize);
            zoneY = (int)Math.Floor(worldY / _worldZoneSize);
        }

        // ── 파일 경로 ─────────────────────────────────────────────────
        private string GetElevPath(int zx, int zy) => Path.Combine(_basePath, $"tile_{zx}_{zy}_elev.raw");
        private string GetNormalPath(int zx, int zy) => Path.Combine(_basePath, $"tile_{zx}_{zy}_normal.raw");
        private string GetFeaturePath(int zx, int zy) => Path.Combine(_basePath, $"tile_{zx}_{zy}_feature.raw");

        private bool FileExists(string path)
        {
            string full = Path.GetFullPath(path);
            return _existingFiles != null ? _existingFiles.Contains(full) : File.Exists(path);
        }

        // ── Dispose ───────────────────────────────────────────────────
        public void Dispose()
        {
            foreach (var tile in _cache.Values) ReleaseGpu(tile);
            foreach (var entry in _retiring.Values) ReleaseGpu(entry.Tile);
            _cache.Clear();
            _retiring.Clear();

            while (_elevTexPool.Count > 0) Gl.DeleteTextures(_elevTexPool.Dequeue());
            while (_normalTexPool.Count > 0) Gl.DeleteTextures(_normalTexPool.Dequeue());
            while (_featureTexPool.Count > 0) Gl.DeleteTextures(_featureTexPool.Dequeue());
        }
    }
}