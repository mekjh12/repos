using System;

namespace Structures
{
    /// <summary>
    /// # 바닥 자리 (Footprint)
    /// 위에서 본 회전 사각형. 두 자리가 겹치는지 분리 축으로 검사한다. 조각에도 건물에도 쓴다
    /// </summary>
    internal readonly struct Footprint
    {
        public readonly double X;           // 중심 X (월드)
        public readonly double Y;           // 중심 Y (월드)
        public readonly float HalfX;        // 회전 전 가로 절반 (m)
        public readonly float HalfY;        // 회전 전 세로 절반 (m)
        public readonly float Yaw;          // 수직축 회전 (라디안)

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="x">중심 X (월드)</param>
        /// <param name="y">중심 Y (월드)</param>
        /// <param name="width">회전 전 가로 (m)</param>
        /// <param name="depth">회전 전 세로 (m)</param>
        /// <param name="yaw">수직축 회전 (라디안)</param>
        public Footprint(double x, double y, float width, float depth, float yaw)
        {
            X = x;
            Y = y;
            HalfX = width * 0.5f;
            HalfY = depth * 0.5f;
            Yaw = yaw;
        }

        /// <summary>이 자리를 감싸는 축 정렬 범위의 절반 크기</summary>
        public void GetExtent(out float extentX, out float extentY)
        {
            GetExtent(Yaw, out extentX, out extentY);
        }

        /// <summary>다른 자리와 겹치는가</summary>
        /// <param name="other">다른 자리</param>
        /// <param name="minOverlap">이보다 많이 겹쳐야 true (m). 음수이면 그만큼 떨어져 있어도 true</param>
        public bool IsOverlapping(Footprint other, float minOverlap)
        {
            float dx = (float)(other.X - X);
            float dy = (float)(other.Y - Y);
            return IsOverlappingOnAxes(this, other, dx, dy, minOverlap) && IsOverlappingOnAxes(other, this, dx, dy, minOverlap);
        }

        /// <summary>이 자리의 두 축에서 모두 절반 넘게 겹치는가. (두 중심의 거리가 두 절반 크기의 평균보다 가깝다)</summary>
        public bool IsOverlappingHalf(Footprint other)
        {
            float dx = (float)(other.X - X);
            float dy = (float)(other.Y - Y);
            float cos = (float)Math.Cos(Yaw);
            float sin = (float)Math.Sin(Yaw);
            other.GetExtent(other.Yaw - Yaw, out float extentX, out float extentY);

            return Math.Abs(dx * cos + dy * sin) < (HalfX + extentX) * 0.5f && Math.Abs(-dx * sin + dy * cos) < (HalfY + extentY) * 0.5f;
        }

        private void GetExtent(float yaw, out float extentX, out float extentY)
        {
            float cos = Math.Abs((float)Math.Cos(yaw));
            float sin = Math.Abs((float)Math.Sin(yaw));

            extentX = HalfX * cos + HalfY * sin;
            extentY = HalfX * sin + HalfY * cos;
        }

        /// <summary>조각의 자리</summary>
        public static Footprint Of(Piece piece, int zoneSize)
        {
            return new Footprint(piece.ZoneX * (double)zoneSize + piece.LocalX, piece.ZoneY * (double)zoneSize + piece.LocalY,
                piece.Kind.Width, piece.Kind.Depth, piece.Yaw);
        }

        /// <summary>건물의 자리. 모든 부재를 감싸는 사각형이다 (처마는 뺀다)</summary>
        public static Footprint Of(Building building, int zoneSize)
        {
            return new Footprint(building.ZoneX * (double)zoneSize + building.LocalX, building.ZoneY * (double)zoneSize + building.LocalY,
                building.Blueprint.Width, building.Blueprint.Depth, building.Yaw);
        }

        /// <summary>a 의 두 축에서 두 자리가 겹치는가. (dx, dy) 는 두 중심의 차이 (부호는 상관없다)</summary>
        private static bool IsOverlappingOnAxes(Footprint a, Footprint b, float dx, float dy, float minOverlap)
        {
            float cos = (float)Math.Cos(a.Yaw);
            float sin = (float)Math.Sin(a.Yaw);
            b.GetExtent(b.Yaw - a.Yaw, out float extentX, out float extentY);

            return Math.Abs(dx * cos + dy * sin) < a.HalfX + extentX - minOverlap
                && Math.Abs(-dx * sin + dy * cos) < a.HalfY + extentY - minOverlap;
        }
    }
}