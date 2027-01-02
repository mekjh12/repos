using System;
using System.Collections.Generic;
using Structures;

namespace KoreaVillage
{
    /// <summary>논밭을 둘 수 없는 자리 하나</summary>
    internal struct FarmObstacle
    {
        public Footprint Area;      // 자리
        public float Margin;        // 둘레로 더 비우는 거리 (m)
    }

    /// <summary>
    /// # 마을 둘레의 논밭 나누기 (FarmPlanner)
    /// 땅의 높이, 물, 길, 집을 보고 논과 밭의 자리를 정해 배미로 나눈다. 백그라운드에서 부른다
    ///
    /// ## 차례
    /// 1. 둘레 300 m 를 2 m 칸으로 나누어 높이를 읽는다
    /// 2. 길, 물, 집, 큰 나무, 가파른 곳을 뺀다
    /// 3. 낮고 평평하고 물에 가까운 칸은 논, 나머지는 밭으로 한다
    /// 4. 배미의 씨앗을 뿌리고, 칸마다 가까운 씨앗에 붙인다. **높이가 다르면 먼 것으로 친다** -> 배미가 등고선을 따라 길어진다
    /// 5. 마을에 가까운 배미부터 넓이가 찰 때까지 고른다
    /// 6. 둘레를 다듬고 바닥의 높이를 정한다. 땅을 많이 파거나 돋워야 하는 배미는 뺀다
    ///
    /// | | 논 | 밭 |
    /// |---|---|---|
    /// | 바닥 | 평평하다 | 비탈을 따라 기운다 |
    /// | 비탈 | `PADDY_SLOPE` 까지 | `DRY_SLOPE` 까지 |
    /// | 배미 하나 | 200 평 안팎 | 150 평 안팎 |
    ///
    /// > 같은 땅과 같은 씨앗에서는 언제나 같은 논밭이 나온다
    /// </summary>
    internal sealed class FarmPlanner
    {
        public const float REACH = 300.0f;              // 가운데에서 논밭을 두는 거리 (m)

        private const float CELL = 2.0f;                // 칸 한 변 (m)
        private const int SIDE = 2 * (int)(REACH / CELL);       // 한 변의 칸 수
        private const float WAY_GAP = 3.5f;             // 길 가장자리와의 거리 (m). 둑의 비탈이 길을 덮지 않게 한다
        private const float WATER_GAP = 5.0f;           // 물가와의 거리 (m)
        private const float NEAR_WATER = 160.0f;        // 이 안에 물이 있으면 논이 되기 쉽다 (m)
        private const float HOUSE_REACH = 260.0f;       // 가장 가까운 집과의 거리의 최대 (m)
        private const float PADDY_SLOPE = 0.12f;        // 논을 두는 비탈의 최대
        private const float DRY_SLOPE = 0.27f;          // 밭을 두는 비탈의 최대
        private const float AREA_PER_HOUSE = 2600.0f;   // 집 한 채의 논밭 (m²)
        private const float MIN_AREA = 14000.0f;        // 마을 하나의 논밭의 최소 (m²)
        private const float MAX_AREA = 70000.0f;        // 마을 하나의 논밭의 최대 (m²)
        private const float PADDY_SHARE = 0.62f;        // 논의 비율. 논이 될 땅이 모자라면 밭이 늘어난다
        private const float MAX_CUT = 1.5f;             // 깎거나 돋우는 높이의 최대 (m)
        private const int MIN_PLOTS = 6;                // 배미가 이보다 적으면 논밭을 만들지 않는다
        private const int BUCKET = 25;                  // 씨앗을 찾는 칸 묶음의 한 변 (칸)
        private const int BUCKETS = (SIDE + BUCKET - 1) / BUCKET;       // 한 변의 묶음 수
        private const int NONE = 0, PADDY = 1, DRY = 2; // 칸의 쓰임. `FarmKind` 와 같은 값이다

        /// <summary>논이나 밭을 나누는 기준</summary>
        private struct Rule
        {
            public float Along;     // 등고선을 따라 나란한 씨앗의 간격 (m)
            public float Across;    // 비탈을 오르내리는 쪽의 간격 (m)
            public float Rise;      // 높이 차이가 이만큼이면 간격 하나로 친다 (m)
            public float MinArea;   // 배미의 최소 넓이 (m²)
        }

        /// <summary>배미의 씨앗</summary>
        private struct Seed
        {
            public int Kind;        // 논인가 밭인가
            public float X;         // 자리 (칸)
            public float Y;         // 자리 (칸)
            public float Height;    // 높이 (m)
            public float DirX;      // 등고선의 방향
            public float DirY;      // 등고선의 방향
        }

        /// <summary>배미의 바닥</summary>
        private struct FloorPlan
        {
            public double X;            // 가운데 (월드)
            public double Y;            // 가운데 (월드)
            public float Height;        // 가운데의 높이 (m)
            public float SlopeX;        // X 쪽 기울기
            public float SlopeY;        // Y 쪽 기울기
            public byte Direction;      // 이랑의 방향
        }

        private static readonly Rule[] RULES =          // 쓰임마다의 기준
        {
            default(Rule),
            new Rule { Along = 25.0f, Across = 17.0f, Rise = 0.62f, MinArea = 90.0f },
            new Rule { Along = 24.0f, Across = 12.5f, Rise = 2.40f, MinArea = 80.0f },
        };

        private readonly IVillageGround _ground;        // 땅
        private readonly float[] _heights = new float[SIDE * SIDE];     // 칸의 높이
        private readonly float[] _smooth = new float[SIDE * SIDE];      // 잔 굴곡을 없앤 높이. 나눌 때 쓴다
        private readonly float[] _broad = new float[SIDE * SIDE];       // 넓게 고른 높이. 등고선의 방향을 볼 때 쓴다
        private readonly float[] _scratch = new float[SIDE * SIDE];     // 섞을 때 쓰는 자리
        private readonly float[] _houseDistances = new float[SIDE * SIDE];  // 가장 가까운 집까지의 거리 (m)
        private readonly bool[] _isFree = new bool[SIDE * SIDE];        // 논밭을 둘 수 있는 칸
        private readonly byte[] _kinds = new byte[SIDE * SIDE];         // 칸의 쓰임
        private readonly int[] _labels = new int[SIDE * SIDE];          // 칸이 붙은 배미 (0 = 없음, 씨앗의 번호 + 1)
        private readonly List<Seed> _seeds = new List<Seed>();          // 씨앗
        private readonly List<List<int>> _cells = new List<List<int>>();    // 배미마다의 칸
        private double _originX;                        // 첫 칸의 왼쪽 끝 (월드 X)
        private double _originY;                        // 첫 칸의 아래 끝 (월드 Y)
        private Random _random;                         // 난수
        private int _noiseSeed;                         // 무늬의 씨앗

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="ground">땅. `Prepare` 를 먼저 불러 길과 물을 읽어 두어야 한다</param>
        public FarmPlanner(IVillageGround ground)
        {
            _ground = ground ?? throw new ArgumentNullException(nameof(ground));
        }

        /// <summary>마을 하나의 논밭을 만든다. 둘 땅이 없으면 null.</summary>
        /// <param name="centerX">마을의 가운데 X (월드)</param>
        /// <param name="centerY">마을의 가운데 Y (월드)</param>
        /// <param name="houses">그 마을의 집</param>
        /// <param name="obstacles">비워야 할 자리. 멀리 있는 것이 섞여 있어도 된다</param>
        /// <param name="farms">이미 있는 배미. 겹치지 않게 한다</param>
        /// <param name="seed">난수의 씨앗</param>
        public Farmland Plan(double centerX, double centerY, IReadOnlyList<Footprint> houses, IReadOnlyList<FarmObstacle> obstacles,
            IReadOnlyList<FarmPlot> farms, int seed)
        {
            _random = new Random(seed);
            _noiseSeed = seed & 0xFFFF;
            _originX = Math.Floor(centerX / CELL) * CELL - REACH;
            _originY = Math.Floor(centerY / CELL) * CELL - REACH;

            ReadGround(houses);
            for (int i = 0; i < obstacles.Count; i++) Block(obstacles[i].Area, obstacles[i].Margin);
            for (int i = 0; i < farms.Count; i++) BlockFarm(farms[i]);
            Open(_isFree, 2);
            ChooseKinds();
            ScatterSeeds();
            AssignCells();
            SelectPlots(houses.Count);
            List<FarmPlot> plots = BuildPlots();
            return plots.Count < MIN_PLOTS ? null : new Farmland(centerX, centerY, plots.ToArray());
        }

        /// <summary>높이를 읽고, 길과 물과 비탈을 뺀다.</summary>
        private void ReadGround(IReadOnlyList<Footprint> houses)
        {
            float last = 0.0f;
            for (int i = 0; i < _heights.Length; i++)
            {
                double x = GetX(i), y = GetY(i);
                float? height = _ground.SampleHeight((float)x, (float)y);
                _isFree[i] = height.HasValue && height.Value > 1.0f;        // 1 m 아래는 바다로 그린다
                last = _heights[i] = height ?? last;
                _labels[i] = 0;

                float nearest = float.MaxValue;
                for (int k = 0; k < houses.Count; k++)
                {
                    float dx = (float)(houses[k].X - x), dy = (float)(houses[k].Y - y);
                    nearest = Math.Min(nearest, dx * dx + dy * dy);
                }
                _houseDistances[i] = (float)Math.Sqrt(nearest);
            }
            Array.Copy(_heights, _smooth, _heights.Length);
            Blur(_smooth, 2, 2);
            Array.Copy(_smooth, _broad, _smooth.Length);
            Blur(_broad, 9, 2);

            for (int i = 0; i < _isFree.Length; i++)
            {
                if (!_isFree[i]) continue;
                double x = GetX(i), y = GetY(i);
                double dx = x - (_originX + REACH), dy = y - (_originY + REACH);
                _isFree[i] = dx * dx + dy * dy < (REACH - 6.0) * (REACH - 6.0) && _houseDistances[i] < HOUSE_REACH && GetSlope(i) < DRY_SLOPE
                    && _ground.GetWayDistance(x, y) > WAY_GAP && _ground.GetWaterDistance(x, y) > WATER_GAP && _ground.IsOpen(x, y);
            }
        }

        /// <summary>네모난 자리와 그 둘레를 뺀다.</summary>
        private void Block(Footprint area, float margin)
        {
            area.GetExtent(out float extentX, out float extentY);
            float cos = (float)Math.Cos(area.Yaw), sin = (float)Math.Sin(area.Yaw);
            int x0 = Math.Max(0, ToCell(area.X - extentX - margin, _originX)), x1 = Math.Min(SIDE - 1, ToCell(area.X + extentX + margin, _originX));
            int y0 = Math.Max(0, ToCell(area.Y - extentY - margin, _originY)), y1 = Math.Min(SIDE - 1, ToCell(area.Y + extentY + margin, _originY));
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    int i = y * SIDE + x;
                    float dx = (float)(GetX(i) - area.X), dy = (float)(GetY(i) - area.Y);
                    float u = Math.Max(0.0f, Math.Abs(dx * cos + dy * sin) - area.HalfX), v = Math.Max(0.0f, Math.Abs(-dx * sin + dy * cos) - area.HalfY);
                    if (u * u + v * v < margin * margin) _isFree[i] = false;
                }
        }

        /// <summary>이미 있는 배미와 그 비탈을 뺀다.</summary>
        private void BlockFarm(FarmPlot plot)
        {
            const float MARGIN = 6.0f;      // 둘레로 비우는 거리 (m)
            int x0 = Math.Max(0, ToCell(plot.X + plot.MinX - MARGIN, _originX)), x1 = Math.Min(SIDE - 1, ToCell(plot.X + plot.MaxX + MARGIN, _originX));
            int y0 = Math.Max(0, ToCell(plot.Y + plot.MinY - MARGIN, _originY)), y1 = Math.Min(SIDE - 1, ToCell(plot.Y + plot.MaxY + MARGIN, _originY));
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                    if (plot.IsNear(GetX(y * SIDE + x), GetY(y * SIDE + x), MARGIN)) _isFree[y * SIDE + x] = false;
        }

        /// <summary>칸마다 논과 밭을 정한다.</summary>
        private void ChooseKinds()
        {
            // 높이의 차례 (0 = 가장 낮음)
            List<float> sorted = new List<float>();
            for (int i = 0; i < _isFree.Length; i++) if (_isFree[i]) sorted.Add(_broad[i]);
            sorted.Sort();

            for (int i = 0; i < _isFree.Length; i++)
            {
                _scratch[i] = 0.0f;
                if (!_isFree[i] || GetSlope(i) > PADDY_SLOPE) continue;

                int order = sorted.BinarySearch(_broad[i]);
                float rank = (order < 0 ? ~order : order) / (float)sorted.Count;
                float water = Math.Max(0.0f, 1.0f - _ground.GetWaterDistance(GetX(i), GetY(i)) / NEAR_WATER);
                float house = Math.Max(0.0f, 1.0f - _houseDistances[i] / 40.0f);
                float score = 0.66f - rank + water * 0.5f - GetSlope(i) * 3.0f - house * 0.7f + (GetNoise(i, 60.0f, 11) - 0.5f) * 0.5f;
                if (score > 0.0f) _scratch[i] = 1.0f;
            }
            float[] shares = (float[])_scratch.Clone();
            Blur(shares, 4, 1);     // 작은 섬을 없앤다
            for (int i = 0; i < _kinds.Length; i++) _kinds[i] = (byte)(!_isFree[i] ? NONE : shares[i] > 0.5f && GetSlope(i) < PADDY_SLOPE * 1.2f ? PADDY : DRY);
        }

        /// <summary>씨앗을 뿌린다. 같은 쓰임의 씨앗과 간격 하나보다 가까우면 버린다.</summary>
        private void ScatterSeeds()
        {
            _seeds.Clear();
            int[] order = new int[SIDE * SIDE];
            for (int i = 0; i < order.Length; i++) order[i] = i;
            for (int i = order.Length - 1; i > 0; i--)
            {
                int k = _random.Next(i + 1), swap = order[i];
                order[i] = order[k];
                order[k] = swap;
            }

            List<int>[] buckets = CreateBuckets();
            foreach (int i in order)
            {
                if (_kinds[i] == NONE) continue;
                if (FindSeed(i, _kinds[i], buckets, out float distance) >= 0 && distance < 1.0f) continue;

                GetGradient(_broad, i, out float gx, out float gy);
                float length = (float)Math.Sqrt(gx * gx + gy * gy);
                Seed seed = new Seed
                {
                    Kind = _kinds[i],
                    X = i % SIDE,
                    Y = i / SIDE,
                    Height = _smooth[i],
                    DirX = length > 1.0e-5f ? -gy / length : 1.0f,
                    DirY = length > 1.0e-5f ? gx / length : 0.0f,
                };
                buckets[GetBucket(i % SIDE, i / SIDE)].Add(_seeds.Count);
                _seeds.Add(seed);
            }
        }

        /// <summary>칸마다 가장 가까운 씨앗에 붙이고, 배미마다 가장 큰 덩어리만 남긴다.</summary>
        private void AssignCells()
        {
            List<int>[] buckets = CreateBuckets();
            for (int i = 0; i < _seeds.Count; i++) buckets[GetBucket((int)_seeds[i].X, (int)_seeds[i].Y)].Add(i);
            for (int i = 0; i < _labels.Length; i++) _labels[i] = _kinds[i] == NONE ? 0 : FindSeed(i, _kinds[i], buckets, out _) + 1;

            _cells.Clear();
            for (int i = 0; i < _seeds.Count; i++) _cells.Add(new List<int>());
            bool[] isSeen = new bool[_labels.Length];
            Stack<int> stack = new Stack<int>();
            for (int first = 0; first < _labels.Length; first++)
            {
                int label = _labels[first];
                if (label == 0 || isSeen[first]) continue;

                List<int> group = new List<int>();
                isSeen[first] = true;
                stack.Push(first);
                while (stack.Count > 0)
                {
                    int i = stack.Pop();
                    group.Add(i);
                    for (int d = 0; d < 4; d++)
                    {
                        int x = i % SIDE + (d == 0 ? 1 : d == 1 ? -1 : 0), y = i / SIDE + (d == 2 ? 1 : d == 3 ? -1 : 0);
                        if (x < 0 || y < 0 || x >= SIDE || y >= SIDE) continue;
                        int k = y * SIDE + x;
                        if (_labels[k] != label || isSeen[k]) continue;
                        isSeen[k] = true;
                        stack.Push(k);
                    }
                }
                if (group.Count > _cells[label - 1].Count) _cells[label - 1] = group;
            }
        }

        /// <summary>마을에 가까운 배미부터 넓이가 찰 때까지 고르고, 나머지 칸의 번호를 지운다.</summary>
        private void SelectPlots(int houses)
        {
            float area = Math.Max(MIN_AREA, Math.Min(MAX_AREA, houses * AREA_PER_HOUSE));
            List<(float order, int index)> plots = new List<(float order, int index)>();
            for (int i = 0; i < _seeds.Count; i++)
            {
                if (_cells[i].Count * CELL * CELL < RULES[_seeds[i].Kind].MinArea) continue;
                int cell = (int)_seeds[i].Y * SIDE + (int)_seeds[i].X;
                float dx = (_seeds[i].X - SIDE / 2) * CELL, dy = (_seeds[i].Y - SIDE / 2) * CELL;
                // 논은 들 하나에 모이고, 밭은 집 가까이에 흩어진다
                float order = _seeds[i].Kind == PADDY
                    ? (float)Math.Sqrt(dx * dx + dy * dy) + GetNoise(cell, 110.0f, 37) * 240.0f
                    : _houseDistances[cell] + GetNoise(cell, 45.0f, 53) * 110.0f;
                plots.Add((order, i));
            }
            plots.Sort((a, b) => a.order.CompareTo(b.order));

            float paddy = 0.0f, dry = 0.0f;
            bool[] isChosen = new bool[_seeds.Count];
            for (int pass = 0; pass < 2; pass++)
                for (int k = 0; k < plots.Count; k++)
                {
                    int i = plots[k].index;
                    bool isPaddy = _seeds[i].Kind == PADDY;
                    if (isPaddy != (pass == 0)) continue;
                    if (isPaddy ? paddy > area * PADDY_SHARE : paddy + dry > area) break;

                    isChosen[i] = true;
                    if (isPaddy) paddy += _cells[i].Count * CELL * CELL;
                    else dry += _cells[i].Count * CELL * CELL;
                }

            Array.Clear(_labels, 0, _labels.Length);
            for (int i = 0; i < _seeds.Count; i++)
                if (isChosen[i])
                    for (int k = 0; k < _cells[i].Count; k++) _labels[_cells[i][k]] = i + 1;
        }

        /// <summary>고른 배미의 바닥 높이를 정하고 둘레를 뽑는다.</summary>
        private List<FarmPlot> BuildPlots()
        {
            // 먼저 땅을 많이 고쳐야 하는 배미를 뺀다. 둘레를 뽑은 뒤에 빼면 이웃의 둑이 어색하게 남는다
            Dictionary<int, FloorPlan> floors = new Dictionary<int, FloorPlan>();
            for (int i = 0; i < _seeds.Count; i++)
            {
                if (_cells[i].Count == 0 || _labels[_cells[i][0]] != i + 1) continue;
                if (TryGetFloor(i, out FloorPlan floor)) floors.Add(i, floor);
                else for (int k = 0; k < _cells[i].Count; k++) _labels[_cells[i][k]] = 0;
            }

            FarmOutline outline = new FarmOutline(_labels, SIDE);
            List<FarmPlot> plots = new List<FarmPlot>();
            List<float> points = new List<float>();
            foreach (KeyValuePair<int, FloorPlan> pair in floors)
            {
                if (!outline.TryTrace(pair.Key + 1, _cells[pair.Key], points) || points.Count > 2 * byte.MaxValue) continue;

                FloorPlan floor = pair.Value;
                short[] local = new short[points.Count];
                bool isSmall = true;        // 가운데에서 300 m 안인가 (short 로 적을 수 있는가)
                for (int k = 0; k < local.Length; k++)
                {
                    double value = ((k & 1) == 0 ? _originX + points[k] * CELL - floor.X : _originY + points[k] * CELL - floor.Y) * FarmPlot.POINT_SCALE;
                    isSmall &= Math.Abs(value) < 30000.0;
                    local[k] = (short)Math.Round(value);
                }
                if (!isSmall) continue;
                plots.Add(new FarmPlot((FarmKind)_seeds[pair.Key].Kind, floor.X, floor.Y, floor.Height, floor.SlopeX, floor.SlopeY,
                    floor.Direction, (byte)_random.Next(FarmPlot.TONE_COUNT), local));
            }
            return plots;
        }

        /// <summary>바닥을 정한다. 땅을 너무 많이 파거나 돋워야 하면 false.</summary>
        private bool TryGetFloor(int index, out FloorPlan floor)
        {
            List<int> cells = _cells[index];
            double sumX = 0.0, sumY = 0.0, sumZ = 0.0;
            for (int k = 0; k < cells.Count; k++)
            {
                sumX += cells[k] % SIDE;
                sumY += cells[k] / SIDE;
                sumZ += _heights[cells[k]];
            }
            double meanX = sumX / cells.Count, meanY = sumY / cells.Count, meanZ = sumZ / cells.Count;

            double xx = 0.0, xy = 0.0, yy = 0.0, xz = 0.0, yz = 0.0;
            for (int k = 0; k < cells.Count; k++)
            {
                double dx = cells[k] % SIDE - meanX, dy = cells[k] / SIDE - meanY, dz = _heights[cells[k]] - meanZ;
                xx += dx * dx;
                xy += dx * dy;
                yy += dy * dy;
                xz += dx * dz;
                yz += dy * dz;
            }
            double determinant = xx * yy - xy * xy;
            float slopeX = 0.0f, slopeY = 0.0f;
            if (_seeds[index].Kind == DRY && determinant > 1.0e-6)
            {
                slopeX = (float)((xz * yy - yz * xy) / determinant / CELL);
                slopeY = (float)((yz * xx - xz * xy) / determinant / CELL);
            }

            floor = new FloorPlan
            {
                X = Math.Round(_originX + (meanX + 0.5) * CELL, 2),
                Y = Math.Round(_originY + (meanY + 0.5) * CELL, 2),
                Height = (float)meanZ,
                SlopeX = slopeX,
                SlopeY = slopeY,
            };
            for (int k = 0; k < cells.Count; k++)
            {
                double dx = (cells[k] % SIDE - meanX) * CELL, dy = (cells[k] / SIDE - meanY) * CELL;
                if (Math.Abs(_heights[cells[k]] - (meanZ + slopeX * dx + slopeY * dy)) > MAX_CUT) return false;
            }

            // 이랑은 배미가 긴 쪽을 따른다
            double angle = 0.5 * Math.Atan2(2.0 * xy, xx - yy);
            if (angle < 0.0) angle += Math.PI;
            floor.Direction = (byte)((int)Math.Round(angle / Math.PI * FarmPlot.DIRECTION_COUNT) % FarmPlot.DIRECTION_COUNT);
            return true;
        }

        /// <summary>같은 쓰임의 가장 가까운 씨앗. 없으면 -1. distance 는 간격을 1 로 친 거리의 제곱</summary>
        private int FindSeed(int cell, int kind, List<int>[] buckets, out float distance)
        {
            Rule rule = RULES[kind];
            int x = cell % SIDE, y = cell / SIDE, found = -1;
            float height = _smooth[cell];
            distance = float.MaxValue;
            for (int by = Math.Max(0, y / BUCKET - 1); by <= Math.Min(BUCKETS - 1, y / BUCKET + 1); by++)
                for (int bx = Math.Max(0, x / BUCKET - 1); bx <= Math.Min(BUCKETS - 1, x / BUCKET + 1); bx++)
                {
                    List<int> bucket = buckets[by * BUCKETS + bx];
                    for (int k = 0; k < bucket.Count; k++)
                    {
                        Seed seed = _seeds[bucket[k]];
                        if (seed.Kind != kind) continue;

                        float dx = (x - seed.X) * CELL, dy = (y - seed.Y) * CELL, dz = (height - seed.Height) / rule.Rise;
                        float u = Math.Abs(dx * seed.DirX + dy * seed.DirY) / rule.Along, v = Math.Abs(-dx * seed.DirY + dy * seed.DirX) / rule.Across;
                        u *= u;
                        v *= v;
                        float d = (float)Math.Sqrt(u * u + v * v) + dz * dz;      // 네 제곱의 합이라 배미가 네모에 가까워진다
                        if (d >= distance) continue;
                        distance = d;
                        found = bucket[k];
                    }
                }
            return found;
        }

        private static List<int>[] CreateBuckets()
        {
            List<int>[] buckets = new List<int>[BUCKETS * BUCKETS];
            for (int i = 0; i < buckets.Length; i++) buckets[i] = new List<int>();
            return buckets;
        }

        private static int GetBucket(int x, int y) => y / BUCKET * BUCKETS + x / BUCKET;

        private float GetSlope(int cell)
        {
            GetGradient(_smooth, cell, out float gx, out float gy);
            return (float)Math.Sqrt(gx * gx + gy * gy);
        }

        /// <summary>1 m 갈 때 오르는 높이</summary>
        private static void GetGradient(float[] heights, int cell, out float gx, out float gy)
        {
            int x = cell % SIDE, y = cell / SIDE;
            int x0 = Math.Max(0, x - 1), x1 = Math.Min(SIDE - 1, x + 1), y0 = Math.Max(0, y - 1), y1 = Math.Min(SIDE - 1, y + 1);
            gx = (heights[y * SIDE + x1] - heights[y * SIDE + x0]) / ((x1 - x0) * CELL);
            gy = (heights[y1 * SIDE + x] - heights[y0 * SIDE + x]) / ((y1 - y0) * CELL);
        }

        /// <summary>부드러운 무늬 (0 ~ 1)</summary>
        /// <param name="size">무늬 하나의 크기 (m)</param>
        private float GetNoise(int cell, float size, int salt)
        {
            float x = cell % SIDE * CELL / size, y = cell / SIDE * CELL / size;
            int ix = (int)x, iy = (int)y;
            float s = x - ix, t = y - iy;
            s = s * s * (3.0f - 2.0f * s);
            t = t * t * (3.0f - 2.0f * t);
            float low = Hash(ix, iy, salt) * (1.0f - s) + Hash(ix + 1, iy, salt) * s;
            float high = Hash(ix, iy + 1, salt) * (1.0f - s) + Hash(ix + 1, iy + 1, salt) * s;
            return low * (1.0f - t) + high * t;
        }

        private float Hash(int x, int y, int salt)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + (_noiseSeed + salt) * 1274126177);
                h = (h ^ (h >> 13)) * 1103515245u;
                return ((h ^ (h >> 16)) & 0xFFFFFF) / (float)0x1000000;
            }
        }

        /// <summary>좁은 틈을 없앤다. 한 변이 2 x reach + 1 칸보다 좁은 곳은 빠진다.</summary>
        private void Open(bool[] cells, int reach)
        {
            for (int i = 0; i < cells.Length; i++) _scratch[i] = cells[i] ? 1.0f : 0.0f;
            Blur(_scratch, reach, 1);
            float[] core = new float[cells.Length];
            for (int i = 0; i < cells.Length; i++) core[i] = _scratch[i] > 0.999f ? 1.0f : 0.0f;
            Blur(core, reach, 1);
            for (int i = 0; i < cells.Length; i++) cells[i] = cells[i] && core[i] > 1.0e-4f;
        }

        /// <summary>둘레 네모의 평균으로 바꾼다.</summary>
        /// <param name="reach">네모의 반지름 (칸)</param>
        /// <param name="times">되풀이하는 수</param>
        private static void Blur(float[] values, int reach, int times)
        {
            float[] line = new float[SIDE];
            for (int step = 0; step < times * 2; step++)
            {
                bool isRow = (step & 1) == 0;
                int stride = isRow ? 1 : SIDE, next = isRow ? SIDE : 1;
                for (int k = 0; k < SIDE; k++)
                {
                    int first = k * next;
                    for (int i = 0; i < SIDE; i++) line[i] = values[first + i * stride];
                    for (int i = 0; i < SIDE; i++)
                    {
                        double sum = 0.0;
                        int from = Math.Max(0, i - reach), to = Math.Min(SIDE - 1, i + reach);
                        for (int m = from; m <= to; m++) sum += line[m];
                        values[first + i * stride] = (float)(sum / (to - from + 1));
                    }
                }
            }
        }

        private double GetX(int cell) => _originX + (cell % SIDE + 0.5) * CELL;

        private double GetY(int cell) => _originY + (cell / SIDE + 0.5) * CELL;

        private static int ToCell(double world, double origin) => (int)Math.Floor((world - origin) / CELL);
    }
}