using System;
using System.Collections.Generic;

namespace KoreaVillage
{
    /// <summary>
    /// # 도성의 성벽 긋기 (CityWallTracer)
    /// 정해진 모양에서 시작해, 땅에 맞게 밖이나 안으로 밀어 가장 좋은 줄을 찾는다
    ///
    /// ## 마디
    /// 둘레에 마디 열한 개가 있다. 셋은 성문이고 나머지는 모퉁이이다
    /// - 마디마다 밖으로 미는 거리 일곱 가지와, 줄을 따라 옮기는 거리 세 가지를 살핀다
    /// - 성문의 마디는 `GATE_ARM` 씩 양쪽으로 곧다. 성문은 곧게 들어와야 세울 수 있다
    ///
    /// ## 고르는 방법
    /// 이웃한 두 마디의 자리마다 그 사이에 성벽을 놓는 비용을 매기고, 한 바퀴의 합이 가장 작은 것을 고른다
    /// | 것 | 비용 |
    /// |---|---|
    /// | 물, 논밭, 지은 것 | 지날 수 없다 |
    /// | 가파른 곳, 옆으로 비탈진 곳 | 비싸다 |
    /// | 길을 가로지르는 곳 | 비싸다. 성문의 자리이면 싸다 |
    /// | 둘레보다 높은 곳 (능선) | 싸다 |
    ///
    /// 고른 줄에 성벽을 놓을 수 없으면 그 구간을 막고(`Forbid`) 다시 고른다
    /// </summary>
    internal sealed class CityWallTracer
    {
        private const float GATE_ARM = 45.0f;           // 성문의 가운데에서 곧은 줄의 끝까지 (m)
        private const int OUTS = 7;                     // 밖으로 미는 거리의 수
        private const int SLIDES = 3;                   // 줄을 따라 옮기는 거리의 수
        private const int STATES = OUTS * SLIDES;       // 마디 하나의 자리의 수
        private const float STEP = 6.0f;                // 비용을 재는 간격 (m)
        private const float BLOCK_COST = 5000.0f;       // 지날 수 없는 곳의 비용 (1 m 마다). 한 번만 걸려도 `FORBID_COST` 를 넘는다
        private const float FORBID_COST = 20000.0f;     // 막은 구간의 비용
        private const float WAY_GATE = 160.0f;          // 원래 있던 길 위에 성문을 두면 깎아 주는 비용. 길을 가로지르는 비용보다 크다
        private const float BASTION_GAP = 62.0f;        // 치성 사이의 거리 (m)
        private const float MAX_BASTION_TURN = 40.0f;   // 치성을 세울 수 있는 꺾임 (도)

        /// <summary>마디 하나의 처음 자리</summary>
        private struct Anchor
        {
            public double U;            // 자리 (`CityPlan` 의 자리, m)
            public double V;            // 자리
            public double OutU;         // 밖의 방향
            public double OutV;         // 밖의 방향
            public bool IsGate;         // 성문인가
            public bool IsRear;         // 궁의 뒤인가. 안으로는 조금만 민다
        }

        private readonly CityTerrain _terrain;          // 땅
        private readonly CityPlan _plan;                // 계획
        private readonly Anchor[] _anchors;             // 마디
        private readonly float[][] _edges;              // 마디 i 의 자리 s 에서 다음 마디의 자리 t 까지의 비용 [i][s * STATES + t]
        private readonly float[][] _nodes;              // 마디 i 의 자리 s 의 비용
        private int[] _chosen;                          // 고른 자리

        /// <summary>
        /// 생성자
        /// </summary>
        public CityWallTracer(CityTerrain terrain, CityPlan plan)
        {
            _terrain = terrain;
            _plan = plan;
            _anchors = CreateAnchors(plan.Size);
            int count = _anchors.Length;
            _edges = new float[count][];
            _nodes = new float[count][];
            for (int i = 0; i < count; i++)
            {
                _nodes[i] = new float[STATES];
                for (int s = 0; s < STATES; s++) _nodes[i][s] = GetNodeCost(i, s);
            }
            for (int i = 0; i < count; i++)
            {
                int next = (i + 1) % count;
                _edges[i] = new float[STATES * STATES];
                for (int s = 0; s < STATES; s++)
                {
                    GetPosition(i, s, GATE_ARM, out double x0, out double y0);
                    for (int t = 0; t < STATES; t++)
                    {
                        GetPosition(next, t, -GATE_ARM, out double x1, out double y1);
                        _edges[i][s * STATES + t] = GetLineCost(x0, y0, x1, y1);
                    }
                }
            }
        }

        /// <summary>가장 좋은 줄을 골라 계획에 넣는다. 지날 수 없는 곳을 피할 수 없으면 false.</summary>
        /// <param name="cost">1 m 마다의 비용. 평평한 땅이 1 이다</param>
        public bool TryTrace(out float cost)
        {
            int count = _anchors.Length;
            float best = float.MaxValue;
            int[,] from = new int[count + 1, STATES];
            for (int first = 0; first < STATES; first++)
            {
                if (_nodes[0][first] >= best) continue;
                float[] sums = new float[STATES];
                for (int s = 0; s < STATES; s++) sums[s] = s == first ? 0.0f : float.MaxValue;
                for (int i = 0; i < count; i++)
                {
                    float[] next = new float[STATES];
                    int to = (i + 1) % count;
                    for (int t = 0; t < STATES; t++)
                    {
                        next[t] = float.MaxValue;
                        for (int s = 0; s < STATES; s++)
                        {
                            if (sums[s] == float.MaxValue) continue;
                            float sum = sums[s] + _edges[i][s * STATES + t] + _nodes[to][t];
                            if (sum >= next[t]) continue;
                            next[t] = sum;
                            from[i + 1, t] = s;
                        }
                    }
                    sums = next;
                }
                if (sums[first] >= best) continue;
                best = sums[first];
                _chosen = new int[count];
                for (int i = count, t = first; i > 0; i--)
                {
                    t = from[i, t];
                    _chosen[i - 1] = t;
                }
            }
            _plan.SetPoints(CreatePoints());
            cost = best / _plan.WallLength;
            return best < FORBID_COST;
        }

        /// <summary>고른 줄에서 그 점으로 오는 구간을 막는다. 다음 `TryTrace` 는 그곳을 피한다</summary>
        /// <param name="point">놓을 수 없던 구간의 끝의 번호. 첫 점으로 돌아와 닫는 구간이면 0</param>
        public void Forbid(int point)
        {
            int link = _plan.Points[point].Link;
            if (link < 0) _nodes[-1 - link][_chosen[-1 - link]] += FORBID_COST;
            else _edges[link][_chosen[link] * STATES + _chosen[(link + 1) % _anchors.Length]] += FORBID_COST;
        }

        /// <summary>앞 성문에서 시계 반대 방향으로 도는 마디들</summary>
        private static Anchor[] CreateAnchors(CitySize size)
        {
            const double D = 0.7071;
            double w = size.HalfWidth, f = size.Front, r = CityPlan.REAR;
            Anchor[] right =
            {
                new Anchor { U = w * 0.78, V = -f * 0.80, OutU = D, OutV = -D },
                new Anchor { U = w, V = -CityPlan.PLAZA, OutU = 1.0, IsGate = true },
                new Anchor { U = w * 0.97, V = r * 0.45, OutU = 1.0 },
                new Anchor { U = w * 0.84, V = r * 0.84, OutU = D, OutV = D },
                new Anchor { U = w * 0.38, V = r, OutV = 1.0, IsRear = true }
            };
            List<Anchor> anchors = new List<Anchor> { new Anchor { V = -f, OutV = -1.0, IsGate = true } };
            anchors.AddRange(right);
            for (int i = right.Length - 1; i >= 0; i--)
            {
                Anchor anchor = right[i];
                anchor.U = -anchor.U;
                anchor.OutU = -anchor.OutU;
                anchors.Add(anchor);
            }
            return anchors.ToArray();
        }

        /// <summary>마디의 자리 (월드). 성문이면 줄을 따라 along 만큼 간 곳이다</summary>
        private void GetPosition(int index, int state, float along, out double x, out double y)
        {
            Anchor anchor = _anchors[index];
            GetMove(anchor, state, out double push, out double slide);
            if (anchor.IsGate) slide += along;
            // 나아가는 방향은 밖의 방향에서 왼쪽으로 90도이다
            _plan.ToWorld(anchor.U + anchor.OutU * push - anchor.OutV * slide, anchor.V + anchor.OutV * push + anchor.OutU * slide, out x, out y);
        }

        private void GetMove(Anchor anchor, int state, out double push, out double slide)
        {
            const double MIN_REAR = 16.0;       // 궁의 뒤에서 안으로 미는 가장 먼 거리 (m)
            double reach = _plan.Size.HalfWidth * 0.2;
            push = (state % OUTS - OUTS / 2) / (double)(OUTS / 2) * reach;
            if (anchor.IsRear && push < 0.0) push *= MIN_REAR / reach;
            slide = (state / OUTS - SLIDES / 2) * reach * 0.6;
        }

        private float GetNodeCost(int index, int state)
        {
            Anchor anchor = _anchors[index];
            GetMove(anchor, state, out double push, out double slide);
            float cost = (float)(Math.Abs(push) + Math.Abs(slide)) * 0.25f;
            if (!anchor.IsGate) return cost;
            if (index == 0 && slide != 0.0) return FORBID_COST;      // 앞 성문은 궁의 축 위에 둔다

            GetPosition(index, state, -GATE_ARM, out double x0, out double y0);
            GetPosition(index, state, GATE_ARM, out double x1, out double y1);
            cost += GetLineCost(x0, y0, x1, y1);
            GetPosition(index, state, 0.0f, out double x, out double y);
            if (_terrain.IsWay(x, y)) cost -= WAY_GATE;

            // 성문의 터. 한 높이로 골라야 한다
            const int COLUMNS = 6, ROWS = 4;
            const float HALF_X = 19.2f, FRONT = 7.2f, BACK = 13.7f, MAX_CHANGE = 5.0f;     // 터의 크기와, 깎거나 돋우는 가장 큰 높이 (m)
            double alongX = (x1 - x0) / (GATE_ARM * 2.0), alongY = (y1 - y0) / (GATE_ARM * 2.0);
            float lowest = float.MaxValue, highest = float.MinValue, sum = 0.0f;
            for (int j = 0; j <= ROWS; j++)
                for (int i = 0; i <= COLUMNS; i++)
                {
                    double a = (i * 2.0 / COLUMNS - 1.0) * HALF_X, b = -FRONT + (FRONT + BACK) * j / ROWS;       // b 는 안쪽으로
                    double px = x + alongX * a - alongY * b, py = y + alongY * a + alongX * b;
                    if (_terrain.IsBlocked(px, py)) return FORBID_COST;
                    float height = _terrain.GetHeight(px, py);
                    lowest = Math.Min(lowest, height);
                    highest = Math.Max(highest, height);
                    sum += height;
                }
            float average = sum / ((COLUMNS + 1) * (ROWS + 1)), change = Math.Max(highest - average, average - lowest);
            return change > MAX_CHANGE || float.IsNaN(change) ? FORBID_COST : cost + change * 12.0f;
        }

        /// <summary>곧은 성벽 한 줄의 비용</summary>
        private float GetLineCost(double x0, double y0, double x1, double y1)
        {
            const float SIDE = 5.0f;            // 옆 비탈을 재는 거리 (m)
            const float RIDGE = 30.0f;          // 능선인지 보는 거리 (m)
            const float EASY = 0.25f;           // 이보다 완만하면 공짜이다
            const float STEEP = 0.65f;          // 이보다 가파르면 아주 비싸다. 윗길은 0.75 까지 오른다
            double length = Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
            if (length < RampartPlanner.MIN_LENGTH * 2.0f) return FORBID_COST;

            int steps = (int)Math.Ceiling(length / STEP);
            float distance = (float)(length / steps), cost = 0.0f, previous = float.NaN;
            double outX = (y1 - y0) / length, outY = -(x1 - x0) / length;
            for (int i = 0; i <= steps; i++)
            {
                double x = x0 + (x1 - x0) * i / steps, y = y0 + (y1 - y0) * i / steps;
                float height = _terrain.GetHeight(x, y);
                if (float.IsNaN(height) || _terrain.IsBlocked(x, y) || _terrain.IsBlocked(x + outX * SIDE, y + outY * SIDE) || _terrain.IsBlocked(x - outX * SIDE, y - outY * SIDE))
                {
                    cost += BLOCK_COST * distance;
                    previous = float.NaN;
                    continue;
                }
                float cross = Math.Abs(_terrain.GetHeight(x + outX * SIDE, y + outY * SIDE) - _terrain.GetHeight(x - outX * SIDE, y - outY * SIDE)) / (SIDE * 2.0f);
                float along = float.IsNaN(previous) ? 0.0f : Math.Abs(height - previous) / distance;
                float rise = height - (_terrain.GetHeight(x + outX * RIDGE, y + outY * RIDGE) + _terrain.GetHeight(x - outX * RIDGE, y - outY * RIDGE)) * 0.5f;
                float rate = 1.0f + Math.Max(0.0f, along - EASY) * 3.0f + Math.Max(0.0f, cross - EASY) * 3.0f + (along > STEEP ? 4.0f : 0.0f) + (cross > STEEP ? 3.0f : 0.0f);
                if (_terrain.IsWay(x, y)) rate += 8.0f;
                if (!float.IsNaN(rise)) rate -= Math.Max(-4.0f, Math.Min(4.0f, rise)) * 0.06f;
                cost += rate * distance;
                previous = height;
            }
            return cost;
        }

        /// <summary>고른 마디를 잇고 사이에 치성과 계단을 둔다.</summary>
        private List<CityWallPoint> CreatePoints()
        {
            List<CityWallPoint> points = new List<CityWallPoint>();
            int count = _anchors.Length;
            for (int i = 0; i < count; i++)
            {
                GetPosition(i, _chosen[i], -GATE_ARM, out double x, out double y);
                points.Add(new CityWallPoint { X = x, Y = y, Link = (i + count - 1) % count });
                if (_anchors[i].IsGate)
                {
                    GetPosition(i, _chosen[i], 0.0f, out x, out y);
                    points.Add(new CityWallPoint { X = x, Y = y, Kind = RampartPointKind.Gate, Link = -1 - i });
                    GetPosition(i, _chosen[i], GATE_ARM, out x, out y);
                    points.Add(new CityWallPoint { X = x, Y = y, Link = -1 - i });
                }

                GetPosition((i + 1) % count, _chosen[(i + 1) % count], -GATE_ARM, out double nextX, out double nextY);
                double length = Math.Sqrt((nextX - x) * (nextX - x) + (nextY - y) * (nextY - y));
                int parts = Math.Max(1, (int)Math.Round(length / BASTION_GAP));
                bool isBack = _anchors[i].IsRear && _anchors[(i + 1) % count].IsRear;
                if (isBack) parts = Math.Max(2, parts);
                for (int k = 1; k < parts; k++)
                    points.Add(new CityWallPoint
                    {
                        X = x + (nextX - x) * k / parts, Y = y + (nextY - y) * k / parts, Link = i,
                        Kind = isBack && k == parts / 2 ? RampartPointKind.Stairs : RampartPointKind.Bastion
                    });
            }

            // 완만하게 꺾인 점에는 치성을 둔다
            for (int i = 0; i < points.Count; i++)
            {
                CityWallPoint point = points[i], before = points[(i + points.Count - 1) % points.Count], after = points[(i + 1) % points.Count];
                if (point.Kind != RampartPointKind.Corner) continue;
                double turn = Math.Atan2(after.Y - point.Y, after.X - point.X) - Math.Atan2(point.Y - before.Y, point.X - before.X);
                if (Math.Abs(Math.IEEERemainder(turn, Math.PI * 2.0)) * 180.0 / Math.PI > MAX_BASTION_TURN) continue;
                point.Kind = RampartPointKind.Bastion;
                points[i] = point;
            }
            return points;
        }
    }
}
