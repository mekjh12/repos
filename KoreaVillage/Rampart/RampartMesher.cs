using OpenGL;
using Structures;
using System;
using System.Runtime.InteropServices;

namespace KoreaVillage
{
    /// <summary>
    /// # 성벽의 메시 (RampartMesher)
    /// 성벽을 몇 마디씩 묶은 토막(`Chunk`)마다 메시를 만든다. 치성과 계단은 저마다 한 토막이다
    ///
    /// | LOD | 내용 |
    /// |---|---|
    /// | 0 | 모두. 여장의 총안이 뚫려 있다 |
    /// | 1 | 총안을 메우고 미석과 지붕돌을 간단히 한다 |
    /// | 2 | 벽 두 면, 윗길, 여장의 띠 |
    ///
    /// 재질은 구조물과 같은 텍스처 배열을 쓴다. 성돌의 줄은 월드 높이에 맞으므로 육축과 이어진다
    /// > GL 을 쓰지 않는다. 버퍼는 다음 토막에 다시 쓴다
    /// </summary>
    public sealed partial class RampartMesher
    {
        public const int LOD_COUNT = 3;                 // LOD 의 수
        public const int CHUNK_BAYS = 12;               // 토막 하나의 마디의 수

        private const float STEP_SLOPE = 0.16f;         // 이보다 가파르면 윗길을 계단으로 만든다
        private const float STEP_RISE = 0.19f;          // 윗길의 한 단의 가장 높은 높이 (m)
        private const float TIER_RISE = 0.45f;          // 여장 한 타가 견디는 높이 차 (m). 넘으면 한 마디를 나눈다
        private const float SILL = 0.35f;               // 여장에서 타 사이의 틈이 시작하는 높이 (m)
        private const float CAP = 0.26f;                // 지붕돌의 높이 (m)
        private const float CAP_EDGE = 0.08f;           // 지붕돌의 처마의 두께 (m)
        private const float CAP_LIP = 0.07f;            // 지붕돌이 여장에서 나온 길이 (m)
        private const float TIER_GAP = 0.06f;           // 타 사이의 틈의 절반 (m)
        private const float HOLE_HALF = 0.09f;          // 총안의 너비의 절반 (m)
        private const float HOLE_LOW = 0.46f;           // 총안의 밑 (타의 밑에서, m)
        private const float HOLE_HIGH = 0.72f;          // 총안의 위 (m)
        private const float HOLE_SPACING = 0.72f;       // 총안의 간격 (m)
        private const float EDGE_LIP = 0.12f;           // 미석이 벽에서 나온 길이 (m)
        private const float EDGE_DEPTH = 0.26f;         // 미석의 두께 (m)
        private const float TEXTURE = 2.4f;             // 텍스처 한 변의 길이 (m). inc_structure.glsl 과 같다
        private const float STONE = KoreaPieceBuilder.LAYER_FORT_STONE;     // 성돌
        private const float CARVED = PieceMesher.LAYER_STONE_BASE;          // 다듬은 돌
        private const float PAVING = KoreaPieceBuilder.LAYER_PAVING;        // 박석

        private static readonly Vertex3f PLAIN = new Vertex3f(1.0f, 1.0f, 1.0f);            // 텍스처 색 그대로
        private static readonly Vertex3f BRIGHT = new Vertex3f(1.06f, 1.05f, 1.02f);        // 다듬은 돌에 곱하는 색
        private static readonly Vertex3f DARK = new Vertex3f(0.45f, 0.44f, 0.42f);          // 총안의 속
        private static readonly Vertex3f SKY = new Vertex3f(0.0f, 0.0f, 1.0f);              // 위쪽

        /// <summary>꼭짓점 (Rampart.vert 의 레이아웃)</summary>
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct Vertex
        {
            public const int SIZE = 36;                 // 크기 (바이트)

            public float X, Y, Z;                       // 토막의 원점 기준 자리 (높이는 월드)
            public float Lift;                          // 거친 땅까지 옮기는 거리 (m)
            public float U, V;                          // 텍스처 좌표
            public byte R, G, B, Layer;                 // 곱하는 색 (0 ~ 2 배), 재질 번호
            public sbyte NormalX, NormalY, NormalZ, NormalPad;      // 바깥쪽
            public sbyte TangentX, TangentY, TangentZ, TangentPad;  // 텍스처의 가로 방향
        }

        /// <summary>토막 하나. 치성이나 계단이 아니면 구간의 마디 몇 개이다</summary>
        public sealed class Chunk
        {
            public RampartRun Run;              // 구간 (치성과 계단이면 null)
            public int From, To;                // 첫 마디와 끝 마디 다음
            public RampartBastion Bastion;      // 치성 (아니면 null)
            public RampartStairs Stairs;        // 계단 (아니면 null)
            public RampartPoint Gate;           // 나무 문 (아니면 null)
            public RampartProfile Profile;      // 단계
            public bool IsOuterLeft;            // 나아가는 방향의 왼쪽이 밖인가
            public double X, Y;                 // 원점 (월드)
            public float Radius;                // 원점에서 가장 먼 곳까지의 수평 거리 (m)
            public float MinZ, MaxZ;            // 높이의 범위 (월드)
        }

        /// <summary>단면 위의 점</summary>
        private struct Spot
        {
            public float X, Y, Z;       // 토막의 원점 기준 자리
            public float Lift;          // 거친 땅까지 옮기는 거리 (m)
            public float Base;          // 선 면의 텍스처 세로가 시작하는 높이 (월드). 0 이면 월드 높이에 맞춘다
        }

        private Vertex[] _vertices = new Vertex[4096];      // 꼭짓점
        private ushort[] _indices = new ushort[6144];       // 번호
        private Chunk _chunk;                               // 지금 만드는 토막
        private Func<double, double, float, float> _lift;   // 월드 (x, y) 와 그 자리의 땅에서, 거친 땅까지 옮기는 거리
        private int _lod;                                   // 지금 만드는 LOD

        /// <summary>꼭짓점. 앞의 `VertexCount` 개만 쓴다</summary>
        public Vertex[] Vertices => _vertices;

        /// <summary>번호. 앞의 `IndexCount` 개만 쓴다</summary>
        public ushort[] Indices => _indices;

        /// <summary>꼭짓점의 수</summary>
        public int VertexCount { get; private set; }

        /// <summary>번호의 수</summary>
        public int IndexCount { get; private set; }

        /// <summary>성벽을 토막으로 나눈다.</summary>
        public static void Split(RampartShape shape, System.Collections.Generic.List<Chunk> output)
        {
            foreach (RampartRun run in shape.Runs)
            {
                int bays = run.Stations.Length - 1, count = Math.Max(1, (int)Math.Round(bays / (float)CHUNK_BAYS));
                for (int i = 0; i < count; i++)
                {
                    Chunk chunk = new Chunk { Profile = shape.Rampart.Profile, Run = run, From = bays * i / count, To = bays * (i + 1) / count, MinZ = float.MaxValue, MaxZ = float.MinValue };
                    run.AtStraight((run.Stations[chunk.From].S + run.Stations[chunk.To].S) * 0.5f, 0.0f, out chunk.X, out chunk.Y);
                    chunk.Radius = (run.Stations[chunk.To].S - run.Stations[chunk.From].S) * 0.5f + 6.0f;
                    for (int k = chunk.From; k <= chunk.To; k++)
                    {
                        chunk.MinZ = Math.Min(chunk.MinZ, Math.Min(run.Stations[k].OuterBottom, run.Stations[k].InnerBottom));
                        chunk.MaxZ = Math.Max(chunk.MaxZ, run.Stations[k].Top + shape.Rampart.Profile.ParapetHeight * 2.0f);
                    }
                    output.Add(chunk);
                }
            }
            foreach (RampartBastion bastion in shape.Bastions)
                output.Add(new Chunk { Bastion = bastion, X = bastion.Point.X, Y = bastion.Point.Y, Radius = 12.0f, MinZ = bastion.Point.Low - 2.0f, MaxZ = bastion.Point.Top + 2.0f });
            foreach (RampartStairs stairs in shape.Stairs)
            {
                if (stairs.StepCount == 0) continue;
                float length = RampartShape.STAIRS_LANDING + stairs.StepCount * RampartShape.STAIRS_RUN;
                Chunk chunk = new Chunk { Stairs = stairs, Radius = length * 0.5f + 4.0f, MinZ = stairs.Point.Top - stairs.StepCount * RampartShape.STAIRS_RISE - 8.0f, MaxZ = stairs.Point.Top + 1.0f };
                stairs.At(length * 0.5f, RampartShape.STAIRS_INNER, out chunk.X, out chunk.Y);
                output.Add(chunk);
            }
            SplitGates(shape, output);
        }

        /// <summary>토막의 메시를 만든다.</summary>
        /// <param name="lift">월드 (x, y) 와 그 자리의 땅에서, 거친 땅까지 옮기는 거리 (m)</param>
        public void Build(Chunk chunk, int lod, Func<double, double, float, float> lift)
        {
            VertexCount = IndexCount = 0;
            _chunk = chunk;
            _lod = lod;
            _lift = lift;
            if (chunk.Gate != null) BuildWoodGate(chunk);
            else if (chunk.Bastion != null) BuildBastion(chunk.Bastion);
            else if (chunk.Stairs != null) BuildStairs(chunk.Stairs);
            else if (chunk.Profile.Grade == RampartProfile.PALISADE_GRADE) for (int i = chunk.From; i < chunk.To; i++) BuildPalisadeBay(chunk.Run, i);
            else for (int i = chunk.From; i < chunk.To; i++) BuildBay(chunk.Run, i);
            _chunk = null;
            _lift = null;
        }

        /// <summary>마디 하나</summary>
        private void BuildBay(RampartRun run, int i)
        {
            RampartRun.Station a = run.Stations[i], b = run.Stations[i + 1];
            float liftA = GetLift(run, i), liftB = GetLift(run, i + 1);
            Vertex3f along = new Vertex3f(run.DirX, run.DirY, 0.0f), back = new Vertex3f(-run.DirX, -run.DirY, 0.0f);

            // 바깥면과 안쪽 면. 밑으로 갈수록 나온다
            float footA = RampartShape.OUTER + RampartShape.OUTER_BATTER * (a.Top - a.OuterBottom), footB = RampartShape.OUTER + RampartShape.OUTER_BATTER * (b.Top - b.OuterBottom);
            float heelA = RampartShape.INNER - RampartShape.INNER_BATTER * (a.Top - a.InnerBottom), heelB = RampartShape.INNER - RampartShape.INNER_BATTER * (b.Top - b.InnerBottom);
            Vertex3f outward = Tilt(run.OutX, run.OutY, RampartShape.OUTER_BATTER), inward = Tilt(-run.OutX, -run.OutY, RampartShape.INNER_BATTER);
            AddWall(On(run, i, footA, a.OuterBottom, liftA), On(run, i + 1, footB, b.OuterBottom, liftB), On(run, i + 1, RampartShape.OUTER, b.Top, liftB), On(run, i, RampartShape.OUTER, a.Top, liftA), outward, STONE, PLAIN);
            AddWall(On(run, i, heelA, a.InnerBottom, liftA), On(run, i + 1, heelB, b.InnerBottom, liftB), On(run, i + 1, RampartShape.INNER, b.Top, liftB), On(run, i, RampartShape.INNER, a.Top, liftA), inward, STONE, PLAIN);

            // 끊긴 끝
            if (i == 0 && run.IsStartOpen) AddEnd(run, 0, a, footA, heelA, liftA, back);
            if (i == run.Stations.Length - 2 && run.IsEndOpen) AddEnd(run, i + 1, b, footB, heelB, liftB, along);

            bool isStepped = AddWalk(run, i, a, b, liftA, liftB, along);
            if (_lod < 2)
            {
                if (a.HasParapet) AddEdge(run, i, a, b, liftA, liftB, RampartShape.OUTER, 1.0f, 0.0f, along);
                AddEdge(run, i, a, b, liftA, liftB, RampartShape.INNER, -1.0f, isStepped ? 0.11f : 0.0f, back);
            }
            if (!a.HasParapet) return;

            // 여장. 가파르면 한 마디를 여러 타로 나누어 층을 진다
            if (_lod == 2)
            {
                AddRailBand(On(run, i, RampartShape.PARAPET_IN, a.Top, liftA), On(run, i + 1, RampartShape.PARAPET_IN, b.Top, liftB),
                    On(run, i, RampartShape.PARAPET_OUT, a.Top, liftA), On(run, i + 1, RampartShape.PARAPET_OUT, b.Top, liftB), new Vertex3f(run.OutX, run.OutY, 0.0f), along);
                return;
            }
            int tiers = Math.Max(1, Math.Min(4, (int)Math.Ceiling(Math.Abs(b.Top - a.Top) / TIER_RISE)));
            const float CENTER = (RampartShape.PARAPET_IN + RampartShape.PARAPET_OUT) * 0.5f;
            Spot cutA = new Spot { X = a.CutX, Y = a.CutY }, cutB = new Spot { X = b.CutX, Y = b.CutY };
            Spot from = On(run, i, CENTER, a.Top, liftA), to = On(run, i + 1, CENTER, b.Top, liftB);
            for (int k = 0; k < tiers; k++)
            {
                float t0 = k / (float)tiers, t1 = (k + 1) / (float)tiers;
                AddTier(Mix(from, to, t0), Mix(from, to, t1), Mix(cutA, cutB, t0), Mix(cutA, cutB, t1), new Vertex3f(run.OutX, run.OutY, 0.0f), along, (b.S - a.S) / tiers);
            }
        }

        /// <summary>윗길. 가파르면 계단이 된다. 계단이면 true</summary>
        private bool AddWalk(RampartRun run, int i, RampartRun.Station a, RampartRun.Station b, float liftA, float liftB, Vertex3f along)
        {
            float rise = b.Top - a.Top;
            bool isStepped = _lod < 2 && Math.Abs(rise) > STEP_SLOPE * (b.S - a.S);
            Spot innerA = On(run, i, RampartShape.INNER, a.Top, liftA), innerB = On(run, i + 1, RampartShape.INNER, b.Top, liftB);
            Spot outerA = On(run, i, RampartShape.OUTER, a.Top, liftA), outerB = On(run, i + 1, RampartShape.OUTER, b.Top, liftB);
            if (!isStepped)
            {
                AddFloor(innerA, innerB, outerB, outerA, along, PAVING, PLAIN);
                return false;
            }

            int steps = (int)Math.Ceiling(Math.Abs(rise) / STEP_RISE);
            Vertex3f face = rise > 0.0f ? new Vertex3f(-along.x, -along.y, 0.0f) : along;
            Vertex3f side = new Vertex3f(-face.y, face.x, 0.0f);
            for (int k = 0; k < steps; k++)
            {
                // 디딤판은 마디의 기울기의 가운데 높이에 있다. 충돌은 그 기울기를 따라간다
                float t0 = k / (float)steps, t1 = (k + 1) / (float)steps, z = a.Top + rise * (k + 0.5f) / steps;
                Spot n0 = Level(Mix(innerA, innerB, t0), z), n1 = Level(Mix(innerA, innerB, t1), z), m0 = Level(Mix(outerA, outerB, t0), z), m1 = Level(Mix(outerA, outerB, t1), z);
                AddFloor(n0, n1, m1, m0, along, PAVING, PLAIN);

                float half = rise * 0.5f / steps;
                AddWall(Level(n0, k == 0 ? a.Top : z - half * 2.0f), Level(m0, k == 0 ? a.Top : z - half * 2.0f), m0, n0, face, CARVED, PLAIN);
                if (k == steps - 1) AddWall(n1, m1, Level(m1, b.Top), Level(n1, b.Top), face, CARVED, PLAIN);
            }
            return true;
        }

        /// <summary>윗길의 가장자리에 두른 미석. 벽에서 조금 나온다</summary>
        /// <param name="sign">나오는 쪽. 바깥이면 1</param>
        /// <param name="raise">윗길보다 높이는 높이 (m). 계단의 옆을 가린다</param>
        private void AddEdge(RampartRun run, int i, RampartRun.Station a, RampartRun.Station b, float liftA, float liftB, float offset, float sign, float raise, Vertex3f tangent)
        {
            float lip = offset + sign * EDGE_LIP, inside = offset - sign * (raise > 0.0f ? 0.2f : 0.02f), up = raise > 0.0f ? raise : 0.004f;
            Vertex3f face = new Vertex3f(run.OutX * sign, run.OutY * sign, 0.0f);
            Spot lipA = On(run, i, lip, a.Top + up, liftA), lipB = On(run, i + 1, lip, b.Top + up, liftB);
            AddWall(Lower(lipA, EDGE_DEPTH), Lower(lipB, EDGE_DEPTH), lipB, lipA, face, CARVED, BRIGHT);
            AddFloor(On(run, i, inside, a.Top + up, liftA), On(run, i + 1, inside, b.Top + up, liftB), lipB, lipA, tangent, CARVED, BRIGHT);
            if (raise > 0.0f)
                AddWall(On(run, i, inside, a.Top - 0.1f, liftA), On(run, i + 1, inside, b.Top - 0.1f, liftB), On(run, i + 1, inside, b.Top + up, liftB), On(run, i, inside, a.Top + up, liftA),
                    new Vertex3f(-face.x, -face.y, 0.0f), CARVED, BRIGHT);
            if (_lod == 0)
                AddFloor(On(run, i, offset, a.Top + up - EDGE_DEPTH, liftA), On(run, i + 1, offset, b.Top + up - EDGE_DEPTH, liftB), Lower(lipB, EDGE_DEPTH), Lower(lipA, EDGE_DEPTH), tangent, CARVED, BRIGHT, true);
        }

        /// <summary>끊긴 끝의 단면</summary>
        private void AddEnd(RampartRun run, int i, RampartRun.Station at, float foot, float heel, float lift, Vertex3f normal)
        {
            Vertex3f side = new Vertex3f(-normal.y, normal.x, 0.0f);
            AddWall(On(run, i, heel, at.InnerBottom, lift), On(run, i, foot, at.OuterBottom, lift), On(run, i, RampartShape.OUTER, at.Top, lift), On(run, i, RampartShape.INNER, at.Top, lift), normal, STONE, PLAIN);
        }

        /// <summary>먼 곳의 여장. 안팎의 면과 윗면</summary>
        private void AddRailBand(Spot innerA, Spot innerB, Spot outerA, Spot outerB, Vertex3f outward, Vertex3f along)
        {
            const float HIGH = RampartShape.PARAPET_HEIGHT - 0.1f;
            Spot innerTopA = Lower(innerA, -HIGH), innerTopB = Lower(innerB, -HIGH), outerTopA = Lower(outerA, -HIGH), outerTopB = Lower(outerB, -HIGH);
            AddWall(outerA, outerB, outerTopB, outerTopA, outward, STONE, PLAIN);
            AddWall(innerA, innerB, innerTopB, innerTopA, new Vertex3f(-outward.x, -outward.y, 0.0f), STONE, PLAIN);
            AddFloor(innerTopA, innerTopB, outerTopB, outerTopA, along, CARVED, BRIGHT);
        }

        /// <summary>
        /// 여장 한 타. 윗면은 평평하고, 밑은 윗길을 따라간다
        /// </summary>
        /// <param name="from">가운데 줄의 시작. 높이는 윗길이다</param>
        /// <param name="to">가운데 줄의 끝</param>
        /// <param name="cutFrom">시작에서 두께의 방향 (x, y 만 쓴다)</param>
        /// <param name="cutTo">끝에서 두께의 방향</param>
        /// <param name="length">길이 (m)</param>
        private void AddTier(Spot from, Spot to, Spot cutFrom, Spot cutTo, Vertex3f outward, Vertex3f along, float length)
        {
            const float HALF = (RampartShape.PARAPET_OUT - RampartShape.PARAPET_IN) * 0.5f;
            const float SINK = 0.15f;       // 윗길 밑으로 묻는 깊이 (m). 계단의 틈을 가린다
            float floor = Math.Max(from.Z, to.Z), top = floor + RampartShape.PARAPET_HEIGHT, body = top - CAP, sill = floor + SILL;
            Vertex3f inward = new Vertex3f(-outward.x, -outward.y, 0.0f), back = new Vertex3f(-along.x, -along.y, 0.0f);
            Func<float, float, float, Spot> at = (t, offset, z) =>
            {
                Spot center = Mix(from, to, t), cut = Mix(cutFrom, cutTo, t);
                return new Spot { X = center.X + cut.X * offset, Y = center.Y + cut.Y * offset, Z = z, Lift = center.Lift };
            };

            float gap = _lod == 0 ? TIER_GAP / length : 0.0f;
            for (int side = -1; side <= 1; side += 2)
            {
                float offset = side * HALF;
                Vertex3f normal = side > 0 ? outward : inward, tangent = side > 0 ? along : back;
                AddWall(at(0.0f, offset, from.Z - SINK), at(1.0f, offset, to.Z - SINK), at(1.0f, offset, sill), at(0.0f, offset, sill), normal, STONE, PLAIN);
                if (_lod == 0) AddPierced(at, offset, sill, body, floor, gap, length, normal, tangent);
                else AddWall(at(0.0f, offset, sill), at(1.0f, offset, sill), at(1.0f, offset, body), at(0.0f, offset, body), normal, STONE, PLAIN);
            }
            for (int end = 0; end < 2; end++)
            {
                Vertex3f normal = end == 0 ? back : along, tangent = end == 0 ? inward : outward;
                float low = end == 0 ? from.Z : to.Z, t = end == 0 ? gap : 1.0f - gap;
                AddWall(at(end, -HALF, low - SINK), at(end, HALF, low - SINK), at(end, HALF, sill), at(end, -HALF, sill), normal, STONE, PLAIN);
                AddWall(at(t, -HALF, sill), at(t, HALF, sill), at(t, HALF, body), at(t, -HALF, body), normal, STONE, PLAIN);
                if (_lod == 0) AddFloor(at(end, -HALF, sill), at(t, -HALF, sill), at(t, HALF, sill), at(end, HALF, sill), along, STONE, PLAIN);
            }
            if (_lod == 0) AddHoles(at, HALF, floor, length, along);
            AddCap(at, HALF + CAP_LIP, body, top, gap * 0.4f, outward, inward, along, back);
        }

        /// <summary>총안이 뚫린 면. 총안의 위아래와 그 사이를 따로 붙인다</summary>
        private void AddPierced(Func<float, float, float, Spot> at, float offset, float sill, float body, float floor, float gap, float length, Vertex3f normal, Vertex3f tangent)
        {
            int holes = GetHoleCount(length);
            float from = gap, half = HOLE_HALF / length;
            for (int k = 0; k <= holes; k++)
            {
                float middle = k < holes ? 0.5f + (k - (holes - 1) * 0.5f) * HOLE_SPACING / length : 0.0f, to = k < holes ? middle - half : 1.0f - gap;
                AddWall(at(from, offset, sill), at(to, offset, sill), at(to, offset, body), at(from, offset, body), normal, STONE, PLAIN);
                if (k == holes) return;
                from = middle + half;
                AddWall(at(to, offset, sill), at(from, offset, sill), at(from, offset, floor + HOLE_LOW), at(to, offset, floor + HOLE_LOW), normal, STONE, PLAIN);
                AddWall(at(to, offset, floor + HOLE_HIGH), at(from, offset, floor + HOLE_HIGH), at(from, offset, body), at(to, offset, body), normal, STONE, PLAIN);
            }
        }

        /// <summary>총안의 속</summary>
        private void AddHoles(Func<float, float, float, Spot> at, float half, float floor, float length, Vertex3f along)
        {
            int holes = GetHoleCount(length);
            Vertex3f across = new Vertex3f(-along.y, along.x, 0.0f), back = new Vertex3f(-along.x, -along.y, 0.0f);
            for (int k = 0; k < holes; k++)
            {
                float middle = 0.5f + (k - (holes - 1) * 0.5f) * HOLE_SPACING / length, t0 = middle - HOLE_HALF / length, t1 = middle + HOLE_HALF / length;
                float low = floor + HOLE_LOW, high = floor + HOLE_HIGH;
                AddWall(at(t0, -half, low), at(t0, half, low), at(t0, half, high), at(t0, -half, high), along, CARVED, DARK);
                AddWall(at(t1, -half, low), at(t1, half, low), at(t1, half, high), at(t1, -half, high), back, CARVED, DARK);
                AddFloor(at(t0, -half, low), at(t1, -half, low), at(t1, half, low), at(t0, half, low), along, CARVED, DARK);
                AddFloor(at(t0, -half, high), at(t1, -half, high), at(t1, half, high), at(t0, half, high), along, CARVED, DARK, true);
            }
        }

        /// <summary>여장을 덮은 지붕돌. 안팎으로 기운다</summary>
        private void AddCap(Func<float, float, float, Spot> at, float half, float low, float top, float gap, Vertex3f outward, Vertex3f inward, Vertex3f along, Vertex3f back)
        {
            float t0 = gap, t1 = 1.0f - gap, eave = low + CAP_EDGE;
            for (int side = -1; side <= 1; side += 2)
            {
                Vertex3f face = side > 0 ? outward : inward, tangent = side > 0 ? along : back;
                AddWall(at(t0, side * half, low), at(t1, side * half, low), at(t1, side * half, eave), at(t0, side * half, eave), face, CARVED, BRIGHT);
                AddWall(at(t0, side * half, eave), at(t1, side * half, eave), at(t1, 0.0f, top), at(t0, 0.0f, top), Tilt(face.x, face.y, half / (CAP - CAP_EDGE)), CARVED, BRIGHT);
            }
            AddFloor(at(t0, -half, low), at(t1, -half, low), at(t1, half, low), at(t0, half, low), along, CARVED, BRIGHT, true);
            for (int end = 0; end < 2; end++)
            {
                float t = end == 0 ? t0 : t1;
                Vertex3f normal = end == 0 ? back : along;
                AddWall(at(t, -half, low), at(t, half, low), at(t, half, eave), at(t, -half, eave), normal, CARVED, BRIGHT);
                AddWall(at(t, -half, eave), at(t, half, eave), at(t, 0.0f, top), at(t, 0.0f, top), normal, CARVED, BRIGHT);
            }
        }

        /// <summary>치성: 세 면의 벽과 윗면, 여장</summary>
        private void BuildBastion(RampartBastion bastion)
        {
            const float FRONT = RampartShape.BASTION_FRONT, WALL = RampartShape.PARAPET_OUT - RampartShape.PARAPET_IN;
            float top = bastion.Point.Top, bottom = bastion.Point.Low - 1.0f, left = bastion.Left, right = bastion.Right, batter = 0.06f * (top - bottom);
            float leftBatter = bastion.Before != null ? batter : 0.0f, rightBatter = bastion.After != null ? batter : 0.0f;       // 성벽의 끝에서는 단면과 나란하게
            float lift = _lift(bastion.Point.X, bastion.Point.Y, bastion.Point.Top - RampartShape.HEIGHT);
            Func<float, float, float, Spot> at = (a, b, z) =>
            {
                bastion.At(a, b, out double x, out double y);
                return ToSpot(x, y, z, lift);
            };
            bastion.Turn(1.0f, 0.0f, out float ax, out float ay);
            bastion.Turn(0.0f, 1.0f, out float bx, out float by);
            Vertex3f along = new Vertex3f(ax, ay, 0.0f), back = new Vertex3f(-ax, -ay, 0.0f), outward = new Vertex3f(bx, by, 0.0f), inward = new Vertex3f(-bx, -by, 0.0f);

            AddWall(at(left - leftBatter, FRONT + batter, bottom), at(right + rightBatter, FRONT + batter, bottom), at(right, FRONT, top), at(left, FRONT, top), Tilt(bx, by, 0.06f), STONE, PLAIN);
            AddWall(at(left - leftBatter, 0.5f, bottom), at(left - leftBatter, FRONT + batter, bottom), at(left, FRONT, top), at(left, 0.5f, top), Tilt(-ax, -ay, leftBatter > 0.0f ? 0.06f : 0.0f), STONE, PLAIN);
            AddWall(at(right + rightBatter, 0.5f, bottom), at(right + rightBatter, FRONT + batter, bottom), at(right, FRONT, top), at(right, 0.5f, top), Tilt(ax, ay, rightBatter > 0.0f ? 0.06f : 0.0f), STONE, PLAIN);

            // 윗면. 성벽의 윗길이 끝나는 줄에서 시작한다
            Spot corner = OnEdge(bastion, 0, top, lift), cornerFront = at(0.0f, FRONT, top);
            if (bastion.Before != null) AddFloor(OnEdge(bastion, -1, top, lift), corner, cornerFront, at(left, FRONT, top), along, PAVING, PLAIN);
            if (bastion.After != null) AddFloor(corner, OnEdge(bastion, 1, top, lift), at(right, FRONT, top), cornerFront, along, PAVING, PLAIN);

            if (_lod < 2)
            {
                const float EDGE = 0.12f;
                AddWall(at(left - EDGE, FRONT + EDGE, top - EDGE_DEPTH), at(right + EDGE, FRONT + EDGE, top - EDGE_DEPTH), at(right + EDGE, FRONT + EDGE, top), at(left - EDGE, FRONT + EDGE, top), outward, CARVED, BRIGHT);
                AddFloor(at(left - EDGE, FRONT, top), at(right + EDGE, FRONT, top), at(right + EDGE, FRONT + EDGE, top), at(left - EDGE, FRONT + EDGE, top), along, CARVED, BRIGHT);
                for (int side = -1; side <= 1; side += 2)
                {
                    float edge = side < 0 ? left : right, lip = edge + side * EDGE, start = RampartShape.OUTER;
                    Vertex3f face = side < 0 ? back : along, run = side < 0 ? outward : inward;
                    AddWall(at(lip, start, top - EDGE_DEPTH), at(lip, FRONT + EDGE, top - EDGE_DEPTH), at(lip, FRONT + EDGE, top), at(lip, start, top), face, CARVED, BRIGHT);
                    AddFloor(at(edge, start, top), at(edge, FRONT, top), at(lip, FRONT, top), at(lip, start, top), outward, CARVED, BRIGHT);
                }
            }

            // 여장. 모퉁이는 앞의 것이 차지한다
            AddRail(at, left, right, FRONT - WALL * 0.5f, true, top, outward, along);
            AddRail(at, bastion.LeftParapet, FRONT - WALL, left + WALL * 0.5f, false, top, back, outward);
            AddRail(at, bastion.RightParapet, FRONT - WALL, right - WALL * 0.5f, false, top, along, inward);
        }

        /// <summary>치성의 여장 한 줄</summary>
        /// <param name="isFront">앞의 것인가. 아니면 from, to 가 b 이고 line 이 a 이다</param>
        private void AddRail(Func<float, float, float, Spot> at, float from, float to, float line, bool isFront, float top, Vertex3f outward, Vertex3f along)
        {
            int count = Math.Max(1, (int)Math.Round((to - from) / KoreaPieces.KAN));
            Spot cut = new Spot { X = outward.x, Y = outward.y };
            bool isTurned = !isFront && along.x * (at(0.0f, 1.0f, 0.0f).X - at(0.0f, 0.0f, 0.0f).X) + along.y * (at(0.0f, 1.0f, 0.0f).Y - at(0.0f, 0.0f, 0.0f).Y) < 0.0f;
            for (int i = 0; i < count; i++)
            {
                float t0 = from + (to - from) * i / count, t1 = from + (to - from) * (i + 1) / count;
                Spot a = isFront ? at(t0, line, top) : at(line, t0, top), b = isFront ? at(t1, line, top) : at(line, t1, top);
                if (isTurned) (a, b) = (b, a);
                if (_lod < 2) AddTier(a, b, cut, cut, outward, along, (to - from) / count);
                else
                {
                    const float HALF = (RampartShape.PARAPET_OUT - RampartShape.PARAPET_IN) * 0.5f;
                    AddRailBand(Shift(a, outward, -HALF), Shift(b, outward, -HALF), Shift(a, outward, HALF), Shift(b, outward, HALF), outward, along);
                }
            }
        }

        /// <summary>계단: 참과 단, 안쪽으로 보이는 옆면</summary>
        private void BuildStairs(RampartStairs stairs)
        {
            const float WALL = RampartShape.INNER + 0.05f, SIDE = RampartShape.STAIRS_INNER;
            RampartRun run = stairs.Run;
            float top = stairs.Point.Top, lift = _lift(stairs.Point.X, stairs.Point.Y, top - RampartShape.HEIGHT);
            Func<float, float, float, Spot> at = (distance, offset, z) =>
            {
                stairs.At(distance, offset, out double x, out double y);
                return ToSpot(x, y, z, lift);
            };
            stairs.At(0.0f, 0.0f, out double x0, out double y0);
            stairs.At(1.0f, 0.0f, out double x1, out double y1);
            Vertex3f down = new Vertex3f((float)(x1 - x0), (float)(y1 - y0), 0.0f), up = new Vertex3f(-down.x, -down.y, 0.0f);
            Vertex3f inward = new Vertex3f(-run.OutX, -run.OutY, 0.0f), tangent = new Vertex3f(run.OutY, -run.OutX, 0.0f);
            const float LANDING = RampartShape.STAIRS_LANDING, RUN = RampartShape.STAIRS_RUN, RISE = RampartShape.STAIRS_RISE;
            float end = LANDING + stairs.StepCount * RUN, low = top - stairs.StepCount * RISE;

            // 참
            AddFloor(at(0.0f, WALL, top), at(LANDING, WALL, top), at(LANDING, SIDE, top), at(0.0f, SIDE, top), tangent, PAVING, PLAIN);
            AddWall(at(0.0f, SIDE, stairs.GetLow(0.0f) - 1.0f), at(LANDING, SIDE, stairs.GetLow(LANDING) - 1.0f), at(LANDING, SIDE, top), at(0.0f, SIDE, top), inward, STONE, PLAIN);
            AddWall(at(0.0f, SIDE, stairs.GetLow(0.0f) - 1.0f), at(0.0f, WALL, stairs.GetLow(0.0f) - 1.0f), at(0.0f, WALL, top), at(0.0f, SIDE, top), up, STONE, PLAIN);

            if (_lod == 2)
            {
                AddFloor(at(LANDING, WALL, top), at(end, WALL, low), at(end, SIDE, low), at(LANDING, SIDE, top), tangent, CARVED, PLAIN);
                AddWall(at(LANDING, SIDE, stairs.GetLow(LANDING) - 1.0f), at(end, SIDE, Math.Min(low, stairs.GetLow(end)) - 1.0f), at(end, SIDE, low), at(LANDING, SIDE, top), inward, STONE, PLAIN);
                return;
            }
            for (int i = 0; i < stairs.StepCount; i++)
            {
                float s0 = LANDING + i * RUN, s1 = s0 + RUN, z = top - (i + 1) * RISE, bottom = Math.Min(z, stairs.GetLow(s0)) - 1.0f;
                AddFloor(at(s0, WALL, z), at(s1, WALL, z), at(s1, SIDE, z), at(s0, SIDE, z), tangent, PAVING, PLAIN);
                AddWall(at(s0, WALL, z), at(s0, SIDE, z), at(s0, SIDE, z + RISE), at(s0, WALL, z + RISE), down, CARVED, BRIGHT);
                AddWall(at(s0, SIDE, bottom), at(s1, SIDE, bottom), at(s1, SIDE, z), at(s0, SIDE, z), inward, STONE, PLAIN);
            }
            AddWall(at(end, WALL, low - 1.0f), at(end, SIDE, low - 1.0f), at(end, SIDE, low), at(end, WALL, low), down, CARVED, BRIGHT);

            // 옆의 소맷돌
            const float CURB = 0.22f, RAISE = 0.16f;
            Spot o0 = at(LANDING, SIDE - 0.05f, top + RAISE - RISE * 0.5f), o1 = at(end, SIDE - 0.05f, low + RAISE - RISE * 0.5f);
            Spot i0 = at(LANDING, SIDE + CURB, top + RAISE - RISE * 0.5f), i1 = at(end, SIDE + CURB, low + RAISE - RISE * 0.5f);
            AddFloor(i0, i1, o1, o0, tangent, CARVED, BRIGHT);
            AddWall(Lower(o0, 0.4f), Lower(o1, 0.4f), o1, o0, inward, CARVED, BRIGHT);
            AddWall(Lower(i0, 0.4f), Lower(i1, 0.4f), i1, i0, new Vertex3f(run.OutX, run.OutY, 0.0f), CARVED, BRIGHT);
            AddWall(Lower(i0, 0.4f), Lower(o0, 0.4f), o0, i0, up, CARVED, BRIGHT);
            AddWall(Lower(i1, 0.4f), Lower(o1, 0.4f), o1, i1, down, CARVED, BRIGHT);
        }

        // ── 점과 면 ──────────────────────────────────────────────────

        private float GetLift(RampartRun run, int i)
        {
            run.At(i, 0.0f, out double x, out double y);
            return _lift(x, y, run.Stations[i].Ground);
        }

        private Spot On(RampartRun run, int i, float offset, float z, float lift)
        {
            run.At(i, offset, out double x, out double y);
            return ToSpot(x, y, z, lift);
        }

        /// <summary>성벽의 윗길의 바깥쪽 끝. side 는 치성의 왼쪽 옆면(-1), 가운데(0), 오른쪽 옆면(1)</summary>
        private Spot OnEdge(RampartBastion bastion, int side, float z, float lift)
        {
            bool isBefore = side < 0 || (side == 0 && bastion.Before != null);
            RampartRun run = isBefore ? bastion.Before : bastion.After;
            int last = run.Stations.Length - 1;
            return On(run, isBefore ? (side < 0 ? last - 1 : last) : (side > 0 ? 1 : 0), RampartShape.OUTER, z, lift);
        }

        private Spot ToSpot(double x, double y, float z, float lift)
        {
            return new Spot { X = (float)(x - _chunk.X), Y = (float)(y - _chunk.Y), Z = z, Lift = lift };
        }

        private static int GetHoleCount(float length) => length > 1.9f ? 3 : 1;

        private static Spot Level(Spot spot, float z)
        {
            spot.Z = z;
            return spot;
        }

        private static Spot Lower(Spot spot, float depth)
        {
            spot.Z -= depth;
            return spot;
        }

        private static Spot Shift(Spot spot, Vertex3f direction, float distance)
        {
            spot.X += direction.x * distance;
            spot.Y += direction.y * distance;
            return spot;
        }

        private static Spot Mix(Spot a, Spot b, float t)
        {
            return new Spot { X = a.X + (b.X - a.X) * t, Y = a.Y + (b.Y - a.Y) * t, Z = a.Z + (b.Z - a.Z) * t, Lift = a.Lift + (b.Lift - a.Lift) * t, Base = a.Base + (b.Base - a.Base) * t };
        }

        /// <summary>수평 방향 (x, y) 를 위로 slope 만큼 기울인 법선</summary>
        private static Vertex3f Tilt(float x, float y, float slope)
        {
            float scale = 1.0f / (float)Math.Sqrt(x * x + y * y + slope * slope);
            return new Vertex3f(x * scale, y * scale, slope * scale);
        }

        /// <summary>선 면. 텍스처의 세로는 월드 높이이고, 가로는 밖에서 볼 때의 오른쪽이다</summary>
        private void AddWall(Spot a, Spot b, Spot c, Spot d, Vertex3f normal, float layer, Vertex3f color)
        {
            float scale = 1.0f / Math.Max(1.0e-4f, (float)Math.Sqrt(normal.x * normal.x + normal.y * normal.y));
            AddQuad(a, b, c, d, normal, new Vertex3f(-normal.y * scale, normal.x * scale, 0.0f), layer, color, false);
        }

        /// <summary>누운 면. 텍스처의 세로는 tangent 에 직각이다</summary>
        /// <param name="isDown">아래를 보는가</param>
        private void AddFloor(Spot a, Spot b, Spot c, Spot d, Vertex3f tangent, float layer, Vertex3f color, bool isDown = false)
        {
            AddQuad(a, b, c, d, isDown ? new Vertex3f(0.0f, 0.0f, -1.0f) : SKY, tangent, layer, color, true);
        }

        private void AddQuad(Spot a, Spot b, Spot c, Spot d, Vertex3f normal, Vertex3f tangent, float layer, Vertex3f color, bool isFlat)
        {
            if (VertexCount + 4 > ushort.MaxValue) return;
            if (VertexCount + 4 > _vertices.Length) Array.Resize(ref _vertices, _vertices.Length * 2);
            if (IndexCount + 6 > _indices.Length) Array.Resize(ref _indices, _indices.Length * 2);

            int first = VertexCount;
            AddVertex(a, normal, tangent, layer, color, isFlat);
            AddVertex(b, normal, tangent, layer, color, isFlat);
            AddVertex(c, normal, tangent, layer, color, isFlat);
            AddVertex(d, normal, tangent, layer, color, isFlat);

            // 바깥에서 볼 때 반시계가 되게 번호를 맞춘다
            float ux = c.X - a.X, uy = c.Y - a.Y, uz = c.Z - a.Z, vx = d.X - b.X, vy = d.Y - b.Y, vz = d.Z - b.Z;
            bool isTurned = (uy * vz - uz * vy) * normal.x + (uz * vx - ux * vz) * normal.y + (ux * vy - uy * vx) * normal.z < 0.0f;
            AddTriangle(first, first + (isTurned ? 2 : 1), first + (isTurned ? 1 : 2));
            AddTriangle(first, first + (isTurned ? 3 : 2), first + (isTurned ? 2 : 3));
        }

        private void AddTriangle(int a, int b, int c)
        {
            _indices[IndexCount++] = (ushort)a;
            _indices[IndexCount++] = (ushort)b;
            _indices[IndexCount++] = (ushort)c;
        }

        private void AddVertex(Spot spot, Vertex3f normal, Vertex3f tangent, float layer, Vertex3f color, bool isFlat)
        {
            // 월드에서의 자리로 구한다. 토막이 바뀌어도 무늬가 이어진다
            float across = spot.X * tangent.x + spot.Y * tangent.y + (float)((_chunk.X * tangent.x + _chunk.Y * tangent.y) % TEXTURE), down = spot.Base - spot.Z;
            if (isFlat)
            {
                float upX = -tangent.y * normal.z, upY = tangent.x * normal.z;
                down = -(spot.X * upX + spot.Y * upY) - (float)((_chunk.X * upX + _chunk.Y * upY) % TEXTURE);
            }
            _vertices[VertexCount++] = new Vertex
            {
                X = spot.X, Y = spot.Y, Z = spot.Z, Lift = spot.Lift,
                U = across / TEXTURE, V = down / TEXTURE,
                R = ToByte(color.x), G = ToByte(color.y), B = ToByte(color.z), Layer = (byte)layer,
                NormalX = ToSbyte(normal.x), NormalY = ToSbyte(normal.y), NormalZ = ToSbyte(normal.z),
                TangentX = ToSbyte(tangent.x), TangentY = ToSbyte(tangent.y), TangentZ = ToSbyte(tangent.z)
            };
        }

        private static byte ToByte(float value) => (byte)Math.Max(0.0f, Math.Min(255.0f, value * 127.5f + 0.5f));

        private static sbyte ToSbyte(float value) => (sbyte)Math.Round(Math.Max(-1.0f, Math.Min(1.0f, value)) * 127.0f);
    }
}
