using System;
using Structures;

namespace KoreaVillage
{
    /// <summary>
    /// # 집터 (VillageLot)
    /// 울타리로 두른 네모난 땅 하나. 집, 울타리, 살림의 자리를 집터 기준으로 정한다
    ///
    /// - u : 앞에서 볼 때 오른쪽 (+). 가운데가 0
    /// - v : 뒤쪽 (+). 앞(길 쪽)은 -Depth / 2
    /// - 방향이 0 이면 도면처럼 -y 가 앞이다
    /// </summary>
    internal sealed class VillageLot
    {
        private readonly double _cos;       // cos(Yaw)
        private readonly double _sin;       // sin(Yaw)

        /// <summary>중심 X (월드)</summary>
        public double X { get; }

        /// <summary>중심 Y (월드)</summary>
        public double Y { get; }

        /// <summary>가로 (m)</summary>
        public float Width { get; }

        /// <summary>세로 (m)</summary>
        public float Depth { get; }

        /// <summary>방향 (라디안)</summary>
        public float Yaw { get; }

        /// <summary>위에서 본 자리</summary>
        public Footprint Area { get; }

        public VillageLot(double x, double y, float width, float depth, float yaw)
        {
            X = x;
            Y = y;
            Width = width;
            Depth = depth;
            Yaw = yaw;
            Area = new Footprint(x, y, width, depth, yaw);
            _cos = Math.Cos(yaw);
            _sin = Math.Sin(yaw);
        }

        /// <summary>집터 기준 자리를 월드로 바꾼다.</summary>
        public void ToWorld(float u, float v, out double x, out double y)
        {
            x = X + u * _cos - v * _sin;
            y = Y + u * _sin + v * _cos;
        }

        /// <summary>집터 안의 네모 하나의 월드 자리</summary>
        public Footprint GetArea(float u, float v, float width, float depth, float yaw)
        {
            ToWorld(u, v, out double x, out double y);
            return new Footprint(x, y, width, depth, Yaw + yaw);
        }
    }
}