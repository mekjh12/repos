using OpenGL;
using System;

namespace Terrain.Plant
{
    /// <summary>
    /// # 밭작물의 메시
    /// | 번호 | 작물 | 생김새 |
    /// |---|---|---|
    /// | 0 | 콩 | 둥글게 우거진 포기. 잎이 겉에 모인다 |
    /// | 1 | 수수 | 두 포기. 사람보다 큰 대에 긴 잎이 휘어지고 이삭이 숙인다 |
    /// | 2 | 고추 | 갈라진 가지에 잎이 성기고 고추가 매달린다 |
    /// | 3 | 배추 | 겉잎이 벌어지고 속이 찬다 |
    /// | 4 | 무 | 두 포기. 흙 위로 뿌리가 조금 나오고 무청이 선다 |
    ///
    /// - 다 자란 모습이다. 어린 모습은 셰이더가 키와 폭을 줄여 그린다 (`inc_crop.glsl` 의 `GetFieldStage`)
    /// - 두 포기인 것은 난수를 (포기 번호 + 난수) / 4 로 적는다. 벼와 같다
    /// </summary>
    public sealed partial class PlantMeshBuilder
    {
        private const float PART_BEAN = 12.0f;          // 부분: 콩의 잎과 대
        private const float PART_SORGHUM = 13.0f;       // 부분: 수수의 잎과 대
        private const float PART_GRAIN = 14.0f;         // 부분: 수수의 이삭
        private const float PART_PEPPER = 15.0f;        // 부분: 고추의 잎과 대
        private const float PART_FRUIT = 16.0f;         // 부분: 고추
        private const float PART_CABBAGE = 17.0f;       // 부분: 배추
        private const float PART_RADISH = 18.0f;        // 부분: 무청
        private const float PART_ROOT = 19.0f;          // 부분: 무의 뿌리

        private const float SORGHUM_HEIGHT = 1.78f;     // 수수의 대 (m). 이삭까지는 inc_crop.glsl 의 SORGHUM_TOP
        private const float GOLDEN_ANGLE = 2.39996f;    // 황금각 (라디안). 앞에서부터 몇 개를 남겨도 고르게 퍼진다
        private const float RISE_STEP = 0.7549f;        // 잎마다 높이를 바꾸는 걸음. 황금비를 쓰면 방향과 맞물려 나선이 된다

        private static readonly float[] FIELD_TOPS = { 0.62f, 1.40f, 0.78f, 0.34f, 0.46f };     // 작물마다 비율 1 이 되는 높이 (m)
        private static readonly int[] BEAN_LEAVES = { 44, 22, 10 };     // LOD 마다의 콩잎 수
        private static readonly int[] SORGHUM_LEAVES = { 8, 6, 4 };     // LOD 마다 수수 한 포기의 잎 수
        private static readonly int[] PEPPER_LEAVES = { 46, 22, 9 };    // LOD 마다의 고춧잎 수
        private static readonly int[] PEPPER_FRUITS = { 13, 7, 3 };     // LOD 마다의 고추 수
        private static readonly int[] CABBAGE_LEAVES = { 16, 11, 6 };   // LOD 마다의 배춧잎 수
        private static readonly int[] RADISH_LEAVES = { 11, 7, 4 };     // LOD 마다 무 한 포기의 잎 수

        /// <summary>밭작물 하나. crop = 밭작물의 번호 (0 콩, 1 수수, 2 고추, 3 배추, 4 무)</summary>
        private void AddFieldCrop(int lod, int crop)
        {
            float top = _top;
            _top = FIELD_TOPS[crop];
            if (crop == 0) AddBean(lod);
            else if (crop == 1) AddSorghum(lod);
            else if (crop == 2) AddPepper(lod);
            else if (crop == 3) AddCabbage(lod);
            else AddRadish(lod);
            _top = top;
        }

        /// <summary>콩. 짧은 대 여럿에서 넓은 잎이 나와 둥근 덤불이 된다.</summary>
        private void AddBean(int lod)
        {
            Random random = new Random(5100);
            int leafCount = BEAN_LEAVES[lod];
            float widen = GetWiden(BEAN_LEAVES[0], leafCount);
            for (int i = 0; i < BEAN_LEAVES[0]; i++)
            {
                float yaw = i * GOLDEN_ANGLE + Range(random, -0.3f, 0.3f);
                float rise = (float)Math.Sqrt((i * RISE_STEP + 0.3f) % 1.0f);           // 위쪽에 더 많다
                float height = Lerp(0.14f, 0.55f, rise) * Range(random, 0.94f, 1.06f);
                float radius = 0.30f * (float)Math.Sqrt(Math.Max(0.0f, 1.0f - rise * rise * 0.85f)) * Range(random, 0.60f, 1.0f);
                float shade = Lerp(0.74f, 1.12f, rise) * Range(random, 0.90f, 1.10f);
                float value = (float)random.NextDouble();
                if (i < leafCount) AddFlatLeaf(new Vertex3f((float)Math.Cos(yaw) * radius, (float)Math.Sin(yaw) * radius, height), yaw, 0.135f * (float)Math.Sqrt(widen), 0.100f * (float)Math.Sqrt(widen), Range(random, -0.25f, 0.35f), lod == 0 ? 2 : 1, PART_BEAN, shade, value);
            }
            for (int i = 0; i < (lod == 0 ? 6 : lod == 1 ? 3 : 0); i++)
            {
                float yaw = i * GOLDEN_ANGLE + 0.6f;
                Vertex3f way = new Vertex3f((float)Math.Cos(yaw), (float)Math.Sin(yaw), 0.0f);
                AddStrand(way * 0.01f, way * 0.06f + new Vertex3f(0.0f, 0.0f, 0.24f), way * 0.15f + new Vertex3f(0.0f, 0.0f, 0.46f), new Vertex3f(-way.y, way.x, 0.0f), 0.010f, 1, PART_BEAN, 0.70f, 0.5f);
            }
        }

        /// <summary>수수 두 포기.</summary>
        private void AddSorghum(int lod)
        {
            for (int stalk = 0; stalk < 2; stalk++)
            {
                Random random = new Random(5200 + stalk * 41);
                _origin = new Vertex3f(stalk == 0 ? -RICE_HILL : RICE_HILL, 0.0f, 0.0f);
                float turn = (float)(random.NextDouble() * Math.PI * 2.0);
                float tilt = Range(random, 0.02f, 0.06f);
                float height = SORGHUM_HEIGHT * (stalk == 0 ? 1.0f : 0.93f);
                Vertex3f top = new Vertex3f((float)Math.Cos(turn) * height * tilt, (float)Math.Sin(turn) * height * tilt, height);
                float stem = GetHillRandom(stalk, random);
                AddStalk(top, lod == 2 ? 0.036f : 0.024f, lod, stem);

                // 잎 : 대에서 비스듬히 솟았다가 끝이 늘어진다
                int leafCount = SORGHUM_LEAVES[lod];
                float widen = GetWiden(SORGHUM_LEAVES[0], leafCount);
                for (int i = 0; i < SORGHUM_LEAVES[0]; i++)
                {
                    float at = 0.20f + 0.70f * ((i * 0.618f + 0.1f) % 1.0f);          // 대에 붙는 높이. 앞의 몇 개만 남겨도 고르다
                    float yaw = turn + (i % 2) * 3.14159f + Range(random, -0.55f, 0.55f);
                    float length = Range(random, 0.55f, 0.74f) * (1.08f - 0.35f * Math.Abs(at - 0.5f));
                    float shade = Range(random, 0.88f, 1.10f);
                    float value = GetHillRandom(stalk, random);
                    if (i >= leafCount) continue;

                    float c = (float)Math.Cos(yaw), s = (float)Math.Sin(yaw);
                    Vertex3f root = top * at;
                    Vertex3f middle = root + new Vertex3f(c * length * 0.42f, s * length * 0.42f, length * 0.62f);
                    Vertex3f tip = root + new Vertex3f(c * length * 0.90f, s * length * 0.90f, -length * 0.10f);
                    AddStrand(root, middle, tip, new Vertex3f(-s, c, 0.0f), 0.058f * widen, lod == 0 ? 4 : lod == 1 ? 3 : 2, PART_SORGHUM, shade, value);
                }

                // 이삭 : 무거워 한쪽으로 숙인 뭉치
                float bend = turn + Range(random, -0.5f, 0.5f);
                Vertex3f way = new Vertex3f((float)Math.Cos(bend), (float)Math.Sin(bend), 0.0f);
                float grain = GetHillRandom(stalk, random);
                Vertex3f neck = top + new Vertex3f(way.x * 0.07f, way.y * 0.07f, 0.12f);
                Vertex3f end = neck + new Vertex3f(way.x * 0.16f, way.y * 0.16f, 0.13f);
                AddSpindle(top, (top + neck) * 0.5f, neck, new Vertex3f(-way.y, way.x, 0.0f), 0.014f, 1, PART_GRAIN, 0.9f, grain);
                AddGrain(neck, end, way, lod, grain, random);
            }
        }

        /// <summary>수수의 이삭. 거친 덩이에 낟알 가지가 끝 쪽으로 쓸려 술처럼 늘어진다.</summary>
        private void AddGrain(Vertex3f neck, Vertex3f end, Vertex3f way, int lod, float value, Random random)
        {
            AddLump(neck, end, lod == 2 ? 0.050f : 0.040f, lod == 0 ? 7 : lod == 1 ? 5 : 4, lod == 0 ? 6 : lod == 1 ? 4 : 2, lod == 2 ? 0.0f : 0.40f, PART_GRAIN, 0.72f, 0.92f, value, random);
            int sprigs = lod == 0 ? 20 : lod == 1 ? 7 : 0;
            Vertex3f axis = Normalize(end - neck);
            for (int i = 0; i < sprigs; i++)
            {
                float yaw = i * GOLDEN_ANGLE, t = (i + 0.5f) / sprigs;
                Vertex3f away = new Vertex3f((float)Math.Cos(yaw) + way.x * 0.6f, (float)Math.Sin(yaw) + way.y * 0.6f, 0.0f);
                Vertex3f root = neck + (end - neck) * t + away * 0.012f;
                float length = Range(random, 0.10f, 0.15f);
                Vertex3f middle = root + away * (length * 0.26f) + axis * (length * 0.55f);
                Vertex3f tip = root + away * (length * 0.24f) + axis * (length * 0.80f) + new Vertex3f(0.0f, 0.0f, -length * 0.45f);
                AddSpindle(root, middle, tip, Normalize(new Vertex3f(-away.y, away.x, 0.0f)), lod == 0 ? 0.032f : 0.048f, 1, PART_GRAIN, Range(random, 0.80f, 1.40f), value);
            }
        }

        /// <summary>고추. 대가 갈라지고 잎 사이에 고추가 매달린다.</summary>
        private void AddPepper(int lod)
        {
            Random random = new Random(5300);
            Vertex3f fork = new Vertex3f(0.0f, 0.0f, 0.26f);
            if (lod < 2) AddStrand(new Vertex3f(0.0f, 0.0f, 0.0f), new Vertex3f(0.0f, 0.0f, 0.15f), new Vertex3f(0.0f, 0.0f, 0.40f), new Vertex3f(1.0f, 0.0f, 0.0f), 0.020f, 1, PART_PEPPER, 0.75f, 0.5f);
            for (int i = 0; i < (lod == 0 ? 7 : lod == 1 ? 4 : 0); i++)
            {
                float yaw = i * GOLDEN_ANGLE;
                Vertex3f way = new Vertex3f((float)Math.Cos(yaw), (float)Math.Sin(yaw), 0.0f);
                AddStrand(fork, fork + way * 0.12f + new Vertex3f(0.0f, 0.0f, 0.16f), fork + way * 0.20f + new Vertex3f(0.0f, 0.0f, 0.40f), new Vertex3f(-way.y, way.x, 0.0f), 0.010f, 1, PART_PEPPER, 0.80f, 0.5f);
            }

            int leafCount = PEPPER_LEAVES[lod];
            float widen = (float)Math.Sqrt(GetWiden(PEPPER_LEAVES[0], leafCount));
            for (int i = 0; i < PEPPER_LEAVES[0]; i++)
            {
                float yaw = i * GOLDEN_ANGLE + Range(random, -0.4f, 0.4f);
                float rise = (i * RISE_STEP + 0.4f) % 1.0f;
                float height = Lerp(0.24f, 0.72f, rise);
                float radius = Lerp(0.13f, 0.25f, 1.0f - Math.Abs(rise * 2.0f - 1.1f)) * Range(random, 0.45f, 1.0f);
                float shade = Lerp(0.78f, 1.15f, rise) * Range(random, 0.88f, 1.10f);
                float value = (float)random.NextDouble();
                float lift = Range(random, -0.65f, 0.10f);
                if (i < leafCount) AddFlatLeaf(new Vertex3f((float)Math.Cos(yaw) * radius, (float)Math.Sin(yaw) * radius, height), yaw, 0.115f * widen, 0.050f * widen, lift, lod == 0 ? 2 : 1, PART_PEPPER, shade, value);
            }

            int fruitCount = PEPPER_FRUITS[lod];
            float wide = (float)Math.Sqrt(PEPPER_FRUITS[0] / (double)fruitCount);
            for (int i = 0; i < PEPPER_FRUITS[0]; i++)
            {
                float yaw = i * GOLDEN_ANGLE + 1.1f;
                float height = Range(random, 0.32f, 0.62f);
                float radius = Range(random, 0.07f, 0.17f);
                float length = Range(random, 0.095f, 0.135f);
                float shade = Range(random, 0.88f, 1.12f);
                float value = (float)random.NextDouble();
                if (i >= fruitCount) continue;

                float c = (float)Math.Cos(yaw), s = (float)Math.Sin(yaw);
                Vertex3f root = new Vertex3f(c * radius, s * radius, height);
                Vertex3f tip = root + new Vertex3f(c * 0.022f, s * 0.022f, -length);
                if (lod == 2) AddSpindle(root, (root + tip) * 0.5f, tip, new Vertex3f(-s, c, 0.0f), 0.024f * wide, 1, PART_FRUIT, shade, value);
                else AddLump(root, tip, 0.0115f * (lod == 1 ? wide : 1.0f), lod == 0 ? 5 : 3, lod == 0 ? 3 : 2, 0.0f, PART_FRUIT, shade, shade, value, random);
            }
        }

        /// <summary>배추. 겉잎은 눕고 안으로 갈수록 서서 속을 감싼다.</summary>
        private void AddCabbage(int lod)
        {
            Random random = new Random(5400);
            int leafCount = CABBAGE_LEAVES[lod];
            for (int i = 0; i < leafCount; i++)
            {
                float inner = (i + 0.5f) / leafCount;       // 0 = 겉잎, 1 = 속잎
                float yaw = i * GOLDEN_ANGLE + Range(random, -0.15f, 0.15f);
                float length = Lerp(0.33f, 0.25f, inner) * Range(random, 0.93f, 1.07f);
                float width = Lerp(0.23f, 0.16f, inner) * (lod == 2 ? 1.35f : lod == 1 ? 1.12f : 1.0f);
                float from = Lerp(0.45f, 1.30f, inner), to = Lerp(-0.05f, 1.75f, inner);       // 밑동과 끝이 솟는 각도 (라디안)
                AddBroadLeaf(yaw, Lerp(0.045f, 0.030f, inner), length, width, from, to, Lerp(0.18f, 0.42f, inner), lod == 0 ? 4 : lod == 1 ? 3 : 2, Lerp(1.45f, 1.85f, inner), Lerp(0.92f, 1.40f, inner), (float)random.NextDouble());
            }
            AddLump(new Vertex3f(0.0f, 0.0f, 0.02f), new Vertex3f(0.0f, 0.0f, 0.27f), 0.088f, lod == 0 ? 8 : lod == 1 ? 6 : 4, lod == 0 ? 5 : 3, lod == 2 ? 0.0f : 0.14f, PART_CABBAGE, 1.30f, 1.72f, 0.5f, random);
        }

        /// <summary>무 두 포기.</summary>
        private void AddRadish(int lod)
        {
            for (int hill = 0; hill < 2; hill++)
            {
                Random random = new Random(5500 + hill * 29);
                _origin = new Vertex3f(hill == 0 ? -RICE_HILL : RICE_HILL, 0.0f, 0.0f);
                float turn = (float)(random.NextDouble() * Math.PI * 2.0);
                float height = hill == 0 ? 0.135f : 0.110f;       // 흙 위로 나온 뿌리
                float root = GetHillRandom(hill, random);
                if (lod < 2) AddLump(new Vertex3f(0.0f, 0.0f, -0.20f), new Vertex3f(0.0f, 0.0f, height + 0.015f), 0.041f, lod == 0 ? 8 : 5, lod == 0 ? 5 : 3, 0.0f, PART_ROOT, 0.95f, 1.0f, root, random);

                int leafCount = RADISH_LEAVES[lod];
                float widen = GetWiden(RADISH_LEAVES[0], leafCount);
                for (int i = 0; i < RADISH_LEAVES[0]; i++)
                {
                    float yaw = turn + i * GOLDEN_ANGLE + Range(random, -0.2f, 0.2f);
                    float length = Range(random, 0.30f, 0.42f);
                    float lean = Range(random, 0.35f, 0.95f);
                    float shade = Range(random, 0.86f, 1.14f);
                    float value = GetHillRandom(hill, random);
                    if (i >= leafCount) continue;

                    float c = (float)Math.Cos(yaw), s = (float)Math.Sin(yaw);
                    Vertex3f start = new Vertex3f(c * 0.012f, s * 0.012f, height - 0.01f);
                    Vertex3f middle = start + new Vertex3f(c * length * lean * 0.40f, s * length * lean * 0.40f, length * 0.80f);
                    Vertex3f tip = start + new Vertex3f(c * length * lean, s * length * lean, length * (1.02f - lean * 0.72f));
                    AddRadishLeaf(start, middle, tip, new Vertex3f(-s, c, 0.0f), 0.070f * widen, lod, shade, value);
                }
            }
        }

        /// <summary>무 잎 하나. 가까이에서는 가장자리가 깊게 파인다.</summary>
        private void AddRadishLeaf(Vertex3f p0, Vertex3f p1, Vertex3f p2, Vertex3f side, float width, int lod, float shade, float random)
        {
            if (lod > 0)
            {
                AddSpindle(p0, p1, p2, side, width, lod == 1 ? 2 : 1, PART_RADISH, shade, random);
                return;
            }

            const int LOBES = 7;
            uint left = 0, right = 0;
            for (int i = 0; i <= LOBES; i++)
            {
                float t = i / (float)LOBES;
                float half = width * 0.5f * (i == 0 ? 0.12f : (i % 2 == 0 ? 0.42f : 1.0f) * (0.45f + 1.0f * t - 0.75f * t * t));
                Vertex3f p = GetCurve(p0, p1, p2, t);
                Vertex3f normal = Normalize(Cross(side, GetTangent(p0, p1, p2, t)));
                uint a = AddVertex(p - side * half, normal, PART_RADISH, shade, random);
                uint b = AddVertex(p + side * half, normal, PART_RADISH, shade, random);
                if (i > 0)
                {
                    AddTriangle(left, right, a);
                    AddTriangle(a, right, b);
                }
                left = a;
                right = b;
            }
        }

        /// <summary>대 하나. 엇갈린 두 장이고, 먼 단계는 한 장이다.</summary>
        private void AddStalk(Vertex3f top, float width, int lod, float random)
        {
            Vertex3f root = new Vertex3f(0.0f, 0.0f, 0.0f);
            for (int k = 0; k < (lod == 2 ? 1 : 2); k++)
            {
                Vertex3f side = k == 0 ? new Vertex3f(1.0f, 0.0f, 0.0f) : new Vertex3f(0.0f, 1.0f, 0.0f);
                Vertex3f normal = new Vertex3f(-side.y, side.x, 0.0f);
                uint a = 0, b = 0;
                for (int i = 0; i <= 3; i++)        // 바람에 휘므로 마디를 나눈다
                {
                    float t = i / 3.0f, half = width * (0.5f - 0.22f * t);
                    Vertex3f p = root + (top - root) * t;
                    uint c = AddVertex(p - side * half, normal, PART_SORGHUM, 0.92f, random);
                    uint d = AddVertex(p + side * half, normal, PART_SORGHUM, 0.92f, random);
                    if (i > 0)
                    {
                        AddTriangle(a, b, c);
                        AddTriangle(c, b, d);
                    }
                    a = c;
                    b = d;
                }
            }
        }

        /// <summary>둥근 잎 한 장. 자리에서 yaw 쪽으로 뻗고 lift 만큼 들린다 (-1 = 늘어진다).</summary>
        private void AddFlatLeaf(Vertex3f middle, float yaw, float length, float width, float lift, int segments, float part, float shade, float random)
        {
            float c = (float)Math.Cos(yaw), s = (float)Math.Sin(yaw);
            Vertex3f half = new Vertex3f(c * length * 0.5f, s * length * 0.5f, length * 0.5f * lift);
            AddSpindle(middle - half, middle + new Vertex3f(0.0f, 0.0f, length * 0.16f), middle + half, new Vertex3f(-s, c, 0.0f), width, segments, part, shade, random);
        }

        /// <summary>
        /// 넓은 잎 한 장. 가로로 세 점이라 가운데가 오목하다. 배춧잎에 쓴다
        /// </summary>
        /// <param name="from">밑동이 솟는 각도 (라디안, 0 = 눕는다)</param>
        /// <param name="to">끝이 솟는 각도 (라디안). 1.57 을 넘으면 안으로 굽는다</param>
        /// <param name="cup">가장자리가 들리는 정도</param>
        /// <param name="rib">잎줄기의 밝기</param>
        /// <param name="edge">가장자리의 밝기</param>
        private void AddBroadLeaf(float yaw, float spread, float length, float width, float from, float to, float cup, int segments, float rib, float edge, float random)
        {
            float c = (float)Math.Cos(yaw), s = (float)Math.Sin(yaw);
            Vertex3f side = new Vertex3f(-s, c, 0.0f);
            Vertex3f p = new Vertex3f(c * spread, s * spread, 0.015f);
            uint a = 0, b = 0, d = 0;
            for (int i = 0; i <= segments; i++)
            {
                float t = i / (float)segments;
                float angle = Lerp(from, to, t);
                Vertex3f way = new Vertex3f(c * (float)Math.Cos(angle), s * (float)Math.Cos(angle), (float)Math.Sin(angle));
                if (i > 0) p += way * (length / segments);
                float half = width * 0.5f * (0.38f + 1.75f * t - 1.35f * t * t);       // 위가 넓고 끝이 둥글다
                Vertex3f inward = new Vertex3f(-c * way.z, -s * way.z, (float)Math.Cos(angle));      // 잎의 안쪽 (위)
                float wave = (i % 2 == 0 ? 0.10f : -0.06f) * half;          // 물결치는 가장자리
                Vertex3f up = inward * (cup * half + wave);
                uint l = AddVertex(p - side * half + up, Normalize(inward + side * cup), PART_CABBAGE, edge, random);
                uint m = AddVertex(p, inward, PART_CABBAGE, Lerp(rib, (rib + edge) * 0.5f, t), random);
                uint r = AddVertex(p + side * half + up, Normalize(inward - side * cup), PART_CABBAGE, edge, random);
                if (i > 0)
                {
                    AddTriangle(a, b, l);
                    AddTriangle(l, b, m);
                    AddTriangle(b, d, m);
                    AddTriangle(m, d, r);
                }
                a = l;
                b = m;
                d = r;
            }
        }

        /// <summary>
        /// 길쭉한 덩이. 두 끝이 닫힌다. 이삭, 고추, 뿌리, 배추의 속에 쓴다
        /// </summary>
        /// <param name="radius">가장 굵은 곳의 반지름 (m)</param>
        /// <param name="rough">겉이 울퉁불퉁한 정도 (0 = 매끈하다)</param>
        /// <param name="low">p0 쪽의 밝기</param>
        /// <param name="high">p1 쪽의 밝기</param>
        private void AddLump(Vertex3f p0, Vertex3f p1, float radius, int sides, int rings, float rough, float part, float low, float high, float value, Random random)
        {
            Vertex3f axis = Normalize(p1 - p0);
            Vertex3f u = Normalize(Cross(axis, Math.Abs(axis.z) > 0.9f ? new Vertex3f(1.0f, 0.0f, 0.0f) : new Vertex3f(0.0f, 0.0f, 1.0f)));
            Vertex3f v = Cross(axis, u);
            uint start = AddVertex(p0, axis * -1.0f, part, low, value);
            uint first = start + 1;
            for (int ring = 0; ring < rings; ring++)
            {
                float t = (ring + 0.6f) / (rings + 0.2f);
                float wide = radius * (float)Math.Pow(Math.Sin(Math.PI * Math.Pow(t, 0.85)), 0.6);
                for (int i = 0; i < sides; i++)
                {
                    float angle = (i + 0.5f * (ring % 2)) * (float)(Math.PI * 2.0) / sides;
                    float bump = 1.0f + rough * Range(random, -1.0f, 1.0f);
                    Vertex3f way = u * (float)Math.Cos(angle) + v * (float)Math.Sin(angle);
                    AddVertex(p0 + (p1 - p0) * t + way * (wide * bump), way, part, Lerp(low, high, t) * (1.0f + (bump - 1.0f) * 0.9f), value);
                }
            }
            for (int ring = 0; ring + 1 < rings; ring++)
            {
                for (int i = 0; i < sides; i++)
                {
                    uint a = first + (uint)(ring * sides + i), b = first + (uint)(ring * sides + (i + 1) % sides);
                    AddTriangle(a, b, a + (uint)sides);
                    AddTriangle(a + (uint)sides, b, b + (uint)sides);
                }
            }
            uint last = first + (uint)((rings - 1) * sides);
            uint end = AddVertex(p1, axis, part, high, value);
            for (int i = 0; i < sides; i++)
            {
                AddTriangle(start, first + (uint)((i + 1) % sides), first + (uint)i);
                AddTriangle(last + (uint)i, last + (uint)((i + 1) % sides), end);
            }
        }
    }
}
