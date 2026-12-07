using OpenGL;

namespace Physics.Collision
{
    /// <summary>
    /// 충돌 원형의 종류. 값의 순서가 디스패치 테이블의 행/열 순서이며,
    /// 쌍의 두 원형은 값이 작은 쪽이 먼저 오도록 정렬되어 처리된다.
    /// </summary>
    public enum PrimitiveType
    {
        Sphere = 0,
        Box = 1,
        Cylinder = 2,
        Cone = 3,
        Plane = 4,
    }

    /// <summary>
    /// 충돌 원형.<br/>
    /// 원형은 강체를 만들 때 한 번 만들어 강체와 연결하고, 매 스텝에는 <see cref="Refresh"/>로 위치와 축만 갱신한다.
    /// </summary>
    public abstract class CollisionPrimitive
    {
        /// <summary>
        /// 원형 종류의 수 (디스패치 테이블의 한 변의 크기)
        /// </summary>
        public const int TYPE_COUNT = 5;

        readonly PrimitiveType _type;   // 원형의 종류
        protected RigidBody _body;      // 연결된 강체
        protected Vertex3f _position;   // 월드 공간의 위치

        /// <summary>
        /// 원형의 종류
        /// </summary>
        public PrimitiveType Type
        {
            get => _type;
        }

        /// <summary>
        /// 충돌 원형의 월드 공간의 위치
        /// </summary>
        public Vertex3f Position
        {
            get => _position;
            set => _position = value;
        }

        /// <summary>
        /// 연결된 강체
        /// </summary>
        public RigidBody RigidBody
        {
            get => _body;
            set => _body = value;
        }

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="body">연결할 강체</param>
        /// <param name="type">원형의 종류</param>
        protected CollisionPrimitive(RigidBody body, PrimitiveType type)
        {
            _body = body;
            _type = type;
        }

        /// <summary>
        /// 강체의 현재 위치와 자세로 원형의 월드 데이터(위치, 축 등)를 갱신한다.
        /// 강체가 Integrate에서 파생 데이터를 계산한 직후에 호출된다.
        /// </summary>
        public abstract void Refresh();
    }
}