using OpenGL;
using System;
using System.Collections.Generic;

namespace Terrain.Plant
{
    /// <summary>
    /// # 포기 메시 만들기 (PlantMeshBuilder)
    /// 한 층(`PlantLayer`)의 포기를 모두 만든다. 텍스처 없이 삼각형만 쓴다
    /// - 큰 풀: 억새 (이 파일), 갈대 (`.Reed.cs`)
    /// - 낮은 잡초: 잡초, 질경이 (`.Weed.cs`), 물가의 강돌 (`.Stone.cs`)
    /// - 들꽃: 강아지풀, 쑥부쟁이, 산국 (`.Meadow.cs`)
    /// - 작물: 벼, 볏단 (`.Rice.cs`), 콩, 수수, 고추, 배추, 무 (`.FieldCrop.cs`)
    ///
    /// ## LOD
    /// | 단계 | 억새 | 삼각형 | 잡초 | 삼각형 |
    /// |---|---|---|---|---|
    /// | 0 | 12 m 까지 | 약 300 | 10 m 까지 | 100 |
    /// | 1 | 35 m 까지 | 약 100 | 22 m 까지 | 33 |
    /// | 2 | 그 너머 | 약 17 | 그 너머 | 8 |
    /// - 세 단계가 같은 난수에서 나온다. 뒤 단계는 앞 단계의 잎과 대를 솎고, 없앤 만큼 폭을 넓힌다 -> 바뀌는 순간이 눈에 띄지 않는다
    ///
    /// ## 정점
    /// 위치 3, 법선 3, 값 4 (뿌리에서 끝까지의 비율, 밝기, 부분, 난수). `plant.vert` 가 읽는다
    /// </summary>
    public sealed partial class PlantMeshBuilder
    {
        public const int LOD_COUNT = 3;                 // LOD 수
        public const int FLOATS_PER_VERTEX = 10;        // 정점 하나의 float 수

        private const int LEAF_COUNT = 18;              // 잎 수 (LOD 0)
        private const int STEM_COUNT = 5;               // 대 수 (LOD 0)
        private const int STRAND_COUNT = 8;             // 이삭 하나의 가닥 수 (LOD 0)
        private const float LEAF_WIDTH = 0.026f;        // 잎의 폭 (m)
        private const float STEM_WIDTH = 0.012f;        // 대의 폭 (m)
        private const float STRAND_WIDTH = 0.015f;      // 이삭 가닥의 폭 (m)
        private const float PLUME_LENGTH = 0.36f;       // 이삭의 길이 (m)

        private const float PART_LEAF = 0.0f;           // 부분: 잎
        private const float PART_STEM = 1.0f;           // 부분: 대
        private const float PART_PLUME = 2.0f;          // 부분: 억새의 이삭
        private const int SILVER_VARIANTS = 3;          // 큰 풀의 모양 가운데 억새의 수. 나머지는 갈대이다

        private static readonly int[] LEAF_COUNTS = { LEAF_COUNT, 10, 5 };          // LOD 마다의 잎 수
        private static readonly int[] LEAF_SEGMENTS = { 4, 2, 1 };                  // LOD 마다의 잎 마디 수
        private static readonly int[] STEM_COUNTS = { STEM_COUNT, STEM_COUNT, 4 };  // LOD 마다의 대 수
        private static readonly int[] STRAND_COUNTS = { STRAND_COUNT, 3, 1 };       // LOD 마다의 이삭 가닥 수

        /// <summary>메시 하나가 버퍼에서 차지한 자리</summary>
        public struct MeshRange
        {
            public int First;       // 첫 인덱스
            public int Count;       // 인덱스 수
        }

        private float _top;                                             // 비율 1 이 되는 높이 (m). 작물은 모양마다 다르다
        private readonly int _variantCount;                             // 모양 수
        private readonly List<float> _vertices = new List<float>();     // 정점
        private readonly List<uint> _indices = new List<uint>();        // 인덱스
        private readonly MeshRange[] _ranges;                             // 메시마다의 자리
        private Vertex3f _origin;                                       // 지금 만드는 포기의 뿌리. 정점의 자리에 더한다 (벼는 한 묶음에 네 포기)

        /// <summary>
        /// 생성자. 층의 모든 LOD 와 모양을 만든다
        /// </summary>
        /// <param name="layer">풀의 층</param>
        public PlantMeshBuilder(PlantLayer layer)
        {
            _top = layer.Index == PlantLayer.MEADOW.Index ? layer.Top * 0.5f : layer.Top;       // 들꽃은 성겨서 뿌리의 그늘이 낮은 곳에만 있다
            _variantCount = layer.VariantCount;
            _ranges = new MeshRange[LOD_COUNT * _variantCount];
            for (int lod = 0; lod < LOD_COUNT; lod++)
            {
                for (int variant = 0; variant < _variantCount; variant++)
                {
                    int first = _indices.Count;
                    if (layer.Index == PlantLayer.WEED.Index) AddWeedLayer(lod, variant);
                    else if (layer.Index == PlantLayer.MEADOW.Index) AddMeadowLayer(lod, variant);
                    else if (layer.Index == PlantLayer.CROP.Index) AddCropLayer(lod, variant);
                    else if (variant < SILVER_VARIANTS) AddSilverGrass(lod, variant);
                    else AddReed(lod, variant - SILVER_VARIANTS);
                    _ranges[lod * _variantCount + variant] = new MeshRange { First = first, Count = _indices.Count - first };
                }
            }
        }

        /// <summary>모든 메시의 정점</summary>
        public float[] GetVertices() => _vertices.ToArray();

        /// <summary>모든 메시의 인덱스. 정점 번호는 버퍼 전체의 번호이다</summary>
        public uint[] GetIndices() => _indices.ToArray();

        /// <summary>메시 하나의 자리</summary>
        /// <param name="lod">LOD</param>
        /// <param name="variant">모양 번호</param>
        public MeshRange GetRange(int lod, int variant) => _ranges[lod * _variantCount + variant];

        /// <summary>억새 한 포기. 잎은 둥글게 휘어 늘어지고, 대는 곧게 서서 은빛 이삭을 단다.</summary>
        private void AddSilverGrass(int lod, int variant)
        {
            Random leafRandom = new Random(1200 + variant * 17);
            float turn = (float)(leafRandom.NextDouble() * Math.PI * 2.0);
            int leafCount = LEAF_COUNTS[lod];
            float leafWiden = GetWiden(LEAF_COUNT, leafCount);
            for (int i = 0; i < LEAF_COUNT; i++)
            {
                // LOD 가 달라도 잎마다의 난수가 같게, 그리지 않는 잎도 난수를 뽑는다
                float yaw = turn + i * 2.39996f + Range(leafRandom, -0.3f, 0.3f);      // 황금각. 앞에서부터 몇 개를 남겨도 고르게 퍼진다
                float length = Range(leafRandom, 0.95f, 1.45f);
                float lean = Range(leafRandom, 0.25f, 0.85f);
                float shade = Range(leafRandom, 0.82f, 1.10f);
                float random = (float)leafRandom.NextDouble();
                if (i >= leafCount) continue;

                AddBlade(yaw, 0.05f, length, lean, LEAF_WIDTH * leafWiden, LEAF_SEGMENTS[lod], PART_LEAF, shade, random);
            }

            Random stemRandom = new Random(7700 + variant * 31);
            float bend = (float)(stemRandom.NextDouble() * Math.PI * 2.0);      // 이삭이 쏠린 방향. 한 포기는 한쪽으로 쏠린다
            int stemCount = STEM_COUNTS[lod];
            float stemWiden = GetWiden(STEM_COUNT, stemCount);
            for (int i = 0; i < STEM_COUNT; i++)
            {
                float yaw = turn + 0.7f + i * 2.39996f;
                float height = Range(stemRandom, 1.30f, 1.72f);
                float lean = Range(stemRandom, 0.06f, 0.22f);
                float shade = Range(stemRandom, 0.90f, 1.08f);
                float random = (float)stemRandom.NextDouble();
                int strandSeed = stemRandom.Next();
                if (i >= stemCount) continue;

                float c = (float)Math.Cos(yaw), s = (float)Math.Sin(yaw);
                Vertex3f root = new Vertex3f(c * 0.04f, s * 0.04f, 0.0f);
                Vertex3f top = new Vertex3f(c * height * lean, s * height * lean, height);
                AddStem(root, top, STEM_WIDTH * stemWiden * (lod == 0 ? 1.0f : 1.35f), shade, random, lod);
                AddPlume(top, bend, stemWiden, shade, strandSeed, STRAND_COUNTS[lod], lod == 2 ? 1 : 2);
            }
        }

        /// <summary>뿌리에서 솟아 둥글게 휘는 잎 하나.</summary>
        /// <param name="yaw">뻗는 방향 (라디안)</param>
        /// <param name="spread">포기의 가운데에서 뿌리까지 (m)</param>
        /// <param name="length">잎의 길이 (m)</param>
        /// <param name="lean">눕는 정도 (0 = 곧게 선다, 1 = 땅으로 늘어진다)</param>
        private void AddBlade(float yaw, float spread, float length, float lean, float width, int segments, float part, float shade, float random)
        {
            float c = (float)Math.Cos(yaw), s = (float)Math.Sin(yaw);
            float reach = length * (0.18f + lean * 0.72f);
            float height = length * (1.00f - lean * 0.60f);
            Vertex3f root = new Vertex3f(c * spread, s * spread, 0.0f);
            Vertex3f middle = new Vertex3f(c * reach * 0.42f, s * reach * 0.42f, height * 1.30f);
            Vertex3f tip = new Vertex3f(c * reach, s * reach, height * (1.05f - lean * 0.55f));
            AddStrand(root, middle, tip, new Vertex3f(-s, c, 0.0f), width, segments, part, shade, random);
        }

        /// <summary>대 하나. 폭이 그대로인 띠이고, 가장 먼 단계는 삼각형 하나이다.</summary>
        private void AddStem(Vertex3f root, Vertex3f top, float width, float shade, float random, int lod)
        {
            // 가까이에서는 두 장을 엇갈려, 어느 쪽에서 보아도 사라지지 않게 한다
            for (int k = 0; k < (lod == 0 ? 2 : 1); k++)
            {
                float angle = random * 6.28f + k * 1.5708f;
                Vertex3f side = new Vertex3f((float)Math.Cos(angle), (float)Math.Sin(angle), 0.0f);
                Vertex3f normal = new Vertex3f(-side.y, side.x, 0.0f);
                uint a = AddVertex(root - side * (width * 0.5f), normal, PART_STEM, shade, random);
                uint b = AddVertex(root + side * (width * 0.5f), normal, PART_STEM, shade, random);
                if (lod == 2)
                {
                    AddTriangle(a, b, AddVertex(top, normal, PART_STEM, shade, random));
                    continue;
                }
                uint c = AddVertex(top - side * (width * 0.35f), normal, PART_STEM, shade, random);
                uint d = AddVertex(top + side * (width * 0.35f), normal, PART_STEM, shade, random);
                AddTriangle(a, b, c);
                AddTriangle(c, b, d);
            }
        }

        /// <summary>이삭 하나. 대의 끝에서 가닥이 갈라져 한쪽으로 늘어진다.</summary>
        private void AddPlume(Vertex3f top, float bend, float widen, float shade, int seed, int strandCount, int segments)
        {
            Random random = new Random(seed);
            float wide = widen * (strandCount == STRAND_COUNT ? 1.0f : GetWiden(STRAND_COUNT, strandCount) * (segments == 1 ? 1.25f : 0.95f));
            for (int i = 0; i < STRAND_COUNT; i++)
            {
                float spread = Range(random, -0.8f, 0.8f);
                float length = PLUME_LENGTH * Range(random, 0.75f, 1.1f);
                float tone = shade * Range(random, 0.90f, 1.08f);
                float value = (float)random.NextDouble();
                if (i >= strandCount) continue;

                if (strandCount == 1) spread = 0.0f;
                float yaw = bend + spread;
                float c = (float)Math.Cos(yaw), s = (float)Math.Sin(yaw);
                float fan = 0.10f + 0.10f * (i % 4);        // 가닥마다 눕는 정도가 다르다
                Vertex3f root = top - new Vertex3f(0.0f, 0.0f, 0.022f * i);
                Vertex3f middle = root + new Vertex3f(c * length * 0.12f, s * length * 0.12f, length * 0.65f);
                Vertex3f tip = root + new Vertex3f(c * length * (fan + 0.30f), s * length * (fan + 0.30f), length * (0.98f - fan * 0.5f));
                float twist = yaw + 1.5708f + (i % 2 == 0 ? 0.6f : -0.6f);
                Vertex3f side = new Vertex3f((float)Math.Cos(twist), (float)Math.Sin(twist), 0.0f);
                AddSpindle(root, middle, tip, side, STRAND_WIDTH * wide, segments, PART_PLUME, tone, value);
            }
        }

        /// <summary>뿌리에서 넓고 끝에서 뾰족한 띠. 잎에 쓴다.</summary>
        private void AddStrand(Vertex3f p0, Vertex3f p1, Vertex3f p2, Vertex3f side, float width, int segments, float part, float shade, float random)
        {
            uint left = 0, right = 0;
            if (segments == 1) width *= 2.1f;      // 삼각형 하나는 곡선의 띠보다 좁다
            for (int i = 0; i < segments; i++)
            {
                float t = segments == 4 ? i * (0.36f - 0.035f * i) : segments == 3 ? i * (0.44f - 0.04f * i) : i * 0.55f;      // 휘는 끝 쪽에 마디를 모은다
                float half = width * 0.5f * (0.75f + 0.55f * t - 0.75f * t * t);       // 가운데가 가장 넓다
                Vertex3f p = GetCurve(p0, p1, p2, t);
                Vertex3f normal = Normalize(Cross(side, GetTangent(p0, p1, p2, t)));
                uint a = AddVertex(p - side * half, normal, part, shade, random);
                uint b = AddVertex(p + side * half, normal, part, shade, random);
                if (i > 0)
                {
                    AddTriangle(left, right, a);
                    AddTriangle(a, right, b);
                }
                left = a;
                right = b;
            }
            AddTriangle(left, right, AddVertex(p2, Normalize(Cross(side, GetTangent(p0, p1, p2, 1.0f))), part, shade, random));
        }

        /// <summary>가운데가 넓고 양 끝이 뾰족한 띠. 이삭의 가닥과 둥근 잎에 쓴다. 마디가 하나이면 삼각형 두 개이다.</summary>
        private void AddSpindle(Vertex3f p0, Vertex3f p1, Vertex3f p2, Vertex3f side, float width, int segments, float part, float shade, float random)
        {
            Vertex3f normal = Normalize(Cross(side, p2 - p0));
            uint root = AddVertex(p0, normal, part, shade, random);
            uint tip = AddVertex(p2, normal, part, shade, random);
            uint left = root, right = root;
            for (int i = 1; i <= segments; i++)
            {
                float t = segments == 1 ? 0.45f : i == 1 ? 0.30f : 0.68f;
                float half = width * (segments == 1 || i == 1 ? 0.5f : 0.42f);
                Vertex3f p = GetCurve(p0, p1, p2, t);
                uint a = AddVertex(p - side * half, normal, part, shade, random);
                uint b = AddVertex(p + side * half, normal, part, shade, random);
                if (i == 1) AddTriangle(root, b, a);
                else
                {
                    AddTriangle(left, right, a);
                    AddTriangle(a, right, b);
                }
                left = a;
                right = b;
            }
            AddTriangle(left, right, tip);
        }

        private uint AddVertex(Vertex3f p, Vertex3f normal, float part, float shade, float random)
        {
            uint index = (uint)(_vertices.Count / FLOATS_PER_VERTEX);
            _vertices.Add(p.x + _origin.x);
            _vertices.Add(p.y + _origin.y);
            _vertices.Add(p.z + _origin.z);
            _vertices.Add(normal.x);
            _vertices.Add(normal.y);
            _vertices.Add(normal.z);
            _vertices.Add(Math.Min(Math.Max(p.z / _top, (float)Math.Sqrt(p.x * p.x + p.y * p.y) * 1.14f / _top), 1.0f));   // 늘어진 잎의 끝도 뿌리로 치지 않는다
            _vertices.Add(shade);
            _vertices.Add(part);
            _vertices.Add(random);
            return index;
        }

        private void AddTriangle(uint a, uint b, uint c)
        {
            _indices.Add(a);
            _indices.Add(b);
            _indices.Add(c);
        }

        /// <summary>수를 줄인 만큼 넓히는 배율. 겹치던 것이 풀리므로 면적의 비율보다 조금 작게 넓힌다.</summary>
        private static float GetWiden(int full, int left) => (float)Math.Pow(full / (double)left, 0.9);

        private static float Lerp(float low, float high, float t) => low + (high - low) * t;

        private static float Range(Random random, float low, float high) => low + (high - low) * (float)random.NextDouble();

        private static Vertex3f GetCurve(Vertex3f p0, Vertex3f p1, Vertex3f p2, float t)
        {
            float s = 1.0f - t;
            return p0 * (s * s) + p1 * (2.0f * s * t) + p2 * (t * t);
        }

        private static Vertex3f GetTangent(Vertex3f p0, Vertex3f p1, Vertex3f p2, float t)
        {
            return (p1 - p0) * (1.0f - t) + (p2 - p1) * t;
        }

        private static Vertex3f Cross(Vertex3f a, Vertex3f b)
        {
            return new Vertex3f(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);
        }

        private static Vertex3f Normalize(Vertex3f v)
        {
            float length = (float)Math.Sqrt(v.x * v.x + v.y * v.y + v.z * v.z);
            return length > 1.0e-6f ? v * (1.0f / length) : new Vertex3f(0.0f, 0.0f, 1.0f);
        }
    }
}