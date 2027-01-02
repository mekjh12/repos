using Structures;
using System;

namespace KoreaVillage
{
    /// <summary>
    /// # 도성의 마을이 보는 땅 (CityGround)
    /// 도성의 길을 길로 보이고, 궁과 성벽의 둘레를 막는다. 나머지는 원래의 땅 그대로이다
    /// > `VillageMaker` 는 도성인 줄 모르고 길을 따라 집을 놓는다
    /// </summary>
    public sealed class CityGround : IVillageGround
    {
        private readonly IVillageGround _ground;        // 원래의 땅

        /// <summary>지금 짓는 도성. 마을을 만들기 전에 넣는다</summary>
        public CityPlan Plan { get; set; }

        /// <summary>
        /// 생성자
        /// </summary>
        public CityGround(IVillageGround ground)
        {
            _ground = ground ?? throw new ArgumentNullException(nameof(ground));
        }

        public bool Prepare(double worldX, double worldY, float radius) => _ground.Prepare(worldX, worldY, radius);

        /// <summary>원래의 땅은 도성을 짓는 쪽이 버린다</summary>
        public void Release()
        {
        }

        public float? SampleHeight(float worldX, float worldY) => _ground.SampleHeight(worldX, worldY);

        public bool IsZoneLoaded(int zoneX, int zoneY) => _ground.IsZoneLoaded(zoneX, zoneY);

        public bool IsOpen(double worldX, double worldY) => Plan.IsOpen(worldX, worldY);

        public float GetWaterDistance(double worldX, double worldY) => _ground.GetWaterDistance(worldX, worldY);

        public float GetWayDistance(double worldX, double worldY)
        {
            return Math.Min(_ground.GetWayDistance(worldX, worldY), Plan.GetStreetDistance(worldX, worldY));
        }
    }
}
