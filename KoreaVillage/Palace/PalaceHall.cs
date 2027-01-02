namespace KoreaVillage
{
    /// <summary>전각 안을 꾸미는 정도. 뒤의 것이 앞의 것을 포함한다</summary>
    public enum PalaceInteriorLevel
    {
        Ceiling,        // 반자와 대들보
        Throne,         // 어좌와 병풍까지
        Canopy          // 어좌 위의 닫집까지
    }

    /// <summary>
    /// # 전각의 속 (PalaceHall)
    /// 안을 꾸미는 데 쓰는 전각 한 채의 치수. 짓는 중인 전각은 `PalaceHallBuilder` 가, 이미 지은 전각은 `PalaceRoofPlanner.TryFindHall` 이 만든다
    /// </summary>
    public sealed class PalaceHall
    {
        /// <summary>바깥 기둥의 네모. 앞(-y)이 어좌가 보는 쪽이다</summary>
        public PalaceYardPlan Plan { get; }

        /// <summary>바닥의 높이 (월드)</summary>
        public float FloorZ { get; }

        /// <summary>바깥 공포의 윗면 (월드). 이층이면 아래층의 것이다</summary>
        public float Support { get; }

        /// <summary>위층 공포의 윗면 (월드). 단층이면 null. 위층의 벽은 사방으로 한 칸 안에 선다</summary>
        public float? UpperSupport { get; }

        /// <summary>
        /// 생성자
        /// </summary>
        public PalaceHall(PalaceYardPlan plan, float floorZ, float support, float? upperSupport)
        {
            Plan = plan;
            FloorZ = floorZ;
            Support = support;
            UpperSupport = upperSupport;
        }
    }
}
