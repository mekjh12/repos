using System;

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
    /// > 크기는 바위만 바꿀 수 있다. 그래서 크기를 쓸 때는 `Kind` 의 값이 아니라 `Width`, `Depth`, `Rise`, `Thickness`, `Radius` 를 읽는다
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

        /// <summary>자동으로 놓은 조각인가 (`VillageMaker`, `WorldBridgeMaker`). 사용자가 놓은 것은 false</summary>
        public bool IsGenerated { get; internal set; }

        /// <summary>저절로 난 바위인가 (`RockField`). 저장하지 않고, 지우면 지웠다는 것만 저장한다</summary>
        public bool IsWild { get; internal set; }

        /// <summary>문이 처음과 반대로 되어 있는가 (`PieceKind.IsOpenAtFirst`). `StructureStore.SetDoorOpen` 으로 바꾼다</summary>
        public bool IsDoorFlipped { get; internal set; }

        /// <summary>문이 열려 있는가. 문이 아니면 뜻이 없다</summary>
        public bool IsDoorOpen => Kind.IsOpenAtFirst != IsDoorFlipped;

        /// <summary>수직축 회전 (라디안, 위에서 볼 때 반시계 방향)</summary>
        public float Yaw { get; }

        /// <summary>크기 (%, 100 = 종류의 크기 그대로). 바위가 아니면 언제나 100</summary>
        public int ScalePercent { get; }

        /// <summary>땅을 따라 기운 정도, 월드 X 로 1 m 갈 때 오르는 높이 (m). 바위가 아니면 0</summary>
        public float TiltX { get; }

        /// <summary>땅을 따라 기운 정도, 월드 Y 로 1 m 갈 때 오르는 높이 (m). 바위가 아니면 0</summary>
        public float TiltY { get; }

        /// <summary>가장 높은 곳의 높이 (월드, m). 기운 바위는 `TopZ` 보다 높을 수 있다</summary>
        public float HighestZ => Kind.IsRock ? TopZ + (float)Math.Sqrt(TiltX * TiltX + TiltY * TiltY) * Radius : TopZ;

        /// <summary>크기 배율</summary>
        public float Scale => ScalePercent * 0.01f;

        /// <summary>회전 전 가로 (x 방향, m)</summary>
        public float Width => Kind.Width * Scale;

        /// <summary>회전 전 세로 (y 방향, m)</summary>
        public float Depth => Kind.Depth * Scale;

        /// <summary>놓인 면에서 윗면까지의 높이 (m)</summary>
        public float Rise => Kind.Rise * Scale;

        /// <summary>몸체의 높이 (m)</summary>
        public float Thickness => Kind.Thickness * Scale;

        /// <summary>위에서 볼 때 중심에서 모퉁이까지의 거리 (m)</summary>
        public float Radius => Kind.Radius * Scale;

        /// <summary>
        /// 생성자. `PiecePlacer` 와 `RockField` 가 놓을 때, `StructureZoneFile` 이 읽을 때 만든다.
        /// </summary>
        /// <param name="scalePercent">크기 (%). 바위가 아니면 쓰지 않는다</param>
        /// <param name="tiltX">땅을 따라 기운 정도 (`TiltX`). 바위가 아니면 쓰지 않는다</param>
        /// <param name="tiltY">땅을 따라 기운 정도 (`TiltY`). 바위가 아니면 쓰지 않는다</param>
        public Piece(PieceKind kind, int zoneX, int zoneY, float localX, float localY, float topZ, float bottomZ, float yaw, bool isGrounded,
            int scalePercent = 100, float tiltX = 0.0f, float tiltY = 0.0f)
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
            ScalePercent = kind.IsRock ? scalePercent : 100;
            TiltX = kind.IsRock ? tiltX : 0.0f;
            TiltY = kind.IsRock ? tiltY : 0.0f;
        }

        /// <summary>조각의 중심과 방향 기준 자리 (x, y) 에서 기울기 때문에 오르는 높이 (m). 바위가 아니면 0</summary>
        internal float GetTiltHeight(float x, float y)
        {
            if (TiltX == 0.0f && TiltY == 0.0f) return 0.0f;
            float cos = (float)Math.Cos(Yaw), sin = (float)Math.Sin(Yaw);
            return TiltX * (x * cos - y * sin) + TiltY * (x * sin + y * cos);
        }
    }
}