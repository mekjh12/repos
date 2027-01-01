using System;
using Terrain.Streamer;
using Structures;

namespace KoreaVillage
{
    /// <summary>
    /// # 마을이 보는 땅 (VillageGround)
    /// 지형 스트리머의 높이, 길, 물을 `VillageMaker` 에 넘긴다
    /// </summary>
    public sealed class VillageGround : IVillageGround
    {
        private readonly TerrainStreamingManager2 _terrain;     // 지형
        private readonly FeatureField _features;                // 길과 물까지의 거리. 마을을 만드는 동안만 읽어 둔다
        private readonly Func<int, int, bool> _isZoneLoaded;    // 그 존의 구조물을 다 읽었는가

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="terrain">지형 스트리머</param>
        /// <param name="isZoneLoaded">그 존의 구조물을 다 읽었는가</param>
        public VillageGround(TerrainStreamingManager2 terrain, Func<int, int, bool> isZoneLoaded)
        {
            _terrain = terrain ?? throw new ArgumentNullException(nameof(terrain));
            _features = new FeatureField(terrain.MidFeaturePack);
            _isZoneLoaded = isZoneLoaded ?? throw new ArgumentNullException(nameof(isZoneLoaded));
        }

        public bool Prepare(double worldX, double worldY, float radius)
        {
            return _features.Prepare(worldX, worldY, radius);
        }

        public void Release()
        {
            _features.Clear();
        }

        public float? SampleHeight(float worldX, float worldY)
        {
            return _terrain.SampleZoneHeight(worldX, worldY);
        }

        public bool IsZoneLoaded(int zoneX, int zoneY)
        {
            return _isZoneLoaded(zoneX, zoneY);
        }

        public float GetWaterDistance(double worldX, double worldY)
        {
            return _features.Sample(worldX, worldY).Water;
        }

        public float GetWayDistance(double worldX, double worldY)
        {
            return _features.Sample(worldX, worldY).WayEdge;
        }
    }
}