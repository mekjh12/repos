using Structures;

namespace KoreaVillage
{
    /// <summary>마을 안에서 나무를 심는 기준이 되는 곳</summary>
    internal enum VillagePlaceKind
    {
        Village,        // 마을 전체
        Entrance,       // 어귀 (장승이나 홍살문이 선 곳)
        Well,           // 마을 우물
        Shrine,         // 사당
        Pavilion,       // 정자
        Household       // 살림집
    }

    /// <summary>
    /// # 마을 안의 한 곳 (VillagePlace)
    /// 마을 만들기가 놓은 집터와 시설의 자리를 적어 둔다. `VillageTreePlanner` 가 읽어 둘레에 나무를 심는다
    /// </summary>
    internal sealed class VillagePlace
    {
        /// <summary>무엇인가</summary>
        public VillagePlaceKind Kind { get; }

        /// <summary>자리. 앞은 -v 쪽이다</summary>
        public VillageLot Lot { get; }

        /// <summary>살림집의 계획. 살림집이 아니면 null</summary>
        public HouseholdPlan Plan { get; }

        public VillagePlace(VillagePlaceKind kind, VillageLot lot, HouseholdPlan plan = null)
        {
            Kind = kind;
            Lot = lot;
            Plan = plan;
        }
    }
}