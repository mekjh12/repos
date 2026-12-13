using OpenGL;

namespace Physics
{
    /// <summary>
    /// # 충돌 원형의 종류 (PrimitiveType)
    /// 값의 순서가 디스패치 테이블의 행/열 순서이다
    ///
    /// - 쌍의 두 원형은 값이 작은 쪽이 먼저 오도록 정렬되어 처리된다
    ///
    /// ! `Plane` 은 항상 맨 끝 값이어야 한다 (`CollideWithPlane` 이 `DISPATCH[종류, Plane]` 으로 찾는다)
    /// </summary>
    public enum PrimitiveType
    {
        Sphere = 0,
        Box = 1,
        Cylinder = 2,
        Cone = 3,
        Capsule = 4,
        Plane = 5,
    }

    /// <summary>
    /// # 충돌 원형 (CollisionPrimitive)
    /// 강체의 충돌 모양을 나타내는 추상 클래스
    ///
    /// ## 동작
    /// 1. 강체를 만들 때 원형을 한 번 만들어 강체와 연결한다
    /// 2. 매 스텝에는 `UpdatePose` 로 위치와 축만 갱신한다
    ///
    /// ## 속성 한눈에 보기
    /// | 이름 | 설명 |
    /// |---|---|
    /// | `Type` | 원형의 종류 (읽기 전용) |
    /// | `Position` | 월드 공간의 위치 |
    /// | `RigidBody` | 연결된 강체 |
    ///
    /// ---
    /// > `UpdatePose` 는 강체가 적분에서 파생 데이터를 계산한 직후에 불린다
    /// </summary>
    public abstract class CollisionPrimitive
    {
        /// <summary>원형 종류의 수 (디스패치 테이블의 한 변의 크기)</summary>
        public const int TYPE_COUNT = 6;

        /// <summary>원형의 종류</summary>
        public PrimitiveType Type { get; }

        /// <summary>충돌 원형의 월드 공간의 위치</summary>
        public Vertex3f Position { get; set; }

        /// <summary>연결된 강체</summary>
        public RigidBody RigidBody { get; set; }

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="body">연결할 강체</param>
        /// <param name="type">원형의 종류</param>
        protected CollisionPrimitive(RigidBody body, PrimitiveType type)
        {
            RigidBody = body;
            Type = type;
        }

        /// <summary>
        /// 강체의 현재 위치와 자세로 원형의 월드 데이터(위치, 축 등)를 갱신한다.
        /// </summary>
        public abstract void UpdatePose();
    }
}