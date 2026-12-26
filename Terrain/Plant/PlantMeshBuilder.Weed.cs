using OpenGL;
using System;

namespace Terrain.Plant
{
    /// <summary>
    /// # 낮은 잡초의 메시
    /// 잎만으로 된 작은 포기이다. 긴 잎이 가운데에 서고 짧은 잎이 둘레에 누워, 밑동이 땅의 무늬에 묻힌다
    /// | 모양 | 생김새 |
    /// |---|---|
    /// | 0 | 가는 잎이 둥글게 퍼진다 |
    /// | 1 | 넓은 잎이 낮게 퍼진다 |
    /// | 2 | 가는 잎이 드문드문 높이 선다 |
    /// </summary>
    public sealed partial class PlantMeshBuilder
    {
        private const float PART_WEED = 3.0f;           // 부분: 잡초의 잎
        private const int WEED_LONG_STEP = 3;           // 잎 몇 개마다 긴 잎 하나인가

        private static readonly int[] WEED_BLADES = { 20, 11, 8 };      // LOD 마다의 잎 수
        private static readonly int[] WEED_SEGMENTS = { 3, 2, 1 };      // LOD 마다의 잎 마디 수
        private static readonly float[] WEED_SHORT = { 0.11f, 0.09f, 0.12f };       // 모양마다 가장 짧은 잎 (m)
        private static readonly float[] WEED_LONG = { 0.30f, 0.21f, 0.38f };        // 모양마다 가장 긴 잎 (m)
        private static readonly float[] WEED_WIDTH = { 0.0100f, 0.0170f, 0.0090f }; // 모양마다의 잎 폭 (m)
        private static readonly float[] WEED_UPRIGHT = { 0.10f, 0.35f, 0.04f };     // 모양마다 가장 곧은 잎이 기운 각도 (라디안)
        private static readonly float[] WEED_LYING = { 1.15f, 1.25f, 1.00f };       // 모양마다 가장 누운 잎이 기운 각도 (라디안)

        /// <summary>낮은 잡초 한 포기. LOD 가 달라도 앞쪽의 잎은 같은 자리에 난다.</summary>
        private void AddWeed(int lod, int variant)
        {
            Random random = new Random(3100 + variant * 53);
            float turn = (float)(random.NextDouble() * Math.PI * 2.0);
            int bladeCount = WEED_BLADES[lod];
            float width = WEED_WIDTH[variant] * GetWiden(WEED_BLADES[0], bladeCount);
            for (int i = 0; i < WEED_BLADES[0]; i++)
            {
                bool isLong = i % WEED_LONG_STEP == 0;      // 앞에서부터 몇 개를 남겨도 긴 잎과 짧은 잎이 함께 남는다
                float yaw = turn + i * 2.39996f + Range(random, -0.5f, 0.5f);
                float size = Range(random, 0.0f, 1.0f);
                float length = isLong ? Lerp(WEED_LONG[variant] * 0.68f, WEED_LONG[variant], size) : Lerp(WEED_SHORT[variant], WEED_LONG[variant] * 0.72f, size);
                float tilt = Lerp(WEED_UPRIGHT[variant], WEED_LYING[variant], isLong ? Range(random, 0.0f, 0.45f) : Range(random, 0.30f, 1.0f));
                float spread = Range(random, 0.0f, isLong ? 0.045f : 0.095f);
                float shade = Range(random, 0.80f, 1.12f);
                float value = (float)random.NextDouble();
                if (i >= bladeCount) continue;

                AddWeedBlade(yaw, spread, length, tilt, width, WEED_SEGMENTS[lod], shade, value);
            }
        }

        /// <summary>잡초의 잎 하나. 솟을수록 조금씩 더 기울고, 많이 기운 잎만 끝이 처진다.</summary>
        /// <param name="tilt">기운 각도 (라디안, 0 = 곧게 선다)</param>
        private void AddWeedBlade(float yaw, float spread, float length, float tilt, float width, int segments, float shade, float random)
        {
            float c = (float)Math.Cos(yaw), s = (float)Math.Sin(yaw);
            float reach = length * (float)Math.Sin(tilt);
            float height = length * (float)Math.Cos(tilt * 0.92f);
            float bow = 0.55f + 0.42f * tilt;       // 가운데가 솟은 정도. 곧은 잎은 거의 곧고, 누운 잎은 둥글다
            Vertex3f root = new Vertex3f(c * spread, s * spread, 0.0f);
            Vertex3f middle = root + new Vertex3f(c * reach * 0.34f, s * reach * 0.34f, height * bow);
            Vertex3f tip = root + new Vertex3f(c * reach, s * reach, height);

            // 잎마다 조금 비튼다. 모두 가운데를 보면 막대가 나란히 선 것처럼 보인다
            float twist = yaw + 1.5708f + (random - 0.5f) * 1.6f;
            AddStrand(root, middle, tip, new Vertex3f((float)Math.Cos(twist), (float)Math.Sin(twist), 0.0f), width, segments, PART_WEED, shade, random);
        }
    }
}