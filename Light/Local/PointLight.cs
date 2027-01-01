using OpenGL;
using System;

namespace Light
{
    /// <summary>
    /// # 점광원 (PointLight)
    /// 한 점에서 사방으로 퍼지는 빛. 등불, 초롱, 화롯불
    ///
    /// - 밝기는 거리의 제곱에 반비례하고 `Radius` 에서 0 이 된다 (`LocalLight.frag`)
    /// - 색은 선형 HDR. 하늘과 땅의 빛이 쓰는 단위와 같다
    ///
    /// > 그리는 것은 `LocalLightRenderer` 이다. 이 클래스는 값만 가진다
    /// </summary>
    public class PointLight
    {
        private const float MIN_RADIUS = 0.1f;      // 가장 작은 반지름 (m)

        private float _radius;                      // 빛이 닿는 반지름 (m)

        /// <summary>자리 (월드, m)</summary>
        public Vertex3f Position { get; set; }

        /// <summary>색 (선형, 보통 0 ~ 1)</summary>
        public Vertex3f Color { get; set; }

        /// <summary>밝기. 색에 곱한다</summary>
        public float Intensity { get; set; }

        /// <summary>빛이 닿는 반지름 (m). 이 거리에서 0 이 된다</summary>
        public float Radius
        {
            get => _radius;
            set => _radius = Math.Max(value, MIN_RADIUS);
        }

        /// <summary>켜져 있는가</summary>
        public bool IsEnabled { get; set; } = true;

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="position">자리 (월드, m)</param>
        /// <param name="color">색 (선형)</param>
        /// <param name="intensity">밝기</param>
        /// <param name="radius">빛이 닿는 반지름 (m)</param>
        public PointLight(Vertex3f position, Vertex3f color, float intensity, float radius)
        {
            Position = position;
            Color = color;
            Intensity = intensity;
            Radius = radius;
        }

        /// <summary>원뿔의 축(xyz)과 안쪽 각의 코사인(w). 점광원은 쓰지 않는다</summary>
        internal virtual Vertex4f ConeAxis => new Vertex4f(0f, 0f, -1f, -1f);

        /// <summary>원뿔 바깥 각의 코사인. -2 = 원뿔이 없다</summary>
        internal virtual float ConeOuterCos => -2f;
    }
}
