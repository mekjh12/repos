using System;
using System.Collections.Generic;

namespace Common.Abstractions
{
    /// <summary>
    /// # 땅 위의 회전 사각형 (GroundRect)
    /// 위에서 본 자리. 월드 좌표이다
    /// </summary>
    public struct GroundRect
    {
        public float X;         // 중심 X (월드, m)
        public float Y;         // 중심 Y (월드, m)
        public float Cos;       // cos(수직축 회전)
        public float Sin;       // sin(수직축 회전)
        public float HalfX;     // 회전 전 가로 절반 (m)
        public float HalfY;     // 회전 전 세로 절반 (m)
        public bool IsRock;     // 바위인가. 풀은 바위에 덮인 곳에만 나지 않고, 바로 옆에는 난다

        /// <summary>월드 (x, y) 가 사각형 안에 있는가</summary>
        public bool Contains(float x, float y)
        {
            float dx = x - X;
            float dy = y - Y;
            return Math.Abs(dx * Cos + dy * Sin) <= HalfX && Math.Abs(-dx * Sin + dy * Cos) <= HalfY;
        }
    }

    /// <summary>
    /// # 땅을 차지한 것 (IGroundCover)
    /// 풀과 나무가 나지 않아야 할 자리와, 밟혀서 흙이 드러난 땅을 알려 준다. 구조물이 구현하고(`StructureGroundCover`), 풀과 나무가 읽는다. 흙바닥은 지형과 나무가 읽는다
    /// > 풀과 나무, 지형은 구조물을 모른다. 그래서 둘이 함께 참조하는 `Common` 에 둔다
    /// ! 메인 스레드 전용이다
    /// </summary>
    public interface IGroundCover
    {
        /// <summary>
        /// 땅에 닿는 것이 덮은 자리를 덧붙인다. 풀을 비우는 데 쓴다. 여유를 거의 두지 않는다.
        /// </summary>
        /// <param name="worldX">중심 X (월드)</param>
        /// <param name="worldY">중심 Y (월드)</param>
        /// <param name="reach">중심에서 살필 거리 (m)</param>
        /// <param name="output">덧붙일 목록 (비우지 않는다)</param>
        void CollectBases(float worldX, float worldY, float reach, List<GroundRect> output);

        /// <summary>
        /// 존 안에서 나무가 없어야 하는 자리를 채운다. 가지가 지붕에 닿지 않게 여유를 두었다. 이웃 존에서 넘어온 것도 들어온다.
        /// </summary>
        /// <param name="zoneX">존 X</param>
        /// <param name="zoneY">존 Y</param>
        /// <param name="output">채울 목록 (먼저 비운다)</param>
        void CollectTreeless(int zoneX, int zoneY, List<GroundRect> output);

        /// <summary>
        /// 저절로 난 바위가 덮은 자리를 덧붙인다. 풀만 쓴다. 터를 닦거나 논밭을 놓을 때는 바위가 비켜나므로 보지 않는다.
        /// </summary>
        /// <param name="worldX">중심 X (월드)</param>
        /// <param name="worldY">중심 Y (월드)</param>
        /// <param name="reach">중심에서 살필 거리 (m)</param>
        /// <param name="output">덧붙일 목록 (비우지 않는다)</param>
        void CollectWildRocks(float worldX, float worldY, float reach, List<GroundRect> output);

        /// <summary>존의 저절로 난 바위가 바뀔 때마다 달라지는 값. 없으면 0</summary>
        int GetWildRockVersion(int zoneX, int zoneY);

        /// <summary>존과 그 이웃의 내용이 바뀔 때마다 달라지는 값. 달라졌으면 그 존의 나무를 다시 심고 흙바닥을 다시 그려야 한다</summary>
        int GetVersion(int zoneX, int zoneY);

        /// <summary>
        /// 존 안에서 밟혀서 흙이 드러난 땅(마당, 고샅)을 그림으로 채운다. 흙이 하나도 없으면 false 이고, 그때 그림의 내용은 쓰지 않는다.
        /// </summary>
        /// <param name="zoneX">존 X</param>
        /// <param name="zoneY">존 Y</param>
        /// <param name="mask">채울 그림 (0 = 흙 없음, 255 = 흙). 고도와 같은 코너 정렬이다</param>
        /// <param name="pixels">그림 한 변의 텍셀 수</param>
        bool FillYards(int zoneX, int zoneY, byte[] mask, int pixels);
    }
}