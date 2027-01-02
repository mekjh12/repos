using System;
using System.Collections.Generic;

namespace Landscape
{
    /// <summary>
    /// # 거리 그림에서 길의 선을 되살리기 (RoadVectorizer)
    /// 원래 길은 선이 아니라 "길 가운데까지의 거리" 그림이다. 거리가 0 인 줄을 찾아 선으로 바꾼다
    ///
    /// ## 순서
    /// 1. 가운데에서 `LINE_REACH` 안인 칸을 모아 한 칸 굵기로 깎는다
    /// 2. 칸을 이어 갈림목에서 갈림목까지의 선으로 나눈다. 깎다 생긴 짧은 가시는 지우고, 붙은 갈림목은 하나로 합친다
    /// 3. 양옆의 거리를 견주어 선을 길의 한가운데로 옮기고, 조금 매끈하게 한다
    ///
    /// > 거리 그림을 정확한 선에서 쟀든 격자에 그린 선에서 쟀든 된다
    /// ! `LINE_REACH` 의 두 배보다 가까이 나란한 두 길은 하나로 본다
    /// </summary>
    public static class RoadVectorizer
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const float LINE_REACH = 1.5f;      // 길의 가운데에서 이만큼까지를 선으로 본다 (m)
        private const double JOIN_LENGTH = 6.0;     // 이보다 짧은 선으로 이어진 두 갈림목은 하나로 합친다 (m)
        private const double SPUR_LENGTH = 5.0;     // 갈림목에서 나와 이보다 짧게 끝나는 선은 지운다 (m)
        private const double SIDE_REACH = 4.0;      // 한가운데를 찾으려고 양옆으로 재는 거리 (m)
        private const double SIDE_ERROR = 1.6;      // 양옆 거리의 합이 이만큼 넘게 다르면 다른 길이 섞인 것으로 본다 (m)
        private const double NODE_CLEAR = 7.0;      // 갈림목에서 이 안의 점은 버리고 곧게 잇는다 (m)
        private const double POINT_GAP = 4.0;       // 돌려주는 점의 간격 (m)
        private const int SMOOTH_COUNT = 4;         // 매끈하게 하는 횟수
        private static readonly int[] DX = { 1, 1, 0, -1, -1, -1, 0, 1 };   // 이웃 여덟 칸의 X (짝수 번째가 상하좌우)
        private static readonly int[] DY = { 0, 1, 1, 1, 0, -1, -1, -1 };   // 이웃 여덟 칸의 Y

        // ── 구조체 ───────────────────────────────────────────────────

        /// <summary>갈림목에서 갈림목까지의 선</summary>
        private sealed class Edge
        {
            public int From;                    // 시작 갈림목
            public int To;                      // 끝 갈림목
            public List<RoadPoint> Points;      // 점 (칸 단위). 양 끝은 갈림목의 자리
            public bool IsDead;                 // 지웠거나 다른 선에 이어 붙였는가
        }

        // ── 공개함수 ─────────────────────────────────────────────────

        /// <summary>갈림목(또는 끝)에서 갈림목까지의 선을 모두 찾는다.</summary>
        /// <param name="distances">길 가운데까지의 거리 (m), side x side</param>
        /// <param name="side">한 변의 칸 수</param>
        /// <param name="originX">첫 칸의 월드 X</param>
        /// <param name="originY">첫 칸의 월드 Y</param>
        /// <param name="step">칸의 간격 (m)</param>
        public static List<RoadPoint[]> Trace(float[] distances, int side, double originX, double originY, double step)
        {
            byte[] cells = new byte[side * side];
            List<int> line = new List<int>();
            for (int y = 1; y < side - 1; y++)
                for (int x = 1; x < side - 1; x++)
                {
                    int at = y * side + x;
                    if (distances[at] >= LINE_REACH) continue;
                    cells[at] = 1;
                    line.Add(at);
                }
            List<RoadPoint[]> result = new List<RoadPoint[]>();
            if (line.Count == 0) return result;

            Thin(cells, side, line);
            List<RoadPoint> nodes = new List<RoadPoint>();
            List<Edge> edges = Link(cells, side, line, nodes);
            Simplify(edges, nodes, side, step);

            foreach (Edge edge in edges)
                if (!edge.IsDead) Refine(edge.Points, distances, side, step);
            SettleNodes(edges, nodes, step);
            foreach (Edge edge in edges)
            {
                if (edge.IsDead) continue;
                RoadPoint[] points = Finish(edge, step, originX, originY);
                if (points.Length >= 2) result.Add(points);
            }
            return result;
        }

        // ── 정적함수 ─────────────────────────────────────────────────

        /// <summary>한 칸 굵기가 될 때까지 가장자리를 깎는다 (Zhang-Suen). 이어진 것은 끊지 않는다</summary>
        private static void Thin(byte[] cells, int side, List<int> line)
        {
            List<int> gone = new List<int>();
            bool isChanged = true;
            while (isChanged)
            {
                isChanged = false;
                for (int pass = 0; pass < 2; pass++)
                {
                    gone.Clear();
                    foreach (int at in line)
                    {
                        // p[0] = 오른쪽부터 시계 반대 방향
                        int count = 0, turns = 0, bits = 0;
                        for (int k = 0; k < 8; k++)
                            if (cells[at + DY[k] * side + DX[k]] != 0) { bits |= 1 << k; count++; }
                        if (count < 2 || count > 6) continue;
                        for (int k = 0; k < 8; k++)
                            if ((bits >> k & 1) == 0 && (bits >> ((k + 1) & 7) & 1) != 0) turns++;
                        if (turns != 1) continue;

                        bool right = (bits & 1) != 0, up = (bits & 4) != 0, left = (bits & 16) != 0, down = (bits & 64) != 0;
                        bool isKept = pass == 0 ? (up && right && down) || (right && down && left) : (up && right && left) || (up && down && left);
                        if (!isKept) gone.Add(at);
                    }
                    foreach (int at in gone) cells[at] = 0;
                    if (gone.Count == 0) continue;
                    isChanged = true;
                    line.RemoveAll(at => cells[at] == 0);
                }
            }
        }

        /// <summary>그 쪽의 이웃과 이어져 있는가. 상하좌우로 돌아갈 수 있으면 대각선으로는 잇지 않는다</summary>
        private static bool IsLinked(byte[] cells, int side, int at, int k)
        {
            if (cells[at + DY[k] * side + DX[k]] == 0) return false;
            return (k & 1) == 0 || (cells[at + DX[k]] == 0 && cells[at + DY[k] * side] == 0);
        }

        /// <summary>칸을 이어 선으로 나눈다. 이웃이 둘이 아닌 칸이 갈림목이나 끝이다</summary>
        private static List<Edge> Link(byte[] cells, int side, List<int> line, List<RoadPoint> nodes)
        {
            Dictionary<int, int> nodeOf = new Dictionary<int, int>();
            foreach (int at in line)
            {
                int degree = 0;
                for (int k = 0; k < 8; k++) if (IsLinked(cells, side, at, k)) degree++;
                if (degree == 2 || degree == 0) continue;
                nodeOf.Add(at, nodes.Count);
                nodes.Add(new RoadPoint(at % side, at / side));
            }

            List<Edge> edges = new List<Edge>();
            HashSet<long> used = new HashSet<long>();       // 지나간 이음 (칸 x 8 + 방향)
            HashSet<int> visited = new HashSet<int>();      // 선의 가운데로 쓴 칸
            List<int> starts = new List<int>(nodeOf.Keys);
            for (int pass = 0; pass < 2; pass++)
            {
                foreach (int start in starts)
                {
                    if (pass == 1)
                    {
                        // 갈림목이 없는 고리. 아무 칸이나 끊는다
                        if (visited.Contains(start) || nodeOf.ContainsKey(start)) continue;
                        bool isAlone = true;
                        for (int k = 0; k < 8; k++) if (IsLinked(cells, side, start, k)) isAlone = false;
                        if (isAlone) continue;
                        nodeOf.Add(start, nodes.Count);
                        nodes.Add(new RoadPoint(start % side, start / side));
                    }
                    for (int first = 0; first < 8; first++)
                    {
                        if (!IsLinked(cells, side, start, first) || !used.Add(start * 8L + first)) continue;

                        Edge edge = new Edge { From = nodeOf[start], Points = new List<RoadPoint> { new RoadPoint(start % side, start / side) } };
                        int at = start, k = first;
                        while (true)
                        {
                            at += DY[k] * side + DX[k];
                            edge.Points.Add(new RoadPoint(at % side, at / side));
                            int back = (k + 4) & 7;
                            used.Add(at * 8L + back);
                            if (nodeOf.TryGetValue(at, out int node))
                            {
                                edge.To = node;
                                break;
                            }
                            visited.Add(at);
                            for (k = 0; k < 8; k++) if (k != back && IsLinked(cells, side, at, k)) break;
                            used.Add(at * 8L + k);
                        }
                        edges.Add(edge);
                    }
                }
                starts = line;
            }
            return edges;
        }

        /// <summary>붙은 갈림목을 합치고, 가시를 지우고, 갈라지지 않는 자리에서 선을 잇는다.</summary>
        private static void Simplify(List<Edge> edges, List<RoadPoint> nodes, int side, double step)
        {
            int[] degree = CountDegrees(edges, nodes.Count);
            int[] parent = new int[nodes.Count];
            for (int i = 0; i < parent.Length; i++) parent[i] = i;
            foreach (Edge edge in edges)
            {
                if (degree[edge.From] < 3 || degree[edge.To] < 3 || GetLength(edge.Points) * step >= JOIN_LENGTH) continue;
                edge.IsDead = true;
                parent[FindRoot(parent, edge.From)] = FindRoot(parent, edge.To);
            }

            double[] sumX = new double[nodes.Count], sumY = new double[nodes.Count];
            int[] count = new int[nodes.Count];
            for (int i = 0; i < nodes.Count; i++)
            {
                int root = FindRoot(parent, i);
                sumX[root] += nodes[i].X;
                sumY[root] += nodes[i].Y;
                count[root]++;
            }
            for (int i = 0; i < nodes.Count; i++) if (count[i] > 0) nodes[i] = new RoadPoint(sumX[i] / count[i], sumY[i] / count[i]);
            foreach (Edge edge in edges)
            {
                edge.From = FindRoot(parent, edge.From);
                edge.To = FindRoot(parent, edge.To);
                edge.Points[0] = nodes[edge.From];
                edge.Points[edge.Points.Count - 1] = nodes[edge.To];
            }

            degree = CountDegrees(edges, nodes.Count);
            foreach (Edge edge in edges)
            {
                if (edge.IsDead || degree[edge.From] + degree[edge.To] < 4 || (degree[edge.From] > 1 && degree[edge.To] > 1)) continue;
                RoadPoint tip = nodes[degree[edge.From] == 1 ? edge.From : edge.To];
                bool isCut = tip.X < 3 || tip.Y < 3 || tip.X > side - 4 || tip.Y > side - 4;      // 살피는 네모의 끝에서 잘린 것
                if (!isCut && GetLength(edge.Points) * step < SPUR_LENGTH) edge.IsDead = true;
            }

            // 가시가 없어져 둘만 남은 갈림목은 갈림목이 아니다
            List<Edge>[] touching = new List<Edge>[nodes.Count];
            foreach (Edge edge in edges)
            {
                if (edge.IsDead) continue;
                (touching[edge.From] ?? (touching[edge.From] = new List<Edge>())).Add(edge);
                (touching[edge.To] ?? (touching[edge.To] = new List<Edge>())).Add(edge);
            }
            for (int node = 0; node < nodes.Count; node++)
            {
                List<Edge> pair = touching[node];
                if (pair == null || pair.Count != 2 || pair[0] == pair[1]) continue;

                Edge a = pair[0], b = pair[1];
                if (a.To != node) Reverse(a);
                if (b.From != node) Reverse(b);
                for (int i = 1; i < b.Points.Count; i++) a.Points.Add(b.Points[i]);
                a.To = b.To;
                b.IsDead = true;
                List<Edge> far = touching[b.To];
                far[far.IndexOf(b)] = a;
            }
        }

        /// <summary>양옆의 거리를 견주어 점을 길의 한가운데로 옮긴다. 다른 길이 섞인 곳은 앞뒤의 점을 따른다</summary>
        private static void Refine(List<RoadPoint> points, float[] distances, int side, double step)
        {
            int count = points.Count;
            if (count < 4) return;

            double reach = SIDE_REACH / step;
            RoadPoint[] normals = new RoadPoint[count];
            double[] offsets = new double[count];
            for (int i = 0; i < count; i++)
            {
                RoadPoint a = points[Math.Max(0, i - 3)], b = points[Math.Min(count - 1, i + 3)];
                double dx = b.X - a.X, dy = b.Y - a.Y, length = Math.Sqrt(dx * dx + dy * dy);
                offsets[i] = double.NaN;
                if (length < 1.0e-6) continue;
                normals[i] = new RoadPoint(-dy / length, dx / length);
                double left = Sample(distances, side, points[i].X + normals[i].X * reach, points[i].Y + normals[i].Y * reach);
                double right = Sample(distances, side, points[i].X - normals[i].X * reach, points[i].Y - normals[i].Y * reach);
                if (Math.Abs(left + right - 2.0 * SIDE_REACH) > SIDE_ERROR) continue;
                offsets[i] = Math.Max(-1.0, Math.Min(1.0, (right - left) * 0.5 / step));
            }

            int last = -1;
            for (int i = 0; i <= count; i++)
            {
                if (i < count && double.IsNaN(offsets[i])) continue;
                double from = last >= 0 ? offsets[last] : i < count ? offsets[i] : 0.0, to = i < count ? offsets[i] : from;
                for (int k = last + 1; k < i; k++) offsets[k] = from + (to - from) * (k - last) / (i - last);
                last = i;
            }
            for (int i = 0; i < count; i++) points[i] = new RoadPoint(points[i].X + normals[i].X * offsets[i], points[i].Y + normals[i].Y * offsets[i]);
        }

        /// <summary>갈림목을, 곧게 지나가는 두 선을 잇는 줄 위로 옮긴다. 큰길이 샛길 앞에서 꺾이지 않게 한다</summary>
        private static void SettleNodes(List<Edge> edges, List<RoadPoint> nodes, double step)
        {
            List<RoadPoint>[] arms = new List<RoadPoint>[nodes.Count];       // 갈림목에서 나가는 선마다 조금 떨어진 점
            foreach (Edge edge in edges)
            {
                if (edge.IsDead) continue;
                (arms[edge.From] ?? (arms[edge.From] = new List<RoadPoint>())).Add(GetPointAt(edge.Points, NODE_CLEAR / step, false));
                (arms[edge.To] ?? (arms[edge.To] = new List<RoadPoint>())).Add(GetPointAt(edge.Points, NODE_CLEAR / step, true));
            }
            for (int node = 0; node < nodes.Count; node++)
            {
                List<RoadPoint> arm = arms[node];
                if (arm == null || arm.Count < 3) continue;

                double best = -0.8;      // 이보다 곧은 짝 (두 방향의 코사인)
                RoadPoint center = nodes[node], settled = center;
                for (int i = 0; i < arm.Count; i++)
                    for (int k = i + 1; k < arm.Count; k++)
                    {
                        double ax = arm[i].X - center.X, ay = arm[i].Y - center.Y, bx = arm[k].X - center.X, by = arm[k].Y - center.Y;
                        double size = Math.Sqrt((ax * ax + ay * ay) * (bx * bx + by * by));
                        if (size < 1.0e-6 || (ax * bx + ay * by) / size >= best) continue;
                        best = (ax * bx + ay * by) / size;
                        double dx = bx - ax, dy = by - ay, t = -(ax * dx + ay * dy) / (dx * dx + dy * dy);
                        settled = new RoadPoint(arm[i].X + dx * t, arm[i].Y + dy * t);
                    }
                nodes[node] = settled;
            }

            int[] degree = CountDegrees(edges, nodes.Count);
            foreach (Edge edge in edges)
            {
                if (edge.IsDead) continue;
                double length = GetLength(edge.Points) * step;
                bool isStart = degree[edge.From] >= 3, isEnd = degree[edge.To] >= 3;
                if (length > NODE_CLEAR * 3.0)
                {
                    // 갈림목 가까이는 다른 길의 거리가 섞여 비뚤다
                    double at = 0.0;
                    List<RoadPoint> kept = new List<RoadPoint> { edge.Points[0] };
                    for (int i = 1; i < edge.Points.Count - 1; i++)
                    {
                        at += GetGap(edge.Points[i - 1], edge.Points[i]) * step;
                        if ((!isStart || at > NODE_CLEAR) && (!isEnd || at < length - NODE_CLEAR)) kept.Add(edge.Points[i]);
                    }
                    kept.Add(edge.Points[edge.Points.Count - 1]);
                    edge.Points = kept;
                }
                if (isStart) edge.Points[0] = nodes[edge.From];
                if (isEnd) edge.Points[edge.Points.Count - 1] = nodes[edge.To];
            }
        }

        /// <summary>매끈하게 하고, 고른 간격의 월드 좌표로 바꾼다.</summary>
        private static RoadPoint[] Finish(Edge edge, double step, double originX, double originY)
        {
            List<RoadPoint> points = Resample(edge.Points, 2.0 / step);
            RoadPoint[] next = new RoadPoint[points.Count];
            for (int pass = 0; pass < SMOOTH_COUNT; pass++)
            {
                for (int i = 1; i < points.Count - 1; i++)
                    next[i] = new RoadPoint((points[i - 1].X + 2.0 * points[i].X + points[i + 1].X) * 0.25, (points[i - 1].Y + 2.0 * points[i].Y + points[i + 1].Y) * 0.25);
                for (int i = 1; i < points.Count - 1; i++) points[i] = next[i];
            }
            points = Resample(points, POINT_GAP / step);
            RoadPoint[] result = new RoadPoint[points.Count];
            for (int i = 0; i < result.Length; i++) result[i] = new RoadPoint(originX + points[i].X * step, originY + points[i].Y * step);
            return result;
        }

        /// <summary>선을 따라 고른 간격의 점으로 바꾼다. 양 끝은 그대로 둔다</summary>
        private static List<RoadPoint> Resample(List<RoadPoint> points, double gap)
        {
            double length = GetLength(points);
            int count = Math.Max(1, (int)Math.Round(length / gap));
            List<RoadPoint> result = new List<RoadPoint>(count + 1) { points[0] };
            double at = 0.0;
            int next = 1;
            for (int i = 1; i < points.Count; i++)
            {
                double size = GetGap(points[i - 1], points[i]);
                while (next < count && length * next / count <= at + size)
                {
                    double t = size > 0.0 ? (length * next / count - at) / size : 0.0;
                    result.Add(new RoadPoint(points[i - 1].X + (points[i].X - points[i - 1].X) * t, points[i - 1].Y + (points[i].Y - points[i - 1].Y) * t));
                    next++;
                }
                at += size;
            }
            result.Add(points[points.Count - 1]);
            return result;
        }

        /// <summary>선의 한쪽 끝에서 reach 만큼 간 점</summary>
        private static RoadPoint GetPointAt(List<RoadPoint> points, double reach, bool isFromEnd)
        {
            double at = 0.0;
            for (int i = 1; i < points.Count; i++)
            {
                int a = isFromEnd ? points.Count - i : i - 1, b = isFromEnd ? a - 1 : i;
                at += GetGap(points[a], points[b]);
                if (at >= reach) return points[b];
            }
            return points[isFromEnd ? 0 : points.Count - 1];
        }

        private static double Sample(float[] distances, int side, double x, double y)
        {
            int ix = Math.Max(0, Math.Min(side - 2, (int)x)), iy = Math.Max(0, Math.Min(side - 2, (int)y));
            double s = Math.Max(0.0, Math.Min(1.0, x - ix)), t = Math.Max(0.0, Math.Min(1.0, y - iy));
            int at = iy * side + ix;
            return (distances[at] * (1.0 - s) + distances[at + 1] * s) * (1.0 - t) + (distances[at + side] * (1.0 - s) + distances[at + side + 1] * s) * t;
        }

        private static int[] CountDegrees(List<Edge> edges, int count)
        {
            int[] degree = new int[count];
            foreach (Edge edge in edges)
            {
                if (edge.IsDead) continue;
                degree[edge.From]++;
                degree[edge.To]++;
            }
            return degree;
        }

        private static int FindRoot(int[] parent, int i)
        {
            while (parent[i] != i) i = parent[i] = parent[parent[i]];
            return i;
        }

        private static void Reverse(Edge edge)
        {
            edge.Points.Reverse();
            int from = edge.From;
            edge.From = edge.To;
            edge.To = from;
        }

        private static double GetLength(List<RoadPoint> points)
        {
            double length = 0.0;
            for (int i = 1; i < points.Count; i++) length += GetGap(points[i - 1], points[i]);
            return length;
        }

        private static double GetGap(RoadPoint a, RoadPoint b)
        {
            return Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
        }
    }
}
