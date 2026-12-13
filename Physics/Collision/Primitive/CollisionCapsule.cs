using OpenGL;
using ZetaExt;

namespace Physics
{
    /// <summary>
    /// # 충돌 캡슐 (CollisionCapsule)
    /// 중심 선분(축)과 반지름으로 정해지는 알약 모양. 축은 강체의 로컬 Z축이고 원점은 중심이다
    ///
    /// ## 충돌 방식
    /// - 구·상자·평면·캡슐 : 전용 함수 (`CollisionDetector.Capsule.cs`)
    /// - 원기둥·원뿔 : ④단계(MPR) 전까지 외접 상자(`Proxy`)로 상자와 같게 처리
    ///
    /// ## 속성 한눈에 보기
    /// > `CollisionPrimitive` 의 `Position`, `RigidBody` 는 그대로 쓴다
    ///
    /// | 이름 | 설명 |
    /// |---|---|
    /// | `Radius` | 반지름 (읽기 전용) |
    /// | `HalfLength` | 중심 선분의 반 길이 (읽기 전용, 반구 부분은 포함하지 않는다) |
    /// | `Axis` | 월드 공간의 축 단위벡터 |
    /// | `Top` / `Bottom` | 중심 선분의 양 끝점 (축의 + 쪽 / - 쪽, 반구의 중심) |
    ///
    /// ---
    /// > 전체 높이 = `2 * (HalfLength + Radius)`
    /// </summary>
    public class CollisionCapsule : CollisionPrimitive
    {
        /// <summary>반지름</summary>
        public float Radius { get; }

        /// <summary>중심 선분의 반 길이 (반구 부분은 포함하지 않는다)</summary>
        public float HalfLength { get; }

        /// <summary>월드 공간의 캡슐 축(단위벡터)</summary>
        public Vertex3f Axis { get; private set; } = new Vertex3f(0.0f, 0.0f, 1.0f);

        /// <summary>중심 선분의 + 쪽 끝점 (위쪽 반구의 중심)</summary>
        public Vertex3f Top { get; private set; } = Vertex3f.Zero;

        /// <summary>중심 선분의 - 쪽 끝점 (아래쪽 반구의 중심)</summary>
        public Vertex3f Bottom { get; private set; } = Vertex3f.Zero;

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="body">연결할 강체</param>
        /// <param name="radius">반지름</param>
        /// <param name="halfLength">중심 선분의 반 길이</param>
        public CollisionCapsule(RigidBody body, float radius, float halfLength) : base(body, PrimitiveType.Capsule)
        {
            Radius = radius;
            HalfLength = halfLength;
        }

        /// <summary>
        /// 강체의 현재 자세로 위치, 축, 양 끝점을 갱신한다.
        /// </summary>
        public override void UpdatePose()
        {
            Position = RigidBody.Position;
            Axis = RigidBody.TransformMatrix.Column2.xyz().Normalized;
            Top = Position + Axis * HalfLength;
            Bottom = Position - Axis * HalfLength;
        }
    }
}