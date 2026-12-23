namespace Structures
{
    /// <summary>
    /// # 이어 붙인 부재 (PieceRun)
    /// 나란히 이어진 같은 부재를 하나로 늘인 것. 멀리서 그릴 때만 쓴다. 기단만 두 방향으로, 나머지는 가로로만 늘어난다
    /// </summary>
    internal struct PieceRun
    {
        public PieceKind Kind;      // 종류
        public float LocalX;        // 전체의 중심 X (m)
        public float LocalY;        // 전체의 중심 Y (m)
        public float TopZ;          // 윗면 높이 (m)
        public float BottomZ;       // 기초 바닥 높이 (m). 가장 깊은 것
        public float Yaw;           // 수직축 회전 (라디안)
        public int CountX;          // 가로로 이은 수
        public int CountY;          // 세로로 이은 수
        public bool IsGrounded;     // 땅까지 기초가 내려가는가
        public int Group;           // 함께 오르내리는 묶음의 번호 (`StructureFarZone.Groups`)

        /// <summary>전체의 바닥 자리</summary>
        public Footprint GetFootprint()
        {
            return new Footprint(LocalX, LocalY, Kind.Width * CountX, Kind.Depth * CountY, Yaw);
        }
    }
}