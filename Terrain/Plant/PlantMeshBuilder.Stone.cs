using OpenGL;
using System;

namespace Terrain.Plant
{
    /// <summary>
    /// # 강돌의 메시
    /// 물가의 자갈밭에 놓는 손바닥만 한 둥근 돌이다. 낮은 잡초의 층에 섞여 함께 심고 함께 그린다. 바람과 발길에 눕지 않는다
    /// | 모양 | 생김새 | 크기 1 (m) |
    /// |---|---|---|
    /// | 4 | 둥근 돌 | 0.34 x 0.27, 높이 0.13 |
    /// | 5 | 납작한 돌 | 0.42 x 0.30, 높이 0.08 |
    /// > 부딪히는 바위(0.5 m 부터)는 따로 있다 (`RockPlanner`)
    /// </summary>
    public sealed partial class PlantMeshBuilder
    {
        private const float PART_STONE = 20.0f;         // 부분: 강돌
        private const int STONE_VARIANT = 4;            // 강돌의 첫 모양 번호
        private const float STONE_DEEP = 1.95f;         // 땅속으로 이어지는 각도 (라디안, 꼭대기에서). 기운 땅에서도 밑이 뜨지 않게 한다

        private static readonly int[] STONE_SIDES = { 9, 7, 5 };        // LOD 마다의 둘레 칸 수
        private static readonly int[] STONE_ROWS = { 4, 2, 1 };         // LOD 마다의 층 수
        private static readonly Vertex3f[] STONE_SIZES = { new Vertex3f(0.170f, 0.135f, 0.130f), new Vertex3f(0.210f, 0.150f, 0.080f) };       // 모양마다의 반지름과 높이 (m)

        /// <summary>강돌 하나. 찌그러진 타원체의 위쪽이다.</summary>
        private void AddStone(int lod, int variant)
        {
            Vertex3f size = STONE_SIZES[variant - STONE_VARIANT];
            Random random = new Random(6100 + variant * 29);
            float phase2 = Range(random, 0.0f, 6.28f), phase3 = Range(random, 0.0f, 6.28f), tilt = Range(random, -0.10f, 0.10f);
            int sides = STONE_SIDES[lod], rows = STONE_ROWS[lod];
            uint top = AddVertex(new Vertex3f(0.0f, 0.0f, size.z), new Vertex3f(0.0f, 0.0f, 1.0f), PART_STONE, 1.0f, 0.5f);
            uint first = top + 1;
            for (int row = 1; row <= rows; row++)
            {
                float down = STONE_DEEP * row / rows;
                float ring = (float)Math.Sin(down), up = (float)Math.Cos(down);
                for (int i = 0; i < sides; i++)
                {
                    float angle = i * 6.2831853f / sides;
                    float bump = 1.0f + 0.09f * (float)Math.Sin(angle * 2.0f + phase2) + 0.06f * (float)Math.Sin(angle * 3.0f + phase3);
                    float c = (float)Math.Cos(angle), s = (float)Math.Sin(angle);
                    Vertex3f p = new Vertex3f(c * ring * size.x * bump, s * ring * size.y * bump, up * size.z * (1.0f + tilt * c * ring));
                    Vertex3f normal = Normalize(new Vertex3f(c * ring / size.x, s * ring / size.y, up / size.z));
                    AddVertex(p, normal, PART_STONE, row == rows ? 0.55f : 1.0f, 0.5f);     // 땅에 닿는 곳은 어둡다
                }
            }
            for (int i = 0; i < sides; i++) AddTriangle(top, first + (uint)i, first + (uint)((i + 1) % sides));
            for (int row = 1; row < rows; row++)
            {
                uint high = first + (uint)((row - 1) * sides), low = high + (uint)sides;
                for (int i = 0; i < sides; i++)
                {
                    uint a = (uint)i, b = (uint)((i + 1) % sides);
                    AddTriangle(high + a, low + a, high + b);
                    AddTriangle(high + b, low + a, low + b);
                }
            }
        }
    }
}
