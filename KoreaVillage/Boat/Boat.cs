using OpenGL;
using System;

namespace KoreaVillage
{
    /// <summary>
    /// # 배 하나 (Boat)
    /// 자리와 방향, 빠르기, 지금의 흔들림. 움직이는 것은 `BoatField` 가 한다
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

        /// <summary>땅에서 본 빠르기 X (m/s)</summary>
        public float VelocityX { get; internal set; }

        /// <summary>땅에서 본 빠르기 Y (m/s)</summary>
        public float VelocityY { get; internal set; }

        /// <summary>도는 빠르기 (라디안/초, 왼쪽이 양수)</summary>
        public float Spin { get; internal set; }

        /// <summary>물을 가르는 빠르기 (월드, m/s). 물에 떠서 흘러가기만 하면 0 이다</summary>
        public Vertex2f WaterVelocity { get; internal set; }

        /// <summary>지금까지 물을 가른 거리 (m). 물살의 무늬가 이것을 따라 흐른다</summary>
        public float Travel { get; internal set; }

        /// <summary>움직이거나 돌고 있는가</summary>
        public bool IsMoving => VelocityX != 0.0f || VelocityY != 0.0f || Spin != 0.0f;

        /// <summary>저절로 놓은 배인가. 저절로 놓은 나루터를 지울 때 함께 지운다</summary>
        public bool IsGenerated { get; set; }

        /// <summary>고물의 노</summary>
        public BoatOar Oar { get; } = new BoatOar();

        /// <summary>이물이 보는 방향 (수평 단위 벡터)</summary>
        public Vertex3f Forward => new Vertex3f((float)Math.Cos(Yaw), (float)Math.Sin(Yaw), 0.0f);

        /// <summary>월드의 평면 자리를 배의 좌표로 바꾼다</summary>
        /// <param name="forward">이물 쪽 거리 (m)</param>
        /// <param name="left">왼쪽 거리 (m)</param>
        public void GetLocal(double x, double y, out float forward, out float left)
        {
            double cos = Math.Cos(Yaw), sin = Math.Sin(Yaw), dx = x - X, dy = y - Y;
            forward = (float)(dx * cos + dy * sin);
            left = (float)(dy * cos - dx * sin);
        }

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
            GetLocal(x, y, out float forward, out float left);
            return Math.Abs(forward) <= Kind.Length * 0.5f + margin && Math.Abs(left) <= Kind.Width * 0.5f + margin;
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
