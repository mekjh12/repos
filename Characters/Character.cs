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
    /// | 걷는 속도로 방향과 행동을 정한다 | `UpdateAction` (`CharacterManager` 가 부른다) |
    /// | 네발짐승처럼 천천히 도는 종류의 방향을 정한다 | `CharacterSystem` (`Kind.TurnSpeed`) |
    /// | 모델에 위치와 방향을 베낀다 | `ApplyToModel` (`CharacterManager` 가 부른다) |
    ///
    /// ---
    /// > 위치의 원본은 `Motion.FootWorld` 이다. 모델 `Transform` 은 그리기용 사본이다
    /// > 곡괭이질처럼 행동을 직접 정할 때는 `IsActionLocked` 를 true 로 둔다 (모션을 바꾸지 않는다)
    /// ! 삭제된 캐릭터를 들고 있는 쪽(AI 의 추적 대상 등)은 `IsAlive` 를 확인한다
    /// </summary>
    public class Character
    {
        const float SPEED_SMOOTH_TIME = 0.1f;       // 걷기/달리기 판정에 쓰는 속도를 고르는 시간 (초). 프레임 시간이 튀어도 속도가 튀지 않게 한다
        const float SPEED_HYSTERESIS = 0.2f;        // 걷기 <-> 달리기 경계의 여유 비율. WalkSpeed 의 이 비율만큼 넘어야 바뀐다
        const float FALL_DELAY = 0.12f;             // 떨어지기 시작한 뒤 이 시간이 지나야 떨어지는 행동으로 바꾼다 (초). 낮은 턱에서 모션이 깜빡이지 않게 한다
        const float JUMP_BLEND = 0.08f;             // 점프 모션으로 넘어가는 시간 (초). 뛰는 순간이 늦어 보이지 않게 짧게 한다
        const float MIN_ROLL_PLAY = 0.8f;           // 구르기 모션의 가장 느린 재생 속도
        const float MAX_ROLL_PLAY = 3.0f;           // 구르기 모션의 가장 빠른 재생 속도
        const float WADE_PLAY = 0.45f;              // 물에서 아주 느려졌을 때 걷는 모션의 재생 속도
        const float ROLL_UPRIGHT = 0.12f;           // 구르기 모션에서 몸이 바로 선 것으로 보는 구간 (한 바퀴의 비율, 처음과 끝)
        const float MAX_ROLL_FINISH = 1.0f;         // 다 구른 뒤 몸이 바로 설 때까지 기다리는 최대 시간 (초)
        const float TURN_ENTER = 0.6f;              // 도는 빠르기가 `TurnSpeed` 의 이 비율을 넘으면 돌기 모션으로 바꾼다
        const float TURN_LEAVE = 0.3f;              // 이 비율보다 느리게 돌면 걷기 모션으로 돌아온다
        const float GAIT_BLEND = 0.2f;              // 걷기와 달리기를 바꾸는 시간 (초)
        const float TURN_BLEND = 0.45f;             // 돌기 모션으로 들어가고 나오는 시간 (초). 목을 천천히 굽히고 편다
        const float MIN_GAIT_PLAY = 0.4f;           // 걸음 모션의 가장 느린 재생 속도
        const float MAX_GAIT_PLAY = 1.8f;           // 걸음 모션의 가장 빠른 재생 속도
        const float MIN_ACTION_TIME = 0.25f;        // 걷기 <-> 달리기 모션을 한 번 바꾼 뒤 최소로 유지하는 시간 (초)

        readonly CharacterKind _kind;            // 종류 (공유)
        readonly CharacterMotion _motion;        // 물리가 읽고 쓰는 부분
        readonly CharacterStats _stats;          // 체력, 에너지
        readonly IAnimActor _model;              // 모델 (null = 모델 없음)
        float _stopTime;                         // 멈춰 있은 시간 (초)
        bool _isActionLocked;                    // 행동 잠금 (특수 동작 중)
        bool _isActivity;                        // `StartActivity` 로 몸짓을 하는 중인가
        bool _forceMotion;                       // 다음 갱신에서 행동이 같아도 모션을 다시 정해야 하는가
        float _smoothSpeed;                      // 고른 수평 속도 (m/s). 걷기/달리기 판정용
        float _actionTime;                       // 지금 행동이 된 뒤 지난 시간 (초)
        bool _isWadePlay;                        // 물에서 걷느라 모션을 느리게 재생하는 중인가
        float _rollFinishTime;                   // 다 구른 뒤 몸이 바로 서기를 기다린 시간 (초)
        bool _isGaitPlay;                        // 걸음 모션의 빠르기를 실제 속도에 맞추는 중인가
        string _motionName;                      // 모델에 마지막으로 정해 준 모션 이름 (같은 모션을 다시 정해 처음부터 재생되는 것을 막는다)

        internal float PendingSeconds;           // 아직 애니메이터에 쓰지 않은 시간 (초)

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

        /// <summary>보는 방향 (수평 단위 벡터). `Motion.Forward` 와 같다.</summary>
        public Vertex3f Forward => _motion.Forward;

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

        /// <summary>모델의 크기 배율. 사람마다 키를 조금씩 다르게 할 때 쓴다 (충돌은 바뀌지 않는다)</summary>
        public float ModelScale { get; set; } = 1.0f;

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

            _motion = new CharacterMotion(kind.Shape, footWorld)
            {
                IsPushable = !isPlayer,
                CanRoll = kind.CanRoll,
                JumpHeight = kind.JumpHeight,
                TurnSpeed = isPlayer ? 0.0f : kind.TurnSpeed,
                Acceleration = kind.Acceleration,
                YieldSpeed = kind.YieldSpeed
            };
            _stats = new CharacterStats(kind.MaxHealth, kind.MaxEnergy);
            _model = kind.ModelFactory != null ? kind.ModelFactory(name) : null;

            if (_model != null && kind.IdleMotion != null)
            {
                _model.SetMotion(kind.IdleMotion);
                _motionName = kind.IdleMotion;
            }
            ApplyToModel();
        }

        /// <summary>
        /// 풀 뜯기처럼 한자리에서 하는 몸짓을 시작한다. `StopActivity` 를 부를 때까지 되풀이하고, 이동 속도로 모션을 바꾸지 않는다.
        /// </summary>
        /// <param name="motionName">모션 이름</param>
        /// <param name="transitionDuration">넘어가는 시간 (초)</param>
        /// <returns>한 번의 길이 (초). 모델이나 모션이 없으면 0 이고 아무것도 하지 않는다</returns>
        public float StartActivity(string motionName, float transitionDuration = 0.35f)
        {
            Motionable motion = _model != null && motionName != null ? _model.AniRig.GetMotion(motionName) : null;
            if (motion == null) return 0.0f;

            IsActionLocked = true;
            _model.SetMotion(motionName, transitionDuration);
            _motionName = motionName;
            _isActivity = true;
            return motion.PeriodTime;
        }

        /// <summary>
        /// 몸짓을 그친다. 다음 갱신에서 이동 상태에 맞는 모션으로 돌아간다. 하고 있지 않으면 아무것도 하지 않는다.
        /// </summary>
        public void StopActivity()
        {
            if (!_isActivity) return;

            _isActivity = false;
            IsActionLocked = false;
        }

        /// <summary>
        /// 보는 방향을 바로 정한다. (처음 배치, 순간이동)
        /// </summary>
        /// <param name="forward">방향. 수평 성분만 쓴다. 0 이면 바꾸지 않는다</param>
        public void SetForward(Vertex3f forward)
        {
            _motion.SetForward(forward);
        }

        /// <summary>
        /// # 행동 정하기
        /// 이번 갱신에 스스로 걸은 속도(`Motion.WalkVelocity`)로 보는 방향과 행동을 정한다
        ///
        /// ## 순서
        /// 1. 움직이면 이동 방향으로 서서히 돈다 (`TurnRate`). `TurnSpeed` 가 있는 종류는 물리가 이미 돌렸다
        /// 2. 속도를 `SPEED_SMOOTH_TIME` 동안 고른다
        /// 3. 걷기 / 달리기는 `WalkSpeed` 둘레에 `SPEED_HYSTERESIS` 만큼 여유를 두어 정한다
        /// 4. 멈춘 지 `StopDelay` 가 지나면 대기로 바꾼다
        /// 5. 떨어진 지 `FALL_DELAY` 가 지나면 떨어지기로 바꾸고, 바닥에 닿으면 바로 푼다
        /// 6. 점프하면 바로 점프로 바꾸고, `JumpTime` 이 지나도 공중이면 떨어지기로 바꾼다
        /// 7. 구르기가 끝나도 몸이 바로 설 때까지는 구르기 모션을 잇는다
        /// 8. 행동이 바뀌어도 모션 이름이 같으면 모델의 모션은 그대로 둔다
        /// 9. 물에서 느려진 만큼 걷는 모션도 느리게 재생한다 (`Motion.WaterSpeed`)
        /// 10. 네발짐승은 걸음 모션을 실제 속도에 맞춰 재생하고, 크게 돌 때는 돌기 모션을 쓴다. 걸음끼리는 발의 박자를 이어 바꾼다
        ///
        /// ---
        /// > 다른 캐릭터에게 밀려난 이동은 세지 않는다. 서 있는 말을 밀어도 돌거나 걷지 않는다
        /// > 걷기와 달리기가 같은 모션이면 바뀔 때 모션이 다시 시작하지 않는다
        /// > 걷기와 달리기 사이는 바꾼 뒤 `MIN_ACTION_TIME` 동안 다시 바꾸지 않는다 (대기와의 전환은 바로)
        /// ! `IsActionLocked` 가 true 이면 속도만 갱신하고 행동은 바꾸지 않는다
        /// </summary>
        /// <param name="duration">지난 시간 (초)</param>
        internal void UpdateAction(float duration)
        {
            Vertex3f velocity = _motion.WalkVelocity;
            float speed = (float)Math.Sqrt(velocity.x * velocity.x + velocity.y * velocity.y);
            bool isMoving = speed > _kind.MoveThreshold;

            if (isMoving)
            {
                _stopTime = 0.0f;

                if (_motion.TurnSpeed <= 0.0f) TurnToward(velocity, speed, duration);
            }
            else
            {
                _stopTime += duration;
            }

            // 서 있다가 움직이기 시작한 프레임은 고른 값이 아니라 실제 속도로 시작한다 (처음 몇 프레임이 걷기로 잘못 판정되지 않게)
            if (Action == CharacterAction.Idle || !isMoving) _smoothSpeed = speed;
            else _smoothSpeed += (speed - _smoothSpeed) * Math.Min(1.0f, duration / SPEED_SMOOTH_TIME);

            _actionTime += duration;

            if (_isActionLocked)
            {
                UpdateGaitPlaySpeed(CharacterAction.Idle);
                UpdateWadePlaySpeed(false);
                UpdateRollPlaySpeed(false, speed);   // 특수 동작은 원래 빠르기로 재생한다
                return;
            }

            CharacterAction wanted = Action;
            if (_motion.IsRolling || IsFinishingRoll(duration)) wanted = CharacterAction.Roll;
            else if (!_motion.IsGrounded)
            {
                if (_motion.IsJumping && _motion.AirTime < _kind.JumpTime) wanted = CharacterAction.Jump;
                else if (_motion.AirTime >= FALL_DELAY) wanted = CharacterAction.Fall;
            }
            else if (isMoving)
            {
                // 현재 행동 쪽으로 여유를 둔다: 달리는 중이면 더 느려져야 걷기로, 걷는 중이면 더 빨라져야 달리기로 바뀐다
                float limit = _kind.WalkSpeed;
                if (Action == CharacterAction.Run) wanted = _smoothSpeed < limit * (1.0f - SPEED_HYSTERESIS) ? CharacterAction.Walk : CharacterAction.Run;
                else wanted = _smoothSpeed > limit * (1.0f + SPEED_HYSTERESIS) ? CharacterAction.Run : CharacterAction.Walk;
                if (wanted == CharacterAction.Walk && IsTurning()) wanted = CharacterAction.Turn;
            }
            else if (_stopTime > _kind.StopDelay || _forceMotion || !IsLocomotion(Action)) wanted = CharacterAction.Idle;

            UpdateGaitPlaySpeed(wanted);
            UpdateWadePlaySpeed(IsLocomotion(wanted));
            UpdateRollPlaySpeed(wanted == CharacterAction.Roll, speed);

            // 도는 쪽이 바뀌면 행동이 같아도 모션을 바꾼다
            string motionName = _kind.GetMotionName(wanted, _motion.TurningSpeed > 0.0f);
            bool isSideChanged = wanted == CharacterAction.Turn && motionName != _motionName;
            if (wanted == Action && !_forceMotion && !isSideChanged) return;

            // 걷기 <-> 달리기는 바꾼 직후에 다시 바꾸지 않는다 (대기로 가고 대기에서 오는 것은 바로)
            bool isLocomotionSwitch = IsLocomotion(wanted) && IsLocomotion(Action);
            if (isLocomotionSwitch && !_forceMotion && _actionTime < MIN_ACTION_TIME) return;

            bool force = _forceMotion;
            _forceMotion = false;
            bool isInStep = isLocomotionSwitch && !force && _kind.WalkMotionSpeed > 0.0f;
            float stepOffset = GetPhase(motionName) - GetPhase(_motionName);
            float gaitBlend = wanted == CharacterAction.Turn || Action == CharacterAction.Turn ? TURN_BLEND : GAIT_BLEND;
            Action = wanted;
            _actionTime = 0.0f;

            // 잠금 중에 호스트가 모션을 직접 바꿨을 수 있으므로 force 이면 같은 이름이어도 다시 정한다
            if (_model != null && motionName != null && (force || motionName != _motionName))
            {
                Motionable next = isInStep ? _model.AniRig.GetMotion(motionName) : null;
                if (next != null) _model.Animator.SetMotionInStep(next, stepOffset, gaitBlend);
                else if (wanted == CharacterAction.Jump) _model.SetMotion(motionName, JUMP_BLEND);
                else _model.SetMotion(motionName);
                _model.Animator.HoldsEnd = wanted == CharacterAction.Jump;   // 모션보다 오래 떠 있으면 끝 자세로 있는다 (처음으로 돌아가 튀지 않게)
                _motionName = motionName;
            }
        }

        /// <summary>
        /// 모델에 위치와 방향을 베낀다.
        /// </summary>
        internal void ApplyToModel()
        {
            if (_model == null) return;

            Vertex3f forward = _motion.Forward;
            if (!_motion.Shape.IsLong)
            {
                _model.Transform.SetPosition(_motion.FootWorld + forward * _kind.ModelOffset);
                if (ModelScale == 1.0f) _model.Transform.SetForward(forward);
                else
                {
                    // 위쪽을 새로 정해야 지난번 배율이 겹쳐 쌓이지 않는다
                    _model.Transform.SetForward(forward, new Vertex3f(0.0f, 0.0f, 1.0f));
                    _model.Transform.Scale(ModelScale);
                }
                return;
            }

            // 몸이 긴 캐릭터는 앞발과 뒷발이 딛은 땅에 맞춰 기울인다
            float slope = _motion.BodySlope;
            Vertex3f foot = _motion.FootWorld;
            Vertex3f ahead = new Vertex3f(forward.x, forward.y, slope);
            _model.Transform.SetPosition(new Vertex3f(foot.x, foot.y, foot.z + _motion.BodyLift) + ahead * _kind.ModelOffset);
            _model.Transform.SetForward(ahead, new Vertex3f(-forward.x * slope, -forward.y * slope, 1.0f));
        }

        /// <summary>돌기 모션을 쓸 만큼 빨리 도는 중인가</summary>
        private bool IsTurning()
        {
            if (_kind.TurnLeftMotion == null || _kind.TurnRightMotion == null) return false;
            return Math.Abs(_motion.TurningSpeed) > _motion.TurnSpeed * (Action == CharacterAction.Turn ? TURN_LEAVE : TURN_ENTER);
        }

        /// <summary>걸음 모션의 발 박자. 걷기와 오른쪽 돌기 모션이 0 이다.</summary>
        private float GetPhase(string motionName)
        {
            if (motionName == null) return 0.0f;
            if (motionName == _kind.RunMotion) return _kind.RunPhase;
            return motionName == _kind.TurnLeftMotion ? _kind.TurnLeftPhase : 0.0f;
        }

        /// <summary>걸음 모션의 빠르기를 실제로 걷고 도는 빠르기에 맞춘다. 서거나 다른 행동을 하면 원래 빠르기로 되돌린다.</summary>
        private void UpdateGaitPlaySpeed(CharacterAction action)
        {
            if (_model == null || _kind.WalkMotionSpeed <= 0.0f) return;

            float rate = 0.0f;
            if (action == CharacterAction.Walk) rate = _smoothSpeed / _kind.WalkMotionSpeed;
            else if (action == CharacterAction.Run && _kind.RunMotionSpeed > 0.0f) rate = _smoothSpeed / _kind.RunMotionSpeed;
            else if (action == CharacterAction.Turn && _kind.TurnMotionSpeed > 0.0f) rate = _smoothSpeed / _kind.TurnMotionSpeed;

            bool isGait = rate > 0.0f;
            if (isGait) _model.Animator.PlaySpeed = Math.Max(MIN_GAIT_PLAY, Math.Min(MAX_GAIT_PLAY, rate));
            else if (_isGaitPlay) _model.Animator.PlaySpeed = 1.0f;
            _isGaitPlay = isGait;
        }

        /// <summary>이동 방향으로 서서히 돈다.</summary>
        private void TurnToward(Vertex3f velocity, float speed, float duration)
        {
            Vertex3f forward = _motion.Forward;
            float t = Math.Min(1.0f, _kind.TurnRate * duration);
            float inverse = 1.0f / speed;
            float bx = forward.x * (1.0f - t) + velocity.x * inverse * t;
            float by = forward.y * (1.0f - t) + velocity.y * inverse * t;

            // 정반대로 돌 때 합이 0 이 되면 이동 방향으로 바로 맞춘다
            bool isOpposite = bx * bx + by * by < 0.001f * 0.001f;
            _motion.SetForward(isOpposite ? velocity : new Vertex3f(bx, by, 0.0f));
        }

        /// <summary>물리에서는 다 굴렀지만 몸이 아직 뒤집혀 있어 모션을 마저 돌려야 하는가</summary>
        private bool IsFinishingRoll(float duration)
        {
            if (_motion.IsRolling || Action != CharacterAction.Roll || _model == null || _kind.RollMotion == null)
            {
                _rollFinishTime = 0.0f;
                return false;
            }

            _rollFinishTime += duration;
            Motionable motion = _model.CurrentMotion;
            if (_rollFinishTime > MAX_ROLL_FINISH || motion == null || motion.PeriodTime <= 0.0f) return false;

            float turn = _model.MotionTime / motion.PeriodTime;
            return turn > ROLL_UPRIGHT && turn < 1.0f - ROLL_UPRIGHT;
        }

        /// <summary>구르기 모션의 빠르기를 구르는 속도에 맞춘다. 구르지 않으면 원래 빠르기로 되돌린다.</summary>
        private void UpdateRollPlaySpeed(bool isRolling, float speed)
        {
            if (_model == null || _kind.RollMotion == null || (!isRolling && Action != CharacterAction.Roll)) return;

            Motionable motion = _model.CurrentMotion;
            float period = motion != null && motion.Name == _kind.RollMotion ? motion.PeriodTime : 0.0f;
            _model.Animator.PlaySpeed = isRolling && period > 0.0f
                ? Math.Max(MIN_ROLL_PLAY, Math.Min(MAX_ROLL_PLAY, speed / _kind.RollLength * period))
                : 1.0f;
        }

        /// <summary>물에서 걷는 모션의 빠르기를 느려진 정도에 맞춘다. 물에서 나오거나 다른 행동을 하면 원래 빠르기로 되돌린다.</summary>
        private void UpdateWadePlaySpeed(bool isWalking)
        {
            bool isSlowed = isWalking && _motion.WaterSpeed < 1.0f && _kind.WalkMotionSpeed <= 0.0f;     // 실제 속도에 맞추는 종류는 이미 느리다
            if (_model == null || (!isSlowed && !_isWadePlay)) return;

            _model.Animator.PlaySpeed = isSlowed ? WADE_PLAY + (1.0f - WADE_PLAY) * _motion.WaterSpeed : 1.0f;
            _isWadePlay = isSlowed;
        }

        /// <summary>걷기, 달리기, 돌기인가</summary>
        private static bool IsLocomotion(CharacterAction action)
        {
            return action == CharacterAction.Walk || action == CharacterAction.Run || action == CharacterAction.Turn;
        }
    }
}