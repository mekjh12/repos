using System;
using System.Collections.Generic;
using Terrain.Streamer;
using Structures;

namespace KoreaVillage
{
    /// <summary>
    /// # 마을의 성격 (VillageCharacter)
    /// 어떤 집을 얼마나 놓고, 무엇으로 꾸미는지 정한다
    ///
    /// | 성격 | 집 | 시설 |
    /// |---|---|---|
    /// | 반촌 | 기와집이 많고 초가가 섞인다 | 홍살문, 사당, 정자 |
    /// | 농촌 | 초가가 대부분, 기와집 한두 채 | 장승, 솟대, 돌탑, 정자 |
    /// | 주막거리 | 길가에 한 줄로 늘어선다 | 주막 세 채, 장승 |
    /// | 산골 | 초가 몇 채가 띄엄띄엄 | 돌탑, 솟대 |
    ///
    /// | 성격 | 나무 |
    /// |---|---|
    /// | 반촌 | 어귀에 느티나무, 대문 앞에 회화나무, 사당 둘레에 은행나무와 배롱나무와 소나무, 마당에 매화, 집 뒤에 대숲 |
    /// | 농촌 | 어귀에 느티나무, 우물가와 물가에 수양버들, 마당과 뒤꼍에 감나무, 울타리 옆에 뽕나무, 집 뒤에 대숲 |
    /// | 주막거리 | 어귀에 느티나무, 길가에 수양버들, 뒤꼍에 감나무 |
    /// | 산골 | 마을 둘레에 소나무와 참나무, 낮은 곳에 단풍나무, 뒤꼍에 감나무 |
    ///
    /// 도성(`CreateCapital`)은 크기에 맞춰 그때그때 만든다. 기와집과 초가가 섞이고, 주막 셋과 사당, 정자가 있다. 큰길에 버드나무가 선다
    ///
    /// > 나무를 더하거나 줄일 때는 성격마다의 `Trees` 만 고친다. 위에 적은 것이 먼저 자리를 잡는다
    /// </summary>
    public sealed class VillageCharacter
    {
        public static readonly VillageCharacter Scholar = new VillageCharacter("반촌")
        {
            Radius = 190.0f,
            Households = 24,
            ManorShare = 0.45,
            RowHouseShare = 0.1,
            MaxRow = 2,
            Gap = 3.0f,
            FenceShare = 1.0,
            HasShrine = true,
            HasPavilion = true,
            HasRedGate = true,
            Trees = new[]
            {
                new VillageTreeRule(VillagePlaceKind.Entrance, TreeSpot.Around, TreeSpecies.Zelkova, 1.0, 1, 1),
                new VillageTreeRule(VillagePlaceKind.Shrine, TreeSpot.Side, TreeSpecies.Ginkgo, 1.0, 1, 1),
                new VillageTreeRule(VillagePlaceKind.Household, TreeSpot.Gate, TreeSpecies.Sophora, 0.35, 1, 1, HouseRole.Manor),
                new VillageTreeRule(VillagePlaceKind.Shrine, TreeSpot.Front, TreeSpecies.CrapeMyrtle, 1.0, 2, 2),
                new VillageTreeRule(VillagePlaceKind.Shrine, TreeSpot.Behind, TreeSpecies.RedPine, 1.0, 3, 5),
                new VillageTreeRule(VillagePlaceKind.Shrine, TreeSpot.Behind, TreeSpecies.Maple, 1.0, 1, 2),
                new VillageTreeRule(VillagePlaceKind.Pavilion, TreeSpot.Around, TreeSpecies.RedPine, 1.0, 1, 2),
                new VillageTreeRule(VillagePlaceKind.Pavilion, TreeSpot.Around, TreeSpecies.Maple, 1.0, 1, 2),
                new VillageTreeRule(VillagePlaceKind.Pavilion, TreeSpot.Around, TreeSpecies.CrapeMyrtle, 0.5, 1, 1),
                new VillageTreeRule(VillagePlaceKind.Household, TreeSpot.Behind, TreeSpecies.Bamboo, 0.25, 4, 9),
                new VillageTreeRule(VillagePlaceKind.Household, TreeSpot.Yard, TreeSpecies.Maehwa, 0.7, 1, 1, HouseRole.Manor),
                new VillageTreeRule(VillagePlaceKind.Household, TreeSpot.BackYard, TreeSpecies.Persimmon, 0.3, 1, 1),
                new VillageTreeRule(VillagePlaceKind.Village, TreeSpot.Outskirts, TreeSpecies.RedPine, 1.0, 6, 12)
            }
        };

        public static readonly VillageCharacter Farming = new VillageCharacter("농촌")
        {
            Radius = 170.0f,
            Households = 28,
            ManorShare = 0.06,
            RowHouseShare = 0.04,
            MaxRow = 2,
            Gap = 4.0f,
            FenceShare = 0.9,
            HasPavilion = true,
            HasGuardians = true,
            HasStoneTower = true,
            Trees = new[]
            {
                new VillageTreeRule(VillagePlaceKind.Entrance, TreeSpot.Around, TreeSpecies.Zelkova, 1.0, 1, 1),
                new VillageTreeRule(VillagePlaceKind.Well, TreeSpot.Around, TreeSpecies.Willow, 1.0, 1, 1),
                new VillageTreeRule(VillagePlaceKind.Village, TreeSpot.Waterside, TreeSpecies.Willow, 1.0, 3, 8),
                new VillageTreeRule(VillagePlaceKind.Pavilion, TreeSpot.Around, TreeSpecies.RedPine, 1.0, 1, 2),
                new VillageTreeRule(VillagePlaceKind.Pavilion, TreeSpot.Around, TreeSpecies.Maple, 0.5, 1, 1),
                new VillageTreeRule(VillagePlaceKind.Household, TreeSpot.Behind, TreeSpecies.Bamboo, 0.15, 4, 9),
                new VillageTreeRule(VillagePlaceKind.Household, TreeSpot.Yard, TreeSpecies.Persimmon, 0.3, 1, 1, HouseRole.Cottage),
                new VillageTreeRule(VillagePlaceKind.Household, TreeSpot.BackYard, TreeSpecies.Persimmon, 0.45, 1, 1),
                new VillageTreeRule(VillagePlaceKind.Household, TreeSpot.Side, TreeSpecies.Mulberry, 0.35, 1, 3),
                new VillageTreeRule(VillagePlaceKind.Household, TreeSpot.Yard, TreeSpecies.Maehwa, 0.6, 1, 1, HouseRole.Manor)
            }
        };

        public static readonly VillageCharacter Roadside = new VillageCharacter("주막거리")
        {
            Radius = 210.0f,
            Households = 16,
            ManorShare = 0.0,
            RowHouseShare = 0.25,
            MaxRow = 0,
            Gap = 3.0f,
            FenceShare = 0.6,
            Inns = 3,
            HasGuardians = true,
            Trees = new[]
            {
                new VillageTreeRule(VillagePlaceKind.Entrance, TreeSpot.Around, TreeSpecies.Zelkova, 1.0, 1, 1),
                new VillageTreeRule(VillagePlaceKind.Village, TreeSpot.Wayside, TreeSpecies.Willow, 1.0, 8, 14),
                new VillageTreeRule(VillagePlaceKind.Household, TreeSpot.BackYard, TreeSpecies.Persimmon, 0.5, 1, 1),
                new VillageTreeRule(VillagePlaceKind.Household, TreeSpot.Behind, TreeSpecies.Bamboo, 0.1, 4, 7)
            }
        };

        public static readonly VillageCharacter Mountain = new VillageCharacter("산골")
        {
            Radius = 150.0f,
            Households = 9,
            ManorShare = 0.0,
            RowHouseShare = 0.0,
            MaxRow = 1,
            Gap = 12.0f,
            FenceShare = 0.45,
            HasStoneTower = true,
            HasGuardians = true,
            Trees = new[]
            {
                new VillageTreeRule(VillagePlaceKind.Entrance, TreeSpot.Around, TreeSpecies.Zelkova, 0.5, 1, 1),
                new VillageTreeRule(VillagePlaceKind.Village, TreeSpot.Valley, TreeSpecies.Maple, 1.0, 5, 9),
                new VillageTreeRule(VillagePlaceKind.Household, TreeSpot.BackYard, TreeSpecies.Persimmon, 0.5, 1, 1),
                new VillageTreeRule(VillagePlaceKind.Household, TreeSpot.Behind, TreeSpecies.RedPine, 0.5, 1, 3),
                new VillageTreeRule(VillagePlaceKind.Village, TreeSpot.Outskirts, TreeSpecies.RedPine, 1.0, 12, 20),
                new VillageTreeRule(VillagePlaceKind.Village, TreeSpot.Outskirts, TreeSpecies.Oak, 1.0, 8, 14)
            }
        };

        /// <summary>외딴 주막 한 채. 갈림목과 나루터에 놓는다 (`InnPlacer`). 마을의 성격을 고르는 목록에는 없다</summary>
        internal static readonly VillageCharacter Inn = new VillageCharacter("주막")
        {
            Radius = 50.0f,
            Households = 1,
            MaxRow = 0,
            Gap = 3.0f,
            Inns = 1,
            HasWell = false,
            IsWalled = true,        // 어귀를 두지 않는다
            SpotTries = 300,
            Trees = new[]
            {
                new VillageTreeRule(VillagePlaceKind.Household, TreeSpot.Side, TreeSpecies.Zelkova, 1.0, 1, 1),
                new VillageTreeRule(VillagePlaceKind.Household, TreeSpot.Behind, TreeSpecies.Persimmon, 0.6, 1, 1)
            }
        };

        /// <summary>모든 성격</summary>
        public static readonly IReadOnlyList<VillageCharacter> All = Array.AsReadOnly(new[] { Scholar, Farming, Roadside, Mountain });

        /// <summary>이름 (HUD 에 쓴다)</summary>
        public string Name { get; }

        /// <summary>마을의 반지름 (m)</summary>
        public float Radius { get; private set; }

        /// <summary>집터의 수. 자리가 모자라면 덜 놓는다</summary>
        public int Households { get; private set; }

        /// <summary>안채나 사랑채가 있는 기와집의 비율 (0 ~ 1)</summary>
        public double ManorShare { get; private set; }

        /// <summary>작은 기와집의 비율 (0 ~ 1). 나머지는 초가이다</summary>
        public double RowHouseShare { get; private set; }

        /// <summary>길에서 뒤로 몇 줄까지 놓는가. 0 이면 길가에만 놓는다</summary>
        public int MaxRow { get; private set; }

        /// <summary>집터 사이의 거리 (m)</summary>
        public float Gap { get; private set; }

        /// <summary>초가에 싸리울을 두르는 비율 (0 ~ 1). 기와집은 언제나 담장을 두른다</summary>
        public double FenceShare { get; private set; }

        /// <summary>주막의 수</summary>
        public int Inns { get; private set; }

        /// <summary>가운데에 우물을 두는가</summary>
        public bool HasWell { get; private set; } = true;

        /// <summary>뒤쪽 높은 곳에 사당을 두는가</summary>
        public bool HasShrine { get; private set; }

        /// <summary>물가나 전망이 좋은 곳에 정자를 두는가</summary>
        public bool HasPavilion { get; private set; }

        /// <summary>어귀에 홍살문을 세우는가</summary>
        public bool HasRedGate { get; private set; }

        /// <summary>어귀에 장승과 솟대를 세우는가</summary>
        public bool HasGuardians { get; private set; }

        /// <summary>어귀에 돌탑을 쌓는가</summary>
        public bool HasStoneTower { get; private set; }

        /// <summary>성벽이 두른 마을인가. 성문이 어귀이므로 장승과 홍살문을 세우지 않는다</summary>
        public bool IsWalled { get; private set; }

        /// <summary>집 한 채마다 살펴보는 자리의 수</summary>
        internal int SpotTries { get; private set; } = 70;

        /// <summary>심을 나무의 규칙. 앞의 것부터 자리를 잡는다</summary>
        internal IReadOnlyList<VillageTreeRule> Trees { get; private set; }

        private VillageCharacter(string name)
        {
            Name = name;
        }

        /// <summary>도성의 마을. 길을 따라 집이 빽빽하다</summary>
        /// <param name="name">이름</param>
        /// <param name="radius">반지름 (m)</param>
        /// <param name="households">집터의 수</param>
        internal static VillageCharacter CreateCapital(string name, float radius, int households)
        {
            return new VillageCharacter(name)
            {
                Radius = radius,
                Households = households,
                ManorShare = 0.3,
                RowHouseShare = 0.25,
                MaxRow = 2,
                Gap = 2.0f,
                FenceShare = 1.0,
                Inns = 3,
                HasShrine = true,
                HasPavilion = true,
                IsWalled = true,
                SpotTries = 260,
                Trees = new[]
                {
                    new VillageTreeRule(VillagePlaceKind.Well, TreeSpot.Around, TreeSpecies.Zelkova, 1.0, 1, 1),
                    new VillageTreeRule(VillagePlaceKind.Shrine, TreeSpot.Side, TreeSpecies.Ginkgo, 1.0, 1, 1),
                    new VillageTreeRule(VillagePlaceKind.Shrine, TreeSpot.Behind, TreeSpecies.RedPine, 1.0, 3, 5),
                    new VillageTreeRule(VillagePlaceKind.Pavilion, TreeSpot.Around, TreeSpecies.RedPine, 1.0, 1, 2),
                    new VillageTreeRule(VillagePlaceKind.Pavilion, TreeSpot.Around, TreeSpecies.Maple, 1.0, 1, 2),
                    new VillageTreeRule(VillagePlaceKind.Village, TreeSpot.Wayside, TreeSpecies.Willow, 1.0, 14, 24),
                    new VillageTreeRule(VillagePlaceKind.Household, TreeSpot.Gate, TreeSpecies.Sophora, 0.25, 1, 1, HouseRole.Manor),
                    new VillageTreeRule(VillagePlaceKind.Household, TreeSpot.Yard, TreeSpecies.Maehwa, 0.6, 1, 1, HouseRole.Manor),
                    new VillageTreeRule(VillagePlaceKind.Household, TreeSpot.BackYard, TreeSpecies.Persimmon, 0.35, 1, 1),
                    new VillageTreeRule(VillagePlaceKind.Household, TreeSpot.Behind, TreeSpecies.Bamboo, 0.1, 3, 6)
                }
            };
        }
    }
}