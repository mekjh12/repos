using Common;
using System;
using System.Collections.Generic;
using System.Threading;
using Terrain.Streamer;
using Structures;

namespace KoreaVillage
{
    /// <summary>
    /// # 파일에서 바로 읽는 땅 (PackVillageGround)
    /// 캐릭터가 가지 않은 곳의 높이, 길, 물을 `VillageMaker` 에 넘긴다. 백그라운드 스레드에서 쓴다
    ///
    /// | 무엇 | 파일 | 간격 |
    /// |---|---|---|
    /// | 정밀한 높이 | `near_elev.pack` | 1 m |
    /// | 거친 높이 (자리 고르기) | `mid_elev_low.pack`. 없으면 정밀한 높이로 대신한다 | 32 m |
    /// | 길과 물 | `mid_feature.pack`. 없으면 길도 물도 없는 것으로 본다 | 2 m |
    ///
    /// > 한 곳을 다 보면 `Clear` 로 버린다. `Release` 는 아무것도 하지 않는다 (같은 곳에서 마을을 여러 번 만들어 본다)
    /// </summary>
    internal sealed class PackVillageGround : IVillageGround
    {
        private const int ZONE_PIXELS = 257;            // 존 한 변의 텍셀 수
        private const int COARSE_PIXELS = 33;           // 중거리 타일 한 변의 텍셀 수

        private readonly PackHeightField _heights;      // 정밀한 높이
        private readonly PackHeightField _coarse;       // 거친 높이
        private readonly FeatureField _features;        // 길과 물까지의 거리
        private readonly List<Footprint> _walls = new List<Footprint>();        // 성벽이 차지한 자리

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="nearElevation">`near_elev.pack`</param>
        /// <param name="midElevation">`mid_elev_low.pack`. 없으면 null</param>
        /// <param name="midFeature">`mid_feature.pack`. 없으면 null</param>
        /// <param name="editFolder">지형 편집의 폴더. 없으면 null</param>
        /// <param name="land">땅을 닦은 일군 땅. 없으면 null</param>
        /// <param name="river">수면에 맞춰 땅을 다듬는 것. 없으면 null</param>
        public PackVillageGround(TilePackReader nearElevation, TilePackReader midElevation, TilePackReader midFeature, string editFolder, IWorkedLand land, IZoneShaper river)
        {
            _heights = new PackHeightField(nearElevation, Constants.TERRAIN_ZONE_SIZE, ZONE_PIXELS, editFolder, land, river);
            _coarse = midElevation == null ? _heights : new PackHeightField(midElevation, Constants.TERRAIN_TILE_SIZE_LOW, COARSE_PIXELS, null);
            _features = new FeatureField(midFeature, true);
        }

        /// <summary>성벽의 자리를 베껴 둔다. 백그라운드에서 일을 시작하기 전에 메인 스레드에서 부른다.</summary>
        /// <param name="ramparts">놓인 성벽. 없으면 null</param>
        public void CopyWalls(RampartField ramparts)
        {
            _walls.Clear();
            ramparts?.CollectAreas(_walls, true);
        }

        /// <summary>성벽의 둘레가 아닌가</summary>
        public bool IsOpen(double worldX, double worldY)
        {
            const float GAP = 5.0f;     // 성벽에서 띄우는 거리 (m)
            for (int i = 0; i < _walls.Count; i++)
            {
                double dx = _walls[i].X - worldX, dy = _walls[i].Y - worldY, reach = _walls[i].HalfX + _walls[i].HalfY + GAP;
                if (dx * dx + dy * dy < reach * reach && _walls[i].IsOverlapping(new Footprint(worldX, worldY, 0.0f, 0.0f, 0.0f), -GAP)) return false;
            }
            return true;
        }

        /// <summary>길과 물을 다 읽을 때까지 기다린다. 언제나 true.</summary>
        public bool Prepare(double worldX, double worldY, float radius)
        {
            while (!_features.Prepare(worldX, worldY, radius)) Thread.Sleep(1);
            return true;
        }

        public void Release()
        {
        }

        /// <summary>읽어 둔 것을 모두 버린다.</summary>
        public void Clear()
        {
            _heights.Clear();
            _coarse.Clear();
            _features.Clear();
        }

        public float? SampleHeight(float worldX, float worldY)
        {
            return _heights.Sample(worldX, worldY);
        }

        /// <summary>거친 높이 (m). 없으면 null</summary>
        public float? SampleCoarseHeight(double worldX, double worldY)
        {
            return _coarse.Sample(worldX, worldY);
        }

        /// <summary>정밀한 높이가 파일에 있는가. 구조물은 마을을 만들기 전에 모두 읽어 둔다</summary>
        public bool IsZoneLoaded(int zoneX, int zoneY)
        {
            return HasGround(zoneX * (double)Constants.TERRAIN_ZONE_SIZE, zoneY * (double)Constants.TERRAIN_ZONE_SIZE);
        }

        /// <summary>그 자리에 정밀한 높이가 있는가</summary>
        public bool HasGround(double worldX, double worldY)
        {
            return _heights.HasTile(worldX, worldY);
        }

        public float GetWaterDistance(double worldX, double worldY)
        {
            return _features.Sample(worldX, worldY).Water;
        }

        /// <summary>길과 물까지의 거리를 종류마다 따로 읽는다. 먼저 `Prepare` 로 읽어 둔 곳이어야 한다</summary>
        public FeatureDistances SampleFeatures(double worldX, double worldY)
        {
            return _features.Sample(worldX, worldY);
        }

        public float GetWayDistance(double worldX, double worldY)
        {
            return _features.Sample(worldX, worldY).WayEdge;
        }
    }
}