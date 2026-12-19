using OpenGL;
using System;
using System.Threading;
using ZetaExt;

namespace Physics
{
    /// <summary>
    /// # 물리 몸체 (PhysicsBody)
    /// 입자와 강체가 함께 쓰는 기반 클래스
    ///
    /// ## 적분
    /// - 반암시적 오일러: 속도 -> 위치 순서
    /// - `IntegrateVelocity` 와 `IntegratePosition` 으로 나눠 둔다 (나중에 해소기를 두 단계 사이에 넣기 위해)
    /// - `Integrate` 는 둘을 차례로 부른다
    ///
    /// ## 속성 한눈에 보기
    /// > 움직임 상태는 모두 월드 좌표
    ///
    /// ### 식별·관리
    /// - `Id` : 고유번호. 만들 때 정해지고 바뀌지 않는다 (읽기 전용)
    /// - `IsRegistered` : 엔진에 등록되었는지. 등록해야 힘을 걸 수 있다
    /// - `Life` : 남은 수명(초). 0보다 작아지면 엔진이 제거한다
    /// - `Color` : 디버그 그리기 색. 물리에는 영향이 없다
    /// - `Visible` : 디버그 그리기에 그릴지. false 여도 충돌은 그대로 처리된다
    ///
    /// ### 움직임 상태
    /// - `Position` : 무게중심의 위치(m)
    /// - `Velocity` : 선속도(m/s). 던질 때 직접 넣는다
    /// - `Acceleration` : 질량과 무관하게 더해지는 일정 가속도(m/s²). 중력용
    /// - `LastFrameAcceleration` : 지난 스텝에 실제로 쓴 가속도 (읽기 전용, 충돌 해소기가 읽는다)
    ///
    /// ### 질량
    /// - `InverseMass` : 질량의 역수. 0이면 무한 질량(움직이지 않는 물체)
    /// - `Mass` : 질량(kg). `InverseMass` 와 같은 값을 다른 형태로 읽고 쓴다
    /// - `HasFiniteMass` : 질량이 유한한지 (읽기 전용)
    ///
    /// ### 감쇠·상태
    /// - `LinearDamping` : 1초 뒤 남는 속도 비율. 0.99는 1초에 1%씩 느려짐, 1은 감쇠 없음
    /// - `IsAwake` : 깨어 있는지. false면 잠든 상태 (잠자기 기능에서 사용)
    /// </summary>
    public abstract class PhysicsBody
    {
        static int s_lastId = 0;                                     // 마지막으로 발급한 고유번호 (입자와 강체가 같은 번호 공간을 쓴다)

        protected Vertex3f _forceAccum = Vertex3f.Zero;              // 이번 스텝에 누적된 힘

        /// <summary>고유번호 (입자와 강체를 통틀어 겹치지 않는다, 1부터)</summary>
        public int Id { get; }

        /// <summary>무게중심의 월드 위치 (m)</summary>
        public Vertex3f Position { get; set; } = Vertex3f.Zero;

        /// <summary>선속도 (m/s)</summary>
        public Vertex3f Velocity { get; set; } = Vertex3f.Zero;

        /// <summary>질량과 무관하게 더해지는 일정 가속도 (m/s², 중력 등)</summary>
        public Vertex3f Acceleration { get; set; } = Vertex3f.Zero;

        /// <summary>지난 스텝에 실제로 쓴 가속도 (일정 가속도 + 힘 × 역질량)</summary>
        public Vertex3f LastFrameAcceleration { get; protected set; } = Vertex3f.Zero;

        /// <summary>질량의 역수 (0 = 무한 질량)</summary>
        public float InverseMass { get; set; } = 1.0f;

        /// <summary>
        /// 선형 감쇠 계수 (1초 뒤 남는 속도 비율, 1 = 감쇠 없음)
        /// Damping(감쇠)은 가만히 둬도 속도가 조금씩 줄어들게 하는 장치입니다. 
        /// 공기 저항 같은 것을 아주 단순하게 흉내 낸다고 보면 됩니다
        /// </summary>
        public float LinearDamping { get; set; } = 0.99f;

        /// <summary>깨어 있는지 여부 (false = 잠자기)</summary>
        public bool IsAwake { get; set; } = true;

        /// <summary>엔진(보관소)에 등록되었는지 여부</summary>
        public bool IsRegistered { get; set; } = false;

        /// <summary>디버그 렌더링 색상 (물리와 무관)</summary>
        public Vertex3f Color { get; set; } = Vertex3f.Zero;

        /// <summary>디버그 렌더링에 그릴지 여부 (물리와 무관. false 여도 충돌은 그대로 처리된다)</summary>
        public bool Visible { get; set; } = true;

        /// <summary>남은 수명 (초, 0보다 작아지면 엔진이 제거)</summary>
        public float Life { get; set; } = float.MaxValue;

        /// <summary>질량 (kg, 무한 질량은 float.MaxValue, 0 이하를 넣으면 무한 질량)</summary>
        public float Mass
        {
            get => InverseMass <= 0.0f ? float.MaxValue : 1.0f / InverseMass;
            set => InverseMass = (value <= 0.0f || value == float.MaxValue) ? 0.0f : 1.0f / value;
        }

        /// <summary>질량이 유한한지 여부</summary>
        public bool HasFiniteMass => InverseMass > 0.0f;

        /// <summary>
        /// 생성자. 고유번호와 임의의 디버그 색상을 정한다.
        /// </summary>
        protected PhysicsBody()
        {
            Id = Interlocked.Increment(ref s_lastId);
            Color = Rand.NextColor3f;
        }

        /// <summary>
        /// 속도 적분 → 위치 적분 → 힘 누적기 비우기를 한 번에 한다.
        /// </summary>
        public void Integrate(float duration)
        {
            IntegrateVelocity(duration);
            IntegratePosition(duration);
            ClearAccumulator();
        }

        /// <summary>
        /// 누적된 힘과 일정 가속도로 속도를 갱신하고 감쇠를 적용한다.<br/>
        /// 무한 질량이면 가속하지 않는다. (속도는 그대로 두므로 직접 준 속도로는 움직인다.)
        /// </summary>
        protected virtual void IntegrateVelocity(float duration)
        {
            // 무한 질량이면 가속하지 않는다. (속도는 그대로 두므로 직접 준 속도로는 움직인다.)
            if (InverseMass <= 0.0f)
            {
                LastFrameAcceleration = Vertex3f.Zero;
                return;
            }

            // 이번 스텝에 실제로 쓴 가속도 = 일정 가속도 + 힘 × 역질량
            LastFrameAcceleration = Acceleration + _forceAccum * InverseMass;

            // 이번 스텝에 실제로 쓴 가속도로 속도를 갱신
            Velocity += LastFrameAcceleration * duration;

            // 감쇠 적용 (1초 뒤 남는 속도 비율)
            Velocity *= (float)Math.Pow(LinearDamping, duration);
        }

        /// <summary>
        /// 속도로 위치를 갱신한다.
        /// </summary>
        protected virtual void IntegratePosition(float duration)
        {
            Position += Velocity * duration;
        }

        /// <summary>
        /// 무게중심에 힘을 더한다. 무한 질량이면 무시한다.
        /// </summary>
        public void AddForce(Vertex3f force)
        {
            // 무한 질량이면 힘을 더하지 않는다. (속도는 그대로 두므로 직접 준 속도로는 움직인다.)
            if (InverseMass <= 0.0f) return;

            // 여러 힘이 누적되어도 힘의 총합이 벡터의 합이므로 그냥 더한다. 별도로 힘을 합치는 로직은 필요 없다.
            _forceAccum += force;
        }

        /// <summary>
        /// 이번 스텝의 힘 누적기를 비운다.
        /// </summary>
        public virtual void ClearAccumulator()
        {
            _forceAccum = Vertex3f.Zero;
        }
    }
}