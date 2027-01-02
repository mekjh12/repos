using System;
using System.Collections.Generic;
using System.Threading;

namespace Landscape
{
    /// <summary>길의 종류. 저장 파일에 이름으로 적는다</summary>
    public enum RoadKind
    {
        Highway = 0,    // 한길
        Village = 1,    // 마을 길
        Trail = 2,      // 산길
        Stone = 3,      // 돌길
        Great = 4,      // 대로
        Alley = 5,      // 고샅
        Ridge = 6       // 둑길
    }

    /// <summary>길을 누가 놓았는가</summary>
    public enum RoadOrigin
    {
        Hand = 0,       // 손으로 놓았다
        Link = 1,       // 마을과 성문을 이으며 저절로 놓았다
        City = 2        // 도성을 만들며 놓았다. 땅을 다듬지 않는다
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
        public float Z0;        // 시작의 길 높이 (월드, m). 높이가 없는 길은 NaN
        public float Z1;        // 끝의 길 높이
        public int Road;        // 어느 길의 토막인가 (`Road.Number`). 원래 길은 0
        public bool IsHead;     // 길의 첫 토막인가
        public bool IsTail;     // 길의 마지막 토막인가

        /// <summary>그 자리에서 토막까지의 거리 (m)</summary>
        public double GetDistance(double x, double y)
        {
            return GetDistance(x, y, out _, out _);
        }

        /// <summary>그 자리가 길의 끝을 지나 바깥에 있는가. 다른 길에 붙은 끝이 그 길의 건너편으로 불룩해지지 않게 한다</summary>
        public bool IsBeyondEnd(double x, double y)
        {
            if (!IsHead && !IsTail) return false;
            double dx = X1 - X0, dy = Y1 - Y0, along = (x - X0) * dx + (y - Y0) * dy;
            return (IsHead && along < 0.0) || (IsTail && along > dx * dx + dy * dy);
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
        public const float WIDTH_MAX = 18.0f;       // 가장 넓은 폭 (m)
        private const float SAMPLE_GAP = 2.0f;      // 둥글게 이은 선을 나누는 간격 (m)

        // ── 멤버변수 ─────────────────────────────────────────────────
        private static int _lastNumber;             // 마지막에 준 번호
        private readonly RoadPoint[] _points;       // 지나는 점
        private readonly RoadSegment[] _segments;   // 잘게 나눈 토막
        private float[] _heights;                   // 토막의 끝마다의 길 높이 (토막 수 + 1). null = 아직 없음
        private bool[] _steep;                      // 구간(점과 점 사이)마다 너무 가파른가

        // ── 속성 ─────────────────────────────────────────────────────
        /// <summary>종류</summary>
        public RoadKind Kind { get; }

        /// <summary>폭 (m)</summary>
        public float Width { get; }

        /// <summary>길마다 다른 번호 (1 부터). 저장하지 않는다</summary>
        public int Number { get; }

        /// <summary>누가 놓은 길인가. 저절로 놓은 것을 한 번에 지울 때 쓴다</summary>
        public RoadOrigin Origin { get; }

        /// <summary>지나는 점의 수</summary>
        public int PointCount => _points.Length;

        /// <summary>잘게 나눈 토막</summary>
        public IReadOnlyList<RoadSegment> Segments => _segments;

        /// <summary>토막의 끝마다의 길 높이. 아직 없으면 null</summary>
        public float[] Heights => _heights;

        // ── 생성자 ───────────────────────────────────────────────────
        /// <summary>점이 둘 이상이어야 한다</summary>
        public Road(RoadKind kind, float width, IReadOnlyList<RoadPoint> points, RoadOrigin origin = RoadOrigin.Hand)
        {
            if (points.Count < 2) throw new ArgumentException("길의 점은 둘 이상이어야 합니다", nameof(points));

            Kind = kind;
            Number = Interlocked.Increment(ref _lastNumber);
            Origin = origin;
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

        /// <summary>길 높이를 적는다. 저장소에 넣기 전에 한 번만 부른다 (넣은 뒤에는 다른 스레드가 읽는다)</summary>
        /// <param name="heights">토막 수 + 1 개</param>
        /// <param name="steep">구간마다 너무 가파른가. null 이면 모두 아니다</param>
        public void SetHeights(float[] heights, bool[] steep)
        {
            if (heights == null || heights.Length != _segments.Length + 1) return;

            _heights = heights;
            _steep = steep;
            for (int i = 0; i < _segments.Length; i++)
            {
                _segments[i].Z0 = heights[i];
                _segments[i].Z1 = heights[i + 1];
            }
        }

        /// <summary>그 구간이 깎고 돋우는 한도를 넘을 만큼 가파른가</summary>
        public bool IsLegSteep(int leg)
        {
            return _steep != null && leg >= 0 && leg < _steep.Length && _steep[leg];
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
                    segments.Add(new RoadSegment { X0 = x, Y0 = y, X1 = next.X, Y1 = next.Y, Half = half, Kind = Kind, Leg = leg, Z0 = float.NaN, Z1 = float.NaN, Road = Number, IsHead = segments.Count == 0, IsTail = leg == _points.Length - 2 && i == count });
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
