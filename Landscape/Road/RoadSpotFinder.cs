using System;
using System.Collections.Generic;

namespace Landscape
{
    /// <summary>길이 갈라지는 곳</summary>
    public sealed class RoadJunction
    {
        public double X;            // 가운데 X (월드)
        public double Y;            // 가운데 Y
        public double[] Angles;     // 뻗어 나가는 길의 방향 (라디안, 작은 것부터)
    }

    /// <summary>길이 넘는 고갯마루</summary>
    public sealed class RoadPass
    {
        public double X;            // 길의 가운데 X (월드)
        public double Y;            // 길의 가운데 Y
        public double DirX;         // 길이 나아가는 쪽 X (길이 1)
        public double DirY;         // 길이 나아가는 쪽 Y
        public float Half;          // 길의 폭의 절반 (m)
    }

    /// <summary>
    /// # 길에서 눈에 띄는 곳 찾기 (RoadSpotFinder)
    /// 길의 토막만 보고 갈림목과 고갯마루를 고른다
    ///
    /// | 것 | 고르는 법 |
    /// |---|---|
    /// | 갈림목 | 길의 끝이나 마디를 둘레 `RING` 의 원으로 잘라, 길이 세 갈래 이상 나가고 그 가운데 둘 이상이 큰길이다 |
    /// | 고갯마루 | 길을 따라 앞뒤 `PASS_REACH` 안에서 가장 높고, 양쪽으로 `PASS_DROP` 넘게 내려간다 |
    ///
    /// - 가까운 것끼리는 하나만 남긴다. 자리로 정한 차례를 쓰므로 어느 존에서 보아도 같은 것이 남는다
    /// > 상태가 없다. 어느 스레드에서나 부를 수 있다
    /// </summary>
    public static class RoadSpotFinder
    {
        // ── 상수 ─────────────────────────────────────────────────────
        public const double REACH = 320.0;              // 존 밖으로 이만큼의 길까지 보아야 존 안의 것이 바르게 정해진다 (m)
        private const double RING = 16.0;               // 갈래를 세는 원의 반지름 (m)
        private const double MERGE_ANGLE = 0.6;         // 이보다 가까운 두 갈래는 하나로 본다 (라디안)
        private const double JUNCTION_GAP = 150.0;      // 갈림목 사이의 최소 거리 (m)
        private const double PASS_REACH = 150.0;        // 고갯마루인지 살피는 거리 (m)
        private const float PASS_DROP = 8.0f;          // 고갯마루에서 양쪽으로 내려가는 높이 (m)
        private const double PASS_GAP = 200.0;          // 고갯마루 사이의 최소 거리 (m)
        private const double PASS_STEP = 8.0;           // 길을 따라 높이를 재는 간격 (m)
        private const double NODE = 0.5;                // 마디가 같은지 보는 간격 (m)

        // ── 정적함수 ─────────────────────────────────────────────────
        /// <summary>갈림목을 모은다</summary>
        /// <param name="segments">둘레의 길 (`RoadLayer.TryCollect`)</param>
        /// <param name="output">비우고 채운다</param>
        public static void FindJunctions(IReadOnlyList<RoadSegment> segments, List<RoadJunction> output)
        {
            output.Clear();
            List<RoadJunction> found = new List<RoadJunction>();
            foreach (RoadPoint point in CollectNodes(segments))
            {
                double[] angles = FindBranches(segments, point.X, point.Y);
                if (angles != null) found.Add(new RoadJunction { X = point.X, Y = point.Y, Angles = angles });
            }
            foreach (RoadJunction junction in found)
                if (!found.Exists(other => other != junction && IsBefore(other.X, other.Y, junction.X, junction.Y, JUNCTION_GAP))) output.Add(junction);
        }

        /// <summary>고갯마루를 모은다</summary>
        /// <param name="segments">둘레의 길. 같은 길의 토막은 잇달아 있어야 한다</param>
        /// <param name="sampleHeight">땅의 높이. 모르면 null</param>
        /// <param name="output">비우고 채운다</param>
        public static void FindPasses(IReadOnlyList<RoadSegment> segments, Func<float, float, float?> sampleHeight, List<RoadPass> output)
        {
            output.Clear();
            List<RoadPass> found = new List<RoadPass>();
            for (int first = 0; first < segments.Count;)
            {
                int end = first + 1;
                while (end < segments.Count && segments[end].Road == segments[first].Road && Math.Abs(segments[end].X0 - segments[end - 1].X1) < 0.01 && Math.Abs(segments[end].Y0 - segments[end - 1].Y1) < 0.01) end++;
                FindPasses(segments, first, end, sampleHeight, found);
                first = end;
            }
            foreach (RoadPass pass in found)
                if (!found.Exists(other => other != pass && IsBefore(other.X, other.Y, pass.X, pass.Y, PASS_GAP))) output.Add(pass);
        }

        /// <summary>가장 가까운 길가까지의 거리 (m). 길 위는 음수. 길이 없으면 아주 큰 값</summary>
        /// <param name="skip">보지 않을 길의 번호. 음수이면 모두 본다</param>
        public static double GetEdge(IReadOnlyList<RoadSegment> segments, double x, double y, int skip = -1)
        {
            double nearest = double.MaxValue;
            for (int i = 0; i < segments.Count; i++)
            {
                RoadSegment segment = segments[i];
                if (segment.Road == skip) continue;

                // 멀리 있는 토막은 네모로 먼저 거른다
                double reach = nearest + segment.Half;
                if (x < Math.Min(segment.X0, segment.X1) - reach || x > Math.Max(segment.X0, segment.X1) + reach) continue;
                if (y < Math.Min(segment.Y0, segment.Y1) - reach || y > Math.Max(segment.Y0, segment.Y1) + reach) continue;
                nearest = Math.Min(nearest, segment.GetDistance(x, y) - segment.Half);
            }
            return nearest;
        }

        /// <summary>갈림목일 수 있는 자리: 놓은 길의 끝, 원래 길이 끝나거나 셋 이상 만나는 마디</summary>
        private static List<RoadPoint> CollectNodes(IReadOnlyList<RoadSegment> segments)
        {
            List<RoadPoint> nodes = new List<RoadPoint>();
            Dictionary<(long, long), int> counts = new Dictionary<(long, long), int>();
            Dictionary<(long, long), RoadPoint> points = new Dictionary<(long, long), RoadPoint>();
            for (int i = 0; i < segments.Count; i++)
            {
                RoadSegment segment = segments[i];
                if (segment.Road != 0)
                {
                    if (segment.IsHead) nodes.Add(new RoadPoint(segment.X0, segment.Y0));
                    if (segment.IsTail) nodes.Add(new RoadPoint(segment.X1, segment.Y1));
                    continue;
                }
                for (int k = 0; k < 2; k++)
                {
                    RoadPoint point = k == 0 ? new RoadPoint(segment.X0, segment.Y0) : new RoadPoint(segment.X1, segment.Y1);
                    (long, long) key = ((long)Math.Round(point.X / NODE), (long)Math.Round(point.Y / NODE));
                    counts.TryGetValue(key, out int count);
                    counts[key] = count + 1;
                    points[key] = point;
                }
            }
            foreach (KeyValuePair<(long, long), int> pair in counts)
                if (pair.Value != 2) nodes.Add(points[pair.Key]);
            return nodes;
        }

        /// <summary>둘레의 원을 지나는 길의 방향. 갈림목이 아니면 null</summary>
        private static double[] FindBranches(IReadOnlyList<RoadSegment> segments, double x, double y)
        {
            List<(double angle, bool isMain)> crossings = new List<(double angle, bool isMain)>();
            for (int i = 0; i < segments.Count; i++)
            {
                RoadSegment segment = segments[i];
                double d0 = GetGap(segment.X0, segment.Y0, x, y), d1 = GetGap(segment.X1, segment.Y1, x, y);
                if ((d0 < RING) == (d1 < RING)) continue;

                double t = (RING - d0) / (d1 - d0), px = segment.X0 + (segment.X1 - segment.X0) * t, py = segment.Y0 + (segment.Y1 - segment.Y0) * t;
                crossings.Add((Math.Atan2(py - y, px - x), segment.Kind == RoadKind.Highway || segment.Kind == RoadKind.Great || segment.Kind == RoadKind.Stone));
            }
            if (crossings.Count < 3) return null;
            crossings.Sort((a, b) => a.angle.CompareTo(b.angle));

            List<double> angles = new List<double>();
            List<bool> mains = new List<bool>();
            foreach ((double angle, bool isMain) in crossings)
            {
                int same = angles.FindIndex(known => Math.Abs(Math.IEEERemainder(known - angle, Math.PI * 2.0)) < MERGE_ANGLE);
                if (same >= 0) mains[same] |= isMain;
                else
                {
                    angles.Add(angle);
                    mains.Add(isMain);
                }
            }
            return angles.Count >= 3 && mains.FindAll(isMain => isMain).Count >= 2 ? angles.ToArray() : null;
        }

        /// <summary>이어진 길 한 줄의 고갯마루를 더한다.</summary>
        private static void FindPasses(IReadOnlyList<RoadSegment> segments, int first, int end, Func<float, float, float?> sampleHeight, List<RoadPass> output)
        {
            List<RoadPass> stations = new List<RoadPass>();
            List<float> heights = new List<float>();
            double next = 0.0, walked = 0.0;
            for (int i = first; i < end; i++)
            {
                RoadSegment segment = segments[i];
                double dx = segment.X1 - segment.X0, dy = segment.Y1 - segment.Y0, length = Math.Sqrt(dx * dx + dy * dy);
                if (length < 1.0e-6) continue;
                for (; next <= walked + length; next += PASS_STEP)
                {
                    double t = (next - walked) / length, x = segment.X0 + dx * t, y = segment.Y0 + dy * t;
                    stations.Add(new RoadPass { X = x, Y = y, DirX = dx / length, DirY = dy / length, Half = segment.Half });
                    heights.Add(sampleHeight((float)x, (float)y) ?? float.NaN);
                }
                walked += length;
            }

            int reach = (int)(PASS_REACH / PASS_STEP);
            for (int i = 1; i < stations.Count - 1; i++)
                if (!float.IsNaN(heights[i]) && IsPassSide(heights, i, -1, reach) && IsPassSide(heights, i, 1, reach)) output.Add(stations[i]);
        }

        /// <summary>한쪽으로 가면서 더 높은 곳이 없고 충분히 내려가는가</summary>
        private static bool IsPassSide(List<float> heights, int at, int step, int reach)
        {
            float lowest = heights[at];
            for (int k = 1; k <= reach; k++)
            {
                int i = at + step * k;
                if (i < 0 || i >= heights.Count || float.IsNaN(heights[i])) break;
                if (heights[i] > heights[at] || (step < 0 && heights[i] == heights[at])) return false;
                lowest = Math.Min(lowest, heights[i]);
            }
            return heights[at] - lowest >= PASS_DROP;
        }

        /// <summary>gap 안에 있으면서 차례가 앞서는가. 차례는 자리를 섞은 값이라 한 줄로 늘어선 것이 모두 밀려나지 않는다</summary>
        private static bool IsBefore(double x, double y, double ownX, double ownY, double gap)
        {
            if (GetGap(x, y, ownX, ownY) >= gap) return false;
            uint order = GetOrder(x, y), own = GetOrder(ownX, ownY);
            return order != own ? order < own : x != ownX ? x < ownX : y < ownY;
        }

        private static uint GetOrder(double x, double y)
        {
            unchecked
            {
                uint hash = (uint)(int)Math.Floor(x * 0.25) * 73856093u ^ (uint)(int)Math.Floor(y * 0.25) * 19349663u;
                hash = (hash ^ (hash >> 15)) * 2246822519u;
                return hash ^ (hash >> 13);
            }
        }

        private static double GetGap(double ax, double ay, double bx, double by)
        {
            return Math.Sqrt((ax - bx) * (ax - bx) + (ay - by) * (ay - by));
        }
    }
}
