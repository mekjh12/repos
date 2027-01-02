using System;
using System.Collections.Generic;

namespace Landscape
{
    /// <summary>길의 종류. 저장 파일에 이름으로 적는다</summary>
    public enum RoadKind
    {
        Highway = 0,    // 한길
        Village = 1,    // 마을 길
        Trail = 2,      // 산길
        Stone = 3       // 돌길
    }

    /// <summary>길이 지나는 점</summary>
    public struct RoadPoint
    {
        public double X;    // 월드 X
        public double Y;    // 월드 Y

        public RoadPoint(double x, double y)
        {
            X = x;
            Y = y;
        }
    }

    /// <summary>길을 잘게 나눈 한 토막 (곧은 선)</summary>
    public struct RoadSegment
    {
        public double X0;       // 시작 X
        public double Y0;       // 시작 Y
        public double X1;       // 끝 X
        public double Y1;       // 끝 Y
        public float Half;      // 폭의 절반 (m)
        public RoadKind Kind;   // 종류
        public int Leg;         // 점과 점 사이의 몇 번째 구간인가

        /// <summary>그 자리에서 토막까지의 거리 (m)</summary>
        public double GetDistance(double x, double y)
        {
            return GetDistance(x, y, out _, out _);
        }

        /// <summary>그 자리에서 토막까지의 거리 (m). 가장 가까운 점도 돌려준다</summary>
        public double GetDistance(double x, double y, out double nearX, out double nearY)
        {
            double dx = X1 - X0, dy = Y1 - Y0;
            double length = dx * dx + dy * dy;
            double t = length > 0.0 ? ((x - X0) * dx + (y - Y0) * dy) / length : 0.0;
            t = t < 0.0 ? 0.0 : t > 1.0 ? 1.0 : t;
            nearX = X0 + dx * t;
            nearY = Y0 + dy * t;
            return Math.Sqrt((x - nearX) * (x - nearX) + (y - nearY) * (y - nearY));
        }
    }

    /// <summary>
    /// # 길 하나 (Road)
    /// 점을 둥글게 이은 선에 종류와 폭을 준 것. 만든 뒤에는 바뀌지 않는다. 고치려면 새로 만들어 바꿔 넣는다
    /// </summary>
    public sealed class Road
    {
        // ── 상수 ─────────────────────────────────────────────────────
        public const float WIDTH_MIN = 1.0f;        // 가장 좁은 폭 (m)
        public const float WIDTH_MAX = 12.0f;       // 가장 넓은 폭 (m)
        private const float SAMPLE_GAP = 2.0f;      // 둥글게 이은 선을 나누는 간격 (m)

        // ── 멤버변수 ─────────────────────────────────────────────────
        private readonly RoadPoint[] _points;       // 지나는 점
        private readonly RoadSegment[] _segments;   // 잘게 나눈 토막

        // ── 속성 ─────────────────────────────────────────────────────
        /// <summary>종류</summary>
        public RoadKind Kind { get; }

        /// <summary>폭 (m)</summary>
        public float Width { get; }

        /// <summary>지나는 점의 수</summary>
        public int PointCount => _points.Length;

        /// <summary>잘게 나눈 토막</summary>
        public IReadOnlyList<RoadSegment> Segments => _segments;

        // ── 생성자 ───────────────────────────────────────────────────
        /// <summary>점이 둘 이상이어야 한다</summary>
        public Road(RoadKind kind, float width, IReadOnlyList<RoadPoint> points)
        {
            if (points.Count < 2) throw new ArgumentException("길의 점은 둘 이상이어야 합니다", nameof(points));

            Kind = kind;
            Width = Math.Max(WIDTH_MIN, Math.Min(WIDTH_MAX, width));
            _points = new RoadPoint[points.Count];
            for (int i = 0; i < points.Count; i++) _points[i] = points[i];
            _segments = MakeSegments();
        }

        // ── 공개함수 ─────────────────────────────────────────────────
        /// <summary>지나는 점</summary>
        public RoadPoint GetPoint(int index)
        {
            return _points[index];
        }

        /// <summary>점의 사본</summary>
        public List<RoadPoint> CopyPoints()
        {
            return new List<RoadPoint>(_points);
        }

        // ── 비공개함수 ───────────────────────────────────────────────
        /// <summary>점을 지나는 둥근 선(Catmull-Rom)을 토막으로 나눈다</summary>
        private RoadSegment[] MakeSegments()
        {
            List<RoadSegment> segments = new List<RoadSegment>();
            float half = Width * 0.5f;
            for (int leg = 0; leg < _points.Length - 1; leg++)
            {
                RoadPoint p1 = _points[leg], p2 = _points[leg + 1];
                RoadPoint p0 = leg > 0 ? _points[leg - 1] : new RoadPoint(2.0 * p1.X - p2.X, 2.0 * p1.Y - p2.Y);
                RoadPoint p3 = leg + 2 < _points.Length ? _points[leg + 2] : new RoadPoint(2.0 * p2.X - p1.X, 2.0 * p2.Y - p1.Y);

                double length = Math.Sqrt((p2.X - p1.X) * (p2.X - p1.X) + (p2.Y - p1.Y) * (p2.Y - p1.Y));
                int count = Math.Max(1, (int)Math.Ceiling(length / SAMPLE_GAP));
                double x = p1.X, y = p1.Y;
                for (int i = 1; i <= count; i++)
                {
                    double t = i / (double)count;
                    RoadPoint next = Interpolate(p0, p1, p2, p3, t);
                    segments.Add(new RoadSegment { X0 = x, Y0 = y, X1 = next.X, Y1 = next.Y, Half = half, Kind = Kind, Leg = leg });
                    x = next.X;
                    y = next.Y;
                }
            }
            return segments.ToArray();
        }

        // ── 정적함수 ─────────────────────────────────────────────────
        /// <summary>
        /// p1 에서 p2 까지의 t (0 ~ 1) 자리. 점 사이 거리의 제곱근을 매듭으로 쓴다 (centripetal).
        /// 점의 간격이 크게 달라도 선이 되돌아 꺾이거나 고리를 만들지 않는다
        /// </summary>
        private static RoadPoint Interpolate(RoadPoint p0, RoadPoint p1, RoadPoint p2, RoadPoint p3, double t)
        {
            double t1 = GetKnot(p0, p1), t2 = t1 + GetKnot(p1, p2), t3 = t2 + GetKnot(p2, p3);
            double u = t1 + (t2 - t1) * t;
            RoadPoint a1 = Mix(p0, p1, 0.0, t1, u), a2 = Mix(p1, p2, t1, t2, u), a3 = Mix(p2, p3, t2, t3, u);
            RoadPoint b1 = Mix(a1, a2, 0.0, t2, u), b2 = Mix(a2, a3, t1, t3, u);
            return Mix(b1, b2, t1, t2, u);
        }

        private static double GetKnot(RoadPoint a, RoadPoint b)
        {
            return Math.Max(1.0e-4, Math.Sqrt(Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y))));
        }

        private static RoadPoint Mix(RoadPoint a, RoadPoint b, double from, double to, double u)
        {
            double k = (u - from) / (to - from);
            return new RoadPoint(a.X + (b.X - a.X) * k, a.Y + (b.Y - a.Y) * k);
        }
    }
}
