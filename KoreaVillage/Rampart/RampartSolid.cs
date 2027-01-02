using System;

namespace KoreaVillage
{
    /// <summary>
    /// # 성벽의 덩어리 (RampartSolid)
    /// 충돌에 쓰는 네모 기둥 하나. 위에서 보면 볼록한 사각형이고, 윗면은 앞 변에서 뒤 변으로 고르게 기운다
    ///
    /// ```
    /// 3 -- 2   변 0 (0-1), 변 1 (1-2), 변 2 (2-3), 변 3 (3-0)
    /// |    |   윗면의 높이: 변 3 에서 TopA, 변 1 에서 TopB
    /// 0 -- 1
    /// ```
    /// </summary>
    internal sealed class RampartSolid
    {
        private readonly double[] _x = new double[4];       // 꼭짓점 X (월드). 반시계 방향이다
        private readonly double[] _y = new double[4];       // 꼭짓점 Y (월드)
        private readonly float _topA;                       // 변 3 에서의 윗면 (월드)
        private readonly float _topB;                       // 변 1 에서의 윗면 (월드)
        private readonly bool[] _isOpen;                    // 변마다, 속에 든 것을 그쪽으로 밀어낼 수 있는가. 이웃한 덩어리에 붙은 변은 아니다

        /// <summary>성벽</summary>
        public Rampart Owner { get; }

        /// <summary>구간의 번호. 점에 붙은 것은 그 점에 닿는 구간이다</summary>
        public int Leg { get; }

        /// <summary>감싸는 네모 (월드): 왼쪽</summary>
        public double MinX { get; }

        /// <summary>감싸는 네모: 아래</summary>
        public double MinY { get; }

        /// <summary>감싸는 네모: 오른쪽</summary>
        public double MaxX { get; }

        /// <summary>감싸는 네모: 위</summary>
        public double MaxY { get; }

        /// <summary>
        /// 생성자. 꼭짓점의 방향은 안에서 맞춘다
        /// </summary>
        /// <param name="x">꼭짓점 X 넷 (월드). 0 과 3 이 앞 변, 1 과 2 가 뒤 변이다</param>
        /// <param name="y">꼭짓점 Y 넷 (월드)</param>
        /// <param name="isOpen">변마다 밀어낼 수 있는가</param>
        public RampartSolid(Rampart owner, int leg, double[] x, double[] y, float topA, float topB, bool[] isOpen)
        {
            Owner = owner;
            Leg = leg;
            double area = 0.0;
            for (int i = 0; i < 4; i++) area += x[i] * y[(i + 1) % 4] - x[(i + 1) % 4] * y[i];
            bool isTurned = area < 0.0;
            for (int i = 0; i < 4; i++)
            {
                _x[i] = x[isTurned ? 3 - i : i];
                _y[i] = y[isTurned ? 3 - i : i];
            }
            // 거꾸로 적으면 변 0 <-> 2 가 바뀐다. 변 1, 3 은 그대로 뒤 변과 앞 변이다
            _isOpen = isTurned ? new[] { isOpen[2], isOpen[1], isOpen[0], isOpen[3] } : isOpen;
            _topA = topA;
            _topB = topB;
            MinX = Math.Min(Math.Min(_x[0], _x[1]), Math.Min(_x[2], _x[3]));
            MaxX = Math.Max(Math.Max(_x[0], _x[1]), Math.Max(_x[2], _x[3]));
            MinY = Math.Min(Math.Min(_y[0], _y[1]), Math.Min(_y[2], _y[3]));
            MaxY = Math.Max(Math.Max(_y[0], _y[1]), Math.Max(_y[2], _y[3]));
        }

        /// <summary>위에서 본 사각형의 안인가. 이음새에 빠지지 않게 1 cm 너그럽다</summary>
        public bool Contains(double x, double y)
        {
            const double SEAM = 0.01;       // 너그러운 폭 (m)
            for (int i = 0; i < 4; i++) if (GetInside(i, x, y) < -SEAM) return false;
            return true;
        }

        /// <summary>그 자리의 윗면의 높이 (월드)</summary>
        public float GetTop(double x, double y)
        {
            double a = Math.Max(0.0, GetInside(3, x, y)), b = Math.Max(0.0, GetInside(1, x, y));
            return a + b < 1.0e-6 ? _topA : _topA + (_topB - _topA) * (float)(a / (a + b));
        }

        /// <summary>사각형에서 가장 가까운 점과 거리. 안이면 그 자리와 0</summary>
        public double GetNearest(double x, double y, out double nearX, out double nearY)
        {
            nearX = x;
            nearY = y;
            double best = double.MaxValue;
            bool isInside = true;
            for (int i = 0; i < 4; i++)
            {
                if (GetInside(i, x, y) >= 0.0) continue;
                isInside = false;
                int j = (i + 1) % 4;
                double ex = _x[j] - _x[i], ey = _y[j] - _y[i];
                double t = Math.Max(0.0, Math.Min(1.0, ((x - _x[i]) * ex + (y - _y[i]) * ey) / (ex * ex + ey * ey)));
                double px = _x[i] + ex * t, py = _y[i] + ey * t;
                double square = (x - px) * (x - px) + (y - py) * (y - py);
                if (square >= best) continue;
                best = square;
                nearX = px;
                nearY = py;
            }
            return isInside ? 0.0 : Math.Sqrt(best);
        }

        /// <summary>반지름 radius 의 원을 사각형 밖으로 미는 거리와 방향. 닿지 않거나 밀 곳이 없으면 0</summary>
        public double GetPush(double x, double y, double radius, out double pushX, out double pushY)
        {
            pushX = pushY = 0.0;
            double distance = GetNearest(x, y, out double nearX, out double nearY);
            if (distance >= radius) return 0.0;
            if (distance > 1.0e-6)
            {
                pushX = (x - nearX) / distance;
                pushY = (y - nearY) / distance;
                return radius - distance;
            }

            // 속에 들었다. 이웃한 덩어리가 없는 가장 가까운 변으로 나간다
            double best = double.MaxValue;
            for (int i = 0; i < 4; i++)
            {
                if (!_isOpen[i]) continue;
                double inside = GetInside(i, x, y);
                if (inside >= best) continue;
                best = inside;
                int j = (i + 1) % 4;
                double ex = _x[j] - _x[i], ey = _y[j] - _y[i], length = Math.Sqrt(ex * ex + ey * ey);
                pushX = ey / length;
                pushY = -ex / length;
            }
            return best == double.MaxValue ? 0.0 : Math.Max(0.0, best) + radius;
        }

        /// <summary>변 i 에서 안쪽으로 들어온 거리 (m). 밖이면 음수</summary>
        private double GetInside(int i, double x, double y)
        {
            int j = (i + 1) % 4;
            double ex = _x[j] - _x[i], ey = _y[j] - _y[i], length = Math.Sqrt(ex * ex + ey * ey);
            return length < 1.0e-6 ? double.MaxValue : (ex * (y - _y[i]) - ey * (x - _x[i])) / length;
        }
    }
}
