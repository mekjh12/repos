using OpenGL;
using System;

namespace Terrain.Plant
{
    /// <summary>
    /// # 갈대의 메시
    /// 억새보다 키가 크고, 잎이 뿌리가 아니라 **대의 마디마다** 어긋나게 난다. 이삭은 갈색이고 덥수룩하게 숙인다
    /// > 잎과 이삭은 달린 대와 같은 난수를 쓴다. 바람에 따로 떨면 대에서 떨어져 보인다
    /// </summary>
    public sealed partial class PlantMeshBuilder
    {
        private const float PART_REED = 4.0f;           // 부분: 갈대의 이삭
        private const int REED_LEAVES = 5;              // 대 하나의 잎 수 (LOD 0)
        private const int REED_STRANDS = 11;            // 이삭 하나의 가닥 수 (LOD 0)
        private const float REED_LEAF_WIDTH = 0.036f;   // 잎의 폭 (m)
        private const float REED_STRAND_WIDTH = 0.021f; // 이삭 가닥의 폭 (m)

        private static readonly int[] REED_STEM_COUNTS = { 8, 6, 5 };           // LOD 마다의 대 수
        private static readonly int[] REED_LEAF_COUNTS = { REED_LEAVES, 3, 2 }; // LOD 마다 대 하나의 잎 수
        private static readonly int[] REED_STRAND_COUNTS = { REED_STRANDS, 5, 1 };      // LOD 마다의 이삭 가닥 수

        /// <summary>갈대 한 포기.</summary>
        private void AddReed(int lod, int variant)
        {
            Random random = new Random(5100 + variant * 41);
            float bend = (float)(random.NextDouble() * Math.PI * 2.0);      // 이삭과 잎이 쏠린 방향
            int stemCount = REED_STEM_COUNTS[lod];
            float stemWiden = GetWiden(REED_STEM_COUNTS[0], stemCount);
            for (int i = 0; i < REED_STEM_COUNTS[0]; i++)
            {
                float yaw = i * 2.39996f;
                float height = Range(random, 1.55f, 2.25f);
                float lean = Range(random, 0.03f, 0.13f);
                float shade = Range(random, 0.86f, 1.08f);
                float value = (float)random.NextDouble();
                int seed = random.Next();
                if (i >= stemCount) continue;

                float c = (float)Math.Cos(yaw), s = (float)Math.Sin(yaw);
                float spread = 0.05f + 0.045f * i;
                Vertex3f root = new Vertex3f(c * spread, s * spread, 0.0f);
                Vertex3f top = root + new Vertex3f(c * height * lean, s * height * lean, height);
                AddStem(root, top, STEM_WIDTH * 1.15f * stemWiden * (lod == 0 ? 1.0f : 1.35f), shade, value, lod);
                AddReedLeaves(root, top, bend, stemWiden, shade, value, seed, lod);
                AddReedPlume(top, bend, stemWiden, shade, value, seed + 1, lod);
            }
        }

        /// <summary>대의 마디마다 어긋나게 난 잎. 솟았다가 끝이 처진다.</summary>
        private void AddReedLeaves(Vertex3f root, Vertex3f top, float bend, float widen, float shade, float value, int seed, int lod)
        {
            Random random = new Random(seed);
            int leafCount = REED_LEAF_COUNTS[lod];
            float width = REED_LEAF_WIDTH * widen * GetWiden(REED_LEAVES, leafCount);
            for (int i = 0; i < REED_LEAVES; i++)
            {
                int step = i * 3 % REED_LEAVES;                 // 앞에서부터 몇 개를 남겨도 대에 고르게 남는다
                float side = step % 2 == 0 ? 0.0f : 2.6f;       // 어긋나기
                float yaw = bend + side + Range(random, -0.7f, 0.7f);
                float place = 0.10f + 0.70f * step / (REED_LEAVES - 1) + Range(random, -0.03f, 0.03f);
                float length = Range(random, 0.46f, 0.72f);
                float droop = Range(random, 0.00f, 0.34f);
                float twist = Range(random, -0.9f, 0.9f);       // 잎의 면이 기운 각도. 모두 수평이면 옆에서 실처럼 보인다
                float tone = shade * Range(random, 0.86f, 1.12f);
                if (i >= leafCount) continue;

                float c = (float)Math.Cos(yaw), s = (float)Math.Sin(yaw);
                Vertex3f p0 = root + (top - root) * place;
                Vertex3f p1 = p0 + new Vertex3f(c * length * 0.36f, s * length * 0.36f, length * 0.42f);
                Vertex3f p2 = p0 + new Vertex3f(c * length * 0.86f, s * length * 0.86f, length * (0.42f - droop));
                float flat = (float)Math.Cos(twist);
                Vertex3f edge = new Vertex3f(-s * flat, c * flat, (float)Math.Sin(twist));
                if (lod == 0) AddStrand(p0, p1, p2, edge, width, 3, PART_LEAF, tone, value);
                else AddSpindle(p0, p1, p2, edge, width * (lod == 1 ? 1.45f : 1.90f), 1, PART_LEAF, tone, value);
            }
        }

        /// <summary>갈대의 이삭. 가닥이 대의 끝에서부터 아래로 층층이 달려 한쪽으로 숙인다.</summary>
        private void AddReedPlume(Vertex3f top, float bend, float widen, float shade, float value, int seed, int lod)
        {
            Random random = new Random(seed);
            int strandCount = REED_STRAND_COUNTS[lod];
            float width = REED_STRAND_WIDTH * widen * GetWiden(REED_STRANDS, strandCount) * (lod == 0 ? 0.90f : lod == 1 ? 1.10f : 0.55f);
            for (int i = 0; i < REED_STRANDS; i++)
            {
                float spread = i == 0 ? 0.0f : (i % 2 == 0 ? 1.0f : -1.0f) * Range(random, 0.25f, 1.35f);
                float length = i == 0 ? 0.36f : Range(random, 0.19f, 0.30f);
                float tone = shade * Range(random, 0.80f, 1.12f);
                if (i >= strandCount) continue;

                float yaw = bend + spread;
                float c = (float)Math.Cos(yaw), s = (float)Math.Sin(yaw);
                float fan = i == 0 ? 0.30f : 0.62f;             // 곁가닥은 더 벌어진다
                Vertex3f root = top - new Vertex3f(0.0f, 0.0f, i == 0 ? 0.0f : 0.027f * (i - 2));
                Vertex3f middle = root + new Vertex3f(c * length * fan * 0.35f, s * length * fan * 0.35f, length * 0.62f);
                Vertex3f tip = root + new Vertex3f(c * length * fan, s * length * fan, length * (i == 0 ? 0.88f : 0.48f));
                float twist = yaw + 1.5708f + (i % 2 == 0 ? 0.7f : -0.7f);
                Vertex3f side = new Vertex3f((float)Math.Cos(twist), (float)Math.Sin(twist), 0.0f);
                AddSpindle(root, middle, tip, side, width, lod == 0 ? 2 : 1, PART_REED, tone, value);
            }
        }
    }
}