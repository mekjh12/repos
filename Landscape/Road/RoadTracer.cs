using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Landscape
{
    /// <summary>원래 길에서 고른 구간</summary>
    public sealed class RoadTrace
    {
        public int Channel;                 // 길의 갈래 (`OriginalRoads` 의 번호)
        public List<RoadPoint> Points;      // 길의 가운데를 따라가는 점
        public double Length;               // 길이 (m)
        public double Distance;             // 겨눈 자리에서 길의 가운데까지의 거리 (m)
    }

    /// <summary>
    /// # 겨눈 원래 길의 구간 찾기 (RoadTracer)
    /// 겨눈 자리에서 길을 양쪽으로 따라가, 갈림목(또는 길의 끝)에서 갈림목까지를 고른다. 이미 지운 곳에서는 멈춘다
    ///
    /// - 둘레 `SIZE` 네모의 선을 백그라운드에서 되살려 두고 고른다. 네모를 벗어나는 긴 길은 네모의 끝에서 잘린다
    ///
    /// ! 메인 스레드 전용
    /// </summary>
    public sealed class RoadTracer
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const double SIZE = 1000.0;         // 선을 되살려 두는 네모 한 변의 길이 (m)
        private const double MOVE = 200.0;          // 네모의 가운데에서 이만큼 벗어나면 새로 되살린다 (m)

        // ── 구조체 ───────────────────────────────────────────────────

        /// <summary>네모 하나에서 되살린 선</summary>
        private sealed class Window
        {
            public double X;                        // 가운데 X
            public double Y;                        // 가운데 Y
            public List<RoadPoint[]>[] Lines;       // 갈래마다의 선
        }

        // ── 멤버변수 ─────────────────────────────────────────────────
        private readonly OriginalRoads _original;   // 원래 길
        private Window _window;                     // 지금 쓰는 네모 (null = 아직 없음)
        private Task<Window> _task;                 // 되살리는 중인 네모 (null = 없음)

        // ── 생성자 ───────────────────────────────────────────────────
        public RoadTracer(OriginalRoads original)
        {
            _original = original ?? throw new ArgumentNullException(nameof(original));
        }

        // ── 공개함수 ─────────────────────────────────────────────────

        /// <summary>그 자리의 둘레를 되살려 둔다. 고를 수 있으면 true. 도구를 쓰는 동안 매 프레임 부른다</summary>
        public bool Prepare(double x, double y)
        {
            if (_task != null && _task.IsCompleted)
            {
                if (_task.IsFaulted) Console.WriteLine($"[RoadTracer] 길을 되살리지 못함: {_task.Exception.InnerException}");
                else _window = _task.Result;
                _task = null;
            }
            if (_task == null && !IsInside(_window, x, y, MOVE)) _task = Task.Run(() => Make(x, y));
            return IsInside(_window, x, y, SIZE * 0.4);
        }

        /// <summary>겨눈 길의 구간을 고른다. 길가에서 reach 안에 길이 없으면 null</summary>
        /// <param name="limit">구간의 가장 긴 길이 (m). 겨눈 자리의 양쪽으로 반씩 간다</param>
        /// <param name="erasers">이미 지운 자리</param>
        /// <param name="getHalf">갈래의 길이 그려지는 폭의 절반 (m)</param>
        public RoadTrace Pick(double x, double y, double reach, double limit, IReadOnlyList<RoadEraser> erasers, Func<int, float> getHalf)
        {
            if (_window == null) return null;

            RoadPoint[] line = null;
            int channel = 0, at = 0;
            double best = reach, nearX = 0.0, nearY = 0.0, distance = 0.0;
            for (int i = 0; i < OriginalRoads.CHANNELS; i++)
                foreach (RoadPoint[] candidate in _window.Lines[i])
                    for (int k = 1; k < candidate.Length; k++)
                    {
                        RoadSegment piece = GetPiece(candidate, k, i);
                        double toCenter = piece.GetDistance(x, y, out double px, out double py), gap = toCenter - getHalf(i);
                        if (gap >= best || IsErased(erasers, piece)) continue;
                        best = gap;
                        line = candidate;
                        channel = i;
                        at = k;
                        nearX = px;
                        nearY = py;
                        distance = toCenter;
                    }
            if (line == null) return null;

            RoadPoint near = new RoadPoint(nearX, nearY);
            List<RoadPoint> back = Walk(line, channel, at, near, -1, limit * 0.5, erasers), ahead = Walk(line, channel, at, near, 1, limit * 0.5, erasers);
            back.Reverse();
            back.AddRange(ahead.GetRange(1, ahead.Count - 1));      // 겨눈 자리는 양쪽에 다 들어 있다
            RoadTrace trace = new RoadTrace { Channel = channel, Points = back, Distance = distance };
            for (int i = 1; i < back.Count; i++) trace.Length += GetGap(back[i - 1], back[i]);
            return trace.Length > 0.5 ? trace : null;
        }

        /// <summary>선에서 tolerance 보다 덜 벗어나는 점을 뺀다 (Douglas-Peucker). 길로 바꿀 때 점을 줄인다</summary>
        public static List<RoadPoint> Simplify(IReadOnlyList<RoadPoint> points, double tolerance)
        {
            bool[] isKept = new bool[points.Count];
            isKept[0] = isKept[points.Count - 1] = true;
            Stack<(int from, int to)> spans = new Stack<(int from, int to)>();
            spans.Push((0, points.Count - 1));
            while (spans.Count > 0)
            {
                (int from, int to) = spans.Pop();
                RoadSegment chord = new RoadSegment { X0 = points[from].X, Y0 = points[from].Y, X1 = points[to].X, Y1 = points[to].Y };
                double worst = tolerance;
                int split = -1;
                for (int i = from + 1; i < to; i++)
                {
                    double stray = chord.GetDistance(points[i].X, points[i].Y);
                    if (stray <= worst) continue;
                    worst = stray;
                    split = i;
                }
                if (split < 0) continue;
                isKept[split] = true;
                spans.Push((from, split));
                spans.Push((split, to));
            }
            List<RoadPoint> result = new List<RoadPoint>();
            for (int i = 0; i < points.Count; i++) if (isKept[i]) result.Add(points[i]);
            return result;
        }

        // ── 비공개함수 ───────────────────────────────────────────────

        private Window Make(double x, double y)
        {
            Window window = new Window { X = x, Y = y, Lines = new List<RoadPoint[]>[OriginalRoads.CHANNELS] };
            for (int i = 0; i < OriginalRoads.CHANNELS; i++) window.Lines[i] = _original.Trace(x - SIZE * 0.5, y - SIZE * 0.5, SIZE, i);
            return window;
        }

        // ── 정적함수 ─────────────────────────────────────────────────

        /// <summary>near 에서 선을 한쪽으로 따라간다. 선의 끝, 지운 곳, limit 에서 멈춘다</summary>
        private static List<RoadPoint> Walk(RoadPoint[] line, int channel, int at, RoadPoint near, int direction, double limit, IReadOnlyList<RoadEraser> erasers)
        {
            List<RoadPoint> points = new List<RoadPoint> { near };
            double length = 0.0;
            for (int k = at; k >= 1 && k < line.Length; k += direction)
            {
                if (k != at && IsErased(erasers, GetPiece(line, k, channel))) break;

                RoadPoint from = points[points.Count - 1], to = line[direction > 0 ? k : k - 1];
                double gap = GetGap(from, to);
                if (length + gap > limit)
                {
                    double t = (limit - length) / gap;
                    points.Add(new RoadPoint(from.X + (to.X - from.X) * t, from.Y + (to.Y - from.Y) * t));
                    break;
                }
                if (gap > 1.0e-6) points.Add(to);
                length += gap;
            }
            return points;
        }

        private static RoadSegment GetPiece(RoadPoint[] line, int k, int channel)
        {
            return new RoadSegment { X0 = line[k - 1].X, Y0 = line[k - 1].Y, X1 = line[k].X, Y1 = line[k].Y, Leg = channel };
        }

        private static bool IsErased(IReadOnlyList<RoadEraser> erasers, RoadSegment piece)
        {
            for (int i = 0; i < erasers.Count; i++)
                if (erasers[i].Covers(piece)) return true;
            return false;
        }

        private static bool IsInside(Window window, double x, double y, double reach)
        {
            return window != null && Math.Abs(window.X - x) < reach && Math.Abs(window.Y - y) < reach;
        }

        private static double GetGap(RoadPoint a, RoadPoint b)
        {
            return Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
        }
    }
}
