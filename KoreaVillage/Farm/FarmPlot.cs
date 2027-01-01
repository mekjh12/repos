using Common.Abstractions;
using System;

namespace KoreaVillage
{
    /// <summary>배미의 종류</summary>
    public enum FarmKind : byte
    {
        Paddy = 1,      // 논. 바닥이 평평하고 둘레에 둑이 있다
        Dry = 2,        // 밭. 비탈을 따라 완만하게 기울고 이랑이 있다
    }

    /// <summary>
    /// # 배미 하나 (FarmPlot)
    /// 논 한 배미나 밭 한 뙈기. 둘레의 점과 바닥의 높이를 가진다
    ///
    /// - 둘레의 점은 가운데에서의 거리(cm)로 둔다. 파일에 적는 값과 같아서, 저장하고 다시 읽어도 땅의 모양이 바뀌지 않는다
    /// - 이웃한 배미는 둑의 점을 함께 쓴다 -> 사이가 뜨거나 겹치지 않는다
    /// > 한 번 만들면 바뀌지 않는다. 여러 스레드에서 읽어도 된다
    /// </summary>
    public sealed class FarmPlot : IReservedArea
    {
        public const int DIRECTION_COUNT = 32;          // 이랑 방향의 수 (반 바퀴를 나눈다)
        public const int TONE_COUNT = 8;                // 배미마다 다른 땅빛의 수
        public const float POINT_SCALE = 100.0f;        // 둘레의 점의 단위 (1 m 를 이만큼으로 나눈다)

        private readonly short[] _points;               // 둘레의 점 x, y (cm, 가운데에서). 시계 반대 방향

        /// <summary>논인가 밭인가</summary>
        public FarmKind Kind { get; }

        /// <summary>가운데의 월드 X</summary>
        public double X { get; }

        /// <summary>가운데의 월드 Y</summary>
        public double Y { get; }

        /// <summary>가운데의 바닥 높이 (m)</summary>
        public float Height { get; }

        /// <summary>X 로 1 m 갈 때 바닥이 오르는 높이 (m). 논은 0</summary>
        public float SlopeX { get; }

        /// <summary>Y 로 1 m 갈 때 바닥이 오르는 높이 (m). 논은 0</summary>
        public float SlopeY { get; }

        /// <summary>이랑과 모포기 줄의 방향 (0 ~ `DIRECTION_COUNT` - 1, 0 = +x)</summary>
        public byte Direction { get; }

        /// <summary>땅빛 (0 ~ `TONE_COUNT` - 1)</summary>
        public byte Tone { get; }

        /// <summary>둘레의 점 x, y (cm, 가운데에서)</summary>
        public short[] Points => _points;

        /// <summary>둘레를 감싸는 네모의 왼쪽 끝 (m, 가운데에서)</summary>
        public float MinX { get; }

        /// <summary>둘레를 감싸는 네모의 아래 끝 (m, 가운데에서)</summary>
        public float MinY { get; }

        /// <summary>둘레를 감싸는 네모의 오른쪽 끝 (m, 가운데에서)</summary>
        public float MaxX { get; }

        /// <summary>둘레를 감싸는 네모의 위 끝 (m, 가운데에서)</summary>
        public float MaxY { get; }

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="kind">논인가 밭인가</param>
        /// <param name="x">가운데의 월드 X</param>
        /// <param name="y">가운데의 월드 Y</param>
        /// <param name="height">가운데의 바닥 높이 (m)</param>
        /// <param name="slopeX">X 로 1 m 갈 때 오르는 높이</param>
        /// <param name="slopeY">Y 로 1 m 갈 때 오르는 높이</param>
        /// <param name="direction">이랑의 방향</param>
        /// <param name="tone">땅빛</param>
        /// <param name="points">둘레의 점 x, y (cm, 가운데에서). 셋보다 많아야 한다</param>
        public FarmPlot(FarmKind kind, double x, double y, float height, float slopeX, float slopeY, byte direction, byte tone, short[] points)
        {
            if (points == null || points.Length < 6 || (points.Length & 1) != 0) throw new ArgumentException("둘레의 점이 모자랍니다", nameof(points));

            Kind = kind;
            X = x;
            Y = y;
            Height = height;
            SlopeX = slopeX;
            SlopeY = slopeY;
            Direction = direction;
            Tone = tone;
            _points = points;

            int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
            for (int i = 0; i < points.Length; i += 2)
            {
                minX = Math.Min(minX, points[i]);
                maxX = Math.Max(maxX, points[i]);
                minY = Math.Min(minY, points[i + 1]);
                maxY = Math.Max(maxY, points[i + 1]);
            }
            MinX = minX / POINT_SCALE;
            MinY = minY / POINT_SCALE;
            MaxX = maxX / POINT_SCALE;
            MaxY = maxY / POINT_SCALE;
        }

        /// <summary>바닥의 높이 (m)</summary>
        /// <param name="dx">가운데에서의 X (m)</param>
        /// <param name="dy">가운데에서의 Y (m)</param>
        public float GetHeight(float dx, float dy) => Height + SlopeX * dx + SlopeY * dy;

        /// <summary>둘레까지의 거리 (m)와, 배미의 안인지를 구한다.</summary>
        /// <param name="dx">가운데에서의 X (m)</param>
        /// <param name="dy">가운데에서의 Y (m)</param>
        /// <param name="isInside">배미의 안인가</param>
        public float GetEdgeDistance(float dx, float dy, out bool isInside)
        {
            const float TO_METER = 1.0f / POINT_SCALE;
            isInside = false;
            float nearest = float.MaxValue;
            float ax = _points[_points.Length - 2] * TO_METER - dx, ay = _points[_points.Length - 1] * TO_METER - dy;
            for (int i = 0; i < _points.Length; i += 2)
            {
                float bx = _points[i] * TO_METER - dx, by = _points[i + 1] * TO_METER - dy;
                float ex = bx - ax, ey = by - ay;
                float lengthSquared = ex * ex + ey * ey;
                float t = lengthSquared > 0.0f ? -(ax * ex + ay * ey) / lengthSquared : 0.0f;
                t = t < 0.0f ? 0.0f : t > 1.0f ? 1.0f : t;
                float px = ax + ex * t, py = ay + ey * t;
                float squared = px * px + py * py;
                if (squared < nearest) nearest = squared;

                if ((ay > 0.0f) != (by > 0.0f) && ax - ay * ex / ey > 0.0f) isInside = !isInside;      // +x 쪽으로 둘레를 넘는 횟수
                ax = bx;
                ay = by;
            }
            return (float)Math.Sqrt(nearest);
        }

        /// <summary>넓이 (m²)</summary>
        public float GetArea()
        {
            double sum = 0.0;
            for (int i = 0, k = _points.Length - 2; i < _points.Length; k = i, i += 2) sum += (double)_points[k] * _points[i + 1] - (double)_points[i] * _points[k + 1];
            return (float)(Math.Abs(sum) * 0.5 / (POINT_SCALE * POINT_SCALE));
        }

        /// <summary>배미의 안이거나 둘레에서 margin 안인가</summary>
        public bool IsNear(double worldX, double worldY, float margin)
        {
            float dx = (float)(worldX - X), dy = (float)(worldY - Y);
            if (dx < MinX - margin || dx > MaxX + margin || dy < MinY - margin || dy > MaxY + margin) return false;
            return GetEdgeDistance(dx, dy, out bool isInside) <= margin || isInside;
        }

        /// <summary>자리와 둘레의 모양의 표시. ! 식을 바꾸면 논밭 둘레의 남겨 둔 절벽(`CliffCache`)을 모두 다시 만든다</summary>
        public long GetShapeHash()
        {
            long hash = MixHash(MixHash(17, ToMillimeter(X)), ToMillimeter(Y));
            foreach (short point in _points) hash = MixHash(hash, point);
            return hash;
        }

        private static int ToMillimeter(double value) => unchecked((int)(long)Math.Round(value * 1000.0));

        /// <summary>값을 표시에 더한다 (FNV-1a).</summary>
        private static long MixHash(long hash, int value) => unchecked((hash ^ value) * 1099511628211L);
    }
}