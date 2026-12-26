using OpenGL;
using System;

namespace Terrain.Plant
{
    /// <summary>
    /// # 들꽃의 메시
    /// | 모양 | 풀 | 생김새 |
    /// |---|---|---|
    /// | 0, 1 | 강아지풀 | 가는 대 끝에 털이 난 이삭이 숙인다 |
    /// | 2, 3 | 쑥부쟁이 | 가지마다 연보라 꽃잎에 노란 꽃술 |
    /// | 4, 5 | 산국 | 작은 노란 꽃이 가지 끝에 빽빽하다 |
    /// > 꽃과 잎은 달린 대와 같은 난수를 쓴다. 바람에 따로 떨면 대에서 떨어져 보인다
    /// </summary>
    public sealed partial class PlantMeshBuilder
    {
        private const float PART_FOXTAIL = 5.0f;        // 부분: 강아지풀의 이삭
        private const float PART_ASTER = 6.0f;          // 부분: 쑥부쟁이의 꽃잎
        private const float PART_YELLOW = 7.0f;         // 부분: 산국의 꽃, 쑥부쟁이의 꽃술
        private const float PART_HERB = 8.0f;           // 부분: 꽃이 피는 풀의 잎과 대
        private const int KIND_VARIANTS = 2;            // 풀 하나의 모양 수
        private const int ASTER_PETALS = 8;             // 쑥부쟁이의 꽃잎 수 (LOD 0)
        private const int DAISY_SIDES = 6;              // 산국 꽃의 변 수 (LOD 0)

        /// <summary>대가 갈라져 꽃이 피는 풀의 모습</summary>
        private struct FlowerStyle
        {
            public int Seed;            // 난수의 씨앗
            public float Part;          // 꽃의 부분 번호
            public int[] Stems;         // LOD 마다의 대 수
            public int[] Flowers;       // LOD 마다 대 하나의 꽃 수
            public int[] Leaves;        // LOD 마다 대 하나의 잎 수
            public float Low;           // 대의 가장 낮은 높이 (m)
            public float High;          // 대의 가장 높은 높이 (m)
            public float Branch;        // 가지가 갈라지는 높이 (대에 대한 비율)
            public float Spread;        // 꽃이 대의 끝에서 벌어지는 거리 (m)
            public float Radius;        // 꽃의 반지름 (m)
            public float LeafLength;    // 잎의 길이 (m)
            public float LeafWidth;     // 잎의 폭 (m)
        }

        private static readonly int[] FOXTAIL_CULMS = { 7, 6, 4 };      // LOD 마다의 강아지풀 대 수
        private static readonly int[] FOXTAIL_LEAVES = { 9, 5, 2 };     // LOD 마다의 강아지풀 잎 수

        private static readonly FlowerStyle ASTER = new FlowerStyle
        {
            Seed = 6100,
            Part = PART_ASTER,
            Stems = new[] { 5, 5, 4 },
            Flowers = new[] { 4, 4, 2 },
            Leaves = new[] { 7, 4, 2 },
            Low = 0.34f,
            High = 0.58f,
            Branch = 0.62f,
            Spread = 0.085f,
            Radius = 0.024f,
            LeafLength = 0.105f,
            LeafWidth = 0.022f,
        };

        private static readonly FlowerStyle DAISY = new FlowerStyle
        {
            Seed = 6700,
            Part = PART_YELLOW,
            Stems = new[] { 6, 6, 4 },
            Flowers = new[] { 8, 6, 3 },
            Leaves = new[] { 7, 4, 2 },
            Low = 0.30f,
            High = 0.50f,
            Branch = 0.66f,
            Spread = 0.075f,
            Radius = 0.0138f,
            LeafLength = 0.090f,
            LeafWidth = 0.036f,
        };

        private void AddMeadowLayer(int lod, int variant)
        {
            int shape = variant % KIND_VARIANTS;
            if (variant < KIND_VARIANTS) AddFoxtail(lod, shape);
            else AddFlowerPlant(variant < KIND_VARIANTS * 2 ? ASTER : DAISY, lod, shape);
        }

        /// <summary>강아지풀 한 포기.</summary>
        private void AddFoxtail(int lod, int shape)
        {
            Random random = new Random(5800 + shape * 37);
            float turn = (float)(random.NextDouble() * Math.PI * 2.0);
            int culmCount = FOXTAIL_CULMS[lod];
            float widen = GetWiden(FOXTAIL_CULMS[0], culmCount);
            for (int i = 0; i < FOXTAIL_CULMS[0]; i++)
            {
                float yaw = turn + i * 2.39996f + Range(random, -0.4f, 0.4f);
                float height = Range(random, 0.36f, 0.56f);
                float lean = Range(random, 0.10f, 0.38f);
                float length = Range(random, 0.070f, 0.105f);
                float shade = Range(random, 0.88f, 1.10f);
                float value = (float)random.NextDouble();
                if (i >= culmCount) continue;

                float c = (float)Math.Cos(yaw), s = (float)Math.Sin(yaw);
                Vertex3f side = new Vertex3f(-s, c, 0.0f);
                Vertex3f root = new Vertex3f(c * 0.025f, s * 0.025f, 0.0f);
                Vertex3f neck = root + new Vertex3f(c * height * lean, s * height * lean, height);
                AddStrand(root, root + new Vertex3f(c * height * lean * 0.25f, s * height * lean * 0.25f, height * 0.6f), neck,
                    side, 0.0055f * widen * (lod == 0 ? 1.0f : 1.4f), lod == 0 ? 2 : 1, PART_STEM, shade, value);

                // 이삭. 털이 난 붓 모양으로 숙인다. 가까이에서는 두 장을 엇갈려 둥글게 보인다
                Vertex3f middle = neck + new Vertex3f(c * length * 0.28f, s * length * 0.28f, length * 0.60f);
                Vertex3f tip = neck + new Vertex3f(c * length * 0.88f, s * length * 0.88f, length * 0.46f);
                float width = 0.0185f * widen;
                AddBrush(neck, middle, tip, side, width, lod == 0 ? 3 : 1, shade, value);
                if (lod == 0) AddBrush(neck, middle, tip, Normalize(Cross(side, tip - neck)), width, 3, shade * 0.94f, value);
            }

            int leafCount = FOXTAIL_LEAVES[lod];
            float leafWidth = 0.0095f * GetWiden(FOXTAIL_LEAVES[0], leafCount);
            for (int i = 0; i < FOXTAIL_LEAVES[0]; i++)
            {
                float yaw = turn + 1.3f + i * 2.39996f;
                float length = Range(random, 0.18f, 0.34f);
                float lean = Range(random, 0.25f, 0.80f);
                float shade = Range(random, 0.84f, 1.10f);
                float value = (float)random.NextDouble();
                if (i < leafCount) AddBlade(yaw, 0.02f, length, lean, leafWidth, lod == 0 ? 3 : lod == 1 ? 2 : 1, PART_LEAF, shade, value);
            }
        }

        /// <summary>강아지풀의 이삭. 양 끝이 뭉툭한 띠이다.</summary>
        private void AddBrush(Vertex3f p0, Vertex3f p1, Vertex3f p2, Vertex3f side, float width, int segments, float shade, float random)
        {
            Vertex3f normal = Normalize(Cross(side, p2 - p0));
            uint left = 0, right = 0;
            for (int i = 0; i <= segments; i++)
            {
                float t = i / (float)segments;
                float half = width * 0.5f * (segments == 1 ? 0.92f - 0.22f * t : i == 0 ? 0.60f : i == segments ? 0.38f : 1.0f);
                Vertex3f p = GetCurve(p0, p1, p2, t);
                uint a = AddVertex(p - side * half, normal, PART_FOXTAIL, shade * (0.86f + 0.24f * t), random);
                uint b = AddVertex(p + side * half, normal, PART_FOXTAIL, shade * (0.86f + 0.24f * t), random);
                if (i > 0)
                {
                    AddTriangle(left, right, a);
                    AddTriangle(a, right, b);
                }
                left = a;
                right = b;
            }
        }

        /// <summary>대가 갈라져 꽃이 피는 풀 한 포기.</summary>
        private void AddFlowerPlant(FlowerStyle style, int lod, int shape)
        {
            Random random = new Random(style.Seed + shape * 43);
            float turn = (float)(random.NextDouble() * Math.PI * 2.0);
            int stemCount = style.Stems[lod];
            float widen = GetWiden(style.Stems[0], stemCount);
            for (int i = 0; i < style.Stems[0]; i++)
            {
                float yaw = turn + i * 2.39996f + Range(random, -0.3f, 0.3f);
                float height = Range(random, style.Low, style.High);
                float lean = i == 0 ? 0.05f : Range(random, 0.16f, 0.50f);
                float shade = Range(random, 0.88f, 1.10f);
                float value = (float)random.NextDouble();
                int seed = random.Next();
                if (i >= stemCount) continue;

                float c = (float)Math.Cos(yaw), s = (float)Math.Sin(yaw);
                Vertex3f root = new Vertex3f(c * 0.02f, s * 0.02f, 0.0f);
                Vertex3f middle = root + new Vertex3f(c * height * lean * 0.35f, s * height * lean * 0.35f, height * 0.55f);
                Vertex3f top = root + new Vertex3f(c * height * lean, s * height * lean, height);
                AddStrand(root, middle, top, new Vertex3f(-s, c, 0.0f), 0.0070f * widen, lod == 0 ? 2 : 1, PART_HERB, shade * 0.85f, value);
                AddStemLeaves(style, root, middle, top, widen, value, seed, lod);
                AddStemFlowers(style, GetCurve(root, middle, top, style.Branch), top, widen, shade, value, seed + 1, lod);
            }
        }

        /// <summary>대를 돌아 가며 난 짧은 잎.</summary>
        private void AddStemLeaves(FlowerStyle style, Vertex3f root, Vertex3f middle, Vertex3f top, float widen, float value, int seed, int lod)
        {
            Random random = new Random(seed);
            int full = style.Leaves[0];
            int leafCount = style.Leaves[lod];
            float wide = (float)Math.Sqrt(widen * GetWiden(full, leafCount));       // 길이와 폭을 함께 키운다
            for (int i = 0; i < full; i++)
            {
                float yaw = i * 2.39996f + value * 6.28f;
                float place = 0.14f + 0.74f * ((i * 3 + 1) % full) / full + Range(random, 0.0f, 0.06f);
                float length = style.LeafLength * Range(random, 0.75f, 1.25f) * (1.25f - 0.6f * place) * wide;
                float rise = Range(random, 0.10f, 0.60f);
                float tone = Range(random, 0.72f, 1.02f);
                if (i >= leafCount) continue;

                float c = (float)Math.Cos(yaw), s = (float)Math.Sin(yaw);
                Vertex3f p0 = GetCurve(root, middle, top, place);
                Vertex3f p1 = p0 + new Vertex3f(c * length * 0.5f, s * length * 0.5f, length * (rise * 0.6f + 0.12f));
                Vertex3f p2 = p0 + new Vertex3f(c * length, s * length, length * rise * 0.6f);
                AddSpindle(p0, p1, p2, new Vertex3f(-s, c, 0.0f), style.LeafWidth * wide, lod == 0 ? 2 : 1, PART_HERB, tone, value);
            }
        }

        /// <summary>가지 끝의 꽃들. 첫 꽃은 대의 끝에 핀다.</summary>
        private void AddStemFlowers(FlowerStyle style, Vertex3f branch, Vertex3f top, float widen, float shade, float value, int seed, int lod)
        {
            Random random = new Random(seed);
            int full = style.Flowers[0];
            int flowerCount = style.Flowers[lod];
            float radius = style.Radius * (float)Math.Sqrt(widen * GetWiden(full, flowerCount));
            for (int i = 0; i < full; i++)
            {
                float yaw = i * 2.39996f + value * 12.0f;
                float reach = i == 0 ? 0.0f : style.Spread * Range(random, 0.55f, 1.15f);
                float drop = i == 0 ? 0.0f : Range(random, 0.0f, 0.075f);
                float tilt = Range(random, 0.20f, 1.05f);       // 옆에서도 꽃의 얼굴이 보이게 기울인다
                float size = radius * Range(random, 0.86f, 1.16f);
                float tone = Range(random, 0.90f, 1.10f);
                if (i >= flowerCount) continue;

                float c = (float)Math.Cos(yaw), s = (float)Math.Sin(yaw);
                Vertex3f p = top + new Vertex3f(c * reach, s * reach, -drop);
                if (i > 0 && lod < 2)
                {
                    AddStrand(branch, (branch + p) * 0.5f + new Vertex3f(c * 0.012f, s * 0.012f, 0.0f), p, new Vertex3f(-s, c, 0.0f), 0.0034f, 1, PART_HERB, shade * 0.85f, value);
                }
                AddFlower(style.Part, p, Normalize(new Vertex3f(c * tilt, s * tilt, 1.0f)), size, tone, value, lod);
            }
        }

        /// <summary>꽃 하나. 가까이에서는 꽃잎을 따로 그리고, 멀리서는 네모 하나이다.</summary>
        /// <param name="normal">꽃이 보는 쪽</param>
        private void AddFlower(float part, Vertex3f center, Vertex3f normal, float radius, float shade, float value, int lod)
        {
            Vertex3f right = Normalize(Cross(new Vertex3f(0.31f, 0.95f, 0.0f), normal));
            Vertex3f up = Cross(normal, right);
            if (lod > 0)
            {
                AddDisc(center, normal, right, up, radius * (lod == 1 ? 0.95f : 1.00f), 4, part, shade, shade, value);
                if (lod == 1 && part == PART_ASTER) AddDisc(center + normal * 0.004f, normal, right, up, radius * 0.36f, 3, PART_YELLOW, 0.9f, 0.9f, value);
                return;
            }

            if (part != PART_ASTER)
            {
                AddDisc(center + normal * (radius * 0.25f), normal, right, up, radius, DAISY_SIDES, part, shade * 0.72f, shade * 1.08f, value);     // 가운데가 짙다
                return;
            }

            for (int i = 0; i < ASTER_PETALS; i++)
            {
                float angle = i * 6.28319f / ASTER_PETALS;
                float half = 0.27f;                             // 꽃잎 하나의 반각 (라디안). 꽃잎 사이가 조금 빈다
                Vertex3f along = right * (float)Math.Cos(angle) + up * (float)Math.Sin(angle);
                Vertex3f a = right * (float)Math.Cos(angle - half) + up * (float)Math.Sin(angle - half);
                Vertex3f b = right * (float)Math.Cos(angle + half) + up * (float)Math.Sin(angle + half);
                float tone = shade * (i % 2 == 0 ? 1.05f : 0.93f);
                uint root = AddVertex(center, normal, part, tone * 0.82f, value);
                uint left = AddVertex(center + a * (radius * 0.80f), normal, part, tone, value);
                uint tip = AddVertex(center + along * radius, normal, part, tone, value);
                uint rightSide = AddVertex(center + b * (radius * 0.80f), normal, part, tone, value);
                AddTriangle(root, left, tip);
                AddTriangle(root, tip, rightSide);
            }
            AddDisc(center + normal * 0.004f, normal, right, up, radius * 0.32f, 5, PART_YELLOW, 0.95f, 0.78f, value);
        }

        /// <summary>납작한 다각형. 네모까지는 부채꼴 대신 가장 적은 삼각형으로 만든다.</summary>
        private void AddDisc(Vertex3f center, Vertex3f normal, Vertex3f right, Vertex3f up, float radius, int sides, float part, float centerShade, float rimShade, float value)
        {
            uint first = (uint)(_vertices.Count / FLOATS_PER_VERTEX);
            for (int i = 0; i < sides; i++)
            {
                float angle = i * 6.28319f / sides + 0.4f;
                AddVertex(center + right * (radius * (float)Math.Cos(angle)) + up * (radius * (float)Math.Sin(angle)), normal, part, rimShade, value);
            }
            if (sides <= 4)
            {
                for (uint i = 2; i < sides; i++) AddTriangle(first, first + i - 1, first + i);
                return;
            }

            uint middle = AddVertex(center, normal, part, centerShade, value);
            for (uint i = 0; i < sides; i++) AddTriangle(middle, first + i, first + (i + 1) % (uint)sides);
        }
    }
}