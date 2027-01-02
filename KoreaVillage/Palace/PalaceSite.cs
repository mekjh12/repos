using OpenGL;
using Structures;

namespace KoreaVillage
{
    /// <summary>궁의 한 구역. 땅을 한 높이로 고르는 단위이다</summary>
    public struct PalaceSection
    {
        public float MinX;          // 왼쪽 끝 (칸)
        public float MaxX;          // 오른쪽 끝 (칸)
        public float MinY;          // 앞의 끝 (칸)
        public float MaxY;          // 뒤의 끝 (칸)
        public float Height;        // 고를 높이 (월드, m)
        public float Cut;           // 가장 많이 깎는 깊이 (m)
        public float Fill;          // 가장 많이 돋우는 높이 (m)
    }

    /// <summary>
    /// # 궁의 자리 (PalaceSite)
    /// 궁 하나를 놓을 네모와 구역마다의 땅의 높이. `PalaceMaker.Survey` 가 땅을 재어 만든다
    /// </summary>
    public sealed class PalaceSite
    {
        /// <summary>바깥 궁담의 네모. 앞(-y)의 가운데에 궁문이 있다</summary>
        public PalaceYardPlan Wall { get; }

        /// <summary>땅을 고를 구역들. 앞에서부터 정전, 편전, 침전, 정자</summary>
        public PalaceSection[] Sections { get; internal set; }

        /// <summary>놓을 수 없는 까닭. 놓을 수 있으면 null</summary>
        public string Problem { get; internal set; }

        /// <summary>
        /// 생성자
        /// </summary>
        internal PalaceSite(PalaceYardPlan wall)
        {
            Wall = wall;
        }

        /// <summary>한가운데 (월드)</summary>
        public Vertex3f GetCenter()
        {
            return Wall.At(Wall.CountX * 0.5, Wall.CountY * 0.5, Sections == null ? 0.0f : Sections[0].Height);
        }
    }
}
