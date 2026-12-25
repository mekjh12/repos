using System;
using System.Collections.Generic;

namespace Structures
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
            HasRedGate = true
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
            HasStoneTower = true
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
            HasGuardians = true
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
            HasGuardians = true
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

        private VillageCharacter(string name)
        {
            Name = name;
        }
    }
}