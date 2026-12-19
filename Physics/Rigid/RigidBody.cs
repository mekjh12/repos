using Geometry;
using OpenGL;
using Physics.Collision;
using Physics.Mathematics;
using System;
using ZetaExt;

namespace Physics
{
    /// <summary>
    /// # 강체 (RigidBody)
    /// `PhysicsBody` 의 선운동에 회전, 물질, 충돌 모양을 더한 클래스
    ///
    /// ## 적분
    /// 1. `IntegrateVelocity` : 선속도(부모) -> 토크로 각속도 갱신 -> 각 감쇠
    /// 2. `IntegratePosition` : 위치(부모) -> 자세 갱신 -> `CalculateDerivedData`
    /// 3. `ClearAccumulator` : 힘과 토크 누적기 비우기
    ///
    /// ## 위치 적분 뒤에 다시 계산하는 값
    /// - `TransformMatrix` : 월드 변환 행렬
    /// - `InverseInertiaTensorWorld` : 월드 관성텐서의 역행렬
    /// - `AABB` : 월드 바운딩 박스
    /// - `Primitive` : 충돌 원형
    ///
    /// ## 속성 한눈에 보기
    /// > `PhysicsBody` 의 속성(`Position`, `Velocity`, `InverseMass` 등)은 그대로 쓴다
    /// > 움직임 상태는 모두 월드 좌표
    ///
    /// ### 물질·모양
    /// - `Matter` : 물질 (비중, 마찰계수, 반발계수). 만들 때 정해진다 (읽기 전용)
    /// - `Volume` : 부피. 하위 클래스가 모양에 따라 정한다
    /// - `Primitive` : 충돌 원형. 하위 클래스가 생성자에서 한 번 연결한다
    ///
    /// ### 회전 상태
    /// - `Orientation` : 자세 쿼터니언
    /// - `Rotation` : 각속도 벡터
    /// - `AngularDamping` : 1초 뒤 남는 각속도 비율. 1은 감쇠 없음
    /// - `InverseInertiaTensorWorld` : 월드 관성텐서의 역행렬
    ///
    /// ### 변환·방향
    /// - `TransformMatrix` : 월드 변환 행렬 (읽기 전용)
    /// - `Forward` : 로컬 x축의 월드 방향
    /// - `Right` : 로컬 y축의 월드 방향
    /// - `Up` : 로컬 z축의 월드 방향
    ///
    /// ### 충돌 범위
    /// - `AABB` : 월드 바운딩 박스. 하위 클래스가 `Aabb.From*` 결과를 대입한다
    /// - `HasBounds` : 바운딩 박스가 계산되었는지. 엔진에 등록하면 true 가 된다
    ///
    /// ### 몸체 종류
    /// - `BodyType` : 동적 / 정적 / 키네마틱. 등록 전에만 바꿀 수 있다
    ///   - 정적·키네마틱으로 정하면 역질량과 역관성텐서가 0 이 된다
    ///
    /// ## 공개 함수
    /// - `RefreshDerivedData` : 위치·자세를 직접 바꾼 뒤 변환 행렬, AABB, 충돌 원형을 다시 계산한다
    ///   - 엔진이 등록할 때 한 번 부른다. 정적·키네마틱은 적분하지 않으므로 이것으로만 갱신된다
    ///
    /// ---
    /// ! `Orientation`, `AABB` 는 값 형식이라 읽으면 복사본이다
    ///   - 고칠 때는 복사 -> 수정 -> 다시 대입
    /// ! `HasBounds` 가 false 인 동안은 넓은 단계 충돌 검사에서 빠진다
    /// ! 비동적으로 정한 뒤 `Dynamic` 으로 되돌려도 질량은 복원되지 않는다
    /// TODO: 잠자기 (`_canSleep`, `_motion` 사용)
    /// </summary>
    public abstract class RigidBody : PhysicsBody
    {
        protected Vertex3f _angularAcceleration = Vertex3f.Zero;               // 마지막 적분에서 쓴 각가속도
        protected Vertex3f _torqueAccum = Vertex3f.Zero;                       // 이번 스텝에 누적된 토크
        protected Matrix3x3f _inverseInertiaTensor = Matrix3x3f.Identity;      // 로컬 관성텐서의 역행렬 (하위 클래스가 InitInertiaTensor 에서 지정)
        protected bool _canSleep = true;                                       // 휴면 가능 상태 (잠자기 단계에서 사용)
        protected float _motion = 1.0f;                                        // 운동량 이동 평균 (잠자기 단계에서 사용)
        BodyType _bodyType = BodyType.Dynamic;                                 // 몸체 종류 (등록 전에만 바꾼다)

        internal int SolverIndex;                                              // 해소기가 이번 스텝에 붙인 번호
        internal int SolverStamp;                                              // SolverIndex 가 유효한 스텝 번호
        internal int EngineSlot = -1;                                          // 엔진의 강체 슬롯 번호 (미등록이면 -1)

        /// <summary>강체의 물질 (비중, 마찰계수, 반발계수)</summary>
        public Matter Matter { get; }

        /// <summary>강체의 부피. 하위 클래스가 모양에 따라 정한다.</summary>
        public float Volume { get; protected set; } = 0.0f;

        /// <summary>월드공간에서의 각속도 벡터</summary>
        public Vertex3f Rotation { get; set; } = Vertex3f.Zero;

        /// <summary>각 감쇠 계수 (1초 뒤 남는 각속도 비율, 1 = 감쇠 없음)</summary>
        public float AngularDamping { get; set; } = 0.79f;

        /// <summary>월드공간에서의 자세 쿼터니언 (값 형식이므로 읽으면 복사본이다. 고치려면 복사해서 바꾼 뒤 다시 대입한다.)</summary>
        public Quaternion32 Orientation { get; set; } = Quaternion32.Identity;

        /// <summary>월드 변환 행렬</summary>
        public Matrix4x4f TransformMatrix { get; private set; } = Matrix4x4f.Identity;

        /// <summary>월드공간에서의 관성텐서의 역행렬</summary>
        public Matrix3x3f InverseInertiaTensorWorld { get; set; } = Matrix3x3f.Identity;

        /// <summary>월드공간의 바운딩 박스 (값 형식이므로 복사본이 반환된다). 하위 클래스가 Aabb.From* 결과를 대입한다.</summary>
        public Aabb AABB { get; protected set; }

        /// <summary>바운딩 박스가 계산되었는지 여부. 엔진에 등록하기 전에는 false이며, 이때는 넓은 단계 충돌 검사에서 제외된다.</summary>
        public bool HasBounds { get; private set; } = false;

        /// <summary>몸체 종류 (동적, 정적, 키네마틱). 등록 전에만 바꿀 수 있고, 비동적으로 정하면 역질량과 역관성텐서가 0 이 된다.</summary>
        public BodyType BodyType
        {
            get => _bodyType;
            set
            {
                if (value == _bodyType) return;
                if (IsRegistered) throw new InvalidOperationException("몸체 종류는 등록하기 전에만 바꿀 수 있습니다.");

                _bodyType = value;

                // 정적·키네마틱은 힘으로 움직이지 않으므로 역질량과 역관성텐서를 0 으로 한다.
                if (_bodyType != BodyType.Dynamic)
                {
                    InverseMass = 0.0f;
                    _inverseInertiaTensor = new Matrix3x3f();
                    InverseInertiaTensorWorld = new Matrix3x3f();
                }
            }
        }

        /// <summary>충돌 원형. 하위 클래스가 생성자에서 한 번 만들어 연결한다.</summary>
        public CollisionPrimitive Primitive { get; protected set; }

        /// <summary>강체가 앞으로 나가는 월드 방향 (로컬 x축)</summary>
        public Vertex3f Forward => TransformMatrix.Column0.xyz();

        /// <summary>강체의 오른쪽 월드 방향 (로컬 y축)</summary>
        public Vertex3f Right => TransformMatrix.Column1.xyz();

        /// <summary>강체의 위쪽 월드 방향 (로컬 z축)</summary>
        public Vertex3f Up => TransformMatrix.Column2.xyz();

        /// <summary>
        /// 생성자
        /// </summary>
        public RigidBody(Matter matter) : base()
        {
            Matter = matter;
        }

        /// <summary>
        /// 강체의 모양에 따라 관성텐서를 지정한다.
        /// </summary>
        protected abstract void InitInertiaTensor();

        /// <summary>
        /// 강체의 모양에 따라 AABB 바운딩볼륨을 계산한다. 구현은 AABB 에 Aabb.From* 결과를 대입한다.
        /// </summary>
        protected abstract void CalculateAABB();

        /// <summary>
        /// 강체의 모양에 따라 충돌 원형을 갱신한다.
        /// </summary>
        protected abstract void CalculateCollisionPrimitive();

        /// <summary>
        /// 선속도(PhysicsBody)에 더해 토크로 각속도를 갱신하고 각 감쇠를 적용한다.
        /// </summary>
        protected override void IntegrateVelocity(float duration)
        {
            // 선속도 적분
            base.IntegrateVelocity(duration);

            // 토크로 각속도 적분
            _angularAcceleration = InverseInertiaTensorWorld * _torqueAccum;
            Rotation += _angularAcceleration * duration;
            Rotation *= (float)Math.Pow(AngularDamping, duration);
        }

        /// <summary>
        /// 위치(PhysicsBody)와 자세를 갱신한 뒤 변환 행렬, 월드 관성텐서, AABB, 충돌 원형을 다시 계산한다.
        /// </summary>
        protected override void IntegratePosition(float duration)
        {
            // 선속도 적분
            base.IntegratePosition(duration);

            // q = q + dt/2 · ω · q (값 형식을 복사해 제자리에서 고친 뒤 되돌려 넣는다. 임시 객체 없음)
            Quaternion32 q = Orientation;
            q.AddScaledVector(Rotation, duration);
            Orientation = q;

            // 변환 행렬, 월드 관성텐서, AABB, 충돌 원형을 다시 계산한다.
            CalculateDerivedData();
        }

        /// <summary>
        /// 힘과 토크 누적기를 비운다.
        /// </summary>
        public override void ClearAccumulator()
        {
            // PhysicsBody 의 힘 누적기도 비운다.
            base.ClearAccumulator();

            // RigidBody 의 토크 누적기도 비운다.
            _torqueAccum = Vertex3f.Zero;
        }

        /// <summary>
        /// 위치나 자세를 직접 바꾼 뒤 변환 행렬, 월드 관성텐서, AABB, 충돌 원형을 다시 계산한다.
        /// - 엔진이 등록할 때 한 번 부른다 (정적·키네마틱은 적분하지 않으므로 이것으로만 갱신된다)
        /// - 키네마틱을 옮기거나 정적을 순간이동한 뒤에도 부른다
        /// </summary>
        public void RefreshDerivedData()
        {
            CalculateDerivedData();
        }

        /// <summary>
        /// 월드 좌표의 한 점에 월드 방향의 힘을 가한다. 힘과 토크로 나뉘어 누적된다.
        /// </summary>
        /// <param name="force">월드공간의 힘</param>
        /// <param name="point">월드공간의 작용점</param>
        public void AddForceAtPoint(Vertex3f force, Vertex3f point)
        {
            // 질량이 무한대인 정적 물체는 힘을 받지 않는다.
            if (InverseMass <= 0.0f) return;

            Vertex3f arm = point - Position;
            _forceAccum += force;
            _torqueAccum += arm.Cross(force);

            IsAwake = true;
        }

        /// <summary>
        /// 월드공간의 한 점에서의 속도 (선속도 + 각속도 × 팔)
        /// </summary>
        /// <param name="contactPoint">월드 좌표의 점</param>
        public Vertex3f GetWorldVelocity(Vertex3f contactPoint)
        {
            Vertex3f relativeContactPosition = contactPoint - Position;
            Vertex3f velocity = Rotation.Cross(relativeContactPosition);
            velocity += Velocity;
            return velocity;
        }

        /// <summary>
        /// 접촉점에서 법선 방향 단위 충격량이 만드는 법선 방향 속도 변화량 (선성분 + 회전성분)
        /// </summary>
        public float GetVelocityPerUnitImpulse(Vertex3f contactPoint, Vertex3f contactNormal)
        {
            Vertex3f relativeContactPosition = contactPoint - Position;
            Vertex3f torquePerUnitImpulse = relativeContactPosition.Cross(contactNormal);
            Vertex3f rotationPerUnitImpulse = InverseInertiaTensorWorld * torquePerUnitImpulse;
            Vertex3f velocityPerUnitImpulse = rotationPerUnitImpulse.Cross(relativeContactPosition);

            float angularComponent = velocityPerUnitImpulse * contactNormal;
            return angularComponent + InverseMass;
        }

        /// <summary>
        /// 물질의 비중과 부피로 질량을 계산한다.
        /// </summary>
        protected virtual void CalculateMass()
        {
            float mass = Matter.SpecificGravity * Volume;
            InverseMass = 1.0f / mass;
            Console.WriteLine($"물질의 질량 {mass}");
        }

        /// <summary>
        /// 변환 행렬, 월드 관성텐서, 바운딩볼륨, 충돌 원형을 계산한다.
        /// </summary>
        protected void CalculateDerivedData()
        {
            // 회전 쿼터니언을 정규화한다. (값 형식이므로 복사본을 고쳐서 되돌려 넣는다.)
            Quaternion32 q = Orientation;
            q.Normalize();
            Orientation = q;

            // 월드 변환 행렬을 계산한다. (값 형식이므로 복사본을 고쳐서 되돌려 넣는다.)
            TransformMatrix = q.ToMatrix4x4f(Position);

            // 월드 관성텐서의 역행렬을 계산한다. (값 형식이므로 복사본을 고쳐서 되돌려 넣는다.)
            InverseInertiaTensorWorld = TransformInertiaTensor(_inverseInertiaTensor, TransformMatrix);

            // 월드 바운딩 박스를 계산한다. (값 형식이므로 복사본을 고쳐서 되돌려 넣는다.)
            CalculateAABB();
            HasBounds = true;

            // 충돌 원형을 갱신한다. (값 형식이므로 복사본을 고쳐서 되돌려 넣는다.)
            CalculateCollisionPrimitive();
        }

        /// <summary>
        /// 로컬 관성텐서를 월드공간으로 변환한다. W = R·B·Rᵀ (R은 회전행렬이라 역행렬 = 전치)
        /// </summary>
        protected Matrix3x3f TransformInertiaTensor(Matrix3x3f inertiaLocalTensor, Matrix4x4f worldTransMatrix)
        {
            Matrix3x3f rot = worldTransMatrix.Rot3x3f();
            return rot * inertiaLocalTensor * rot.Transposed;
        }
    }
}