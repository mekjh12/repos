using Animate;
using OpenGL;
using Physics.Characters;
using System;

namespace Characters
{
    /// <summary>
    /// 그릴 때의 단계. 거리와 시야로 정해진다.
    /// </summary>
    public enum CharacterLod
    {
        Hidden = 0,     // 그리지 않는다. 애니메이터도 돌리지 않는다
        Reduced = 1,    // 그리지만 애니메이터를 몇 프레임에 한 번만 돌린다
        Full = 2        // 매 프레임 애니메이터를 돌린다
    }

    /// <summary>
    /// # 캐릭터 (Character)
    /// 캐릭터 한 명의 원본. 위치(이동), 행동, 수치, 모델을 한 곳에 가진다
    ///
    /// ## 누가 무엇을 하나
    /// | 하는 일 | 누가 |
    /// |---|---|
    /// | 원하는 속도를 정한다 | 플레이어는 호스트, NPC 는 AI (`Motion.DesiredVelocity`) |
    /// | 충돌을 반영해 위치와 속도를 정한다 | `CharacterSystem` (물리) |
    /// | 속도로 방향과 행동을 정한다 | `UpdateAction` (`CharacterManager` 가 부른다) |
    /// | 모델에 위치와 방향을 베낀다 | `ApplyToModel` (`CharacterManager` 가 부른다) |
    ///
    /// ---
    /// > 위치의 원본은 `Motion.FootWorld` 이다. 모델 `Transform` 은 그리기용 사본이다
    /// > 곡괭이질처럼 행동을 직접 정할 때는 `IsActionLocked` 를 true 로 둔다 (모션을 바꾸지 않는다)
    /// ! 삭제된 캐릭터를 들고 있는 쪽(AI 의 추적 대상 등)은 `IsAlive` 를 확인한다
    /// </summary>
    public class Character
    {
        readonly CharacterKind _kind;            // 종류 (공유)
        readonly CharacterMotion _motion;        // 물리가 읽고 쓰는 부분
        readonly CharacterStats _stats;          // 체력, 에너지
        readonly IAnimActor _model;              // 모델 (null = 모델 없음)
        Vertex3f _forward = new Vertex3f(0.0f, -1.0f, 0.0f);   // 보는 방향 (수평 단위 벡터)
        float _stopTime;                         // 멈춰 있은 시간 (초)
        bool _isActionLocked;                    // 행동 잠금 (특수 동작 중)
        bool _forceMotion;                       // 다음 갱신에서 행동이 같아도 모션을 다시 정해야 하는가

        internal int PendingMs;                  // 아직 애니메이터에 쓰지 않은 시간 (밀리초)

        /// <summary>칸 번호. 플레이어는 0.</summary>
        public int Slot { get; internal set; }

        /// <summary>이름</summary>
        public string Name { get; }

        /// <summary>플레이어인가 (0번)</summary>
        public bool IsPlayer { get; }

        /// <summary>살아 있는가. 삭제되면 false.</summary>
        public bool IsAlive { get; internal set; } = true;

        /// <summary>종류</summary>
        public CharacterKind Kind => _kind;

        /// <summary>물리가 읽고 쓰는 부분 (위치, 속도, 원하는 속도)</summary>
        public CharacterMotion Motion => _motion;

        /// <summary>체력, 에너지</summary>
        public CharacterStats Stats => _stats;

        /// <summary>모델 (null = 모델 없음)</summary>
        public IAnimActor Model => _model;

        /// <summary>발 위치 (월드). `Motion.FootWorld` 와 같다.</summary>
        public Vertex3f FootWorld => _motion.FootWorld;

        /// <summary>보는 방향 (수평 단위 벡터)</summary>
        public Vertex3f Forward => _forward;

        /// <summary>지금 행동</summary>
        public CharacterAction Action { get; private set; } = CharacterAction.Idle;

        /// <summary>
        /// 행동을 바꾸지 않을지 여부. 기본 false.
        /// - 곡괭이질 같은 특수 동작 중에는 true 로 두면 이동 속도로 모션을 바꾸지 않는다
        /// - true 에서 false 로 풀면 다음 갱신에서 지금 행동에 맞는 모션을 다시 정한다
        /// </summary>
        public bool IsActionLocked
        {
            get => _isActionLocked;
            set
            {
                if (_isActionLocked && !value) _forceMotion = true;
                _isActionLocked = value;
            }
        }

        /// <summary>그릴 때의 단계. `CharacterManager.PrepareRender` 가 정한다.</summary>
        public CharacterLod Lod { get; internal set; } = CharacterLod.Hidden;

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="kind">종류</param>
        /// <param name="name">이름</param>
        /// <param name="footWorld">처음 발 위치 (월드)</param>
        /// <param name="isPlayer">플레이어인가 (플레이어는 서로 밀 때 밀리지 않는다)</param>
        public Character(CharacterKind kind, string name, Vertex3f footWorld, bool isPlayer)
        {
            if (kind == null) throw new ArgumentNullException(nameof(kind));

            _kind = kind;
            Name = name;
            IsPlayer = isPlayer;

            _motion = new CharacterMotion(kind.Radius, kind.Height, footWorld) { IsPushable = !isPlayer };
            _stats = new CharacterStats(kind.MaxHealth, kind.MaxEnergy);
            _model = kind.ModelFactory != null ? kind.ModelFactory(name) : null;

            if (_model != null && kind.IdleMotion != null) _model.SetMotion(kind.IdleMotion);
            ApplyToModel();
        }

        /// <summary>
        /// 보는 방향을 바로 정한다. (처음 배치, 순간이동)
        /// </summary>
        /// <param name="forward">방향. 수평 성분만 쓴다. 0 이면 바꾸지 않는다</param>
        public void SetForward(Vertex3f forward)
        {
            float length = (float)Math.Sqrt(forward.x * forward.x + forward.y * forward.y);
            if (length < 0.001f) return;

            _forward = new Vertex3f(forward.x / length, forward.y / length, 0.0f);
        }

        /// <summary>
        /// 이번 갱신의 실제 속도로 보는 방향과 행동을 정한다.
        /// 1. 움직이면 이동 방향으로 서서히 돈다 (`TurnRate`)
        /// 2. 속도로 걷기 / 달리기를 정하고, 멈춘 지 `StopDelay` 가 지나면 대기로 바꾼다
        /// 3. 행동이 바뀔 때만 모델의 모션을 바꾼다
        /// </summary>
        /// <param name="duration">지난 시간 (초)</param>
        internal void UpdateAction(float duration)
        {
            Vertex3f velocity = _motion.Velocity;
            float speed = (float)Math.Sqrt(velocity.x * velocity.x + velocity.y * velocity.y);
            bool isMoving = speed > _kind.MoveThreshold;

            if (isMoving)
            {
                _stopTime = 0.0f;

                float t = Math.Min(1.0f, _kind.TurnRate * duration);
                float inverse = 1.0f / speed;
                float bx = _forward.x * (1.0f - t) + velocity.x * inverse * t;
                float by = _forward.y * (1.0f - t) + velocity.y * inverse * t;
                float length = (float)Math.Sqrt(bx * bx + by * by);

                // 정반대로 돌 때 합이 0 이 되면 이동 방향으로 바로 맞춘다
                _forward = length > 0.001f
                    ? new Vertex3f(bx / length, by / length, 0.0f)
                    : new Vertex3f(velocity.x * inverse, velocity.y * inverse, 0.0f);
            }
            else
            {
                _stopTime += duration;
            }

            if (_isActionLocked) return;

            CharacterAction wanted = Action;
            if (isMoving) wanted = speed > _kind.WalkSpeed ? CharacterAction.Run : CharacterAction.Walk;
            else if (_stopTime > _kind.StopDelay || _forceMotion) wanted = CharacterAction.Idle;

            if (wanted == Action && !_forceMotion) return;

            _forceMotion = false;
            Action = wanted;
            string motionName = _kind.GetMotionName(wanted);
            if (_model != null && motionName != null) _model.SetMotion(motionName);
        }

        /// <summary>
        /// 모델에 위치와 방향을 베낀다.
        /// </summary>
        internal void ApplyToModel()
        {
            if (_model == null) return;

            _model.Transform.SetPosition(_motion.FootWorld);
            _model.Transform.SetForward(_forward);
        }
    }
}