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
    /// 풀과 나무가 나지 않아야 할 자리를 알려 준다. 구조물이 구현하고(`StructureGroundCover`), 풀과 나무가 읽는다
    /// > 풀과 나무는 구조물을 모른다. 그래서 둘이 함께 참조하는 `Common` 에 둔다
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

        /// <summary>존과 그 이웃의 내용이 바뀔 때마다 달라지는 값. 달라졌으면 그 존의 나무를 다시 심어야 한다</summary>
        int GetVersion(int zoneX, int zoneY);
    }
}