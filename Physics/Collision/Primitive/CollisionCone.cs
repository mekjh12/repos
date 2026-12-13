using OpenGL;
using ZetaExt;

namespace Physics.Collision
{
    /// <summary>
    /// # 충돌 원뿔 (CollisionCone)
    /// 축은 강체의 로컬 Z축이고 원점은 무게중심이다
    ///
    /// ## 좌표
    /// - 밑면 중심 : 로컬 z = -h/4
    /// - 꼭짓점 : 로컬 z = +3h/4
    ///
    /// ## 충돌 방식
    /// - 평면·구 : 전용 해석식 (`CollisionDetector.ConeAndHalfPlane`, `SphereAndCone`)
    /// - 상자·원기둥·원뿔 : ④단계(MPR) 전까지 외접 상자(`Proxy`)로 근사
    ///
    /// ## 속성 한눈에 보기
    /// > `CollisionPrimitive` 의 `Position`, `RigidBody` 는 그대로 쓴다
    ///
    /// | 이름 | 설명 |
    /// |---|---|
    /// | `Radius` | 밑면 반지름 (읽기 전용) |
    /// | `Height` | 전체 높이 (읽기 전용) |
    /// | `BaseZ` | 무게중심 기준 로컬 밑면 중심의 z (-h/4) |
    /// | `ApexZ` | 무게중심 기준 로컬 꼭짓점의 z (+3h/4) |
    /// | `SlantLength` | 빗변 길이 (밑면 테두리에서 꼭짓점까지) |
    /// | `Axis` | 월드 공간의 원뿔 축 단위벡터 (밑면에서 꼭짓점 방향) |
    /// | `AxisX` / `AxisY` | 축에 수직인 월드 단위벡터. 밑면 테두리 점의 방향을 안정적으로 정하는 데 쓴다 |
    /// | `Proxy` | 임시 근사용 외접 상자 (중심은 무게중심에서 +h/4) |
    /// </summary>
    public class CollisionCone : CollisionPrimitive
    {
        /// <summary>밑면 반지름</summary>
        public float Radius { get; }

        /// <summary>전체 높이</summary>
        public float Height { get; }

        /// <summary>빗변 길이 (밑면 테두리에서 꼭짓점까지)</summary>
        public float SlantLength { get; }

        /// <summary>무게중심 기준 로컬 밑면 중심의 z (-h/4)</summary>
        public float BaseZ => Height * -0.25f;

        /// <summary>무게중심 기준 로컬 꼭짓점의 z (+3h/4)</summary>
        public float ApexZ => Height * 0.75f;

        /// <summary>월드 공간의 원뿔 축(단위벡터, 밑면에서 꼭짓점 방향)</summary>
        public Vertex3f Axis { get; private set; } = new Vertex3f(0.0f, 0.0f, 1.0f);

        /// <summary>월드 공간의 로컬 x축(단위벡터). 원뿔 축에 수직이다.</summary>
        public Vertex3f AxisX { get; private set; } = new Vertex3f(1.0f, 0.0f, 0.0f);

        /// <summary>월드 공간의 로컬 y축(단위벡터). 원뿔 축에 수직이다.</summary>
        public Vertex3f AxisY { get; private set; } = new Vertex3f(0.0f, 1.0f, 0.0f);

        /// <summary>볼록체끼리의 충돌(④단계 전)에 쓰는 임시 근사용 외접 상자</summary>
        public CollisionBox Proxy { get; }

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="body">연결할 강체</param>
        /// <param name="radius">밑면 반지름</param>
        /// <param name="height">전체 높이</param>
        public CollisionCone(RigidBody body, float radius, float height) : base(body, PrimitiveType.Cone)
        {
            Radius = radius;
            Height = height;
            SlantLength = (float)System.Math.Sqrt(radius * radius + height * height);
            Proxy = new CollisionBox(body, new Vertex3f(radius, radius, height * 0.5f));
            Proxy.LocalCenter = new Vertex3f(0.0f, 0.0f, height * 0.25f);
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