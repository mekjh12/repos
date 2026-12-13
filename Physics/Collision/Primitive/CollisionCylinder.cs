using OpenGL;
using ZetaExt;

namespace Physics.Collision
{
    /// <summary>
    /// # 충돌 원기둥 (CollisionCylinder)
    /// 축은 강체의 로컬 Z축이고 원점은 중심(무게중심)이다
    ///
    /// ## 충돌 방식
    /// - 평면·구 : 전용 해석식 (`CollisionDetector.CylinderAndHalfPlane`, `SphereAndCylinder`)
    /// - 상자·원기둥·원뿔 : ④단계(MPR) 전까지 외접 상자(`Proxy`)로 근사
    ///
    /// ## 속성 한눈에 보기
    /// > `CollisionPrimitive` 의 `Position`, `RigidBody` 는 그대로 쓴다
    ///
    /// | 이름 | 설명 |
    /// |---|---|
    /// | `Radius` | 반지름 (읽기 전용) |
    /// | `HalfHeight` | 반 높이, 로컬 Z축 방향 (읽기 전용) |
    /// | `Axis` | 월드 공간의 원기둥 축 단위벡터 |
    /// | `AxisX` / `AxisY` | 축에 수직인 월드 단위벡터. 밑면 테두리 점의 방향을 안정적으로 정하는 데 쓴다 |
    /// | `Proxy` | 임시 근사용 외접 상자 |
    /// </summary>
    public class CollisionCylinder : CollisionPrimitive
    {
        /// <summary>반지름</summary>
        public float Radius { get; }

        /// <summary>반 높이</summary>
        public float HalfHeight { get; }

        /// <summary>월드 공간의 원기둥 축(단위벡터)</summary>
        public Vertex3f Axis { get; private set; } = new Vertex3f(0.0f, 0.0f, 1.0f);

        /// <summary>월드 공간의 로컬 x축(단위벡터). 원기둥 축에 수직이다.</summary>
        public Vertex3f AxisX { get; private set; } = new Vertex3f(1.0f, 0.0f, 0.0f);

        /// <summary>월드 공간의 로컬 y축(단위벡터). 원기둥 축에 수직이다.</summary>
        public Vertex3f AxisY { get; private set; } = new Vertex3f(0.0f, 1.0f, 0.0f);

        /// <summary>볼록체끼리의 충돌(④단계 전)에 쓰는 임시 근사용 외접 상자</summary>
        public CollisionBox Proxy { get; }

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="body">연결할 강체</param>
        /// <param name="radius">반지름</param>
        /// <param name="halfHeight">반 높이</param>
        public CollisionCylinder(RigidBody body, float radius, float halfHeight) : base(body, PrimitiveType.Cylinder)
        {
            Radius = radius;
            HalfHeight = halfHeight;
            Proxy = new CollisionBox(body, new Vertex3f(radius, radius, halfHeight));
        }

        /// <summary>
        /// 강체의 현재 자세로 위치와 축을 갱신한다.
        /// </summary>
        public override void UpdatePose()
        {
            Position = RigidBody.Position;
            Matrix4x4f m = RigidBody.TransformMatrix;
            Axis = m.Column2.xyz().Normalized;
            AxisX = m.Column0.xyz().Normalized;
            AxisY = m.Column1.xyz().Normalized;
            Proxy.UpdatePose();
        }
    }
}