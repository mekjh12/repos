namespace KoreaVillage
{
    /// <summary>
    /// # 배의 종류 (BoatKind)
    /// 종류마다의 치수. 배의 좌표는 원점이 한가운데의 수면, +X 가 이물(앞), +Y 가 왼쪽, +Z 가 위이다 (m)
    ///
    /// ! 배 안의 바닥(`FloorHeight`)은 수면보다 높아야 한다. 낮으면 배 안에 강물이 차 보인다
    /// </summary>
    public sealed class BoatKind
    {
        /// <summary>나룻배. 바닥이 평평한 강배</summary>
        public static readonly BoatKind Ferry = new BoatKind("나룻배", 8.4f, 2.2f, 0.25f, 0.10f);

        private BoatKind(string name, float length, float width, float draft, float floorHeight)
        {
            Name = name;
            Length = length;
            Width = width;
            Draft = draft;
            FloorHeight = floorHeight;
        }

        /// <summary>이름</summary>
        public string Name { get; }

        /// <summary>길이 (m)</summary>
        public float Length { get; }

        /// <summary>가장 넓은 곳의 너비 (m)</summary>
        public float Width { get; }

        /// <summary>물에 잠기는 깊이 (m)</summary>
        public float Draft { get; }

        /// <summary>배 안의 바닥의 높이. 수면에서 잰다 (m)</summary>
        public float FloorHeight { get; }
    }
}
