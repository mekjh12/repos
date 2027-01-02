using Common;
using OpenGL;
using System;
using System.IO;
using Terrain.Loader2;
using Terrain.Edit;
using Terrain.Streamer;
using ZetaExt;

namespace Terrain.Streamer
{
    public class TerrainStreamingManager2 : IDisposable
    {
        // ──────────────────────────────────────────────────────────────
        private readonly string _terrainFolder;             // 지형 폴더명
        private float _currentTime;                         // 현재시간

        // ── pack 리더 ──────────────────────────────────────────────────
        private readonly TilePackReader _nearElevPack;
        private readonly TilePackReader _nearNormalPack;
        private readonly TilePackReader _nearFeaturePack;
        private readonly TilePackReader _nearCurvaturePack;
        private readonly TilePackReader _nearMetaPack;
        private readonly TilePackReader _midElevLowPack;
        private readonly TilePackReader _midNormalLowPack;
        private readonly TilePackReader _midCurvatureLowPack;
        private readonly TilePackReader _midFeaturePack;
        private readonly TilePackReader _midMetaPack;
        private readonly TilePackReader _waterPack;
        private readonly TilePackReader _nearTreesPack;

        // ── 근거리 지형 ─────────────────────────────────────────────
        private readonly ZoneStreamer _nearZoneStreamer;
        private readonly TreeStreamer _nearTreeStreamer;

        // ── 중거리 지형 ─────────────────────────────────────────────
        private readonly SyncTerrainStreamer _midElevStreamer;
        private readonly SyncTerrainStreamer _midNormalStreamer;
        private readonly CurvatureStreamer _midCurvatureStreamer;
        private readonly FeatureSdfStreamer _midFeatureStreamer;
        private readonly AsyncHeightmapPyramidBuilder _midPyramidMapBuilder;
        private readonly WaterTileStreamer _midWaterTileStreamer;

        // ── 원거리 지형 ───────────────────────────────────────────────
        private readonly uint _farTerrainTexId = 0;      // avg 높이맵
        private readonly uint _farTerrainMinTexId = 0;      // min 높이맵 (near 경계 크랙 방지용)
        private readonly uint _farTerrainNormalTexId = 0;
        private readonly uint _farTerrainFeatureTexId = 0;

        public static bool IsVisibleGridLines { get; set; } = false;

        // ── 속성 ──────────────────────────────────────────────────────
        public int CurrentTileX => _midElevStreamer.CurrentTileX;
        public int CurrentTileY => _midElevStreamer.CurrentTileY;
        public bool IsReady => _nearZoneStreamer.IsReady;
        public int MidTileRadius => _midElevStreamer.TileRadius;
        public uint FarTerrainTextureId => _farTerrainTexId;
        public uint FarTerrainMinTextureId => _farTerrainMinTexId;
        public uint FarTerrainNormalTextureId => _farTerrainNormalTexId;
        public uint FarTerrainFeatureTextureId => _farTerrainFeatureTexId;

        /// <summary>먼 땅의 길과 물의 거리 그림 파일. 읽지 못했으면 null</summary>
        public string FarFeaturePath => _farTerrainFeatureTexId == 0 ? null : Path.Combine(_terrainFolder, "region_feature_sdf_8192.raw");
        public bool IsPyramidSsboReady => _midPyramidMapBuilder.IsGpuReady;
        public int CurrentZoneX => _nearZoneStreamer.CurrentZoneX;
        public int CurrentZoneY => _nearZoneStreamer.CurrentZoneY;
        public uint MidPyramidSsboId => _midPyramidMapBuilder.SsboId;
        public uint CurvatureSsboId => _midCurvatureStreamer.SsboId;
        public bool IsMidReady => _midFeatureStreamer.IsGpuReady && _midPyramidMapBuilder.IsGpuReady;
        public ZoneStreamer NearZoneStreamer => _nearZoneStreamer;
        public TreeStreamer NearTreeStreamer => _nearTreeStreamer;   // 변경: 숲 렌더러가 활성 타일을 읽기 위해 노출
        public FeatureSdfStreamer FeatureSdfStreamer => _midFeatureStreamer;
        public TilePackReader NearElevationPack => _nearElevPack;     // 1 m 간격의 고도 (null = 파일 없음). 먼 곳에 마을을 놓을 때 CPU 로 읽는다
        public TilePackReader MidElevationPack => _midElevLowPack;    // 32 m 간격의 고도 (null = 파일 없음). 마을 자리를 고를 때 CPU 로 읽는다
        public TilePackReader MidFeaturePack => _midFeaturePack;      // 길과 물의 거리 그림 (null = 파일 없음). 마을 자리를 고를 때 CPU 로 읽는다
        public WaterTileStreamer MidWaterTileStreamer => _midWaterTileStreamer;

        public void BindCurvatureSSBO(int slot) => _midCurvatureStreamer.BindSSBO(slot);
        public void UnbindCurvatureSSBO(int slot) => _midCurvatureStreamer.UnbindSSBO(slot);

        // ── Feature SDF API ───────────────────────────────────────────
        public float GetFeatureBlendFactor(int gx, int gy) => _midFeatureStreamer.GetBlendFactor(gx, gy);
        public ulong GetSdfHandle(int gx, int gy) => _midFeatureStreamer.GetSdfHandle(gx, gy);

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="folder">지형들이 있는 폴더</param>
        /// <param name="mapName">지형 이름</param>
        /// <param name="editFolder">지형 편집을 저장하는 폴더</param>
        public TerrainStreamingManager2(string folder, string mapName, string editFolder)
        {
            _terrainFolder = Path.Combine(folder, mapName, "Tiles");

            // ── pack 리더 초기화 ──────────────────────────────────────
            _nearElevPack = OpenPack("near_elev.pack");
            _nearNormalPack = OpenPack("near_normal.pack");
            _nearFeaturePack = OpenPack("near_feature.pack");
            _nearCurvaturePack = OpenPack("near_curvature.pack");

            _midElevLowPack = OpenPack("mid_elev_low.pack");
            _midNormalLowPack = OpenPack("mid_normal_low.pack");
            _midFeaturePack = OpenPack("mid_feature.pack");
            _midCurvatureLowPack = OpenPack("mid_curvature_low.pack");
            _midMetaPack = OpenPack("mid_meta.pack");

            _waterPack = OpenPack("water.pack");
            _nearTreesPack = OpenPack("near_trees.pack");

            // ── 스트리머 생성 ─────────────────────────────────────────
            _nearZoneStreamer = new ZoneStreamer(
                basePath: _terrainFolder,
                editFolder: editFolder,
                worldZoneSize: Constants.TERRAIN_ZONE_SIZE,
                elevPackReader: _nearElevPack,
                normalPackReader: _nearNormalPack,
                featurePackReader: _nearFeaturePack,
                curvaturePackReader: _nearCurvaturePack);

            _midElevStreamer = new SyncTerrainStreamer(
                basePath: _terrainFolder,
                tileName: "mid",
                tileFileSuffix: "_elev_low",
                format: TileFormat.HeightmapLowFloat(),
                tileRadius: 3,
                worldTileSize: Constants.TERRAIN_TILE_SIZE_LOW,
                keepCpuData: true,
                packReader: _midElevLowPack,
                metaPackReader: _midMetaPack);

            _midNormalStreamer = new SyncTerrainStreamer(
                basePath: _terrainFolder,
                tileName: "mid",
                tileFileSuffix: "_normal_low",
                format: TileFormat.MapLowRGB8f(),
                tileRadius: 3,
                worldTileSize: Constants.TERRAIN_TILE_SIZE_LOW,
                keepCpuData: false,
                packReader: _midNormalLowPack);

            _midCurvatureStreamer = new CurvatureStreamer(
                basePath: _terrainFolder,
                tileName: "mid",
                suffix: "_curvature_low",
                format: TileFormat.CurvatureMap(),
                tileRadius: 3,
                worldTileSize: Constants.TERRAIN_TILE_SIZE_LOW,
                ssbo: new CurvatureSSBO(),
                packReader: _midCurvatureLowPack);

            _midWaterTileStreamer = new WaterTileStreamer(
                basePath: _terrainFolder,
                packReader: _waterPack);

            _midPyramidMapBuilder = new AsyncHeightmapPyramidBuilder(33,
                tileWorldSize: Constants.TERRAIN_TILE_SIZE_LOW, _midElevStreamer);

            _midFeatureStreamer = new FeatureSdfStreamer(
                basePath: _terrainFolder,
                packReader: _midFeaturePack);

            _nearTreeStreamer = new TreeStreamer(_terrainFolder, Constants.TERRAIN_ZONE_SIZE, _nearTreesPack);

            // 원거리 지형 텍스처 로드
            // avg : 일반 렌더링용, min : near 경계 크랙 방지용
            string avgFile = Path.Combine(_terrainFolder, "overview_rgb3u8_elev_avg.png");
            string minFile = Path.Combine(_terrainFolder, "overview_rgb3u8_elev_min.png");
            string normalFile = Path.Combine(_terrainFolder, "overview_rgb3u8_normal.png");

            if (File.Exists(avgFile) && File.Exists(minFile) && File.Exists(normalFile))
            {
                _farTerrainTexId = FarTerrainLoader.LoadFarTerrainHeightPNG(avgFile,
                    out float _, out float _);
                _farTerrainMinTexId = FarTerrainLoader.LoadFarTerrainHeightPNG(minFile,
                    out float _, out float _);
                _farTerrainNormalTexId = FarTerrainLoader.LoadFarTerrainNormalPNG(normalFile);
                _farTerrainFeatureTexId = FarTerrainLoader.LoadSdfMapRAW(
                    Path.Combine(_terrainFolder, "region_feature_sdf_8192.raw"));
            }
            else
            {
                if (!File.Exists(avgFile))
                    Console.WriteLine("먼 지형 avg 높이맵 없음: " + avgFile);
                if (!File.Exists(minFile))
                    Console.WriteLine("먼 지형 min 높이맵 없음: " + minFile);
                if (!File.Exists(normalFile))
                    Console.WriteLine("먼 지형 법선맵 없음: " + normalFile);
            }
        }

        /// <summary>먼 땅의 거리 그림의 네모를 바꾼다 (RGBA8). 다 바꾼 뒤에 `RefreshFarFeature` 를 부른다</summary>
        public void UploadFarFeature(int x, int y, int width, int height, byte[] data)
        {
            if (_farTerrainFeatureTexId == 0) return;

            Gl.BindTexture(TextureTarget.Texture2d, _farTerrainFeatureTexId);
            Gl.TexSubImage2D(TextureTarget.Texture2d, 0, x, y, width, height, OpenGL.PixelFormat.Rgba, PixelType.UnsignedByte, data);
            Gl.BindTexture(TextureTarget.Texture2d, 0);
        }

        /// <summary>바꾼 거리 그림의 작은 그림(밉맵)을 다시 만든다</summary>
        public void RefreshFarFeature()
        {
            if (_farTerrainFeatureTexId == 0) return;

            Gl.BindTexture(TextureTarget.Texture2d, _farTerrainFeatureTexId);
            Gl.GenerateMipmap(TextureTarget.Texture2d);
            Gl.BindTexture(TextureTarget.Texture2d, 0);
        }

        public void Update(float duration, float x, float y)
        {
            _currentTime += duration;

            // 1. Elev, Normal, Curvature 동기 업데이트
            _midElevStreamer.Update(x, y);
            _midNormalStreamer.Update(x, y);
            _midCurvatureStreamer.Update(x, y);
            _midWaterTileStreamer.Update(_currentTime, duration, x, y);

            // 2. Feature, Pyramid 비동기 업데이트
            _midFeatureStreamer.Update(_currentTime, duration, x, y);
            _midFeatureStreamer.UpdateOverlay();       // 놓은 길과 지운 길
            _midPyramidMapBuilder.Update(x, y);

            // 3. 근거리 지형 비동기 업데이트
            _nearZoneStreamer.Update(_currentTime, duration, x, y);
            _nearZoneStreamer.UpdateEdits();
            _nearZoneStreamer.UpdateLand();       // 일군 땅과 그 그림 (ZoneStreamer.Land.cs)
            _nearZoneStreamer.UpdateRoad();       // 놓은 길 (ZoneStreamer.Road.cs)
            _nearZoneStreamer.UpdateYardMasks();   // 구조물 둘레의 흙바닥 (ZoneStreamer.YardMask.cs)

            // 4. 근거리 나무 비동기 업데이트
            _nearTreeStreamer.Update(_currentTime, duration, x, y);
        }

        // ── Tile (저해상도) API ────────────────────────────────────────
        public uint GetElevTexture(int tileX, int tileY) => _midElevStreamer.GetTileTexture(tileX, tileY);
        public uint GetNormalTexture(int tileX, int tileY) => _midNormalStreamer.GetTileTexture(tileX, tileY);
        public ulong GetElevHandle(int tileX, int tileY) => _midElevStreamer.GetTileHandle(tileX, tileY);
        public ulong GetNormalHandle(int tileX, int tileY) => _midNormalStreamer.GetTileHandle(tileX, tileY);
        public AABB3f GetTileAABB(int tileX, int tileY) => _midElevStreamer.GetTileAABB(tileX, tileY);

        // ── Zone (고해상도) API ────────────────────────────────────────
        public uint GetZoneElevTexture(int zx, int zy) => _nearZoneStreamer.GetElevTexture(zx, zy);
        public ulong GetZoneElevHandle(int zx, int zy) => _nearZoneStreamer.GetElevHandle(zx, zy);
        public uint GetZoneNormalTexture(int zx, int zy) => _nearZoneStreamer.GetNormalTexture(zx, zy);
        public ulong GetZoneNormalHandle(int zx, int zy) => _nearZoneStreamer.GetNormalHandle(zx, zy);
        public uint GetZoneFeatureTexture(int zx, int zy) => _nearZoneStreamer.GetFeatureTexture(zx, zy);
        public ulong GetZoneFeatureHandle(int zx, int zy) => _nearZoneStreamer.GetFeatureHandle(zx, zy);
        public AABB3f GetZoneAABB(int zx, int zy) => _nearZoneStreamer.GetZoneAABB(zx, zy);
        public float GetZoneBlendFactor(int zx, int zy) => _nearZoneStreamer.GetBlendFactor(zx, zy);

        // ── Height 샘플링 ─────────────────────────────────────────────
        public float? SampleHeight(float worldX, float worldY)
        {
            if (_nearZoneStreamer != null)
            {
                float? hiRes = _nearZoneStreamer.SampleHeight(worldX, worldY);
                if (hiRes.HasValue) return hiRes;
            }

            _midElevStreamer.GetTileCoord(worldX, worldY, out int tx, out int ty);
            float u = (worldX - tx * Constants.TERRAIN_TILE_SIZE_LOW) / Constants.TERRAIN_TILE_SIZE_LOW;
            float v = (worldY - ty * Constants.TERRAIN_TILE_SIZE_LOW) / Constants.TERRAIN_TILE_SIZE_LOW;
            return _midElevStreamer.SampleHeight(tx, ty, u, v);
        }

        public float? SampleZoneHeight(float worldX, float worldY)
            => _nearZoneStreamer.SampleHeight(worldX, worldY);

        /// <summary>
        /// 중거리 타일(32 m 간격)의 높이. 존이 올라와 있어도 거친 높이를 준다. 타일이 없으면 null.
        /// 먼 구조물을 화면에 그려지는 땅에 맞추는 데 쓴다
        /// </summary>
        public float? SampleTileHeight(float worldX, float worldY)
        {
            _midElevStreamer.GetTileCoord(worldX, worldY, out int tx, out int ty);
            float u = (worldX - tx * Constants.TERRAIN_TILE_SIZE_LOW) / Constants.TERRAIN_TILE_SIZE_LOW;
            float v = (worldY - ty * Constants.TERRAIN_TILE_SIZE_LOW) / Constants.TERRAIN_TILE_SIZE_LOW;
            return _midElevStreamer.SampleHeight(tx, ty, u, v);
        }

        public void GetZoneCoord(float worldX, float worldY, out int zx, out int zy)
            => _nearZoneStreamer.GetZoneCoord(worldX, worldY, out zx, out zy);

        // ── 지형 편집 API (근거리 존) ─────────────────────────────────
        /// <summary>브러시를 적용한다. 편집할 수 없으면 false (헛스윙).</summary>
        public bool ApplyTerrainBrush(float worldX, float worldY, TerrainBrush brush)
            => _nearZoneStreamer.ApplyBrush(worldX, worldY, brush);

        /// <summary>존의 땅이 바뀌고 멈출 때마다 달라지는 값. 고친 적도 논밭도 없으면 0. 나무 높이를 다시 맞출 때를 아는 데 쓴다.</summary>
        public int GetZoneEditVersion(int zx, int zy)
            => _nearZoneStreamer.GetEditVersion(zx, zy);

        // ── pack 오픈 헬퍼 ────────────────────────────────────────────
        private TilePackReader OpenPack(string fileName)
        {
            string path = Path.Combine(_terrainFolder, fileName);
            if (!File.Exists(path))
            {
                Console.WriteLine($"[TerrainStreamer] pack 없음: {fileName}");
                return null;
            }
            try
            {
                return new TilePackReader(path);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[TerrainStreamer] pack 열기 실패: {fileName}  {ex.Message}");
                return null;
            }
        }

        public void ReleaseRetiredTiles()
        {
            _midElevStreamer.ReleaseRetiredTiles();
            _midNormalStreamer.ReleaseRetiredTiles();
        }

        public void Dispose()
        {
            // 스트리머 해제
            _midPyramidMapBuilder?.Dispose();
            _midElevStreamer?.Dispose();
            _midNormalStreamer?.Dispose();
            _midCurvatureStreamer?.Dispose();
            _midFeatureStreamer?.Dispose();
            _nearZoneStreamer?.Dispose();
            _midWaterTileStreamer?.Dispose();
            _nearTreeStreamer?.Dispose();

            // pack 리더 해제
            _nearElevPack?.Dispose();
            _nearNormalPack?.Dispose();
            _nearFeaturePack?.Dispose();
            _nearCurvaturePack?.Dispose();
            _midElevLowPack?.Dispose();
            _midNormalLowPack?.Dispose();
            _midCurvatureLowPack?.Dispose();
            _waterPack?.Dispose();
            _midFeaturePack?.Dispose();
            _midMetaPack?.Dispose();
            _nearTreesPack?.Dispose();
        }
    }
}