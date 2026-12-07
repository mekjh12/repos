using OpenGL;
using ZetaExt;

namespace Physics.Collision
{
    /// <summary>
    /// 충돌 평면
    /// </summary>
    public class CollisionPlane : CollisionPrimitive
    {
        Vertex3f _normal = new Vertex3f(0.0f, 0.0f, 1.0f);   // 평면의 법선 (단위벡터)
        float _distance;                     // 원점으로부터의 부호를 갖는 거리
        bool _isHalfPlane = true;            // 반평면 여부 (true면 법선 뒤쪽이 모두 고체)

        /// <summary>
        /// 평면의 법선 벡터
        /// </summary>
        public Vertex3f Normal
        {
            get => _normal;
            set => _normal = value.Normalized;
        }

        /// <summary>
        /// 평면의 원점까지의 부호를 갖는 거리
        /// </summary>
        public float Distance
        {
            get => _distance;
            set => _distance = value;
        }

        /// <summary>
        /// 반평면 여부. 반평면이면 법선 뒤쪽 전체가 고체이고, 아니면 얇은 양면 평면이다.
        /// </summary>
        public bool IsHalfPlane
        {
            get => _isHalfPlane;
            set => _isHalfPlane = value;
        }

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="body">연결할 강체</param>
        public CollisionPlane(RigidBody body) : base(body, PrimitiveType.Plane)
        {
        }

        /// <summary>
        /// 강체의 자세로 법선과 거리를 갱신한다. 법선은 강체의 로컬 Z축이다.
        /// </summary>
        public override void Refresh()
        {
            _position = _body.Position;
            _normal = _body.TransformMatrix.Column2.xyz().Normalized;
            _distance = _position.Dot(_normal);
        }

        /// <summary>
        /// 평면으로부터 점까지의 부호를 갖는 거리를 반환한다.
        /// </summary>
        /// <param name="point"></param>
        /// <returns></returns>
        public float SignedDistance(Vertex3f point)
        {
            return (_normal * point) - _distance;
        }
    }
}