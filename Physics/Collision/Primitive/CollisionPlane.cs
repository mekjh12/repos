using OpenGL;
using ZetaExt;

namespace Physics.Collision
{
    /// <summary>
    /// # 충돌 평면 (CollisionPlane)
    /// 법선과 원점으로부터의 거리로 정해지는 평면
    ///
    /// ## 동작
    /// - 법선은 강체의 로컬 Z축이다
    /// - `UpdatePose` 가 강체의 자세로 법선과 거리를 갱신한다
    ///
    /// ## 속성 한눈에 보기
    /// > `CollisionPrimitive` 의 `Position`, `RigidBody` 는 그대로 쓴다
    ///
    /// | 이름 | 설명 |
    /// |---|---|
    /// | `Normal` | 평면의 법선 단위벡터. 대입하면 정규화된다 |
    /// | `Distance` | 원점으로부터의 부호를 갖는 거리 |
    /// | `IsHalfPlane` | 반평면 여부. true 면 법선 뒤쪽이 모두 고체, false 면 얇은 양면 평면 |
    /// </summary>
    public class CollisionPlane : CollisionPrimitive
    {
        Vertex3f _normal = new Vertex3f(0.0f, 0.0f, 1.0f);   // 평면의 법선 (단위벡터). 대입할 때 정규화하므로 속성 뒤에 둔다

        /// <summary>평면의 법선 벡터 (대입하면 정규화된다)</summary>
        public Vertex3f Normal
        {
            get => _normal;
            set => _normal = value.Normalized;
        }

        /// <summary>평면의 원점까지의 부호를 갖는 거리</summary>
        public float Distance { get; set; }

        /// <summary>반평면 여부. 반평면이면 법선 뒤쪽 전체가 고체이고, 아니면 얇은 양면 평면이다.</summary>
        public bool IsHalfPlane { get; set; } = true;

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
        public override void UpdatePose()
        {
            Position = RigidBody.Position;
            _normal = RigidBody.TransformMatrix.Column2.xyz().Normalized;
            Distance = Position.Dot(_normal);
        }

        /// <summary>
        /// 평면으로부터 점까지의 부호를 갖는 거리를 반환한다.
        /// </summary>
        /// <param name="point">월드 좌표의 점</param>
        public float SignedDistance(Vertex3f point)
        {
            return (_normal * point) - Distance;
        }
    }
}