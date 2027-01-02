using OpenGL;
using System;

namespace KoreaVillage
{
    /// <summary>
    /// # 배 하나 (Boat)
    /// 자리와 방향, 지금의 흔들림
    /// </summary>
    public sealed class Boat
    {
        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="kind">종류</param>
        /// <param name="x">한가운데의 월드 X</param>
        /// <param name="y">한가운데의 월드 Y</param>
        /// <param name="z">수면의 높이 (m)</param>
        /// <param name="yaw">이물이 보는 방향 (라디안, +X 에서 반시계)</param>
        public Boat(BoatKind kind, double x, double y, float z, float yaw)
        {
            Kind = kind ?? throw new ArgumentNullException(nameof(kind));
            X = x;
            Y = y;
            Z = z;
            Yaw = yaw;
        }

        /// <summary>종류</summary>
        public BoatKind Kind { get; }

        /// <summary>한가운데의 월드 X</summary>
        public double X { get; set; }

        /// <summary>한가운데의 월드 Y</summary>
        public double Y { get; set; }

        /// <summary>배 밑의 수면 높이 (m). 수면을 알 수 없는 먼 곳에서는 마지막 값이다</summary>
        public float Z { get; set; }

        /// <summary>이물이 보는 방향 (라디안)</summary>
        public float Yaw { get; set; }

        /// <summary>일렁임으로 오르내린 높이 (m)</summary>
        public float Bob { get; set; }

        /// <summary>이물이 들린 각 (도)</summary>
        public float Pitch { get; set; }

        /// <summary>왼쪽이 들린 각 (도)</summary>
        public float Roll { get; set; }

        /// <summary>배의 좌표의 한 점이 있는 월드의 평면 자리</summary>
        public void GetPlace(float forward, float left, out double x, out double y)
        {
            double cos = Math.Cos(Yaw), sin = Math.Sin(Yaw);
            x = X + forward * cos - left * sin;
            y = Y + forward * sin + left * cos;
        }

        /// <summary>월드의 평면 자리가 배 위(둘레에 margin 을 더한 네모)인가</summary>
        public bool Covers(double x, double y, float margin)
        {
            double cos = Math.Cos(Yaw), sin = Math.Sin(Yaw), dx = x - X, dy = y - Y;
            return Math.Abs(dx * cos + dy * sin) <= Kind.Length * 0.5f + margin && Math.Abs(dy * cos - dx * sin) <= Kind.Width * 0.5f + margin;
        }

        /// <summary>배의 좌표를 eye 기준의 자리로 옮기는 행렬</summary>
        public Matrix4x4f GetModel(Vertex3f eye)
        {
            return Matrix4x4f.Translated((float)(X - eye.x), (float)(Y - eye.y), Z + Bob - eye.z)
                * Matrix4x4f.RotatedZ((float)(Yaw * 180.0 / Math.PI))
                * Matrix4x4f.RotatedY(-Pitch)       // +X 를 올리는 쪽
                * Matrix4x4f.RotatedX(Roll);
        }
    }
}
