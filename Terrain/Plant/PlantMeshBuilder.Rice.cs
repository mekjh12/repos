using OpenGL;
using System;

namespace Terrain.Plant
{
    /// <summary>
    /// # 벼와 볏단의 메시
    /// | 모양 | 작물 | 생김새 |
    /// |---|---|---|
    /// | 0, 1 | 벼 | 네 포기가 0.25 m 간격으로 선다. 잎은 곧고 이삭은 숙인다 |
    /// | 2 | 볏단 | 묶은 볏단 다섯이 서로 기대어 선다 |
    ///
    /// - 메시는 다 자란 가을의 모습이다. 어린 모와 푸른 벼는 셰이더가 키와 폭을 줄이고 색을 바꿔 그린다 (`inc_crop.glsl`)
    /// - 벼의 난수는 (포기 번호 + 난수) / 4 이다. 셰이더가 여기서 포기의 뿌리를 알아낸다
    /// > 이삭은 달린 대와 같은 난수를 쓴다. 바람에 따로 떨면 대에서 떨어져 보인다
    /// </summary>
    public sealed partial class PlantMeshBuilder
    {
        private const float PART_RICE = 9.0f;           // 부분: 벼의 잎과 대
        private const float PART_EAR = 10.0f;           // 부분: 벼의 이삭
        private const float PART_STRAW = 11.0f;         // 부분: 볏단
        private const int RICE_VARIANTS = 2;            // 작물의 모양 가운데 벼의 수. inc_crop.glsl 의 CROP_SHEAF 와 같게
        private const int RICE_HILLS = 4;               // 한 묶음의 벼 포기 수
        private const float RICE_HILL = 0.125f;         // 묶음의 가운데에서 포기까지 (m). inc_crop.glsl 과 같게
        private const float RICE_LEAF_WIDTH = 0.0165f;  // 벼 잎의 폭 (m)
        private const float EAR_WIDTH = 0.0185f;        // 이삭의 폭 (m)
        private const int EAR_BEADS = 6;                // 이삭 하나의 낟알 마디 수 (LOD 0)
        private const int SHEAF_BUNDLES = 5;            // 함께 세운 볏단의 수
        private const float SHEAF_HEIGHT = 0.86f;       // 볏단의 키 (m)

        private static readonly int[] RICE_LEAF_COUNTS = { 10, 6, 3 };      // LOD 마다 벼 한 포기의 잎 수
        private static readonly int[] RICE_EAR_COUNTS = { 6, 4, 2 };        // LOD 마다 벼 한 포기의 이삭 수
        private static readonly int[] SHEAF_SIDES = { 7, 5, 4 };            // LOD 마다 볏단의 변 수
        private static readonly int[] SHEAF_EAR_COUNTS = { 14, 6, 3 };      // LOD 마다 볏단 하나에 늘어진 이삭 수
        private static readonly float[] SHEAF_HEIGHTS = { 0.0f, 0.36f, 0.58f, 0.80f, 1.0f };            // 볏단의 마디 높이 (키에 대한 비율)
        private static readonly float[] SHEAF_RADII = { 0.122f, 0.104f, 0.078f, 0.112f, 0.140f };       // 마디의 반지름 (m). 셋째 마디를 묶는다

        private void AddCropLayer(int lod, int variant)
        {
            if (variant < RICE_VARIANTS) AddRice(lod, variant);
            else if (variant == RICE_VARIANTS) AddSheaves(lod);
            else AddFieldCrop(lod, variant - RICE_VARIANTS - 1);
            _origin = new Vertex3f(0.0f, 0.0f, 0.0f);
        }

        /// <summary>벼 네 포기.</summary>
        private void AddRice(int lod, int variant)
        {
            for (int hill = 0; hill < RICE_HILLS; hill++)
            {
                Random random = new Random(8300 + variant * 97 + hill * 13);
                _origin = new Vertex3f((hill & 1) != 0 ? RICE_HILL : -RICE_HILL, (hill & 2) != 0 ? RICE_HILL : -RICE_HILL, 0.0f);
                float turn = (float)(random.NextDouble() * Math.PI * 2.0);

                int leafCount = RICE_LEAF_COUNTS[lod];
                float leafWidth = RICE_LEAF_WIDTH * GetWiden(RICE_LEAF_COUNTS[0], leafCount) * (lod == 2 ? 1.35f : 1.0f);      // 마디가 하나인 잎은 위가 좁다
                for (int i = 0; i < RICE_LEAF_COUNTS[0]; i++)
                {
                    float yaw = turn + i * 2.39996f + Range(random, -0.3f, 0.3f);
                    float length = Range(random, 0.62f, 0.86f);
                    float lean = Range(random, 0.10f, 0.48f);
                    float shade = Range(random, 0.86f, 1.10f);
                    float value = GetHillRandom(hill, random);
                    if (i < leafCount) AddBlade(yaw, 0.022f, length, lean, leafWidth, lod == 0 ? 3 : lod == 1 ? 2 : 1, PART_RICE, shade, value);
                }

                float bend = turn + 0.9f;       // 이삭이 숙이는 쪽
                int earCount = RICE_EAR_COUNTS[lod];
                float widen = GetWiden(RICE_EAR_COUNTS[0], earCount);
                for (int i = 0; i < RICE_EAR_COUNTS[0]; i++)
                {
                    float yaw = turn + 0.5f + i * 2.39996f;
                    float height = Range(random, 0.74f, 0.90f);
                    float lean = Range(random, 0.05f, 0.20f);
                    float length = Range(random, 0.17f, 0.23f);
                    float swing = bend + Range(random, -1.1f, 1.1f);
                    float shade = Range(random, 0.90f, 1.10f);
                    float value = GetHillRandom(hill, random);
                    if (i >= earCount) continue;

                    Vertex3f root = new Vertex3f((float)Math.Cos(yaw) * 0.018f, (float)Math.Sin(yaw) * 0.018f, 0.0f);
                    Vertex3f neck = new Vertex3f((float)Math.Cos(yaw) * height * lean, (float)Math.Sin(yaw) * height * lean, height);
                    Vertex3f side = new Vertex3f(-(float)Math.Sin(swing), (float)Math.Cos(swing), 0.0f);
                    if (lod < 2) AddStrand(root, (root + neck) * 0.5f, neck, side, 0.0060f * widen, 1, PART_RICE, shade * 0.95f, value);
                    AddEar(neck, swing, length, EAR_WIDTH * widen * (lod == 2 ? 1.40f : 1.0f), lod == 0 ? 2 : 1, shade, value);
                }
            }
        }

        /// <summary>이삭 하나. 위로 조금 솟았다가 swing 쪽으로 숙인다.</summary>
        private void AddEar(Vertex3f neck, float swing, float length, float width, int segments, float shade, float random)
        {
            float c = (float)Math.Cos(swing), s = (float)Math.Sin(swing);
            Vertex3f middle = neck + new Vertex3f(c * length * 0.42f, s * length * 0.42f, length * 0.34f);
            Vertex3f tip = neck + new Vertex3f(c * length * 0.80f, s * length * 0.80f, -length * 0.34f);
            Vertex3f side = new Vertex3f(-s, c, 0.0f);
            if (segments == 1)
            {
                AddSpindle(neck, middle, tip, side, width, 1, PART_EAR, shade, random);
                return;
            }

            // 가까이에서는 낟알이 송이송이 맺힌 띠와, 옆에서도 보이도록 엇갈린 한 장
            Vertex3f normal = Normalize(Cross(side, tip - neck));
            uint left = 0, right = 0;
            for (int i = 0; i <= EAR_BEADS; i++)
            {
                float t = i / (float)EAR_BEADS;
                bool isGrain = i % 2 == 1;
                float half = width * 0.5f * (isGrain ? 1.15f : 0.55f) * (i == 0 ? 0.4f : 1.0f - 0.45f * t);
                Vertex3f p = GetCurve(neck, middle, tip, t);
                uint a = AddVertex(p - side * half, normal, PART_EAR, shade * (isGrain ? 1.12f : 0.78f), random);
                uint b = AddVertex(p + side * half, normal, PART_EAR, shade * (isGrain ? 1.12f : 0.78f), random);
                if (i > 0)
                {
                    AddTriangle(left, right, a);
                    AddTriangle(a, right, b);
                }
                left = a;
                right = b;
            }
            AddSpindle(neck, middle, tip, normal, width * 0.8f, 1, PART_EAR, shade * 0.88f, random);
        }

        /// <summary>서로 기대어 세운 볏단.</summary>
        private void AddSheaves(int lod)
        {
            Random random = new Random(9100);
            for (int i = 0; i < SHEAF_BUNDLES; i++)
            {
                float yaw = i * (float)(Math.PI * 2.0 / SHEAF_BUNDLES) + Range(random, -0.15f, 0.15f);
                float c = (float)Math.Cos(yaw), s = (float)Math.Sin(yaw);
                Vertex3f root = new Vertex3f(c * 0.31f, s * 0.31f, 0.0f);
                Vertex3f top = new Vertex3f(c * 0.12f, s * 0.12f, SHEAF_HEIGHT * Range(random, 0.94f, 1.05f));
                AddSheaf(root, top, random.Next(), lod);
            }
        }

        /// <summary>묶은 볏단 하나. 가운데를 묶어 잘록하고, 위에는 이삭이 늘어진다.</summary>
        private void AddSheaf(Vertex3f root, Vertex3f top, int seed, int lod)
        {
            Random random = new Random(seed);
            int sides = SHEAF_SIDES[lod];
            float turn = (float)(random.NextDouble() * Math.PI * 2.0);
            float[] tones = new float[sides];
            for (int i = 0; i < sides; i++) tones[i] = (float)random.NextDouble();

            uint first = (uint)(_vertices.Count / FLOATS_PER_VERTEX);
            for (int ring = 0; ring < SHEAF_HEIGHTS.Length; ring++)
            {
                float t = SHEAF_HEIGHTS[ring];
                Vertex3f middle = root + (top - root) * t;
                for (int i = 0; i < sides; i++)
                {
                    float angle = turn + i * (float)(Math.PI * 2.0) / sides;
                    Vertex3f way = new Vertex3f((float)Math.Cos(angle), (float)Math.Sin(angle), 0.0f);
                    float rough = ring == SHEAF_HEIGHTS.Length - 1 ? 0.06f * (tones[i] - 0.5f) : 0.0f;      // 위의 끝은 들쭉날쭉하다
                    AddVertex(middle + way * SHEAF_RADII[ring] + new Vertex3f(0.0f, 0.0f, rough), way, PART_STRAW, ring == 2 ? 0.72f : 1.0f, tones[i]);     // 묶은 곳은 그늘진다
                }
            }
            for (int ring = 0; ring + 1 < SHEAF_HEIGHTS.Length; ring++)
            {
                for (int i = 0; i < sides; i++)
                {
                    uint a = first + (uint)(ring * sides + i), b = first + (uint)(ring * sides + (i + 1) % sides);
                    AddTriangle(a, b, a + (uint)sides);
                    AddTriangle(a + (uint)sides, b, b + (uint)sides);
                }
            }
            uint cap = AddVertex(top, new Vertex3f(0.0f, 0.0f, 1.0f), PART_STRAW, 0.80f, 0.5f);
            uint rim = first + (uint)((SHEAF_HEIGHTS.Length - 1) * sides);
            for (int i = 0; i < sides; i++) AddTriangle(rim + (uint)i, rim + (uint)((i + 1) % sides), cap);

            int earCount = SHEAF_EAR_COUNTS[lod];
            float widen = GetWiden(SHEAF_EAR_COUNTS[0], earCount);
            for (int i = 0; i < SHEAF_EAR_COUNTS[0]; i++)
            {
                float angle = turn + i * 2.39996f;
                float length = Range(random, 0.18f, 0.27f);
                float shade = Range(random, 0.86f, 1.08f);
                float value = (float)random.NextDouble();
                if (i >= earCount) continue;

                Vertex3f neck = top + new Vertex3f((float)Math.Cos(angle) * 0.10f, (float)Math.Sin(angle) * 0.10f, -0.01f);
                AddEar(neck, angle, length, 0.030f * widen, lod == 0 ? 2 : 1, shade, value);
            }
        }

        private static float GetHillRandom(int hill, Random random) => (hill + (float)random.NextDouble() * 0.98f) / RICE_HILLS;
    }
}