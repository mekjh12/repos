using Common;
using System;
using System.Collections.Generic;
using System.IO;
using ZetaExt;

namespace Terrain.Loader2
{
    public class TerrainStreamingManager2 : IDisposable
    {
        // ──────────────────────────────────────────────────────────────
        private readonly string _terrainFolder;                     // Tiles 폴더 절대 경로
        private readonly HashSet<string> _existingFiles;            // 폴더 내 .raw 파일 인덱스
        private float _currentTime;                                 // 누적 경과 시간 (TTL 계산용)

        // ── 근거리 지형 ─────────────────────────────────────────────
        private readonly ZoneStreamer _zoneStreamer;                // 고해상도 존 스트리머
        private readonly HeightmapPyramidBuilder2 _heightmapBuilder;// 피라미드식 AABB Max,Min 빌더
        private bool _isPyramidSsboReady = false;                   // SSBO 업로드 완료 상태임을 명시

        // ── 중거리 지형 ─────────────────────────────────────────────
        private readonly LowTerrainStreamer _elevStreamer;          // 저해상도 고도맵 스트리머
        private readonly LowTerrainStreamer _normalStreamer;        // 저해상도 법선맵 스트리머                                                            // 기존 필드들 아래에 추가
        private readonly LowTerrainStreamer _curvatureStreamer;     // 곡률맵 스트리머
        private readonly FeatureStreamer _featureStreamer;          // 지역별 Feature 스트리머
        private readonly MidTerrainStreamer _midStreamer;           // 중거리 지형 스트리머
        private CurvatureSSBO _curvatureSSBO;                       // 곡률 SSBO
        private bool _curvatureUploaded = false;                    // SSBO 업로드 완료 여부
        private bool _isMidGateOpen = false;

        // ── 원거리 지형 ───────────────────────────────────────────────
        private readonly string _farTerrainTextureFileName = "";            // 원거리 고도맵 PNG 경로
        private readonly string _farTerrainNormalTextureFileName = "";      // 원거리 법선맵 PNG 경로
        private readonly uint _farTerrainTexId = 0;                         // 원거리 고도맵 텍스처 ID
        private readonly uint _farTerrainNormalTexId = 0;                   // 원거리 법선맵 텍스처 ID

        // ── 속성 ──────────────────────────────────────────────────────
        public int CurrentTileX => _elevStreamer.CurrentTileX;              // 현재 저해상도 타일 X
        public int CurrentTileY => _elevStreamer.CurrentTileY;              // 현재 저해상도 타일 Y
        public bool IsLowReady => _elevStreamer.IsAllTilesReady;            // 저해상도 7×7 로드 완료 여부
        public bool IsHighReady => _zoneStreamer.IsReady;                   // 고해상도 5×5 로드 완료 여부
        public bool IsReady => _elevStreamer.IsAllTilesReady && _zoneStreamer.IsReady; // 고해상도 3×3 로드 완료 여부
        public int LowTileRadius => _elevStreamer.TileRadius;               // 저해상도 타일 반경
        public uint FarTerrainTextureId => _farTerrainTexId;                // 원거리 고도맵 텍스처 ID
        public uint FarTerrainNormalTextureId => _farTerrainNormalTexId;    // 원거리 법선맵 텍스처 ID
        public bool IsZoneReady => _zoneStreamer.IsReady;                   // 고해상도 3×3 로드 완료 여부
        public int CurrentZoneX => _zoneStreamer.CurrentZoneX;              // 현재 Zone X
        public int CurrentZoneY => _zoneStreamer.CurrentZoneY;              // 현재 Zone Y
        public bool IsPyramidSsboReady => _isPyramidSsboReady;              // 피라미드 빌더 유무
        public uint PyramidSsboId => _heightmapBuilder.SsboId;              // 피라미드 빌더 SSBO ID
        public uint CurvatureSsboId => _curvatureSSBO.SsboId;               // 곡률 SSBO ID
        public bool IsCurvatureSSBOReady => _curvatureUploaded;
        public ZoneStreamer ZoneStreamer => _zoneStreamer;
        public FeatureStreamer FeatureStreamer => _featureStreamer;
        public ulong GetFeatureHandle(int zx, int zy) => _featureStreamer.GetHandle(zx, zy);
        public uint GetFeatureTexture(int zx, int zy) => _featureStreamer.GetTexture(zx, zy);
        public float GetFeatureBlendFactor(int zx, int zy) => _featureStreamer.GetBlendFactor(zx, zy);
        public bool IsMidReady => _midStreamer.IsAllReady;
        public ulong GetMidElevHandle(int tx, int ty) => _midStreamer.GetElevHandle(tx, ty);
        public ulong GetMidNormalHandle(int tx, int ty) => _midStreamer.GetNormalHandle(tx, ty);

        public TerrainStreamingManager2(string folder, string mapName)
        {
            _terrainFolder = Path.Combine(folder, mapName, "Tiles");
            _existingFiles = BuildFileSet(_terrainFolder);
            Console.WriteLine($"[TerrainStreamer] 타일 파일 {_existingFiles.Count}개\r\n * 인덱싱 완료: {_terrainFolder}");

            // 고해상도 존 스트리머 초기화 — Elev, Normal, Feature
            _zoneStreamer = new ZoneStreamer(
                basePath: _terrainFolder,
                worldZoneSize: Constants.TERRAIN_ZONE_SIZE,
                existingFiles: _existingFiles);

            // 중거리 지형 스트리머 초기화 — Elev, Normal, Curvature
            _elevStreamer = new LowTerrainStreamer(
                basePath: _terrainFolder,
                tileFileSuffix: "_elev_low",
                format: TileFormat.HeightmapLowFloat(),
                tileRadius: 3,
                worldTileSize: Constants.TERRAIN_TILE_SIZE_LOW,
                keepCpuData: true,
                existingFiles: _existingFiles);

            _normalStreamer = new LowTerrainStreamer(
                basePath: _terrainFolder,
                tileFileSuffix: "_normal_low",
                format: TileFormat.MapLowRGB8f(),
                tileRadius: 3,
                worldTileSize: Constants.TERRAIN_TILE_SIZE_LOW,
                keepCpuData: false,
                existingFiles: _existingFiles);

            _curvatureStreamer = new LowTerrainStreamer(
                basePath: _terrainFolder,
                tileFileSuffix: "_curvature_low",
                format: TileFormat.CurvatureMap(),
                tileRadius: 3,
                worldTileSize: Constants.TERRAIN_TILE_SIZE_LOW,
                keepCpuData: true,
                existingFiles: _existingFiles);

            _curvatureSSBO = new CurvatureSSBO();
            _curvatureSSBO.Initialize();

            _heightmapBuilder = new HeightmapPyramidBuilder2(33);

            _featureStreamer = new FeatureStreamer(
                basePath: _terrainFolder,
                existingFiles: _existingFiles);

            _midStreamer = new MidTerrainStreamer(_terrainFolder, _existingFiles);

            // 원거리 지형 텍스처 — 한 번만 로드
            _farTerrainTextureFileName = _terrainFolder + "\\overview_rgb3u8_elev.png";
            _farTerrainNormalTextureFileName = _terrainFolder + "\\overview_rgb3u8_normal.png";

            if (File.Exists(_farTerrainTextureFileName) && File.Exists(_farTerrainNormalTextureFileName))
            {
                _farTerrainTexId = FarTerrainLoader.LoadFarTerrainPNG(_farTerrainTextureFileName,
                    out float minHeight, out float maxHeight);
                _farTerrainNormalTexId = FarTerrainLoader.LoadFarTerrainNormalPNG(_farTerrainNormalTextureFileName);
            }
            else
            {
                Console.WriteLine("먼 지형 높이맵 텍스처 파일이 존재하지 않습니다: " + _farTerrainTextureFileName);
                Console.WriteLine("먼 지형 법선맵 텍스처 파일이 존재하지 않습니다: " + _farTerrainNormalTextureFileName);
            }
        }

        /// <summary>Tiles 폴더의 .raw 파일을 전체 경로로 인덱싱한다.</summary>
        private static HashSet<string> BuildFileSet(string folder)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!Directory.Exists(folder))
            {
                Console.WriteLine($"[TerrainStreamer] 폴더 없음: {folder}");
                return set;
            }

            foreach (string path in Directory.GetFiles(folder, "*.raw"))
                set.Add(Path.GetFullPath(path));

            foreach (string path in Directory.GetFiles(folder, "*_meta.txt"))
                set.Add(Path.GetFullPath(path));

            return set;
        }

        public void Update(float duration, float x, float y)
        {
            _currentTime += duration;

            int prevTileX = CurrentTileX;
            int prevTileY = CurrentTileY;

            _elevStreamer.Update(x, y);
            _normalStreamer.Update(x, y);
            _curvatureStreamer.LoadIo(x, y);

            // 타일 이동 감지 → 상태 리셋
            if (CurrentTileX != prevTileX || CurrentTileY != prevTileY)
            {
                _heightmapBuilder.Reset();
                _isPyramidSsboReady = false;
                _curvatureUploaded = false;

                if (_isMidGateOpen)
                    _midStreamer.Reset(CurrentTileX, CurrentTileY);
            }

            // 피라미드 빌드 시작 — 저해상도 타일이 모두 준비되면 큐에 추가
            if (!_isPyramidSsboReady && _elevStreamer.IsAllTilesReady)
            {
                _isPyramidSsboReady = true;
                _heightmapBuilder.EnqueueAll(CurrentTileX, CurrentTileY);
            }

            // 피라미드 빌드 업데이트 — 큐가 비워지면 GPU SSBO 업로드
            _heightmapBuilder.Update(_elevStreamer);

            // [_curvatureStreamer.LoadIo 뒤에 바로와도 상관없음]
            // curvature SSBO 업로드 — curvature 스트리머 기준으로 판단
            if (!_curvatureUploaded && _curvatureStreamer.IsAllTilesReady)
            {
                _curvatureSSBO.Upload(
                    CurrentTileX, CurrentTileY,
                    (tx, ty) => _curvatureStreamer.GetCpuDataBytes(tx, ty));
                _curvatureUploaded = true;
            }

            // 고해상도 존스트리머 업데이트 
            _zoneStreamer.Update(_currentTime, duration, x, y);

            // 지역별 Feature 스트리머 업데이트
            _featureStreamer.Update(_currentTime, duration, x, y);

            // 중거리 지형 스트리머 업데이트 — 고해상도 존이 준비되면 시작
            if (!_isMidGateOpen && IsZoneReady)
            {
                _midStreamer.Start(CurrentTileX, CurrentTileY);
                _isMidGateOpen = true;
            }
            if (_isMidGateOpen)
                _midStreamer.Update();

        }

        // ── Tile (저해상도) API ────────────────────────────────────────
        public uint GetElevTexture(int tileX, int tileY) => _elevStreamer.GetTileTexture(tileX, tileY);
        public uint GetNormalTexture(int tileX, int tileY) => _normalStreamer.GetTileTexture(tileX, tileY);
        public ulong GetElevHandle(int tileX, int tileY) => _elevStreamer.GetTileHandle(tileX, tileY);
        public ulong GetNormalHandle(int tileX, int tileY) => _normalStreamer.GetTileHandle(tileX, tileY);
        public AABB3f GetTileAABB(int tileX, int tileY) => _elevStreamer.GetTileAABB(tileX, tileY);

        /// <summary>
        /// 월드 좌표로 고도를 바이리니어 샘플링한다.
        /// 고해상도 존 데이터가 있으면 우선 사용, 없으면 저해상도로 폴백.
        /// </summary>
        public float? SampleHeight(float worldX, float worldY)
        {
            // ── 1. 고해상도 존 시도 ───────────────────────────────
            // TODO: _zoneElevStreamer 실제 클래스/변수명으로 교체
            if (_zoneStreamer != null)
            {
                float? hiRes = _zoneStreamer.SampleHeight(worldX, worldY);
                if (hiRes.HasValue) return hiRes;
            }

            // ── 2. 저해상도 폴백 ─────────────────────────────────
            _elevStreamer.GetTileCoord(worldX, worldY, out int tx, out int ty);
            float localX = (worldX - tx * Constants.TERRAIN_TILE_SIZE_LOW)
                         / Constants.TERRAIN_TILE_SIZE_LOW * _elevStreamer.TileSize;
            float localY = (worldY - ty * Constants.TERRAIN_TILE_SIZE_LOW)
                         / Constants.TERRAIN_TILE_SIZE_LOW * _elevStreamer.TileSize;
            return _elevStreamer.SampleHeight(tx, ty, localX, localY);
        }

        // ── Zone (고해상도) API ────────────────────────────────────────
        public uint GetZoneElevTexture(int zx, int zy) => _zoneStreamer.GetElevTexture(zx, zy);
        public ulong GetZoneElevHandle(int zx, int zy) => _zoneStreamer.GetElevHandle(zx, zy);
        public uint GetZoneNormalTexture(int zx, int zy) => _zoneStreamer.GetNormalTexture(zx, zy);
        public ulong GetZoneNormalHandle(int zx, int zy) => _zoneStreamer.GetNormalHandle(zx, zy);
        public uint GetZoneFeatureTexture(int zx, int zy) => _zoneStreamer.GetFeatureTexture(zx, zy);
        public ulong GetZoneFeatureHandle(int zx, int zy) => _zoneStreamer.GetFeatureHandle(zx, zy);
        public AABB3f GetZoneAABB(int zx, int zy) => _zoneStreamer.GetZoneAABB(zx, zy);
        public float GetZoneBlendFactor(int zx, int zy) => _zoneStreamer.GetBlendFactor(zx, zy);

        /// <summary>월드 좌표로 고해상도 고도를 바이리니어 샘플링한다.</summary>
        public float? SampleZoneHeight(float worldX, float worldY) => _zoneStreamer.SampleHeight(worldX, worldY);

        /// <summary>월드 좌표 → Zone 좌표 변환</summary>
        public void GetZoneCoord(float worldX, float worldY, out int zx, out int zy)
            => _zoneStreamer.GetZoneCoord(worldX, worldY, out zx, out zy);

        /// <summary>TTL 만료된 은퇴 타일/존의 GPU 리소스를 해제한다. 매 프레임 호출.</summary>
        public void ReleaseRetiredTiles()
        {
            _elevStreamer.ReleaseRetiredTiles();
            _normalStreamer.ReleaseRetiredTiles();
            _curvatureStreamer.ReleaseRetiredTiles();
        }

        public void Dispose()
        {
            _elevStreamer?.Dispose();
            _normalStreamer?.Dispose();
            _zoneStreamer?.Dispose();
            _curvatureStreamer?.Dispose();
            _curvatureSSBO?.Dispose();
            _featureStreamer?.Dispose();
            _midStreamer?.Dispose();
        }
    }
}