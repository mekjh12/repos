using Common.Abstractions;
using Structures;
using System;
using System.Collections.Generic;
using System.Threading;
using Terrain.Streamer;

namespace Landscape
{
    /// <summary>
    /// # 길 찾기 (RoadPathFinder)
    /// 두 곳을 잇거나, 한 곳에서 가장 가까운 길까지 잇는 선을 찾는다. 사람이 걸어 다니다 난 길처럼 비탈을 비스듬히 오르고 물과 집을 돌아간다
    ///
    /// ## 방법
    /// 땅을 4 m 칸으로 나누고 칸마다 열여섯 방향으로 나아가며, 드는 힘이 가장 적은 길을 고른다 (A*). 방향도 기억하므로 꺾는 데도 힘이 든다 -> 굽이가 둥글다
    ///
    /// | 것 | 1 m 에 드는 힘 |
    /// |---|---|
    /// | 평지 | 1 |
    /// | 이미 있는 길 | `ROAD_COST` (더 적다) |
    /// | 비탈 | 종류의 기울기에 가까울수록 늘고, 넘으면 크게 는다 |
    /// | 비탈을 가로지름 | 깎고 돋우는 만큼 는다 |
    /// | 집과 담의 바로 옆 | `NARROW_COST` 를 더한다 |
    /// | 논밭 | `FARM_COST` 를 더한다. 지날 수 없게 할 수도 있다 |
    /// | 다리 없는 물 | `WATER_COST` 를 더한다 |
    /// | 집, 담, 성벽 | 지날 수 없다 |
    ///
    /// > 이미 있는 길을 지나는 곳은 새로 놓지 않는다
    /// ! 백그라운드에서 부른다. 한 번에 한 스레드에서만 쓴다
    /// </summary>
    public sealed class RoadPathFinder
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const int DIRECTIONS = 16;                  // 나아가는 방향의 수
        private const int MAX_TURN = 3;                     // 한 번에 꺾을 수 있는 정도 (방향의 수)
        private const double CELL_MIN = 4.0;                // 칸의 가장 작은 크기 (m)
        private const int MAX_CELLS = 120000;               // 칸의 가장 많은 수. 넓으면 칸이 커진다
        private const float MARGIN = 140.0f;                // 시작과 끝의 둘레로 더 보는 거리 (m)
        private const float ROAD_COST = 0.5f;               // 이미 있는 길 1 m
        private const float NARROW_COST = 5.0f;             // 집과 담의 바로 옆 1 m
        private const float FARM_COST = 8.0f;               // 논밭 1 m
        private const float WATER_COST = 9.0f;              // 물 1 m
        private const float WATER_ENTRY = 40.0f;            // 물에 들어설 때마다 (다리를 놓는 힘)
        private const float STEEP_COST = 20.0f;             // 기울기가 한도의 두 배일 때 더하는 힘
        private const float STAIR_COST = 4.0f;              // 산길은 돌계단이 있어 덜 든다
        private const float SIDE_COST = 6.0f;               // 옆 기울기의 제곱에 곱하는 힘
        private const float TURN_COST = 0.6f;               // 꺾는 정도의 제곱에 곱하는 힘
        private const float ON_ROAD = 1.5f;                 // 길가에서 이 안이면 길 위로 본다 (m)
        private const float WALL_GAP = 1.1f;                // 지날 수 없는 네모를 넓히는 폭 (m). 얇은 담이 칸 사이로 새지 않게 한다
        private const double FREE = 6.0;                    // 시작과 끝에서 이 안은 막히지 않은 것으로 본다 (m)
        private const double PARALLEL = 8.0;                // 길에서 이보다 멀어지지 않은 짧은 구간은 놓지 않는다 (m)
        private const double POINT_GAP = 60.0;              // 점 사이의 가장 먼 거리 (m). 구간마다 지울 수 있게
        private const double SIMPLIFY = 0.5;                // 점을 줄일 때 벗어나도 되는 거리 (m)
        private const int RELAX = 30;                       // 선을 펴는 횟수
        private const byte BLOCKED = 1;                     // 지날 수 없는 칸
        private const byte NARROW = 2;                      // 집과 담의 바로 옆
        private const byte BRIDGE = 4;                      // 다리 위
        private static readonly int[] STEP_X = { 1, 2, 1, 1, 0, -1, -1, -2, -1, -2, -1, -1, 0, 1, 1, 2 };      // 방향마다 나아가는 칸 X. 반시계 방향으로 돈다
        private static readonly int[] STEP_Y = { 0, 1, 1, 2, 1, 2, 1, 1, 0, -1, -1, -2, -1, -2, -1, -1 };      // 방향마다 나아가는 칸 Y

        // ── 구조체 ───────────────────────────────────────────────────

        /// <summary>찾는 동안 쓰는 땅의 그림</summary>
        private sealed class Grid
        {
            public double Left, Bottom, Cell;       // 왼쪽 아래 자리와 칸의 크기 (m)
            public int Width, Height;               // 칸의 수
            public float[] Heights;                 // 칸 가운데의 높이 (NaN = 모름)
            public float[] Ways;                    // 길가까지의 거리. 길 위는 음수
            public float[] Waters;                  // 물가까지의 거리. 물 위는 음수
            public byte[] Blocks;                   // 반 칸마다의 막힘 (BLOCKED, NARROW, BRIDGE)
            public sbyte[] Farms;                   // 논밭인가 (-1 = 아직 보지 않음)
            public bool[] Inners;                   // 닿아도 이어진 것으로 보지 않는 길인가 (`RoadPathRequest.Inner`)

            /// <summary>가까운 길을 찾을 때 여기까지 오면 되는가</summary>
            public bool IsGoal(int cell) => Ways[cell] <= ON_ROAD && !Inners[cell];

            public double GetX(int cell) => Left + (cell % Width + 0.5) * Cell;

            public double GetY(int cell) => Bottom + (cell / Width + 0.5) * Cell;

            public int Find(double x, double y)
            {
                int cx = Math.Max(0, Math.Min(Width - 1, (int)((x - Left) / Cell))), cy = Math.Max(0, Math.Min(Height - 1, (int)((y - Bottom) / Cell)));
                return cy * Width + cx;
            }

            public byte GetBlock(double x, double y)
            {
                int bx = (int)((x - Left) / Cell * 2.0), by = (int)((y - Bottom) / Cell * 2.0);
                return bx < 0 || by < 0 || bx >= Width * 2 || by >= Height * 2 ? BLOCKED : Blocks[by * Width * 2 + bx];
            }
        }

        // ── 멤버변수 ─────────────────────────────────────────────────
        private readonly RoadProfiler _ground;              // 땅의 높이
        private readonly FeatureField _features;            // 길과 물까지의 거리
        private volatile bool _isStopping;                  // 그만두라고 알린다

        // ── 생성자 ───────────────────────────────────────────────────
        /// <param name="ground">땅의 높이. 다른 스레드와 함께 쓰지 않는 것이어야 한다</param>
        /// <param name="feature">`mid_feature.pack`. 놓은 길도 들어 있다 (`Overlay`). 없으면 null</param>
        public RoadPathFinder(RoadProfiler ground, TilePackReader feature)
        {
            _ground = ground ?? throw new ArgumentNullException(nameof(ground));
            _features = new FeatureField(feature);
        }

        // ── 공개함수 ─────────────────────────────────────────────────
        /// <summary>찾는 것을 그만두게 한다. 어느 스레드에서 불러도 된다</summary>
        public void Stop()
        {
            _isStopping = true;
        }

        /// <summary>길을 찾는다. 못 찾으면 `Problem` 에 까닭이 있다</summary>
        public RoadPath Find(RoadPathRequest request)
        {
            _isStopping = false;
            RoadPath path = new RoadPath();
            try
            {
                GetArea(request, out double left, out double bottom, out double right, out double top);
                float reach = (float)Math.Max(right - left, top - bottom) * 0.5f;
                while (!_features.Prepare((left + right) * 0.5, (bottom + top) * 0.5, reach) && !_isStopping) Thread.Sleep(1);
                if (IsBesideRoad(request.Houses))
                {
                    path.IsConnected = true;
                    return path;
                }

                Grid grid = MakeGrid(request, left, bottom, right, top);
                int start = FindOpenCell(grid, request.Start), goal = request.End.HasValue ? FindOpenCell(grid, request.End.Value) : -1;
                if (goal < 0 && grid.IsGoal(start))
                {
                    path.IsConnected = true;
                    return path;
                }
                List<int> cells = Search(request, grid, start, goal);
                if (cells == null) path.Problem = _isStopping ? "그만둠" : goal >= 0 ? "지나갈 데가 없음 (집과 담에 막힘)" : "둘레에 이을 길이 없음";
                else
                {
                    Cut(request, grid, cells, path);
                    path.IsConnected = goal < 0 && path.Pieces.Count == 0;      // 있는 길만 따라가도 닿는다
                }
                return path;
            }
            finally
            {
                _features.Clear();
            }
        }

        // ── 비공개함수 ───────────────────────────────────────────────

        private bool IsBesideRoad(List<RoadPoint> houses)
        {
            const float BESIDE = 20.0f;     // 집의 가운데에서 길가까지 (m)
            if (houses == null) return false;
            foreach (RoadPoint house in houses)
                if (_features.Sample(house.X, house.Y).WayEdge < BESIDE) return true;
            return false;
        }

        private Grid MakeGrid(RoadPathRequest request, double left, double bottom, double right, double top)
        {
            double cell = Math.Max(CELL_MIN, Math.Sqrt((right - left) * (top - bottom) / MAX_CELLS));
            Grid grid = new Grid { Left = left, Bottom = bottom, Cell = cell, Width = (int)Math.Ceiling((right - left) / cell), Height = (int)Math.Ceiling((top - bottom) / cell) };
            int count = grid.Width * grid.Height;
            grid.Heights = new float[count];
            grid.Ways = new float[count];
            grid.Waters = new float[count];
            grid.Farms = new sbyte[count];
            grid.Inners = new bool[count];
            grid.Blocks = new byte[count * 4];
            for (int i = 0; i < count; i++)
            {
                double x = grid.GetX(i), y = grid.GetY(i);
                FeatureDistances feature = _features.Sample(x, y);
                grid.Heights[i] = _ground.Sample(x, y) ?? float.NaN;
                grid.Ways[i] = feature.WayEdge;
                grid.Waters[i] = feature.Water;
                grid.Farms[i] = -1;
            }
            foreach (RoadSegment segment in request.Inner) MarkInner(grid, segment);
            if (request.Kind != RoadKind.Trail) grid.Heights = Blur(grid);      // 길은 잔 굴곡을 깎고 돋우므로 고른 땅을 본다
            foreach (GroundRect rect in request.Obstacles) Mark(grid, rect, request.Width * 0.5f + 0.5f, NARROW);
            foreach (GroundRect rect in request.Obstacles) Mark(grid, rect, WALL_GAP, BLOCKED);
            foreach (GroundRect rect in request.Openings) Mark(grid, rect, 0.5f, 0);
            foreach (GroundRect rect in request.Bridges) Mark(grid, rect, 1.5f, BRIDGE);
            return grid;
        }

        /// <summary>시작에서 끝까지 지나는 칸. 끝이 음수이면 처음 만나는 길까지이다. 없으면 null</summary>
        private List<int> Search(RoadPathRequest request, Grid grid, int start, int goal)
        {
            int cells = grid.Width * grid.Height;
            float[] best = new float[cells * DIRECTIONS], edges = new float[cells * DIRECTIONS];
            byte[] from = new byte[cells * DIRECTIONS];
            bool[] isClosed = new bool[cells * DIRECTIONS];
            for (int i = 0; i < best.Length; i++)
            {
                best[i] = float.MaxValue;
                edges[i] = float.NaN;
            }

            Heap open = new Heap();
            int ahead = request.DirX != 0.0 || request.DirY != 0.0 ? GetDirection(request.DirX, request.DirY) : -1;
            for (int direction = 0; direction < DIRECTIONS; direction++)
            {
                if (ahead >= 0 && GetTurn(ahead, direction) > 1) continue;
                best[start * DIRECTIONS + direction] = 0.0f;
                from[start * DIRECTIONS + direction] = byte.MaxValue;
                open.Push(GetGuess(grid, start, goal), start * DIRECTIONS + direction);
            }

            int found = -1, popped = 0;
            while (open.Count > 0)
            {
                if ((++popped & 4095) == 0 && _isStopping) return null;
                int state = open.Pop();
                if (isClosed[state]) continue;
                isClosed[state] = true;

                int cell = state / DIRECTIONS, facing = state % DIRECTIONS;
                if (goal >= 0 ? cell == goal : grid.IsGoal(cell) && cell != start)
                {
                    found = state;
                    break;
                }
                int x = cell % grid.Width, y = cell / grid.Width;
                for (int turn = -MAX_TURN; turn <= MAX_TURN; turn++)
                {
                    int direction = (facing + turn + DIRECTIONS) % DIRECTIONS, nextX = x + STEP_X[direction], nextY = y + STEP_Y[direction];
                    if (nextX < 0 || nextY < 0 || nextX >= grid.Width || nextY >= grid.Height) continue;

                    int edge = cell * DIRECTIONS + direction, next = nextY * grid.Width + nextX, to = next * DIRECTIONS + direction;
                    if (isClosed[to]) continue;
                    if (float.IsNaN(edges[edge])) edges[edge] = GetCost(request, grid, cell, next, goal >= 0 ? request.End : null);
                    if (edges[edge] == float.MaxValue) continue;

                    float cost = best[state] + edges[edge] + TURN_COST * turn * turn;
                    if (cost >= best[to]) continue;
                    best[to] = cost;
                    from[to] = (byte)facing;
                    open.Push(cost + GetGuess(grid, next, goal), to);
                }
            }
            if (found < 0) return null;

            List<int> result = new List<int>();
            for (int state = found; ;)
            {
                int cell = state / DIRECTIONS, direction = state % DIRECTIONS;
                result.Add(cell);
                if (from[state] == byte.MaxValue) break;
                state = (cell - STEP_Y[direction] * grid.Width - STEP_X[direction]) * DIRECTIONS + from[state];
            }
            result.Reverse();
            return result;
        }

        /// <summary>한 칸에서 다음 칸까지 드는 힘. 지날 수 없으면 `float.MaxValue`</summary>
        private static float GetCost(RoadPathRequest request, Grid grid, int a, int b, RoadPoint? end)
        {
            double ax = grid.GetX(a), ay = grid.GetY(a), bx = grid.GetX(b), by = grid.GetY(b);
            double dx = bx - ax, dy = by - ay;
            float length = (float)Math.Sqrt(dx * dx + dy * dy);

            // 지나는 곳을 1 m 마다 살핀다
            int count = (int)Math.Ceiling(length), narrow = 0, bridge = 0;
            for (int i = 1; i <= count; i++)
            {
                double x = ax + dx * i / count, y = ay + dy * i / count;
                byte block = grid.GetBlock(x, y);
                if ((block & BRIDGE) != 0) bridge++;
                if ((block & NARROW) != 0) narrow++;
                if ((block & BLOCKED) != 0 && !IsFree(x, y, request.Start) && !(end.HasValue && IsFree(x, y, end.Value))) return float.MaxValue;
            }
            if (grid.Ways[a] <= ON_ROAD && grid.Ways[b] <= ON_ROAD) return length * ROAD_COST;
            if (float.IsNaN(grid.Heights[a]) || float.IsNaN(grid.Heights[b])) return float.MaxValue;

            float cost = 1.0f + NARROW_COST * narrow / count;
            bool isBridge = bridge * 2 > count;
            if (!isBridge)
            {
                if (IsFarm(request, grid, b))
                {
                    if (!request.CanCrossFarm && !IsFree(bx, by, request.Start)) return float.MaxValue;
                    cost += FARM_COST;
                }
                bool isWet = grid.Waters[a] < 0.0f || grid.Waters[b] < 0.0f;
                if (isWet) return length * (cost + WATER_COST) + (grid.Waters[a] >= 0.0f ? WATER_ENTRY : 0.0f);
            }

            float grade = Math.Abs(grid.Heights[b] - grid.Heights[a]) / length, limit = GetGrade(request.Kind), ratio = grade / limit;
            cost += ratio <= 1.0f ? ratio * ratio : 1.0f + (ratio - 1.0f) * (request.Kind == RoadKind.Trail ? STAIR_COST : STEEP_COST);
            float side = GetSideSlope(grid, b, dx / length, dy / length);
            return length * (cost + SIDE_COST * side * side);
        }

        /// <summary>지나는 칸에서 이미 길인 곳을 빼고, 남은 곳을 둥근 선으로 편다.</summary>
        private static void Cut(RoadPathRequest request, Grid grid, List<int> cells, RoadPath path)
        {
            List<RoadPoint> line = new List<RoadPoint>();
            for (int i = 0; i <= cells.Count; i++)
            {
                bool isRoad = i < cells.Count && grid.Ways[cells[i]] <= ON_ROAD;
                if (i > 0 && i < cells.Count && isRoad && grid.Ways[cells[i - 1]] <= ON_ROAD)
                    path.RoadLength += GetGap(ToPoint(grid, cells[i - 1]), ToPoint(grid, cells[i]));
                if (i < cells.Count && !isRoad)
                {
                    if (line.Count == 0 && i > 0) line.Add(ToPoint(grid, cells[i - 1]));       // 떠나는 길 위의 칸
                    line.Add(ToPoint(grid, cells[i]));
                    path.HasWater |= grid.Waters[cells[i]] < 0.0f && (grid.GetBlock(grid.GetX(cells[i]), grid.GetY(cells[i])) & BRIDGE) == 0;
                    continue;
                }
                if (line.Count == 0) continue;

                bool isFirst = line.Count == i, isLast = i == cells.Count;
                if (!isLast) line.Add(ToPoint(grid, cells[i]));       // 닿는 길 위의 칸
                if (isFirst) line[0] = request.Start;
                if (isLast && request.End.HasValue)
                {
                    if (line.Count > 1) line[line.Count - 1] = request.End.Value;
                    else line.Add(request.End.Value);
                }
                if (line.Count > 1 && (isFirst || isLast || !IsHugging(grid, line))) AddPiece(request, grid, line, path);
                line = new List<RoadPoint>();
            }
        }

        private static void AddPiece(RoadPathRequest request, Grid grid, List<RoadPoint> line, RoadPath path)
        {
            List<RoadPoint> points = Split(RoadTracer.Simplify(Relax(request, grid, line), SIMPLIFY));
            for (int i = 1; i < points.Count; i++) path.Length += GetGap(points[i - 1], points[i]);
            path.Pieces.Add(points);
        }

        /// <summary>양 끝을 두고 선을 팽팽하게 편다. 막힌 곳이나 물, 논밭으로는 옮기지 않는다</summary>
        private static List<RoadPoint> Relax(RoadPathRequest request, Grid grid, List<RoadPoint> line)
        {
            List<RoadPoint> points = new List<RoadPoint> { line[0] };
            for (int i = 1; i < line.Count; i++)
            {
                int count = Math.Max(1, (int)Math.Round(GetGap(line[i - 1], line[i]) / grid.Cell));
                for (int k = 1; k <= count; k++) points.Add(Mix(line[i - 1], line[i], k / (double)count));
            }

            RoadPoint[] origin = points.ToArray();
            double limit = grid.Cell * 1.5;
            for (int pass = 0; pass < RELAX; pass++)
                for (int i = 1; i < points.Count - 1; i++)
                {
                    RoadPoint moved = Mix(points[i], Mix(points[i - 1], points[i + 1], 0.5), 0.5);
                    if (GetGap(moved, origin[i]) > limit) continue;
                    int cell = grid.Find(moved.X, moved.Y), old = grid.Find(origin[i].X, origin[i].Y);
                    if (cell != old)
                    {
                        bool isWorse = (grid.GetBlock(moved.X, moved.Y) & ~grid.GetBlock(points[i].X, points[i].Y) & (BLOCKED | NARROW)) != 0
                            || (grid.Waters[cell] < 0.0f && grid.Waters[old] >= 0.0f) || (IsFarm(request, grid, cell) && !IsFarm(request, grid, old));
                        if (isWorse) continue;
                    }
                    points[i] = moved;
                }
            return points;
        }

        // ── 정적함수 ─────────────────────────────────────────────────

        /// <summary>길 찾기가 보는 범위 (월드)</summary>
        public static void GetArea(RoadPathRequest request, out double left, out double bottom, out double right, out double top)
        {
            RoadPoint a = request.Start, b = request.End ?? request.Start;
            double margin = request.End.HasValue ? Math.Max(MARGIN, GetGap(a, b) * 0.35) : request.Reach;
            left = Math.Min(a.X, b.X) - margin;
            right = Math.Max(a.X, b.X) + margin;
            bottom = Math.Min(a.Y, b.Y) - margin;
            top = Math.Max(a.Y, b.Y) + margin;
        }

        /// <summary>오르내려도 되는 기울기. 산길도 되도록 완만한 데를 고른다</summary>
        private static float GetGrade(RoadKind kind)
        {
            return kind == RoadKind.Highway || kind == RoadKind.Great ? 0.10f : kind == RoadKind.Trail ? 0.30f : 0.15f;
        }

        /// <summary>남은 힘의 짐작. 실제보다 크지 않아야 한다</summary>
        private static float GetGuess(Grid grid, int cell, int goal)
        {
            if (goal < 0) return Math.Max(0.0f, Math.Min(grid.Ways[cell], FeatureSdfStreamer.SDF_RANGE * 0.9f) - ON_ROAD);

            double dx = grid.GetX(cell) - grid.GetX(goal), dy = grid.GetY(cell) - grid.GetY(goal);
            return (float)Math.Sqrt(dx * dx + dy * dy) * ROAD_COST;
        }

        /// <summary>그 자리에서 가장 가까운 막히지 않은 칸</summary>
        private static int FindOpenCell(Grid grid, RoadPoint point)
        {
            const int REACH = 8;        // 둘레로 살피는 칸 수
            int center = grid.Find(point.X, point.Y), best = center;
            double nearest = double.MaxValue;
            for (int dy = -REACH; dy <= REACH; dy++)
                for (int dx = -REACH; dx <= REACH; dx++)
                {
                    int x = center % grid.Width + dx, y = center / grid.Width + dy;
                    if (x < 0 || y < 0 || x >= grid.Width || y >= grid.Height) continue;
                    int cell = y * grid.Width + x;
                    double gap = GetGap(ToPoint(grid, cell), point);
                    if (gap >= nearest || (grid.GetBlock(grid.GetX(cell), grid.GetY(cell)) & BLOCKED) != 0) continue;
                    nearest = gap;
                    best = cell;
                }
            return best;
        }

        private static bool IsFarm(RoadPathRequest request, Grid grid, int cell)
        {
            if (request.Farms == null) return false;
            if (grid.Farms[cell] < 0) grid.Farms[cell] = (sbyte)(request.Farms.IsReserved(grid.GetX(cell), grid.GetY(cell), 1.0f) ? 1 : 0);
            return grid.Farms[cell] == 1;
        }

        /// <summary>그 길이 가장 가까운 길인 칸을 표시한다. 같은 자리에 다른 길이 겹쳐 있어도 표시되지만, 겹친 곳을 벗어나면 그 길이 끝이 된다</summary>
        private static void MarkInner(Grid grid, RoadSegment segment)
        {
            const double SAME = 1.5;        // 길의 그림(2 m 간격)과 선의 거리가 이만큼 어긋나도 같은 길로 본다 (m)
            double reach = segment.Half + ON_ROAD + SAME;
            int x0 = Math.Max(0, (int)((Math.Min(segment.X0, segment.X1) - reach - grid.Left) / grid.Cell)), x1 = Math.Min(grid.Width - 1, (int)((Math.Max(segment.X0, segment.X1) + reach - grid.Left) / grid.Cell));
            int y0 = Math.Max(0, (int)((Math.Min(segment.Y0, segment.Y1) - reach - grid.Bottom) / grid.Cell)), y1 = Math.Min(grid.Height - 1, (int)((Math.Max(segment.Y0, segment.Y1) + reach - grid.Bottom) / grid.Cell));
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    int cell = y * grid.Width + x;
                    if (segment.GetDistance(grid.GetX(cell), grid.GetY(cell)) - segment.Half <= grid.Ways[cell] + SAME) grid.Inners[cell] = true;
                }
        }

        private static bool IsFree(double x, double y, RoadPoint point)
        {
            return (x - point.X) * (x - point.X) + (y - point.Y) * (y - point.Y) < FREE * FREE;
        }

        /// <summary>나아가는 쪽에서 본 옆 기울기</summary>
        private static float GetSideSlope(Grid grid, int cell, double dirX, double dirY)
        {
            int x = cell % grid.Width, y = cell / grid.Width;
            if (x == 0 || y == 0 || x == grid.Width - 1 || y == grid.Height - 1) return 0.0f;
            float slopeX = grid.Heights[cell + 1] - grid.Heights[cell - 1], slopeY = grid.Heights[cell + grid.Width] - grid.Heights[cell - grid.Width];
            float side = (float)((-slopeX * dirY + slopeY * dirX) / (grid.Cell * 2.0));
            return float.IsNaN(side) ? 0.0f : side;
        }

        /// <summary>둘레 세 칸을 섞어 잔 굴곡을 없앤다.</summary>
        private static float[] Blur(Grid grid)
        {
            float[] output = new float[grid.Heights.Length];
            for (int y = 0; y < grid.Height; y++)
                for (int x = 0; x < grid.Width; x++)
                {
                    float sum = 0.0f;
                    int count = 0, at = y * grid.Width + x;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = x + dx, ny = y + dy;
                            if (nx < 0 || ny < 0 || nx >= grid.Width || ny >= grid.Height || float.IsNaN(grid.Heights[ny * grid.Width + nx])) continue;
                            sum += grid.Heights[ny * grid.Width + nx];
                            count++;
                        }
                    output[at] = float.IsNaN(grid.Heights[at]) ? float.NaN : sum / count;
                }
            return output;
        }

        /// <summary>네모를 gap 만큼 넓혀 반 칸의 그림에 적는다. flag 가 0 이면 막힌 것을 지운다</summary>
        private static void Mark(Grid grid, GroundRect rect, float gap, byte flag)
        {
            double half = grid.Cell * 0.5, halfX = rect.HalfX + gap, halfY = rect.HalfY + gap;
            double extentX = halfX * Math.Abs(rect.Cos) + halfY * Math.Abs(rect.Sin), extentY = halfX * Math.Abs(rect.Sin) + halfY * Math.Abs(rect.Cos);
            int width = grid.Width * 2, height = grid.Height * 2;
            int x0 = Math.Max(0, (int)((rect.X - extentX - grid.Left) / half)), x1 = Math.Min(width - 1, (int)((rect.X + extentX - grid.Left) / half));
            int y0 = Math.Max(0, (int)((rect.Y - extentY - grid.Bottom) / half)), y1 = Math.Min(height - 1, (int)((rect.Y + extentY - grid.Bottom) / half));
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    double dx = grid.Left + (x + 0.5) * half - rect.X, dy = grid.Bottom + (y + 0.5) * half - rect.Y;
                    if (Math.Abs(dx * rect.Cos + dy * rect.Sin) <= halfX && Math.Abs(-dx * rect.Sin + dy * rect.Cos) <= halfY)
                        grid.Blocks[y * width + x] = (byte)(flag != 0 ? grid.Blocks[y * width + x] | flag : 0);
                }
        }

        /// <summary>길에 붙어 나란히 가는 짧은 구간인가. 칸이 굽은 길을 가로지른 것이다</summary>
        private static bool IsHugging(Grid grid, List<RoadPoint> line)
        {
            foreach (RoadPoint point in line)
                if (grid.Ways[grid.Find(point.X, point.Y)] > PARALLEL) return false;
            return true;
        }

        private static List<RoadPoint> Split(List<RoadPoint> points)
        {
            List<RoadPoint> result = new List<RoadPoint> { points[0] };
            for (int i = 1; i < points.Count; i++)
            {
                int count = Math.Max(1, (int)Math.Ceiling(GetGap(points[i - 1], points[i]) / POINT_GAP));
                for (int k = 1; k <= count; k++) result.Add(Mix(points[i - 1], points[i], k / (double)count));
            }
            return result;
        }

        private static int GetDirection(double dirX, double dirY)
        {
            int best = 0;
            double highest = double.MinValue;
            for (int i = 0; i < DIRECTIONS; i++)
            {
                double dot = (STEP_X[i] * dirX + STEP_Y[i] * dirY) / Math.Sqrt(STEP_X[i] * STEP_X[i] + STEP_Y[i] * STEP_Y[i]);
                if (dot <= highest) continue;
                highest = dot;
                best = i;
            }
            return best;
        }

        private static int GetTurn(int a, int b)
        {
            int turn = Math.Abs(a - b);
            return Math.Min(turn, DIRECTIONS - turn);
        }

        private static RoadPoint ToPoint(Grid grid, int cell)
        {
            return new RoadPoint(grid.GetX(cell), grid.GetY(cell));
        }

        private static RoadPoint Mix(RoadPoint a, RoadPoint b, double t)
        {
            return new RoadPoint(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
        }

        private static double GetGap(RoadPoint a, RoadPoint b)
        {
            return Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
        }

        /// <summary>값이 가장 작은 것을 먼저 꺼내는 더미</summary>
        private sealed class Heap
        {
            private float[] _keys = new float[4096];        // 값
            private int[] _items = new int[4096];           // 든 것

            public int Count { get; private set; }

            public void Push(float key, int item)
            {
                if (Count == _keys.Length)
                {
                    Array.Resize(ref _keys, Count * 2);
                    Array.Resize(ref _items, Count * 2);
                }
                int at = Count++;
                while (at > 0)
                {
                    int parent = (at - 1) / 2;
                    if (_keys[parent] <= key) break;
                    _keys[at] = _keys[parent];
                    _items[at] = _items[parent];
                    at = parent;
                }
                _keys[at] = key;
                _items[at] = item;
            }

            public int Pop()
            {
                int result = _items[0];
                Count--;
                float key = _keys[Count];
                int item = _items[Count], at = 0;
                while (at * 2 + 1 < Count)
                {
                    int child = at * 2 + 1;
                    if (child + 1 < Count && _keys[child + 1] < _keys[child]) child++;
                    if (_keys[child] >= key) break;
                    _keys[at] = _keys[child];
                    _items[at] = _items[child];
                    at = child;
                }
                _keys[at] = key;
                _items[at] = item;
                return result;
            }
        }
    }
}
