using OpenGL;

namespace Physics.Collision
{
    /// <summary>
    /// 충돌 구
    /// </summary>
    public class CollisionSphere : CollisionPrimitive
    {
        float _radius;   // 반지름

        /// <summary>
        /// 구의 반지름
        /// </summary>
        public float Radius
        {
            get => _radius;
            set => _radius = value;
        }

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="body">연결할 강체</param>
        /// <param name="radius">반지름</param>
        public CollisionSphere(RigidBody body, float radius) : base(body, PrimitiveType.Sphere)
        {
            _radius = radius;
        }

        /// <summary>
        /// 강체의 위치로 갱신한다.
        /// </summary>
        public override void Refresh()
        {
            _position = _body.Position;
        }
    }
}