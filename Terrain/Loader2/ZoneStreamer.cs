using Common;
using OpenGL;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics;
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
        private const int ZONE_RADIUS = 0;    // 중심 ±1 → 3×3
        private const float RETIRE_TTL = 2f;   // 은퇴 Zone GPU 유지 시간 (초)

        // ── 포맷 (클래스 공유) ────────────────────────────────────────
        private static readonly ZoneFormat _elevFormat = ZoneFormat.HeightmapZoneFloat();
        private static readonly ZoneFormat _normalFormat = ZoneFormat.NormalMapZone();
        private static readonly ZoneFormat _featureFormat = ZoneFormat.FeatureMapZone();

        // ── 경로 / 파일 인덱스 ────────────────────────────────────────
        private readonly string _basePath;
        private readonly HashSet<string> _existingFiles; // null 이면 File.Exists 폴백

        // ── Zone 캐시 ─────────────────────────────────────────────────
        /// <summary>현재 뷰 범위 안의 Zone</summary>
        private readonly Dictionary<(int, int), ZoneCachedTile> _cache = new Dictionary<(int, int), ZoneCachedTile>();
        /// <summary>뷰 범위를 벗어났지만 TTL 만료 전까지 GPU 리소스를 유지하는 Zone</summary>
        private readonly Dictionary<(int, int), ZoneRetiredEntry> _retiring = new Dictionary<(int, int), ZoneRetiredEntry>();

        // ── 현재 Zone 좌표 ────────────────────────────────────────────
        private int _currentZoneX;
        private int _currentZoneY;
        private bool _isReady;

        // ── 월드 단위 Zone 크기 ───────────────────────────────────────
        private readonly int _worldZoneSize; // 단위: m (예: 256)

        // ── 속성 ──────────────────────────────────────────────────────
        public int CurrentZoneX => _currentZoneX;
        public int CurrentZoneY => _currentZoneY;

        /// <summary>
        /// 현재 3×3 범위 내 존재하는 파일이 모두 캐시에 올라왔으면 true.
        /// 파일이 없는 Zone 좌표는 로드 대상에서 제외된다.
        /// </summary>
        public bool IsReady => _isReady;

        // ── 생성자 ────────────────────────────────────────────────────
        /// <param name="basePath">Zone raw 파일이 들어있는 폴더 경로</param>
        /// <param name="worldZoneSize">Zone 하나의 월드 크기 (m 단위, 예: 256)</param>
        /// <param name="existingFiles">미리 인덱싱된 파일 전체 경로 집합. null 이면 File.Exists 로 대체</param>
        public ZoneStreamer(string basePath, int worldZoneSize, HashSet<string> existingFiles = null)
        {
            _basePath = basePath;
            _worldZoneSize = worldZoneSize;
            _existingFiles = existingFiles;
        }

        // ── 매 프레임 ─────────────────────────────────────────────────
        /// <param name="currentTime">경과 시간 (초). TTL 계산에 사용</param>
        public void Update(float currentTime, float worldX, float worldY)
        {
            GetZoneCoord(worldX, worldY, out int zx, out int zy);

            if (zx == _currentZoneX && zy == _currentZoneY) return;

            _currentZoneX = zx;
            _currentZoneY = zy;
            _isReady = false;



            long before = System.Diagnostics.Stopwatch.GetTimestamp();

            long t0 = Stopwatch.GetTimestamp();
            RefreshVisibleZones();
            long t1 = Stopwatch.GetTimestamp();
            RetireOutOfRange(currentTime);
            long t2 = Stopwatch.GetTimestamp();

            double refresh = (t1 - t0) / (double)Stopwatch.Frequency * 1000;
            double retire = (t2 - t1) / (double)Stopwatch.Frequency * 1000;
            Console.WriteLine($"[ZoneStreamer] refresh={refresh:F2}ms retire={retire:F2}ms");

            RefreshVisibleZones();
            RetireOutOfRange(currentTime);

            long elapsed = System.Diagnostics.Stopwatch.GetTimestamp() - before;
            Console.WriteLine($"[ZoneStreamer] Zone 갱신 {elapsed / (double)System.Diagnostics.Stopwatch.Frequency * 1000:F2}ms ({zx},{zy})");
            _isReady = true;
        }

        /// <summary>3×3 범위를 순회하며 미로드 Zone 을 동기 로드한다.</summary>
        private void RefreshVisibleZones()
        {
            int newLoad = 0;
            int oldLoad = 0;
            int retiredLoad = 0;

            for (int dy = -ZONE_RADIUS; dy <= ZONE_RADIUS; dy++)
            {
                for (int dx = -ZONE_RADIUS; dx <= ZONE_RADIUS; dx++)
                {
                    var key = (_currentZoneX + dx, _currentZoneY + dy);

                    // 이미 캐시에 있으면 스킵
                    if (_cache.ContainsKey(key))
                    {
                        oldLoad++;
                        continue;
                    }

                    // 은퇴 중이던 Zone 이 범위 안으로 복귀하면 재로드 없이 캐시로 이동
                    if (_retiring.TryGetValue(key, out var revived))
                    {
                        retiredLoad++;
                        _retiring.Remove(key);
                        _cache[key] = revived.Tile;
                        continue;
                    }

                    LoadZoneSync(key.Item1, key.Item2);
                    newLoad++;
                }
            }
            int total = newLoad + oldLoad + retiredLoad;
            Console.WriteLine($"고해상도 존 업로드현황: {newLoad}/{total} | retired={retiredLoad}, old={oldLoad}");
        }

        /// <summary>3×3 범위를 벗어난 Zone 을 은퇴 목록으로 이동한다.</summary>
        private void RetireOutOfRange(float currentTime)
        {
            var toRetire = new List<(int, int)>();

            foreach (var key in _cache.Keys)
            {
                if (Math.Abs(key.Item1 - _currentZoneX) > ZONE_RADIUS ||
                    Math.Abs(key.Item2 - _currentZoneY) > ZONE_RADIUS)
                    toRetire.Add(key);
            }

            foreach (var key in toRetire)
            {
                _retiring[key] = new ZoneRetiredEntry
                {
                    Tile = _cache[key],
                    RetiredAt = currentTime,
                };
                _cache.Remove(key);
            }
        }

        // ── TTL 만료 Zone GPU 해제 ────────────────────────────────────
        /// <summary>
        /// TTL 이 만료된 은퇴 Zone 의 GPU 리소스를 해제한다.
        /// 렌더러가 매 프레임 또는 적절한 주기로 호출한다.
        /// </summary>
        public void ReleaseRetiredZones(float currentTime)
        {
            var toRelease = new List<(int, int)>();

            foreach (var kvp in _retiring)
            {
                if (currentTime - kvp.Value.RetiredAt >= RETIRE_TTL)
                    toRelease.Add(kvp.Key);
            }

            foreach (var key in toRelease)
            {
                ReleaseGpu(_retiring[key].Tile);
                _retiring.Remove(key);
            }
        }
        private void LoadZoneSync(int zx, int zy)
        {
            uint elevTexId = 0;
            uint normalTexId = 0;
            uint featureTexId = 0;
            float[] elevCpuData = null;

            // ── elev (R32f) ───────────────────────────────────────────
            string elevPath = GetElevPath(zx, zy);
            if (FileExists(elevPath))
            {
                int size = _elevFormat.GetExpectedFileSize();
                byte[] buf = ArrayPool<byte>.Shared.Rent(size);
                try
                {
                    using (var fs = new FileStream(elevPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        if (fs.Length == size)
                        {
                            long t0 = Stopwatch.GetTimestamp();
                            fs.Read(buf, 0, size);
                            long t1 = Stopwatch.GetTimestamp();
                            elevTexId = CreateTexture(_elevFormat);
                            UploadToGpu(elevTexId, buf, size, _elevFormat);
                            long t2 = Stopwatch.GetTimestamp();

                            double io = (t1 - t0) / (double)Stopwatch.Frequency * 1000;
                            double gpu = (t2 - t1) / (double)Stopwatch.Frequency * 1000;
                            Console.WriteLine($"[ZoneStreamer] ({zx},{zy}) elev  IO={io:F2}ms GPU={gpu:F2}ms");

                            elevCpuData = new float[size / 4];
                            System.Buffer.BlockCopy(buf, 0, elevCpuData, 0, size);
                        }
                        else Console.WriteLine($"[ZoneStreamer] elev 크기 불일치 {elevPath} ({fs.Length} != {size})");
                    }
                }
                catch (Exception e) { Console.WriteLine($"[ZoneStreamer] elev 읽기 실패 {elevPath}: {e.Message}"); }
                finally { ArrayPool<byte>.Shared.Return(buf); }
            }

            // ── normal (Rgba8) ────────────────────────────────────────
            string normalPath = GetNormalPath(zx, zy);
            if (FileExists(normalPath))
            {
                int size = _normalFormat.GetExpectedFileSize();
                byte[] buf = ArrayPool<byte>.Shared.Rent(size);
                try
                {
                    using (var fs = new FileStream(normalPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        if (fs.Length == size)
                        {
                            long t0 = Stopwatch.GetTimestamp();
                            fs.Read(buf, 0, size);
                            long t1 = Stopwatch.GetTimestamp();
                            normalTexId = CreateTexture(_normalFormat);
                            UploadToGpu(normalTexId, buf, size, _normalFormat);
                            long t2 = Stopwatch.GetTimestamp();

                            double io = (t1 - t0) / (double)Stopwatch.Frequency * 1000;
                            double gpu = (t2 - t1) / (double)Stopwatch.Frequency * 1000;
                            Console.WriteLine($"[ZoneStreamer] ({zx},{zy}) normal IO={io:F2}ms GPU={gpu:F2}ms");
                        }
                        else Console.WriteLine($"[ZoneStreamer] normal 크기 불일치 {normalPath} ({fs.Length} != {size})");
                    }
                }
                catch (Exception e) { Console.WriteLine($"[ZoneStreamer] normal 읽기 실패 {normalPath}: {e.Message}"); }
                finally { ArrayPool<byte>.Shared.Return(buf); }
            }

            // ── feature (R8ui) ────────────────────────────────────────
            string featurePath = GetFeaturePath(zx, zy);
            if (FileExists(featurePath))
            {
                int size = _featureFormat.GetExpectedFileSize();
                byte[] buf = ArrayPool<byte>.Shared.Rent(size);
                try
                {
                    using (var fs = new FileStream(featurePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        if (fs.Length == size)
                        {
                            long t0 = Stopwatch.GetTimestamp();
                            fs.Read(buf, 0, size);
                            long t1 = Stopwatch.GetTimestamp();
                            featureTexId = CreateTexture(_featureFormat);
                            UploadToGpu(featureTexId, buf, size, _featureFormat);
                            long t2 = Stopwatch.GetTimestamp();

                            double io = (t1 - t0) / (double)Stopwatch.Frequency * 1000;
                            double gpu = (t2 - t1) / (double)Stopwatch.Frequency * 1000;
                            Console.WriteLine($"[ZoneStreamer] ({zx},{zy}) feature IO={io:F2}ms GPU={gpu:F2}ms");
                        }
                        else Console.WriteLine($"[ZoneStreamer] feature 크기 불일치 {featurePath} ({fs.Length} != {size})");
                    }
                }
                catch (Exception e) { Console.WriteLine($"[ZoneStreamer] feature 읽기 실패 {featurePath}: {e.Message}"); }
                finally { ArrayPool<byte>.Shared.Return(buf); }
            }

            // 텍스처가 하나도 없으면 등록하지 않는다
            if (elevTexId == 0 && normalTexId == 0 && featureTexId == 0) return;

            // ── Bindless 핸들 등록 ────────────────────────────────────
            ulong elevHandle = elevTexId != 0 ? MakeResident(elevTexId) : 0UL;
            ulong normalHandle = normalTexId != 0 ? MakeResident(normalTexId) : 0UL;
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

        // ── GPU 헬퍼 ──────────────────────────────────────────────────
        private uint CreateTexture(ZoneFormat fmt)
        {
            uint texId = Gl.GenTexture();
            int tileSize = (int)fmt.TileSize;

            Gl.BindTexture(TextureTarget.Texture2d, texId);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, Gl.CLAMP_TO_EDGE);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, Gl.CLAMP_TO_EDGE);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter, Gl.LINEAR);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter, Gl.LINEAR);
            Gl.TexStorage2D(TextureTarget.Texture2d, 1, fmt.InternalFormat, tileSize, tileSize);
            Gl.BindTexture(TextureTarget.Texture2d, 0);

            return texId;
        }

        /// <summary>
        /// R32f 는 float 배열로 변환 후 업로드.
        /// Rgba8 / R8ui 는 byte 배열 그대로 업로드.
        /// </summary>
        private void UploadToGpu(uint texId, byte[] buf, int validLength, ZoneFormat fmt)
        {
            int tileSize = (int)fmt.TileSize;
            Gl.BindTexture(TextureTarget.Texture2d, texId);

            if (fmt.InternalFormat == InternalFormat.R32f)
            {
                float[] f32 = new float[validLength / 4];
                System.Buffer.BlockCopy(buf, 0, f32, 0, validLength);
                var h = GCHandle.Alloc(f32, GCHandleType.Pinned);
                try
                {
                    Gl.TexSubImage2D(TextureTarget.Texture2d, 0,
                        0, 0, tileSize, tileSize,
                        fmt.PixelFormat, PixelType.Float,
                        h.AddrOfPinnedObject());
                }
                finally { h.Free(); }
            }
            else
            {
                Gl.PixelStore(PixelStoreParameter.UnpackAlignment, 1);
                var h = GCHandle.Alloc(buf, GCHandleType.Pinned);
                try
                {
                    Gl.TexSubImage2D(TextureTarget.Texture2d, 0,
                        0, 0, tileSize, tileSize,
                        fmt.PixelFormat, PixelType.UnsignedByte,
                        h.AddrOfPinnedObject());
                }
                finally { h.Free(); }
                Gl.PixelStore(PixelStoreParameter.UnpackAlignment, 4);
            }

            Gl.BindTexture(TextureTarget.Texture2d, 0);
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

            if (tile.ElevTexId != 0) Gl.DeleteTextures(tile.ElevTexId);
            if (tile.NormalTexId != 0) Gl.DeleteTextures(tile.NormalTexId);
            if (tile.FeatureTexId != 0) Gl.DeleteTextures(tile.FeatureTexId);
        }

        // ── AABB ──────────────────────────────────────────────────────
        private AABB3f LoadAABB(string rawPath, int zx, int zy)
        {
            string dir = Path.GetDirectoryName(rawPath);
            string meta = Path.Combine(dir, $"tile_{zx}_{zy}_meta.txt");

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

            float wx = zx * _worldZoneSize;
            float wy = zy * _worldZoneSize;
            return new AABB3f(
                new Vertex3f(wx, wy, minH),
                new Vertex3f(wx + _worldZoneSize, wy + _worldZoneSize, maxH));
        }

        // ── 공개 API ──────────────────────────────────────────────────
        /// <summary>_cache 와 _retiring 을 모두 조회한다.</summary>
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

        /// <summary>월드 좌표로 고도를 바이리니어 샘플링한다.</summary>
        public float? SampleHeight(float worldX, float worldY)
        {
            GetZoneCoord(worldX, worldY, out int zx, out int zy);

            if (!TryGetZone((zx, zy), out var tile) || tile.ElevCpuData == null)
                return null;

            int size = (int)_elevFormat.TileSize; // 257
            float localX = (worldX - zx * _worldZoneSize) / _worldZoneSize * size;
            float localY = (worldY - zy * _worldZoneSize) / _worldZoneSize * size;

            float texelX = localX - 0.5f;
            float texelY = localY - 0.5f;
            if (texelX < 0 || texelY < 0 || texelX >= size - 1 || texelY >= size - 1)
                return null;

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

        /// <summary>월드 좌표 → Zone 좌표 변환</summary>
        public void GetZoneCoord(float worldX, float worldY, out int zoneX, out int zoneY)
        {
            zoneX = (int)Math.Floor(worldX / _worldZoneSize);
            zoneY = (int)Math.Floor(worldY / _worldZoneSize);
        }

        // ── 파일 경로 헬퍼 ────────────────────────────────────────────
        private string GetElevPath(int zx, int zy) => Path.Combine(_basePath, $"tile_{zx}_{zy}_elev.raw");
        private string GetNormalPath(int zx, int zy) => Path.Combine(_basePath, $"tile_{zx}_{zy}_normal.raw");
        private string GetFeaturePath(int zx, int zy) => Path.Combine(_basePath, $"tile_{zx}_{zy}_feature.raw");

        private bool FileExists(string path)
        {
            string full = Path.GetFullPath(path);
            return _existingFiles != null
                ? _existingFiles.Contains(full)
                : File.Exists(path);
        }

        // ── Dispose ───────────────────────────────────────────────────
        public void Dispose()
        {
            foreach (var tile in _cache.Values)
                ReleaseGpu(tile);
            _cache.Clear();

            foreach (var entry in _retiring.Values)
                ReleaseGpu(entry.Tile);
            _retiring.Clear();
        }
    }
}