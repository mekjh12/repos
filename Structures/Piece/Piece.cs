namespace Structures
{
    /// <summary>
    /// # 놓인 부재 (Piece)
    /// 월드에 놓인 부재 하나. 주석에서는 "조각"이라고 부른다. 항상 수평이고, 윗면에서 기초 바닥까지 상자 하나로 본다
    ///
    /// ## 좌표
    /// - `LocalX`, `LocalY` 는 주인 존의 원점 기준이다 (월드 원점에서 멀어도 정밀도가 떨어지지 않는다)
    /// - `TopZ`, `BottomZ` 는 월드 높이이다
    ///
    /// ---
    /// > 놓은 뒤에는 자리가 바뀌지 않는다. 땅을 파도 조각은 그대로 있다. 문을 여닫는 것만 바뀐다 (`IsDoorOpen`)
    /// </summary>
    public sealed class Piece
    {
        /// <summary>존 안에서 하나뿐인 번호. 저장소에 넣을 때 정해진다. 넣기 전(미리보기)에는 0</summary>
        public uint Id { get; internal set; }

        /// <summary>종류 (크기, 두께, 색)</summary>
        public PieceKind Kind { get; }

        /// <summary>주인 존 X (중심이 들어 있는 존)</summary>
        public int ZoneX { get; }

        /// <summary>주인 존 Y (중심이 들어 있는 존)</summary>
        public int ZoneY { get; }

        /// <summary>중심 X (주인 존 원점 기준, m)</summary>
        public float LocalX { get; }

        /// <summary>중심 Y (주인 존 원점 기준, m)</summary>
        public float LocalY { get; }

        /// <summary>윗면 높이 (월드, m)</summary>
        public float TopZ { get; }

        /// <summary>기초 바닥 높이 (월드, m)</summary>
        public float BottomZ { get; }

        /// <summary>
        /// 땅까지 기초가 내려가는가. 벽 위에 얹힌 바닥(천장)과 그 위의 조각은 false 이다.
        /// - 옆에 이어 놓는 바닥이 이 값을 물려받는다
        /// </summary>
        public bool IsGrounded { get; }

        /// <summary>자동으로 놓은 조각인가 (`VillageMaker`). 사용자가 놓은 것은 false</summary>
        public bool IsGenerated { get; internal set; }

        /// <summary>문이 처음과 반대로 되어 있는가 (`PieceKind.IsOpenAtFirst`). `StructureStore.SetDoorOpen` 으로 바꾼다</summary>
        public bool IsDoorFlipped { get; internal set; }

        /// <summary>문이 열려 있는가. 문이 아니면 뜻이 없다</summary>
        public bool IsDoorOpen => Kind.IsOpenAtFirst != IsDoorFlipped;

        /// <summary>수직축 회전 (라디안, 위에서 볼 때 반시계 방향)</summary>
        public float Yaw { get; }

        /// <summary>
        /// 생성자. `PiecePlacer` 가 놓을 때와 `StructureZoneFile` 이 읽을 때만 만든다.
        /// </summary>
        public Piece(PieceKind kind, int zoneX, int zoneY, float localX, float localY, float topZ, float bottomZ, float yaw, bool isGrounded)
        {
            Kind = kind;
            ZoneX = zoneX;
            ZoneY = zoneY;
            LocalX = localX;
            LocalY = localY;
            TopZ = topZ;
            BottomZ = bottomZ;
            Yaw = yaw;
            IsGrounded = isGrounded;
        }
    }
}