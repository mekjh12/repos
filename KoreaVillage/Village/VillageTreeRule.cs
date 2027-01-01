using Terrain.Streamer;
using Structures;

namespace KoreaVillage
{
    /// <summary>기준이 되는 곳에서 본 나무의 자리</summary>
    internal enum TreeSpot
    {
        Yard,           // 울타리 안의 앞마당
        BackYard,       // 울타리 안의 뒤꼍
        Gate,           // 대문 밖의 옆
        Side,           // 집터 밖의 옆
        Behind,         // 집터 밖의 뒤
        Front,          // 앞의 양옆. 한 그루씩 번갈아 심는다
        Around,         // 둘레
        Waterside,      // 물가 (마을 전체)
        Wayside,        // 길가 (마을 전체). 서로 띄엄띄엄 선다
        Outskirts,      // 마을의 바깥쪽 (마을 전체)
        Valley          // 둘레보다 낮은 곳 (마을 전체)
    }

    /// <summary>
    /// # 마을 나무의 규칙 하나 (VillageTreeRule)
    /// "어떤 곳의 어느 자리에 무슨 나무를 몇 그루" 를 적는다. 성격마다의 목록은 `VillageCharacter.Trees` 에 있다
    /// </summary>
    internal sealed class VillageTreeRule
    {
        /// <summary>기준이 되는 곳</summary>
        public VillagePlaceKind Place { get; }

        /// <summary>그곳에서 본 자리</summary>
        public TreeSpot Spot { get; }

        /// <summary>수종</summary>
        public TreeSpecies Species { get; }

        /// <summary>심는 비율 (0 ~ 1). 그런 곳이 열 곳이고 0.3 이면 세 곳쯤에 심는다</summary>
        public double Share { get; }

        /// <summary>한 곳에 심는 가장 적은 수</summary>
        public int Min { get; }

        /// <summary>한 곳에 심는 가장 많은 수</summary>
        public int Max { get; }

        /// <summary>이 일을 맡은 집에만 심는다. `None` 이면 모든 집</summary>
        public HouseRole Role { get; }

        public VillageTreeRule(VillagePlaceKind place, TreeSpot spot, TreeSpecies species, double share, int min, int max, HouseRole role = HouseRole.None)
        {
            Place = place;
            Spot = spot;
            Species = species;
            Share = share;
            Min = min;
            Max = max;
            Role = role;
        }
    }
}