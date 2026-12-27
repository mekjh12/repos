using OpenGL;
using System;
using System.Collections.Generic;

namespace Structures
{
    /// <summary>
    /// # 바위의 모양 (RockShape)
    /// 바위 종류 하나의 겉면을 만들고, 자리마다의 윗면 높이를 알려 준다. 그리는 메시와 디디는 높이가 같은 면에서 나온다
    ///
    /// ## 모양을 만드는 법
    /// 1. 덩이 하나는 여러 평면으로 깎은 돌이다. 땅 높이의 한가운데에서 사방으로 뻗은 선이 평면에 닿는 거리를 구한다
    /// 2. 평면이 만나는 모서리는 `Round` 만큼 둥글린다. 작으면 강가의 둥근 바위, 크면 갓 깨진 바위가 된다
    /// 3. 겉면에 잔 굴곡을 더한다
    /// 4. 땅 밑으로도 `PieceKind.Thickness` 까지 내려간다. 비탈에 놓으면 아래쪽 면이 그만큼 드러난다
    ///
    /// 큰 바위, 너럭바위, 돌무더기는 덩이 여럿을 겹쳐 만든다. 큰 바위와 너럭바위의 낮은 덩이는 딛고 오르는 턱이 된다
    ///
    /// ## 좌표
    /// 부재와 같다. 가운데가 (0, 0), 가장 높은 곳이 z = 0, 땅이 z = -`Rise` 이다. 크기 배율(`Piece.Scale`)을 곱하기 전의 값이다
    ///
    /// ---
    /// > 난수의 씨앗이 정해져 있어 언제나 같은 모양이 나온다
    /// </summary>
    internal sealed class RockShape
    {
        public const int LOD_COUNT = PieceMeshBuilder.LOD_COUNT;    // 만드는 메시의 수
        public const float EMPTY = float.MinValue;                  // 바위가 없는 자리의 높이

        private const int GRID = 72;                                // 윗면 높이를 담는 칸의 한 변의 수
        private const float NORMAL_STEP = 0.02f;                    // 법선을 구할 때 살피는 거리 (덩이의 크기에 대한 비율)
        private static readonly int[] SIDES = { 40, 22, 12, 7 };    // LOD 마다 한 바퀴를 나누는 수
        private static readonly int[] ROWS = { 14, 8, 4, 3 };       // LOD 마다 꼭대기에서 땅까지를 나누는 수
        private static readonly int[] ROOT_ROWS = { 3, 2, 1, 1 };   // LOD 마다 땅에서 밑동까지를 나누는 수

        /// <summary>바위를 깎는 평면 하나. 땅 높이의 한가운데에서 잰다</summary>
        private struct Plane
        {
            public Vertex3f Normal;     // 바깥쪽 (길이 1)
            public float Distance;      // 한가운데에서 평면까지 (m)
        }

        /// <summary>깎은 돌 한 덩이</summary>
        private sealed class Stone
        {
            public Vertex3f Center;     // 땅 높이의 한가운데 (바위 좌표)
            public float Size;          // 대강의 크기 (m). 굴곡의 크기를 정한다
            public float Round;         // 모서리를 둥글리는 지수. 클수록 날카롭다
            public float Rough;         // 겉면의 굴곡 (크기에 대한 비율)
            public float Root;          // 땅 밑으로 내려가는 깊이 (m)
            public float Tone;          // 덩이의 밝기 (배)
            public int Seed;            // 굴곡의 씨앗
            public Plane[] Planes;      // 깎는 평면
        }

        /// <summary>만든 메시 하나</summary>
        public sealed class Mesh
        {
            public readonly List<Vertex3f> Positions = new List<Vertex3f>();    // 꼭짓점의 자리
            public readonly List<Vertex3f> Normals = new List<Vertex3f>();      // 바깥쪽
            public readonly List<Vertex3f> Colors = new List<Vertex3f>();       // 텍스처에 곱하는 색
            public readonly List<uint> Indices = new List<uint>();              // 삼각형
        }

        private static readonly Dictionary<PieceKind, RockShape> SHAPES = new Dictionary<PieceKind, RockShape>();   // 만들어 둔 모양

        private readonly PieceKind _kind;                   // 종류
        private readonly List<Stone> _stones;               // 덩이
        private readonly Vertex3f _fit;                     // 종류의 크기에 꼭 맞추는 배율
        private readonly Vertex3f _shift;                   // 종류의 한가운데에 맞추는 수평 이동 (배율을 곱하기 전)
        private readonly float[] _heights = new float[GRID * GRID];     // 칸마다의 윗면 높이
        private Mesh _first;                                // 크기를 맞출 때 만든 LOD0 메시. `Build(0)` 이 한 번 가져간다

        private RockShape(PieceKind kind)
        {
            _kind = kind;
            _stones = MakeStones(kind);
            _fit = new Vertex3f(1.0f, 1.0f, 1.0f);

            // 땅 위로 보이는 부분이 종류의 크기에 꼭 맞게 늘이거나 줄인다
            Mesh mesh = Build(0);
            Vertex3f min = new Vertex3f(float.MaxValue, float.MaxValue, 0.0f), max = new Vertex3f(float.MinValue, float.MinValue, float.MinValue);
            for (int i = 0; i < mesh.Positions.Count; i++)
            {
                Vertex3f p = mesh.Positions[i];
                if (p.z < -kind.Rise - 1.0e-3f) continue;
                min = new Vertex3f(Math.Min(min.x, p.x), Math.Min(min.y, p.y), 0.0f);
                max = new Vertex3f(Math.Max(max.x, p.x), Math.Max(max.y, p.y), Math.Max(max.z, p.z));
            }
            _shift = new Vertex3f(-(min.x + max.x) * 0.5f, -(min.y + max.y) * 0.5f, 0.0f);
            _fit = new Vertex3f(kind.Width / (max.x - min.x), kind.Depth / (max.y - min.y), kind.Rise / (max.z + kind.Rise));
            for (int i = 0; i < mesh.Positions.Count; i++)
            {
                Vertex3f p = mesh.Positions[i], n = mesh.Normals[i];
                mesh.Positions[i] = new Vertex3f((p.x + _shift.x) * _fit.x, (p.y + _shift.y) * _fit.y, (p.z + kind.Rise) * _fit.z - kind.Rise);
                mesh.Normals[i] = Normalize(new Vertex3f(n.x / _fit.x, n.y / _fit.y, n.z / _fit.z));
            }
            FillHeights(mesh);
            _first = mesh;
        }

        /// <summary>종류의 모양. 처음 부를 때 만든다. 바위가 아니면 예외를 던진다.</summary>
        public static RockShape Of(PieceKind kind)
        {
            if (kind.Role != PieceRole.Rock) throw new ArgumentException("바위가 아닙니다: " + kind.Name, nameof(kind));
            lock (SHAPES)
            {
                if (!SHAPES.TryGetValue(kind, out RockShape shape)) SHAPES.Add(kind, shape = new RockShape(kind));
                return shape;
            }
        }

        /// <summary>메시를 만든다.</summary>
        /// <param name="lod">자세한 정도 (0 이 가장 자세하다)</param>
        public Mesh Build(int lod)
        {
            Mesh mesh = lod == 0 ? _first : null;
            if (mesh != null)
            {
                _first = null;
                return mesh;
            }

            mesh = new Mesh();
            bool isSmall = _stones.Count > 4;       // 돌무더기의 잔돌은 덜 나누어도 된다
            int count = isSmall && lod == LOD_COUNT - 1 ? 7 : _stones.Count;     // 멀리서는 큰 돌만 남긴다
            for (int i = 0; i < count; i++)
            {
                int sides = isSmall ? Math.Max(5, SIDES[lod] * 2 / 5) : SIDES[lod];
                int rows = isSmall ? Math.Max(2, ROWS[lod] * 2 / 5) : ROWS[lod];
                AddStone(mesh, _stones[i], sides, rows, isSmall ? 1 : ROOT_ROWS[lod]);
            }
            return mesh;
        }

        /// <summary>
        /// 그 자리의 윗면 높이 (가장 높은 곳이 0, 아래로 음수). 바위가 없는 자리이면 `EMPTY`.
        /// </summary>
        /// <param name="x">바위 좌표 (배율을 곱하기 전, m)</param>
        /// <param name="y">바위 좌표 (배율을 곱하기 전, m)</param>
        public float GetHeight(float x, float y)
        {
            float gx = (x / _kind.Width + 0.5f) * GRID - 0.5f;
            float gy = (y / _kind.Depth + 0.5f) * GRID - 0.5f;
            if (gx < -0.5f || gy < -0.5f || gx > GRID - 0.5f || gy > GRID - 0.5f) return EMPTY;

            int ix = Math.Max(0, Math.Min(GRID - 2, (int)gx)), iy = Math.Max(0, Math.Min(GRID - 2, (int)gy));
            float s = Math.Max(0.0f, Math.Min(1.0f, gx - ix)), t = Math.Max(0.0f, Math.Min(1.0f, gy - iy));
            int k = iy * GRID + ix;
            float a = _heights[k], b = _heights[k + 1], c = _heights[k + GRID], d = _heights[k + GRID + 1];
            if (a == EMPTY || b == EMPTY || c == EMPTY || d == EMPTY) return _heights[k + (s >= 0.5f ? 1 : 0) + (t >= 0.5f ? GRID : 0)];     // 가장자리
            return (a * (1.0f - s) + b * s) * (1.0f - t) + (c * (1.0f - s) + d * s) * t;
        }

        /// <summary>덩이 하나를 메시에 덧붙인다.</summary>
        private void AddStone(Mesh mesh, Stone stone, int sides, int rows, int rootRows)
        {
            uint first = (uint)mesh.Positions.Count;
            int ringCount = rows + rootRows;
            AddVertex(mesh, stone, GetSurface(stone, 0.0f, 0.0f, 0.0f));                        // 꼭대기
            for (int j = 1; j <= ringCount; j++)
            {
                bool isRoot = j > rows;
                double polar = isRoot ? Math.PI * 0.5 : Math.PI * 0.5 * j / rows;               // 0 = 위, 90도 = 땅 높이의 옆
                float depth = isRoot ? stone.Root * (j - rows) / rootRows : 0.0f;
                for (int i = 0; i < sides; i++)
                    AddVertex(mesh, stone, GetSurface(stone, (float)polar, (float)(Math.PI * 2.0 * (i + (j & 1) * 0.5) / sides), depth));
            }

            for (uint i = 0; i < sides; i++)
            {
                uint next = (i + 1) % (uint)sides;
                AddTriangle(mesh, first, first + 1 + i, first + 1 + next);
                for (uint j = 0; j + 1 < ringCount; j++)
                {
                    // 줄마다 반 칸씩 어긋나 있다. 홀수 줄(j = 0 이 첫 줄)이 반 칸 앞선다
                    uint upper = first + 1 + j * (uint)sides, lower = upper + (uint)sides;
                    if ((j & 1) == 0)
                    {
                        AddTriangle(mesh, upper + i, lower + i, lower + next);
                        AddTriangle(mesh, upper + i, lower + next, upper + next);
                    }
                    else
                    {
                        AddTriangle(mesh, upper + i, lower + i, upper + next);
                        AddTriangle(mesh, upper + next, lower + i, lower + next);
                    }
                }
            }
        }

        private void AddVertex(Mesh mesh, Stone stone, Vertex3f local)
        {
            // 겉면을 F = 1 인 곳으로 보고, F 가 커지는 쪽을 법선으로 한다
            float e = NORMAL_STEP * stone.Size;
            Vertex3f normal = new Vertex3f(
                GetLevel(stone, new Vertex3f(local.x + e, local.y, local.z)) - GetLevel(stone, new Vertex3f(local.x - e, local.y, local.z)),
                GetLevel(stone, new Vertex3f(local.x, local.y + e, local.z)) - GetLevel(stone, new Vertex3f(local.x, local.y - e, local.z)),
                GetLevel(stone, new Vertex3f(local.x, local.y, local.z + e)) - GetLevel(stone, new Vertex3f(local.x, local.y, local.z - e)));
            normal = Normalize(new Vertex3f(normal.x / _fit.x, normal.y / _fit.y, normal.z / _fit.z));

            Vertex3f p = Add(local, stone.Center);
            mesh.Positions.Add(new Vertex3f((p.x + _shift.x) * _fit.x, (p.y + _shift.y) * _fit.y, p.z * _fit.z - _kind.Rise));
            mesh.Normals.Add(normal);
            mesh.Colors.Add(GetColor(stone, local, normal));
        }

        /// <summary>파인 곳은 어둡게, 땅에 가까운 곳은 흙물이 든 색으로 한다.</summary>
        private static Vertex3f GetColor(Stone stone, Vertex3f local, Vertex3f normal)
        {
            float bump = GetNoise(stone, local);
            float shade = stone.Tone * (1.0f + 0.35f * Math.Max(-0.6f, Math.Min(0.3f, bump)));
            float under = Math.Max(0.0f, -normal.z);
            shade *= 1.0f - 0.35f * under;

            // 땅에서 한 뼘 위까지 흙물이 든다. 비탈에서 드러나는 밑동은 그대로 흙빛이다
            float reach = 0.10f + 0.10f * stone.Size;
            float soil = 1.0f - Math.Max(0.0f, Math.Min(1.0f, (local.z + reach * 0.35f * bump) / reach));
            soil *= 0.75f;
            return new Vertex3f(shade * (1.0f - 0.26f * soil), shade * (1.0f - 0.36f * soil), shade * (1.0f - 0.50f * soil));
        }

        /// <summary>한가운데에서 그 방향으로 뻗은 선이 겉면에 닿는 자리.</summary>
        /// <param name="polar">위에서 잰 각도 (라디안)</param>
        /// <param name="around">둘레의 각도 (라디안)</param>
        /// <param name="depth">땅 밑의 깊이 (m). 0 보다 크면 polar 는 90도여야 한다</param>
        private static Vertex3f GetSurface(Stone stone, float polar, float around, float depth)
        {
            float sin = (float)Math.Sin(polar);
            Vertex3f direction = new Vertex3f(sin * (float)Math.Cos(around), sin * (float)Math.Sin(around), (float)Math.Cos(polar));
            float reach = GetReach(stone, direction, depth);
            Vertex3f smooth = new Vertex3f(direction.x * reach, direction.y * reach, direction.z * reach - depth);
            float rough = 1.0f + stone.Rough * GetNoise(stone, smooth);
            return new Vertex3f(smooth.x * rough, smooth.y * rough, direction.z * reach * rough - depth);
        }

        /// <summary>그 점이 겉면이면 1, 안쪽이면 1 보다 작은 값</summary>
        private static float GetLevel(Stone stone, Vertex3f p)
        {
            float depth = Math.Max(0.0f, -p.z);
            Vertex3f ray = new Vertex3f(p.x, p.y, p.z + depth);
            float length = (float)Math.Sqrt(ray.x * ray.x + ray.y * ray.y + ray.z * ray.z);
            if (length < 1.0e-6f) return 0.0f;

            Vertex3f direction = new Vertex3f(ray.x / length, ray.y / length, ray.z / length);
            return length / (GetReach(stone, direction, depth) * (1.0f + stone.Rough * GetNoise(stone, p)));
        }

        /// <summary>평면에 닿는 가장 가까운 거리. 평면이 만나는 곳은 둥글린다.</summary>
        private static float GetReach(Stone stone, Vertex3f direction, float depth)
        {
            const float ROOT_SPREAD = 0.5f;     // 땅 밑에서 옆으로 벌어지는 정도 (평면의 기울기에 곱한다)
            double sum = 0.0;
            foreach (Plane plane in stone.Planes)
            {
                float facing = plane.Normal.x * direction.x + plane.Normal.y * direction.y + plane.Normal.z * direction.z;
                if (facing <= 0.0f) continue;
                float distance = plane.Distance + Math.Max(0.0f, plane.Normal.z) * depth * ROOT_SPREAD;
                sum += Math.Pow(facing / distance, stone.Round);
            }
            return (float)Math.Pow(sum, -1.0 / stone.Round);
        }

        /// <summary>겉면의 굴곡 (대략 -1 ~ 1). 큰 굴곡 하나와 잔 굴곡 하나에, 갈라진 줄을 파 넣는다</summary>
        private static float GetNoise(Stone stone, Vertex3f p)
        {
            float k = 1.0f / stone.Size;
            float large = Noise(p.x * k * 2.3f, p.y * k * 2.3f, p.z * k * 2.9f, stone.Seed);
            float small = Noise(p.x * k * 6.1f, p.y * k * 6.1f, p.z * k * 7.3f, stone.Seed + 1);
            float crack = Math.Abs(Noise(p.x * k * 1.7f, p.y * k * 1.7f, p.z * k * 2.6f, stone.Seed + 2));
            return large * 0.75f + small * 0.35f - 0.55f * Math.Max(0.0f, 1.0f - crack / 0.14f);
        }

        /// <summary>메시를 위에서 내려다보고 칸마다 가장 높은 면의 높이를 적는다.</summary>
        private void FillHeights(Mesh mesh)
        {
            for (int i = 0; i < _heights.Length; i++) _heights[i] = EMPTY;
            for (int i = 0; i < mesh.Indices.Count; i += 3)
            {
                Vertex3f a = ToGrid(mesh.Positions[(int)mesh.Indices[i]]), b = ToGrid(mesh.Positions[(int)mesh.Indices[i + 1]]), c = ToGrid(mesh.Positions[(int)mesh.Indices[i + 2]]);
                float area = (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
                if (Math.Abs(area) < 1.0e-9f) continue;

                int x0 = Math.Max(0, (int)Math.Ceiling(Math.Min(a.x, Math.Min(b.x, c.x)))), x1 = Math.Min(GRID - 1, (int)Math.Floor(Math.Max(a.x, Math.Max(b.x, c.x))));
                int y0 = Math.Max(0, (int)Math.Ceiling(Math.Min(a.y, Math.Min(b.y, c.y)))), y1 = Math.Min(GRID - 1, (int)Math.Floor(Math.Max(a.y, Math.Max(b.y, c.y))));
                for (int y = y0; y <= y1; y++)
                {
                    for (int x = x0; x <= x1; x++)
                    {
                        float v = ((x - a.x) * (c.y - a.y) - (y - a.y) * (c.x - a.x)) / area;
                        float w = ((b.x - a.x) * (y - a.y) - (b.y - a.y) * (x - a.x)) / area;
                        if (v < -1.0e-4f || w < -1.0e-4f || v + w > 1.0001f) continue;
                        float z = a.z + (b.z - a.z) * v + (c.z - a.z) * w;
                        if (z > _heights[y * GRID + x]) _heights[y * GRID + x] = z;
                    }
                }
            }
        }

        private Vertex3f ToGrid(Vertex3f p)
        {
            return new Vertex3f((p.x / _kind.Width + 0.5f) * GRID - 0.5f, (p.y / _kind.Depth + 0.5f) * GRID - 0.5f, p.z);
        }

        /// <summary>종류마다의 덩이를 만든다.</summary>
        private static List<Stone> MakeStones(PieceKind kind)
        {
            Random random = new Random(kind.Id * 7919);
            float halfX = kind.Width * 0.5f, halfY = kind.Depth * 0.5f, rise = kind.Rise, root = kind.Thickness - kind.Rise;
            List<Stone> stones = new List<Stone>();

            if (kind == PieceKind.RoundRock) stones.Add(MakeStone(random, 0.0f, 0.0f, halfX, halfY, rise, root, 9, 6, 11.0f, 0.06f, 0.10f));
            else if (kind == PieceKind.EdgedRock) stones.Add(MakeStone(random, 0.0f, 0.0f, halfX, halfY, rise, root, 5, 4, 60.0f, 0.045f, 0.20f));
            else if (kind == PieceKind.FlatRock) stones.Add(MakeStone(random, 0.0f, 0.0f, halfX, halfY, rise, root, 7, 4, 45.0f, 0.045f, 0.07f));
            else if (kind == PieceKind.StandingRock) stones.Add(MakeStone(random, 0.0f, 0.0f, halfX, halfY, rise, root, 5, 5, 45.0f, 0.06f, 0.26f));
            else if (kind == PieceKind.GreatRock)
            {
                // 높은 덩이와, 거기에 기댄 낮은 덩이 둘. 낮은 것부터 딛고 오른다
                stones.Add(MakeStone(random, 0.35f, 0.15f, halfX * 0.72f, halfY * 0.80f, rise, root, 6, 5, 50.0f, 0.06f, 0.14f));
                stones.Add(MakeStone(random, -halfX * 0.42f, -halfY * 0.18f, halfX * 0.55f, halfY * 0.62f, rise * 0.64f, root, 5, 4, 50.0f, 0.06f, 0.12f));
                stones.Add(MakeStone(random, -halfX * 0.36f, -halfY * 0.60f, halfX * 0.48f, halfY * 0.38f, rise * 0.30f, root, 5, 3, 50.0f, 0.05f, 0.10f));
            }
            else if (kind == PieceKind.WideRock)
            {
                stones.Add(MakeStone(random, 0.15f, 0.12f, halfX * 0.88f, halfY * 0.88f, rise, root, 8, 5, 36.0f, 0.05f, 0.05f));
                stones.Add(MakeStone(random, -halfX * 0.40f, -halfY * 0.58f, halfX * 0.55f, halfY * 0.40f, rise * 0.5f, root, 6, 3, 40.0f, 0.05f, 0.08f));
            }
            else
            {
                // 돌무더기: 가운데에 큰 것, 둘레로 갈수록 작은 것
                for (int i = 0; i < 17; i++)
                {
                    float t = (i + 0.35f) / 17.0f;
                    float distance = (float)Math.Sqrt(t) * 0.86f, angle = i * 2.39996f + Next(random, -0.3f, 0.3f);
                    float size = (0.64f - 0.40f * t) * Next(random, 0.65f, 1.15f);
                    float x = distance * halfX * (float)Math.Cos(angle), y = distance * halfY * (float)Math.Sin(angle);
                    float height = Math.Min(rise, size * Next(random, 0.65f, 1.0f) + (1.0f - distance) * rise * 0.35f);
                    stones.Add(MakeStone(random, x, y, size, size * Next(random, 0.7f, 1.0f), height, root, 5, 3, 45.0f, 0.05f, 0.40f));
                }
            }
            return stones;
        }

        /// <summary>깎은 돌 하나를 만든다.</summary>
        /// <param name="halfX">가로 절반 (m)</param>
        /// <param name="halfY">세로 절반 (m)</param>
        /// <param name="height">땅에서 꼭대기까지 (m)</param>
        /// <param name="root">땅 밑으로 내려가는 깊이 (m)</param>
        /// <param name="sideCount">옆을 깎는 평면의 수</param>
        /// <param name="shoulderCount">어깨를 비스듬히 깎는 평면의 수</param>
        /// <param name="topTilt">윗면의 기울기 (라디안)</param>
        private static Stone MakeStone(Random random, float x, float y, float halfX, float halfY, float height, float root,
            int sideCount, int shoulderCount, float round, float rough, float topTilt)
        {
            List<Plane> planes = new List<Plane>();
            float turn = Next(random, 0.0f, 6.283f);
            for (int i = 0; i < sideCount; i++)
            {
                double angle = turn + (i + Next(random, -0.28f, 0.28f)) * Math.PI * 2.0 / sideCount;
                float tilt = Next(random, 0.04f, 0.30f);        // 위로 갈수록 좁아진다
                planes.Add(MakePlane(angle, tilt, GetExtent(halfX, halfY, angle) * Next(random, 0.88f, 1.0f)));
            }
            turn = Next(random, 0.0f, 6.283f);
            for (int i = 0; i < shoulderCount; i++)
            {
                double angle = turn + (i + Next(random, -0.3f, 0.3f)) * Math.PI * 2.0 / shoulderCount;
                float tilt = Next(random, 0.65f, 1.05f);
                // 옆 평면과 윗면이 만나는 모서리를 잘라 낸다
                float corner = GetExtent(halfX, halfY, angle) * (float)Math.Cos(tilt) + height * (float)Math.Sin(tilt);
                planes.Add(MakePlane(angle, tilt, corner * Next(random, 0.74f, 0.88f)));
            }
            planes.Add(MakePlane(Next(random, 0.0f, 6.283f), (float)Math.PI * 0.5f - topTilt, height * 0.97f));

            return new Stone
            {
                Center = new Vertex3f(x, y, 0.0f),
                Size = Math.Max(height, (halfX + halfY) * 0.5f),
                Round = round,
                Rough = rough,
                Root = root,
                Tone = Next(random, 0.92f, 1.06f),
                Seed = random.Next(1, 100000),
                Planes = planes.ToArray()
            };
        }

        private static Plane MakePlane(double angle, float tilt, float distance)
        {
            float flat = (float)Math.Cos(tilt);
            return new Plane { Normal = new Vertex3f(flat * (float)Math.Cos(angle), flat * (float)Math.Sin(angle), (float)Math.Sin(tilt)), Distance = distance };
        }

        /// <summary>타원의 그 방향으로의 반지름</summary>
        private static float GetExtent(float halfX, float halfY, double angle)
        {
            double cos = Math.Cos(angle) / halfX, sin = Math.Sin(angle) / halfY;
            return (float)(1.0 / Math.Sqrt(cos * cos + sin * sin));
        }

        private static float Next(Random random, float min, float max) => min + (max - min) * (float)random.NextDouble();

        private static void AddTriangle(Mesh mesh, uint a, uint b, uint c)
        {
            mesh.Indices.Add(a);
            mesh.Indices.Add(b);
            mesh.Indices.Add(c);
        }

        /// <summary>격자마다의 난수를 부드럽게 이은 값 (-1 ~ 1)</summary>
        private static float Noise(float x, float y, float z, int seed)
        {
            int ix = (int)Math.Floor(x), iy = (int)Math.Floor(y), iz = (int)Math.Floor(z);
            float s = Smooth(x - ix), t = Smooth(y - iy), u = Smooth(z - iz);
            float value = 0.0f;
            for (int i = 0; i < 8; i++)
            {
                float weight = ((i & 1) != 0 ? s : 1.0f - s) * ((i & 2) != 0 ? t : 1.0f - t) * ((i & 4) != 0 ? u : 1.0f - u);
                value += weight * (RockPlanner.Hash(ix + (i & 1), iy + ((i >> 1) & 1), iz + (i >> 2), seed) * 2.0f - 1.0f);
            }
            return value;
        }

        private static float Smooth(float t) => t * t * (3.0f - 2.0f * t);

        private static Vertex3f Add(Vertex3f a, Vertex3f b) => new Vertex3f(a.x + b.x, a.y + b.y, a.z + b.z);

        private static Vertex3f Normalize(Vertex3f a)
        {
            float length = (float)Math.Sqrt(a.x * a.x + a.y * a.y + a.z * a.z);
            return length > 1.0e-9f ? new Vertex3f(a.x / length, a.y / length, a.z / length) : new Vertex3f(0.0f, 0.0f, 1.0f);
        }
    }
}
