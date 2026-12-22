using OpenGL;

namespace Terrain.Structures
{
    /// <summary>
    /// # 구조물 종류 (StructureKind)
    /// 같은 종류의 조각이 함께 쓰는 값. 조각마다 따로 저장하지 않는다
    ///
    /// > 지금은 대리석 바닥(`MarbleFloor`) 하나뿐이다
    /// TODO: 벽, 계단, 메시와 재질
    /// </summary>
    public sealed class StructureKind
    {
        /// <summary>대리석 바닥 (2 m x 2 m, 두께 0.2 m)</summary>
        public static readonly StructureKind MarbleFloor = new StructureKind(
            "대리석 바닥", 2.0f, 2.0f, 0.2f,
            new Vertex3f(0.86f, 0.85f, 0.82f), new Vertex3f(0.42f, 0.40f, 0.37f));

        /// <summary>이름 (HUD 표시용)</summary>
        public string Name { get; }

        /// <summary>회전 전 가로 (x 방향, m)</summary>
        public float Width { get; }

        /// <summary>회전 전 세로 (y 방향, m)</summary>
        public float Depth { get; }

        /// <summary>판의 두께 (m). 이보다 아래는 기초로 그린다</summary>
        public float Thickness { get; }

        /// <summary>판의 색</summary>
        public Vertex3f Color { get; }

        /// <summary>기초의 색</summary>
        public Vertex3f FoundationColor { get; }

        /// <summary>
        /// 생성자
        /// </summary>
        private StructureKind(string name, float width, float depth, float thickness, Vertex3f color, Vertex3f foundationColor)
        {
            Name = name;
            Width = width;
            Depth = depth;
            Thickness = thickness;
            Color = color;
            FoundationColor = foundationColor;
        }
    }
}