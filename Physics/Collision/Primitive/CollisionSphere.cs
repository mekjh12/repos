using OpenGL;

namespace Physics.Collision
{
    /// <summary>
    /// # 충돌 구 (CollisionSphere)
    /// 반지름 하나로 정해지는 구
    ///
    /// ## 속성 한눈에 보기
    /// > `CollisionPrimitive` 의 `Position`, `RigidBody` 는 그대로 쓴다
    ///
    /// - `Radius` : 구의 반지름
    /// </summary>
    public class CollisionSphere : CollisionPrimitive
    {
        /// <summary>구의 반지름</summary>
        public float Radius { get; set; }

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="body">연결할 강체</param>
        /// <param name="radius">반지름</param>
        public CollisionSphere(RigidBody body, float radius) : base(body, PrimitiveType.Sphere)
        {
            Radius = radius;
        }

        /// <summary>
        /// 강체의 위치로 갱신한다.
        /// </summary>
        public override void UpdatePose()
        {
            Position = RigidBody.Position;
        }
    }
}