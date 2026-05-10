using Common;
using OpenGL;
using System;
using System.Collections.Generic;
using ZetaExt;

namespace Terrain
{
    public class TerrainStreamingManager
    {
        // 8방향 오프셋을 static readonly로
        private static readonly int[] _adjDx = { 1, 1, 0, -1, -1, -1, 0, 1 };
        private static readonly int[] _adjDy = { 0, 1, 1, 1, 0, -1, -1, -1 };

        // 스트리머들이 사용할 폴더 경로
        private string _terrainFolder;

        // --------------------------------------------------------
        // 지형 관련 변수들
        // --------------------------------------------------------
        private TerrainStreamer _terrainHighStreamer;           // 지형 고해상도 스트리머
        private TerrainStreamer _terrainLowStreamer;            // 지형 저해상도 스트리머
        private TerrainStreamer _terrainNormalMapStreamer;      // 지형 노말맵 스트리머
        private TerrainStreamer _terrainNormalLowMapStreamer;   // 지형 노말맵 저해상도 스트리머
        private TerrainStreamer _terrainFeatureStreamer;        // 지형 특성맵 스트리머 (강, 도로 등)

        private Dictionary<(int, int), uint[]> _adjTilesTextures;   // 주변 인접 텍스처들
        //private Dictionary<(int, int), Vertex2f> _adjTileAABBs;   // 주변 타일들의 AABB 정보 (min, max)
        private int _lastTileX = int.MinValue;
        private int _lastTileY = int.MinValue;

        // --------------------------------------------------------
        // 속성
        // --------------------------------------------------------
        public string CurrentTileCoords => _terrainHighStreamer.CurrentTileCoords;
        public int HighTileRadius => _terrainHighStreamer.TileRadius;
        public int LowTileRadius => _terrainLowStreamer.TileRadius;
        public int CurrentTileX => _terrainLowStreamer.CurrentTileX;
        public int CurrentTileY => _terrainLowStreamer.CurrentTileY;

        // --------------------------------------------------------
        // 생성자
        // --------------------------------------------------------

        public TerrainStreamingManager(string folder)
        {
            // 폴더 경로는 스트리머들이 사용할 것이므로 멤버 변수로 저장한다.
            _terrainFolder = folder;

            _terrainHighStreamer = new TerrainStreamer(
                folder, tileRadius: 1, maxUploadsPerFrame: 1, tileFileSuffix: "_rgb3u8_elev", TileFormat.HeightmapHighFloat(), keepCpuData: true);

            _terrainLowStreamer = new TerrainStreamer(
                folder, tileRadius: 3, maxUploadsPerFrame: 1, tileFileSuffix: "_rgb3u8_elev_low", TileFormat.HeightmapLowFloat(), keepCpuData: true);

            _terrainNormalMapStreamer = new TerrainStreamer(
                folder, tileRadius: 3, maxUploadsPerFrame: 1, tileFileSuffix: "_rgb3u8_normal", TileFormat.NormalMapRGB8(), keepCpuData: false);

            _terrainNormalLowMapStreamer = new TerrainStreamer(
                folder, tileRadius: 3, maxUploadsPerFrame: 1, tileFileSuffix: "_rgb3u8_normal_low", TileFormat.MapLowRGB8f(), keepCpuData: false);

            _terrainFeatureStreamer = new TerrainStreamer(
                folder, tileRadius: 3, maxUploadsPerFrame: 1, tileFileSuffix: "_feature", TileFormat.FeatureMap(), keepCpuData: false);

            _adjTilesTextures = new Dictionary<(int, int), uint[]>();

            //_adjTileAABBs = new Dictionary<(int, int), Vertex2f>(7 * 7);
        }

        public void Update(float duration, float x, float y)
        {
            // 현재 타일 좌표
            int tileRadius = _terrainLowStreamer.TileRadius;
            int currentTileX = _terrainLowStreamer.CurrentTileX;
            int currentTileY = _terrainLowStreamer.CurrentTileY;

            // 타일이 바뀐 경우에만 업데이트한다.
            if (currentTileX != _lastTileX || currentTileY != _lastTileY)
            {
                _lastTileX = currentTileX;
                _lastTileY = currentTileY;
            }            

            // 스트리머를 업데이트한다. 
            _terrainHighStreamer.UpdateStreaming(duration, x, y);
            _terrainLowStreamer.UpdateStreaming(duration, x, y);
            _terrainNormalMapStreamer.UpdateStreaming(duration, x, y);
            _terrainNormalLowMapStreamer.UpdateStreaming(duration, x, y);
            _terrainFeatureStreamer.UpdateStreaming(duration, x, y);

            // 각 스트리머는 내부적으로 로딩이 완료되었는지 체크한다.
            if (_terrainHighStreamer.IsLoadingComplete && 
                _terrainLowStreamer.IsLoadingComplete && 
                _terrainNormalMapStreamer.IsLoadingComplete && 
                _terrainFeatureStreamer.IsLoadingComplete &&
                _terrainNormalLowMapStreamer.IsLoadingComplete)
            {
                Console.WriteLine("*** 로딩완료 " + _terrainLowStreamer.CurrentTileX + "," + _terrainLowStreamer.CurrentTileY);
                _terrainHighStreamer.IsLoadingComplete = false;
                _terrainLowStreamer.IsLoadingComplete = false;
                _terrainNormalMapStreamer.IsLoadingComplete = false;
                _terrainFeatureStreamer.IsLoadingComplete = false;
                _terrainNormalLowMapStreamer.IsLoadingComplete = false;

                // 주변 타일들의 텍스처 아이디를 업데이트한다.
                UpdateAdjTilesTextureIds();
            }
        }

        private void UpdateAdjTilesTextureIds()
        {
            int _tileRadius = _terrainLowStreamer.TileRadius;
            int _currentTileX = _terrainLowStreamer.CurrentTileX;
            int _currentTileY = _terrainLowStreamer.CurrentTileY;
            int highRadius = _terrainHighStreamer.TileRadius; // 1

            _adjTilesTextures.Clear();

            for (int dy = -_tileRadius; dy <= _tileRadius; dy++)
            {
                for (int dx = -_tileRadius; dx <= _tileRadius; dx++)
                {
                    int tx = _currentTileX + dx;
                    int ty = _currentTileY + dy;

                    uint[] textures = new uint[8];

                    for (int i = 0; i < 8; i++)
                    {
                        int nx = tx + _adjDx[i];
                        int ny = ty + _adjDy[i];

                        // 인접 타일이 고해상도 범위 내인지 판별
                        int relX = nx - _currentTileX;
                        int relY = ny - _currentTileY;

                        if (Math.Abs(relX) <= highRadius && Math.Abs(relY) <= highRadius)
                        {
                            // 고해상도 우선, 없으면 저해상도 폴백
                            uint tex = _terrainHighStreamer.GetTileTexture(nx, ny);
                            textures[i] = tex != 0 ? tex : _terrainLowStreamer.GetTileTexture(nx, ny);
                        }
                        else
                        {
                            textures[i] = _terrainLowStreamer.GetTileTexture(nx, ny);
                        }
                    }

                    _adjTilesTextures.Add((tx, ty), textures);
                }
            }
        }

        public AABB3f GetTileAABB(int tileX, int tileY)
        {
            return _terrainLowStreamer.GetTileAABB(tileX, tileY);
        }

        public void SetTileAABBColor(int tileX, int tileY, Vertex4f color)
        {
            _terrainLowStreamer.SetTileAABBColor(tileX, tileY, color);
        }

        public float? SampleHeightWorld(float worldX, float worldY, float verticalScale, float baseHeight)
        {
            _terrainHighStreamer.GetTileCoord(worldX, worldY, out int rx, out int ry);

            int tileSize = Constants.TERRAIN_TILE_SIZE;
            float u = ((worldX - rx * tileSize) / tileSize).Clamp(0f, 1f);
            float v = ((worldY - ry * tileSize) / tileSize).Clamp(0f, 1f);

            float? h = _terrainHighStreamer.SampleHeightByUV(rx, ry, u, v);

            if (h == null)
                h = _terrainLowStreamer.SampleHeightByUV(rx, ry, u, v);

            if (h == null)
                return null;

            // High는 이미 실제 미터값, Low는 여전히 0~1 정규화값
            if (_terrainHighStreamer.HasCachedTile(rx, ry))
                return h.Value + baseHeight;              // ← verticalScale 제거
            else
                return h.Value * verticalScale + baseHeight;  // ← Low는 기존 유지
        }

        public uint GetRiverRoadTexture(int px, int py)
        {
            return _terrainFeatureStreamer.GetTileTexture(px, py);
        }

        public uint GetTileTexture(int tileX, int tileY)
        {
            if (_terrainHighStreamer.IsTileReady(tileX, tileY))
            {
                // 중심 타일과 인접 타일은 고해상도 텍스처를 우선 가져온다.
                uint tex = _terrainHighStreamer.GetTileTexture(tileX, tileY);
                return tex != 0 ? tex : _terrainLowStreamer.GetTileTexture(tileX, tileY);
            }
            else
            {
                // 그 외 타일은 저해상도 텍스처만 가져온다.
                return _terrainLowStreamer.GetTileTexture(tileX, tileY);
            }
        }

        public uint GetTileNormalTexture(int tileX, int tileY)
        {
            if (_terrainNormalMapStreamer.IsTileReady(tileX, tileY))
            {
                // 중심 타일과 인접 타일은 고해상도 텍스처를 우선 가져온다.
                uint tex = _terrainNormalMapStreamer.GetTileTexture(tileX, tileY);
                return tex != 0 ? tex : _terrainNormalLowMapStreamer.GetTileTexture(tileX, tileY);
            }
            else
            {
                // 그 외 타일은 저해상도 텍스처만 가져온다.
                return _terrainNormalLowMapStreamer.GetTileTexture(tileX, tileY);
            }
        }

        public uint GetTileNormalLowTexture(int tileX, int tileY)
        {
            return _terrainNormalLowMapStreamer.GetTileTexture(tileX, tileY);
        }

        public uint[] GetAdjTileTextures(int tileX, int tileY)
        {
            _adjTilesTextures.TryGetValue((tileX, tileY), out uint[] result);
            return result;
        }

        public void Print()
        {
            _terrainLowStreamer.PrintTiles();
            _terrainHighStreamer.PrintTiles();
            _terrainNormalMapStreamer.PrintTiles();
            _terrainFeatureStreamer.PrintTiles();
            _terrainNormalLowMapStreamer.PrintTiles();

            foreach (var key in _adjTilesTextures)
            {
                string txt = $"{key.Key}=";
                foreach (var item in key.Value)
                {
                    txt += "," + item;
                }
                Console.WriteLine(txt);
            }
        }


    }
}
