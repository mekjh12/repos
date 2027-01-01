using OpenGL;
using System;
using ZetaExt;

namespace Light
{
    /// <summary>
    /// # 스폿광 (SpotLight)
    /// 한쪽을 향해 원뿔 모양으로 퍼지는 빛. 점광원에 방향과 각을 더한 것이다
    ///
    /// - 안쪽 각까지는 다 밝고, 바깥 각에서 0 이 된다
    /// - 각은 축에서 잰 반각(도)이다
    /// </summary>
    public class SpotLight : PointLight
    {
        private const float MIN_OUTER = 1f;         // 가장 좁은 바깥 각 (도)
        private const float MAX_OUTER = 89f;        // 가장 넓은 바깥 각 (도)
        private const float MIN_BAND = 0.5f;        // 안쪽 각과 바깥 각의 가장 작은 차이 (도)

        private Vertex3f _direction;                // 비추는 방향 (단위 벡터)
        private float _innerCos;                    // 안쪽 각의 코사인
        private float _outerCos;                    // 바깥 각의 코사인

        /// <summary>비추는 방향. 넣으면 길이를 1 로 맞춘다</summary>
        public Vertex3f Direction
        {
            get => _direction;
            set => _direction = value.Normalized;
        }

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="position">자리 (월드, m)</param>
        /// <param name="direction">비추는 방향</param>
        /// <param name="color">색 (선형)</param>
        /// <param name="intensity">밝기</param>
        /// <param name="radius">빛이 닿는 거리 (m)</param>
        /// <param name="innerAngle">다 밝은 원뿔의 반각 (도)</param>
        /// <param name="outerAngle">빛이 끝나는 원뿔의 반각 (도)</param>
        public SpotLight(Vertex3f position, Vertex3f direction, Vertex3f color, float intensity, float radius, float innerAngle, float outerAngle)
            : base(position, color, intensity, radius)
        {
            Direction = direction;
            SetCone(innerAngle, outerAngle);
        }

        /// <summary>원뿔의 각을 정한다. 안쪽 각은 바깥 각보다 작게 맞춘다.</summary>
        public void SetCone(float innerAngle, float outerAngle)
        {
            float outer = Math.Max(MIN_OUTER, Math.Min(MAX_OUTER, outerAngle));
            float inner = Math.Max(0f, Math.Min(outer - MIN_BAND, innerAngle));
            _outerCos = (float)Math.Cos(outer.ToRadian());
            _innerCos = (float)Math.Cos(inner.ToRadian());
        }

        internal override Vertex4f ConeAxis => new Vertex4f(_direction.x, _direction.y, _direction.z, _innerCos);

        internal override float ConeOuterCos => _outerCos;
    }
}
