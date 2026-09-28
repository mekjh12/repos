using Common;
using System;
using System.Collections.Generic;
using System.IO;

namespace Terrain.Loader2
{
    public class TerrainStreamingManager2 : IDisposable
    {
        private readonly string _terrainFolder;
        private readonly HashSet<string> _existingFiles;

        private readonly LowTerrainStreamer _elevStreamer;
        private readonly LowTerrainStreamer _normalStreamer;

        // ────────────────────────────────────────────────
        // 먼 타일 로딩 안정성 체크 변수들
        // ────────────────────────────────────────────────
        private readonly string _farTerrainTextureFileName = "";        // 먼 지형 텍스처 파일 이름
        private readonly string _farTerrainNormalTextureFileName = "";  // 먼 지형 노말맵 텍스처 파일 이름
        private readonly uint _farTerrainTexId = 0;                     // 먼 지형 텍스처 아이디
        private readonly uint _farTerrainNormalTexId = 0;               // 먼 지형 노말맵 텍스처 아이디

        // ────────────────────────────────────────────────
        // 속성
        // ────────────────────────────────────────────────

        /// <summary>
        /// 저해상도 타일의 X좌표
        /// </summary>
        public int CurrentTileX => _elevStreamer.CurrentTileX;
        /// <summary>
        /// 저해상도 타일의 Y좌표
        /// </summary>
        public int CurrentTileY => _elevStreamer.CurrentTileY;
        public bool IsLowReady => _elevStreamer.IsAllTilesReady;
        public int LowTileRadius => _elevStreamer.TileRadius;
        public uint FarTerrainTextureId => _farTerrainTexId;
        public uint FarTerrainNormalTextureId => _farTerrainNormalTexId;

        public TerrainStreamingManager2(string folder, string mapName)
        {
            _terrainFolder = Path.Combine(folder, mapName, "Tiles");
            _existingFiles = BuildFileSet(_terrainFolder);
            Console.WriteLine($"[TerrainStreamer] 타일 파일 {_existingFiles.Count}개\r\n * 인덱싱 완료: {_terrainFolder}");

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

            // 원거리 타일의 텍스처 파일 이름을 초기화한다.
            // 이 값들은 먼 지형이 안정적으로 로드된 후에 한 번만 설정되어야 한다.
            _farTerrainTextureFileName = _terrainFolder + "\\overview_rgb3u8_elev.png";
            _farTerrainNormalTextureFileName = _terrainFolder + "\\overview_rgb3u8_normal.png";

            // 먼 지형 텍스처를 로드하여 스트리머에 설정한다.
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

            return set;
        }

        public void Update(float duration, float x, float y)
        {
            _elevStreamer.Update(x, y);
            _normalStreamer.Update(x, y);
        }

        public uint GetElevTexture(int tileX, int tileY) => _elevStreamer.GetTileTexture(tileX, tileY);
        public uint GetNormalTexture(int tileX, int tileY) => _normalStreamer.GetTileTexture(tileX, tileY);
        public ulong GetElevHandle(int tileX, int tileY) => _elevStreamer.GetTileHandle(tileX, tileY);
        public ulong GetNormalHandle(int tileX, int tileY) => _normalStreamer.GetTileHandle(tileX, tileY);
        public AABB3f GetTileAABB(int tileX, int tileY) => _elevStreamer.GetTileAABB(tileX, tileY);

        public float? SampleHeight(float worldX, float worldY)
        {
            _elevStreamer.GetTileCoord(worldX, worldY, out int tx, out int ty);
            float localX = (worldX - tx * Constants.TERRAIN_TILE_SIZE_LOW)
                         / Constants.TERRAIN_TILE_SIZE_LOW * _elevStreamer.TileSize;
            float localY = (worldY - ty * Constants.TERRAIN_TILE_SIZE_LOW)
                         / Constants.TERRAIN_TILE_SIZE_LOW * _elevStreamer.TileSize;
            return _elevStreamer.SampleHeight(tx, ty, localX, localY);
        }

        public void Dispose()
        {
            _elevStreamer?.Dispose();
            _normalStreamer?.Dispose();
        }

        public void ReleaseRetiredTiles()
        {
            _elevStreamer.ReleaseRetiredTiles();
            _normalStreamer.ReleaseRetiredTiles();
        }
    }
}