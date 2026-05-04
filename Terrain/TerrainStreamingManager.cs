using Common;
using OpenGL;
using System;
using System.Collections.Generic;
using ZetaExt;

namespace Terrain
{
    public class TerrainStreamingManager
    {
        private string _terrainFolder;

        // 지형 관련 변수들
        private TerrainStreamer _terrainHighStreamer;           // 지형 고해상도 스트리머
        private TerrainStreamer _terrainLowStreamer;            // 지형 저해상도 스트리머
        private TerrainStreamer _terrainNormalMapStreamer;      // 지형 노말맵 스트리머
        private TerrainStreamer _terrainNormalLowMapStreamer;   // 지형 노말맵 저해상도 스트리머
        private Dictionary<(int, int), uint[]> _adjRegionTilesTextures;     // 주변 인접 텍스처들
        //private Dictionary<(int, int), Vertex2f> _adjTileAABBs;   // 주변 타일들의 AABB 정보 (min, max)
        private int _lastRegionX = int.MinValue;
        private int _lastRegionY = int.MinValue;
        private TerrainStreamer _terrainFeatureStreamer;

        // 8방향 오프셋을 static readonly로
        private static readonly int[] _adjDx = { 1, 1, 0, -1, -1, -1, 0, 1 };
        private static readonly int[] _adjDy = { 0, 1, 1, 1, 0, -1, -1, -1 };

        // 속성
        public string CurrentRegionCoords => _terrainHighStreamer.CurrentRegionCoords;
        public int HighTileRadius => _terrainHighStreamer.TileRadius;
        public int LowTileRadius => _terrainLowStreamer.TileRadius;
        public int CurrentRegionX => _terrainLowStreamer.CurrentRegionX;
        public int CurrentRegionY => _terrainLowStreamer.CurrentRegionY;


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

            _adjRegionTilesTextures = new Dictionary<(int, int), uint[]>();

            //_adjTileAABBs = new Dictionary<(int, int), Vertex2f>(7 * 7);
        }

        public void Update(float duration, float x, float y)
        {
            // 현재 리전 좌표
            int tileRadius = _terrainLowStreamer.TileRadius;
            int currentRegionX = _terrainLowStreamer.CurrentRegionX;
            int currentRegionY = _terrainLowStreamer.CurrentRegionY;

            // 리전이 바뀐 경우에만 업데이트한다. (리전 중심이 바뀌었을 때, 주변 타일들의 AABB 정보 초기화 및 텍스처 아이디 업데이트)
            if (currentRegionX != _lastRegionX || currentRegionY != _lastRegionY)
            {
                _lastRegionX = currentRegionX;
                _lastRegionY = currentRegionY;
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
                Console.WriteLine("*** 로딩완료 " + _terrainLowStreamer.CurrentRegionX + "," + _terrainLowStreamer.CurrentRegionY);
                _terrainHighStreamer.IsLoadingComplete = false;
                _terrainLowStreamer.IsLoadingComplete = false;
                _terrainNormalMapStreamer.IsLoadingComplete = false;
                _terrainFeatureStreamer.IsLoadingComplete = false;
                _terrainNormalLowMapStreamer.IsLoadingComplete = false;

                // 주변 타일들의 텍스처 아이디를 업데이트한다.
                UpdateAdjTilesTextureIds();
            }
        }

        public AABB3f GetTileAABB(int regionX, int regionY)
        {
            return _terrainLowStreamer.GetTileAABB(regionX, regionY);
        }

        public void SetTileAABBColor(int regionX, int regionY, Vertex4f color)
        {
            _terrainLowStreamer.SetTileAABBColor(regionX, regionY, color);
        }

        public float? SampleHeightWorld(float worldX, float worldY, float verticalScale, float baseHeight)
        {
            _terrainHighStreamer.GetRegionCoord(worldX, worldY, out int rx, out int ry);

            int tileSize = Constants.TERRAIN_TILE_SIZE - 1;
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
            return _terrainFeatureStreamer.GetRegionTexture(px, py);
        }

        /// <summary>
        /// 특정 리전의 텍스처 가져오기
        /// </summary>
        public uint GetRegionTexture(int regionX, int regionY, int dx, int dy)
        {
            if (Math.Abs(dx) <= 1 && Math.Abs(dy) <= 1)
            {
                uint tex = _terrainHighStreamer.GetRegionTexture(regionX, regionY);
                return tex != 0 ? tex : _terrainLowStreamer.GetRegionTexture(regionX, regionY);
            }
            else
            {
                return _terrainLowStreamer.GetRegionTexture(regionX, regionY);
            }
        }

        public uint GetRegionNormalTexture(int regionX, int regionY)
        {
            return _terrainNormalMapStreamer.GetRegionTexture(regionX, regionY);
        }

        public uint GetRegionNormalLowTexture(int regionX, int regionY)
        {
            return _terrainNormalLowMapStreamer.GetRegionTexture(regionX, regionY);
        }

        public uint[] GetAdjRegionTextures(int regionX, int regionY)
        {
            _adjRegionTilesTextures.TryGetValue((regionX, regionY), out uint[] result);
            return result;
        }

        public void Print()
        {
            _terrainLowStreamer.PrintRegion();
            _terrainHighStreamer.PrintRegion();
            _terrainNormalMapStreamer.PrintRegion();
            _terrainFeatureStreamer.PrintRegion();
            _terrainNormalLowMapStreamer.PrintRegion();

            foreach (var key in _adjRegionTilesTextures)
            {
                string txt = $"{key.Key}=";
                foreach (var item in key.Value)
                {
                    txt += "," + item;
                }
                Console.WriteLine(txt);
            }
        }

        private void UpdateAdjTilesTextureIds()
        {
            int _tileRadius = _terrainLowStreamer.TileRadius;
            int _currentRegionX = _terrainLowStreamer.CurrentRegionX;
            int _currentRegionY = _terrainLowStreamer.CurrentRegionY;
            int highRadius = _terrainHighStreamer.TileRadius; // 1

            _adjRegionTilesTextures.Clear();

            for (int dy = -_tileRadius; dy <= _tileRadius; dy++)
            {
                for (int dx = -_tileRadius; dx <= _tileRadius; dx++)
                {
                    int rx = _currentRegionX + dx;
                    int ry = _currentRegionY + dy;

                    uint[] textures = new uint[8];

                    for (int i = 0; i < 8; i++)
                    {
                        int nx = rx + _adjDx[i];
                        int ny = ry + _adjDy[i];

                        // 인접 타일이 고해상도 범위 내인지 판별
                        int relX = nx - _currentRegionX;
                        int relY = ny - _currentRegionY;

                        if (Math.Abs(relX) <= highRadius && Math.Abs(relY) <= highRadius)
                        {
                            // 고해상도 우선, 없으면 저해상도 폴백
                            uint tex = _terrainHighStreamer.GetRegionTexture(nx, ny);
                            textures[i] = tex != 0 ? tex : _terrainLowStreamer.GetRegionTexture(nx, ny);
                        }
                        else
                        {
                            textures[i] = _terrainLowStreamer.GetRegionTexture(nx, ny);
                        }
                    }

                    _adjRegionTilesTextures.Add((rx, ry), textures);
                }
            }
        }

    }
}
