using System;
using System.Collections.Generic;

namespace Landscape
{
    /// <summary>
    /// # 지운 자리 하나 (RoadEraser)
    /// 원래 길에서 지운 구간. 길의 가운데를 따라가는 선과 길의 갈래를 적는다. 만든 뒤에는 바뀌지 않는다
    ///
    /// > 나란히 놓인 다른 길이나 가로지르는 길은 지우지 않는다. 방향이 같고 선에서 `REACH` 안인 토막만 지운다
    /// </summary>
    public sealed class RoadEraser
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const double REACH = 2.5;           // 지운 선에서 이만큼 안의 토막을 지운다 (m)
        private const double ALONG = 0.7;           // 두 방향의 코사인이 이보다 커야 같은 길로 본다 (약 45도)
        private const double OVERSHOOT = 0.3;       // 지운 선의 끝을 이만큼까지 넘은 토막도 지운다 (m)

        // ── 멤버변수 ─────────────────────────────────────────────────
        private readonly RoadPoint[] _points;       // 지나는 점

        // ── 속성 ─────────────────────────────────────────────────────
        /// <summary>길의 갈래 (`OriginalRoads` 의 번호)</summary>
        public int Channel { get; }

        /// <summary>지나는 점</summary>
        public IReadOnlyList<RoadPoint> Points => _points;

        /// <summary>가장 작은 X</summary>
        public double MinX { get; }

        /// <summary>가장 작은 Y</summary>
        public double MinY { get; }

        /// <summary>가장 큰 X</summary>
        public double MaxX { get; }

        /// <summary>가장 큰 Y</summary>
        public double MaxY { get; }

        // ── 생성자 ───────────────────────────────────────────────────
        /// <summary>점이 둘 이상이어야 한다</summary>
        public RoadEraser(int channel, IReadOnlyList<RoadPoint> points)
        {
            if (points.Count < 2) throw new ArgumentException("지운 자리의 점은 둘 이상이어야 합니다", nameof(points));
            if (channel < 0 || channel >= OriginalRoads.CHANNELS) throw new ArgumentException("없는 갈래입니다", nameof(channel));

            Channel = channel;
            _points = new RoadPoint[points.Count];
            MinX = MinY = double.MaxValue;
            MaxX = MaxY = double.MinValue;
            for (int i = 0; i < points.Count; i++)
            {
                _points[i] = points[i];
                MinX = Math.Min(MinX, points[i].X);
                MinY = Math.Min(MinY, points[i].Y);
                MaxX = Math.Max(MaxX, points[i].X);
                MaxY = Math.Max(MaxY, points[i].Y);
            }
        }

        // ── 공개함수 ─────────────────────────────────────────────────
        /// <summary>원래 길의 이 토막이 지워졌는가. `Leg` 를 갈래로 본다</summary>
        public bool Covers(RoadSegment segment)
        {
            if (segment.Leg != Channel) return false;

            double x = (segment.X0 + segment.X1) * 0.5, y = (segment.Y0 + segment.Y1) * 0.5;
            if (x < MinX - REACH || x > MaxX + REACH || y < MinY - REACH || y > MaxY + REACH) return false;

            double ax = segment.X1 - segment.X0, ay = segment.Y1 - segment.Y0, size = Math.Sqrt(ax * ax + ay * ay);
            for (int i = 1; i < _points.Length; i++)
            {
                double dx = _points[i].X - _points[i - 1].X, dy = _points[i].Y - _points[i - 1].Y, length = Math.Sqrt(dx * dx + dy * dy);
                if (length < 1.0e-6) continue;

                double along = ((x - _points[i - 1].X) * dx + (y - _points[i - 1].Y) * dy) / length;
                if (i == 1 && along < -OVERSHOOT || i == _points.Length - 1 && along > length + OVERSHOOT) continue;
                double over = along < 0.0 ? -along : along > length ? along - length : 0.0;
                double side = ((x - _points[i - 1].X) * dy - (y - _points[i - 1].Y) * dx) / length;
                if (over * over + side * side > REACH * REACH) continue;
                if (size < 1.0e-6 || Math.Abs(ax * dx + ay * dy) >= ALONG * size * length) return true;
            }
            return false;
        }

        /// <summary>그 자리에서 지운 선까지의 거리 (m)</summary>
        public double GetDistance(double x, double y)
        {
            double best = double.MaxValue;
            for (int i = 1; i < _points.Length; i++)
                best = Math.Min(best, new RoadSegment { X0 = _points[i - 1].X, Y0 = _points[i - 1].Y, X1 = _points[i].X, Y1 = _points[i].Y }.GetDistance(x, y));
            return best;
        }

        /// <summary>그 토막이 이 가운데 하나에라도 지워졌는가</summary>
        public static bool IsErased(RoadEraser[] erasers, RoadSegment segment)
        {
            foreach (RoadEraser eraser in erasers)
                if (eraser.Covers(segment)) return true;
            return false;
        }
    }
}
