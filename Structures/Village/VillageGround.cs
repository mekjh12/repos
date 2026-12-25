using System;
using Terrain.Streamer;

namespace Structures
{
    /// <summary>
    /// # 마을이 보는 땅 (VillageGround)
    /// 지형 스트리머의 높이, 길, 물을 `VillageMaker` 에 넘긴다
    ///
    /// > 길의 폭은 지형에 그려지는 폭에 맞춘다. 길을 넓게 그리면 아래 값도 키운다
    /// </summary>
    public sealed class VillageGround : IVillageGround
    {
        private const float MOTORWAY_HALF = 20.0f;      // 고속도로 폭의 절반 (m)
        private const float ROAD_HALF = 10.0f;          // 큰길 폭의 절반 (m)
        private const float PATH_HALF = 4.0f;           // 작은 길 폭의 절반 (m)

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
            return GetWayDistance(_features.Sample(worldX, worldY));
        }

        /// <summary>가장 가까운 길의 가장자리까지의 거리 (m). 길 위는 음수</summary>
        internal static float GetWayDistance(FeatureDistances distances)
        {
            return Math.Min(distances.Motorway - MOTORWAY_HALF, Math.Min(distances.Road - ROAD_HALF, distances.Path - PATH_HALF));
        }
    }
}