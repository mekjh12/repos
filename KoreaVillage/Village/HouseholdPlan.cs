using System;
using Structures;

namespace KoreaVillage
{
    /// <summary>
    /// # 살림집 한 채의 계획 (HouseholdPlan)
    /// 집, 부속채, 울타리, 대문의 자리를 집터 기준(`VillageLot`)으로 정한다. 땅은 보지 않는다
    ///
    /// - 집은 뒤쪽에 두고 앞에 마당을 둔다. 뒤꼍에는 장독대와 굴뚝이 들어갈 만큼 남긴다
    /// - 부속채(행랑채, 곳간, 헛간)는 마당의 한쪽에서 마당을 본다
    /// - 대문은 부속채의 반대쪽으로 낸다
    /// </summary>
    internal sealed class HouseholdPlan
    {
        private const float KAN = KoreaPieces.KAN;            // 울타리 한 칸
        private const float BACK_YARD = 3.4f;               // 집 뒤에서 울타리까지 (m)
        private const float SIDE_YARD = 2.3f;               // 집 옆에서 울타리까지의 최소 (m)
        private const float FENCE_GAP = 1.5f;               // 부속채와 울타리 사이 (m)
        private const float MIN_YARD = 6.0f;                // 앞마당의 최소 깊이 (m)
        private const float MAX_OUTBUILDING = 8.0f;         // 부속채의 최대 가로 (m)
        internal const float PATH_WIDTH = 2.0f;             // 대문에서 집까지 비워 두는 폭 (m)
        internal const float FRONT_GAP = 1.6f;              // 집 앞에 비워 두는 깊이 (m)

        /// <summary>맡은 일</summary>
        public HouseRole Role { get; }

        /// <summary>본채</summary>
        public Blueprint House { get; }

        /// <summary>부속채. 없으면 null</summary>
        public Blueprint Outbuilding { get; }

        /// <summary>울타리를 두르는가</summary>
        public bool IsFenced { get; }

        /// <summary>울타리 앞면의 칸 수</summary>
        public int Columns { get; }

        /// <summary>울타리 옆면의 칸 수</summary>
        public int Rows { get; }

        /// <summary>대문이 있는 칸 (왼쪽부터 0)</summary>
        public int GateColumn { get; }

        /// <summary>집터의 가로 (m)</summary>
        public float Width => Columns * KAN;

        /// <summary>집터의 세로 (m)</summary>
        public float Depth => Rows * KAN;

        /// <summary>본채의 자리</summary>
        public float HouseU { get; }

        /// <summary>본채의 자리</summary>
        public float HouseV { get; }

        /// <summary>본채 앞면의 v</summary>
        public float FrontV => HouseV - House.Depth * 0.5f;

        /// <summary>본채 뒷면의 v</summary>
        public float BackV => HouseV + House.Depth * 0.5f;

        /// <summary>부속채가 있는 쪽. 왼쪽 -1, 오른쪽 1. 부속채가 없어도 살림을 어느 쪽에 둘지 정하는 데 쓴다</summary>
        public int Side { get; }

        /// <summary>부속채의 자리</summary>
        public float OutbuildingU { get; }

        /// <summary>부속채의 자리</summary>
        public float OutbuildingV { get; }

        /// <summary>부속채의 방향. 정면이 마당을 본다</summary>
        public float OutbuildingYaw => Side < 0 ? (float)Math.PI * 0.5f : -(float)Math.PI * 0.5f;

        /// <summary>대문 가운데의 u</summary>
        public float GateU => (GateColumn + 0.5f) * KAN - Width * 0.5f;

        /// <summary>담장(기와)인가. 아니면 싸리울이다</summary>
        public bool IsTiled => Role == HouseRole.Manor || Role == HouseRole.RowHouse;

        private HouseholdPlan(HouseRole role, Blueprint house, Blueprint outbuilding, bool isFenced, Random random)
        {
            Role = role;
            House = house;
            Outbuilding = outbuilding;
            IsFenced = isFenced;
            Side = random.Next(2) == 0 ? -1 : 1;

            float yard = MIN_YARD + (float)random.NextDouble() * 2.0f;
            float width = house.Width + SIDE_YARD * 2.0f;
            if (outbuilding != null)
            {
                yard = Math.Max(yard, outbuilding.Width + FENCE_GAP + 1.0f);
                width = Math.Max(width, outbuilding.Depth + FENCE_GAP + 6.0f);
            }
            Columns = (int)Math.Ceiling(width / KAN);
            Rows = (int)Math.Ceiling((BACK_YARD + house.Depth + yard) / KAN);

            float slack = (Width - house.Width) * 0.5f - SIDE_YARD;
            HouseU = slack * ((float)random.NextDouble() * 2.0f - 1.0f);
            HouseV = Depth * 0.5f - BACK_YARD - house.Depth * 0.5f;
            if (outbuilding != null)
            {
                OutbuildingU = Side * (Width * 0.5f - FENCE_GAP - outbuilding.Depth * 0.5f);
                OutbuildingV = -Depth * 0.5f + FENCE_GAP + outbuilding.Width * 0.5f;
            }

            // 대문은 가운데에서 부속채의 반대쪽까지의 칸 가운데 하나
            int reach = random.Next(Math.Max(1, Columns / 2 - 1)) + (outbuilding != null ? 1 : 0);
            GateColumn = Math.Max(1, Math.Min(Columns - 2, Side < 0 ? Columns / 2 + reach : (Columns - 1) / 2 - reach));
        }

        /// <summary>대문에서 집까지의 비워 둘 자리 (월드)</summary>
        public Footprint GetPathArea(VillageLot lot)
        {
            float start = -lot.Depth * 0.5f;
            return lot.GetArea(GateU, (start + FrontV) * 0.5f, PATH_WIDTH, FrontV - start, 0.0f);
        }

        /// <summary>집 앞의 비워 둘 자리 (월드)</summary>
        public Footprint GetFrontArea(VillageLot lot)
        {
            return lot.GetArea(HouseU, FrontV - FRONT_GAP * 0.5f, House.Width, FRONT_GAP, 0.0f);
        }

        /// <summary>계획을 만든다. 맞는 도면이 없으면 null.</summary>
        public static HouseholdPlan Create(HouseRole role, VillageBlueprints blueprints, VillageCharacter character, Random random)
        {
            Blueprint house = blueprints.Pick(role, random);
            if (house == null) return null;

            HouseRole outRole = HouseRole.None;
            if (role == HouseRole.Manor) outRole = random.NextDouble() < 0.5 ? HouseRole.RowHouse : HouseRole.Storehouse;
            else if (role == HouseRole.RowHouse && random.NextDouble() < 0.3) outRole = HouseRole.Storehouse;
            else if (role == HouseRole.Cottage && random.NextDouble() < 0.45) outRole = HouseRole.Barn;
            Blueprint outbuilding = outRole == HouseRole.None ? null : blueprints.Pick(outRole, random, MAX_OUTBUILDING);

            bool isFenced = role == HouseRole.Manor || role == HouseRole.RowHouse || (role == HouseRole.Cottage && random.NextDouble() < character.FenceShare);
            return new HouseholdPlan(role, house, outbuilding, isFenced, random);
        }
    }
}