using Animate;
using OpenGL;
using System;
using Characters;

namespace KoreaVillage
{
    /// <summary>
    /// 동물이 지금 하는 짓
    /// </summary>
    public enum AnimalState
    {
        Rest = 0,   // 서서 쉰다
        Graze,      // 풀을 뜯는다
        Walk,       // 고른 자리로 걸어간다
        Drink,      // 물을 마신다
        Alert,      // 고개를 들고 본다
        Startle,    // 놀라 앞발을 든다
        Flee,       // 달아난다
        Led,        // 고삐에 끌려 사람을 따라간다
        Board,      // 배에 오르거나 내린다
        Aboard      // 배에 서 있다
    }

    /// <summary>
    /// # 동물 한 마리 (Animal)
    /// 무엇을 할지 정해서 `Character` 에 원하는 속도와 몸짓을 넘긴다. 움직임과 충돌은 물리가 한다
    ///
    /// ## 하는 짓의 흐름
    /// ```
    /// 쉬기 -> 자리 고르기 -> 걷기 -> 풀 뜯기 -> 쉬기 ...
    ///                          `-> 물가 -> 물 마시기
    /// 사람이 다가옴 -> 멈추고 보기 -> (가만히 있으면) 마음을 놓고 하던 짓으로
    /// 빨리 다가옴, 돌이 곁을 지나감 -> 달아나기 -> 보기
    /// 돌에 맞음 -> 앞발 들기 -> 달아나기
    /// 고삐를 잡음 -> 따라가기 -> (놓으면) 그 자리에 서서 쉬기
    ///                   `-> 사람이 배 뒤쪽으로 감 -> 배에 오르기 -> 배에 서 있기 -> (고삐를 잡고 내리면) 따라 내리기
    /// ```
    ///
    /// ---
    /// > 땅을 살피는 일(자리 고르기, 물 찾기)은 비싸서 `AnimalSystem` 이 한 프레임에 한 마리만 하게 한다
    /// > 밤에는 거의 서서 쉰다
    /// > 줄에 매인 동물(`Tether`)은 줄 안에서만 다니고, 물을 찾아가지 않으며, 놀라도 멀리 달아나지 못한다
    /// > 짐을 실은 동물(`LoadId`)은 달리지 못한다. 짐은 놓거나 매어도 그대로 있다
    /// > 배에 오르면 고삐가 저절로 풀린다. 배에 있는 동안에는 놀라지 않고 돌아다니지 않는다 (`BoatPassage`)
    /// > 고삐에 끌리는 동물(`Lead`)은 사람과 `LEAD_GAP` 만큼 떨어져 따라가고, 집의 마루나 방에는 올라가지 않는다
    /// </summary>
    public class Animal
    {
        const float ARRIVE_DISTANCE = 0.45f;        // 이만큼 남으면 멈추기 시작한다 (m). 서서히 멈추며 가는 거리이다
        const float STOPPED_SPEED = 0.06f;          // 이보다 느리면 멈춘 것으로 본다 (m/s)
        const float LOOK_INTERVAL = 0.25f;          // 앞을 살피는 간격 (초)
        const float LOOK_AHEAD = 1.7f;              // 걸을 때 앞을 살피는 거리 (m, 몸 가운데에서)
        const float STUCK_TIME = 2.0f;              // 이만큼 나아가지 못하면 그만둔다 (초)
        const float STUCK_DISTANCE = 0.4f;          // 그동안 이보다 적게 움직였으면 막힌 것이다 (m)
        const float MAX_FLEE_TIME = 7.0f;           // 달아나는 최대 시간 (초)
        const float MIN_FLEE_TIME = 1.5f;           // 달아나는 최소 시간 (초)
        const float FLEE_REST_TIME = 0.7f;          // 놀란 뒤 다시 놀라지 않는 시간 (초)
        const float ALERT_TIME = 2.5f;              // 보고 있는 시간 (초)
        const float USED_TIME = 5.0f;               // 사람이 곁에 이만큼 있으면 마음을 놓는다 (초)
        const float USED_FORGET = 8.0f;             // 사람이 이만큼 멀어지면 다시 낯설어한다 (m)
        const float FIDGET_CHANCE = 0.35f;          // 쉴 때 몸짓을 하는 비율
        const float TETHER_MARGIN = 0.25f;          // 매인 동물이 줄 끝에서 남겨 두는 거리 (m)
        const float STAKE_DISTANCE = 0.9f;          // 말뚝에서 이만큼 떨어진 곳으로 간다 (m)
        const float TETHERED_FLEE_SPEED = 2.2f;     // 매인 동물이 놀라 움직이는 속도의 한도 (m/s). 줄에 세게 걸리지 않게 한다
        const float TETHER_PULL_SPEED = 0.8f;       // 줄 밖에서 매였을 때 줄이 짧아지는 빠르기 (m/s)
        const float LEAD_GAP = 2.4f;                // 끌려갈 때 사람과 몸 가운데 사이의 거리 (m). 주둥이가 사람의 등 뒤에 온다
        const float LEAD_GAP_TIME = 0.4f;           // 빨리 갈수록 더 떨어지는 정도 (초)
        const float LEAD_START = 0.6f;              // 서 있다가 이만큼 더 멀어지면 걷기 시작한다 (m)
        const float LEAD_STOP = 0.15f;              // 이만큼 남으면 멈춘다 (m)
        const float LEAD_GAIN = 1.5f;               // 벌어진 거리만큼 더 빨리 걷는 정도 (1/초)
        const float LEAD_MIN_SPEED = 0.5f;          // 따라갈 때의 가장 느린 속도 (m/s)
        const float LEAD_ACCELERATION = 5.0f;       // 끌려갈 때 빨라지고 느려지는 정도 (m/s²)
        const float LEAD_TURN_SPEED = 120.0f;       // 끌려갈 때 도는 빠르기 (초당 도)
        const float LEAD_YIELD_SPEED = 0.7f;        // 끌려갈 때 사람이 밀면 비켜서는 빠르기 (m/s)
        const float LEAD_FLOOR_REACH = 1.2f;        // 앞에 마루가 있는지 살피는 거리 (m). 빨리 갈수록 더 멀리 본다
        const float LEAD_STUCK_TIME = 1.2f;         // 따라가려는데 이만큼 나아가지 못하면 막힌 것이다 (초)
        const float LEAD_STUCK_DISTANCE = 0.2f;     // 그동안 이보다 적게 움직였으면 막힌 것이다 (m)
        const float RELEASED_ROAM = 8.0f;           // 고삐를 놓은 자리에서 돌아다니는 거리 (m)
        const float BOARD_WAIT = 1.6f;              // 오를 차례를 기다리며 이물에서 떨어져 서는 거리 (m)
        const float ABOARD_YIELD_SPEED = 0.0001f;   // 배에서 사람이 밀 때 비켜서는 빠르기 (m/s). 0 이면 바로 밀려나므로 아주 작게 둔다
        const float NO_MOTION_TIME = 4.0f;          // 모션이 없을 때 한 번으로 보는 시간 (초)
        const float ACTIVITY_BLEND = 0.35f;         // 몸짓으로 넘어가는 시간 (초)
        const float STARTLE_BLEND = 0.15f;          // 놀라는 몸짓으로 넘어가는 시간 (초)

        readonly Character _character;              // 몸
        readonly AnimalKind _kind;                  // 종류
        readonly AnimalSystem _system;              // 땅과 다른 동물을 묻는 곳
        readonly Random _random;                    // 고르는 난수
        Vertex3f _home;                             // 집 (세운 자리)
        Vertex3f _goal;                             // 가려는 자리
        AnimalState _arrival;                       // 다 가서 할 짓
        float _timer;                               // 지금 하는 짓의 남은 시간 (초)
        float _lookTimer;                           // 앞을 살피기까지 남은 시간 (초)
        float _stuckTimer;                          // 막혔는지 보기까지 남은 시간 (초)
        Vertex3f _stuckFrom;                        // 막혔는지 볼 때의 시작 자리
        float _thirst;                              // 물을 마신 뒤 지난 시간 (초)
        Vertex3f _threat;                           // 무서운 것이 있던 자리
        float _fleeTime;                            // 달아난 시간 (초)
        Vertex3f _fleeDirection;                    // 달아나는 방향
        float _panicDelay;                          // 다른 동물을 따라 놀라기까지 남은 시간 (초). 0 이하이면 없다
        float _calmTime;                            // 놀란 뒤 지난 시간 (초)
        float _nearTime;                            // 사람이 곁에 있은 시간 (초)
        float _tether;                              // 줄 안에서 몸 가운데가 다닐 수 있는 거리 (m). 0 이면 매이지 않았다
        bool _isUsedToPlayer;                       // 곁의 사람에게 마음을 놓았는가
        float _roamRadius;                          // 집에서 돌아다니는 거리 (m)
        readonly LeadTrail _trail = new LeadTrail();      // 끌고 가는 사람의 발자취
        Character _leader;                          // 고삐를 잡은 사람. null 이면 끌려가지 않는다
        BoatPassage _passage;                       // 배에 오르내리는 길. 배에 있지 않으면 null
        bool _isFollowing;                          // 끌려가며 걷는 중인가 (false 이면 사람 곁에 서 있다)

        /// <summary>몸</summary>
        public Character Character => _character;

        /// <summary>종류</summary>
        public AnimalKind Kind => _kind;

        /// <summary>지금 하는 짓</summary>
        public AnimalState State { get; private set; } = AnimalState.Rest;

        /// <summary>집. 여기에서 `AnimalKind.RoamRadius` 안을 돌아다닌다.</summary>
        public Vertex3f Home
        {
            get => _home;
            set => _home = value;
        }

        /// <summary>줄에 매여 있는가</summary>
        public bool IsTethered => _tether > 0.0f;

        /// <summary>고삐에 끌려가는 중인가. 돌에 맞아 놀라면 저절로 풀린다</summary>
        public bool IsLed => _leader != null;

        /// <summary>등에 실은 짐의 번호. 0 이면 빈 등이다. 무엇인지는 호스트가 정한다. 짐을 실으면 `AnimalKind.LoadedSpeed` 보다 빨리 가지 못한다</summary>
        public int LoadId { get; set; }

        /// <summary>타고 있거나 오르내리는 배. 없으면 null</summary>
        public Boat Boat => _passage?.Boat;

        /// <summary>이물 앞에서 오를 차례를 기다리는가</summary>
        public bool IsAtBoat { get; private set; }

        /// <summary>그때 사람이 배의 뒤쪽으로 비켜 주었는가. 그런데도 오르지 못하면 이물이 뭍에서 먼 것이다</summary>
        public bool IsBoatClear { get; private set; }

        /// <summary>끌려가다 나무나 담에 막혔는가</summary>
        public bool IsLeadStuck { get; private set; }

        /// <summary>끌려가다 집의 마루나 방 앞에서 버티고 섰는가</summary>
        public bool IsAtFloor { get; private set; }

        /// <summary>
        /// 생성자
        /// </summary>
        internal Animal(Character character, AnimalKind kind, AnimalSystem system, int seed)
        {
            _character = character;
            _kind = kind;
            _system = system;
            _random = new Random(seed);
            _home = character.FootWorld;
            _roamRadius = kind.RoamRadius;
            _calmTime = FLEE_REST_TIME;
            _thirst = kind.ThirstTime * Next(0.2f, 0.9f);
            _timer = Next(0.5f, 4.0f);      // 함께 세운 동물이 한꺼번에 움직이지 않게 한다
        }

        /// <summary>
        /// 말뚝에 맨다. 말뚝이 집이 된다. 끌려가던 중이면 고삐를 놓은 것이 된다.
        /// 줄 밖에 서 있으면 말뚝 쪽으로 걸어온다.
        /// </summary>
        /// <param name="stake">말뚝의 자리 (월드)</param>
        /// <param name="reach">말뚝에서 몸 가운데가 벗어날 수 있는 거리 (m). 0 이면 푼다</param>
        public void Tether(Vertex3f stake, float reach)
        {
            _home = stake;
            _tether = Math.Max(0.0f, reach);
            _leader = null;
            LeavePassage();

            float distance = GetDistance(_character.FootWorld, stake);
            _character.Motion.TetherCenter = stake;
            _character.Motion.TetherLength = _tether > 0.0f ? Math.Max(_tether, distance) : 0.0f;
            if (_tether > 0.0f && distance > _tether)
            {
                _goal = stake + (_character.FootWorld - stake) * (_tether * 0.5f / distance);
                BeginWalk(AnimalState.Rest);
            }
            else if (State == AnimalState.Led || State == AnimalState.Board || State == AnimalState.Aboard) BeginRest(Next(3.0f, 8.0f), false);
        }

        /// <summary>
        /// 고삐를 잡고 끌기 시작한다. 매여 있었으면 줄을 푼다.
        /// </summary>
        /// <param name="leader">고삐를 잡은 사람</param>
        public void Lead(Character leader)
        {
            if (leader == null) throw new ArgumentNullException(nameof(leader));

            if (_passage != null)
            {
                _leader = leader;       // 배에서는 그대로 서 있다가, 사람이 내리면 따라 내린다
                _trail.Clear();
                return;
            }

            Tether(_character.FootWorld, 0.0f);
            _leader = leader;
            _trail.Clear();
            _panicDelay = 0.0f;
            BeginLed();
        }

        /// <summary>
        /// 고삐를 놓는다. 그 자리가 집이 되어 가까이에서만 돌아다닌다. 끌려가지 않으면 아무것도 하지 않는다.
        /// </summary>
        public void LetGo()
        {
            if (!IsLed) return;
            if (_passage != null)
            {
                _leader = null;         // 배에 그대로 있는다. 오르내리던 중이면 마저 한다
                return;
            }

            Release();
            _isUsedToPlayer = true;     // 놓자마자 사람을 낯설어하지 않는다
            BeginRest(Next(4.0f, 10.0f), false);
        }

        /// <summary>
        /// 고삐가 달린 자리 (월드). 모델이 자세를 정한 뒤에 부른다.
        /// </summary>
        /// <param name="halter">고삐의 자리</param>
        /// <returns>모델이나 뼈가 없으면 false</returns>
        public bool TryGetHalter(out Vertex3f halter)
        {
            Matrix4x4f world;
            bool isFound = TryGetBone(_kind.HalterBone, out world);
            halter = isFound ? new Vertex3f(world[3, 0], world[3, 1], world[3, 2]) : _character.FootWorld;
            return isFound;
        }

        /// <summary>
        /// 짐을 놓는 등의 자세 (월드). 모델이 자세를 정한 뒤에 부른다.
        /// </summary>
        /// <param name="saddle">원점은 등의 윗면, X 는 앞, Y 는 왼쪽, Z 는 위 (m)</param>
        /// <returns>모델이나 뼈가 없으면 false</returns>
        public bool TryGetSaddle(out Matrix4x4f saddle)
        {
            if (!TryGetBone(_kind.SaddleBone, out saddle)) return false;

            saddle = saddle * _kind.SaddleTransform;
            return true;
        }

        /// <summary>
        /// 무서운 것을 알린다. 달아난다.
        /// </summary>
        /// <param name="from">무서운 것의 자리 (월드)</param>
        /// <param name="isHit">몸에 맞았는가. 맞았으면 앞발을 들며 놀란 뒤 달아난다</param>
        public void Frighten(Vertex3f from, bool isHit)
        {
            if (_passage != null || _calmTime < FLEE_REST_TIME || State == AnimalState.Startle) return;
            if (IsLed && !isHit) return;        // 사람이 고삐를 잡고 있으면 스쳐 가는 것에는 놀라지 않는다
            if (IsLed) Release();               // 맞으면 고삐를 뿌리친다

            _threat = from;
            _panicDelay = 0.0f;
            _system.SpreadPanic(this, from);
            if (isHit && _kind.StartleMotion != null && State != AnimalState.Flee) BeginStartle();
            else BeginFlee();
        }

        /// <summary>
        /// 한 프레임을 갱신한다. 원하는 속도를 정한다.
        /// </summary>
        /// <param name="duration">지난 시간 (초)</param>
        /// <param name="player">플레이어 (없으면 null)</param>
        internal void Update(float duration, Character player)
        {
            _timer -= duration;
            _thirst += duration;
            _calmTime += duration;
            if (_panicDelay > 0.0f)
            {
                _panicDelay -= duration;
                if (_panicDelay <= 0.0f && _passage == null && State != AnimalState.Flee && State != AnimalState.Startle) BeginFlee();
            }
            if (player != null && !IsLed && _passage == null) WatchPlayer(player, duration);
            if (IsTethered && _character.Motion.TetherLength > _tether)
                _character.Motion.TetherLength = Math.Max(_tether, _character.Motion.TetherLength - TETHER_PULL_SPEED * duration);

            switch (State)
            {
                case AnimalState.Walk:
                    UpdateWalk(duration);
                    break;
                case AnimalState.Flee:
                    UpdateFlee(duration);
                    break;
                case AnimalState.Led:
                    UpdateLed(duration);
                    break;
                case AnimalState.Board:
                case AnimalState.Aboard:
                    UpdatePassage();
                    break;
                case AnimalState.Graze:
                    Vertex3f ahead = _character.FootWorld + _character.Forward * LOOK_AHEAD;
                    _lookTimer -= duration;
                    if (_lookTimer <= 0.0f)
                    {
                        _lookTimer = 1.0f;
                        _goal = IsWalkable(ahead) && IsInTether(ahead - _character.Forward) ? ahead : _character.FootWorld;     // 앞이 막히면 제자리에서 뜯는다
                    }
                    bool isOpen = GetDistance(_goal, _character.FootWorld) > ARRIVE_DISTANCE;
                    SetVelocity(_character.Forward, isOpen ? _kind.GrazeSpeed : 0.0f);
                    if (_timer <= 0.0f) ChooseNext();
                    break;
                case AnimalState.Startle:
                    Stop();
                    if (_timer <= 0.0f) BeginFlee();
                    break;
                default:
                    Stop();
                    if (_timer <= 0.0f) ChooseNext();
                    break;
            }
        }

        /// <summary>
        /// 다른 동물을 따라 조금 뒤에 달아난다.
        /// </summary>
        internal void Panic(Vertex3f from)
        {
            if (IsLed || _passage != null || _panicDelay > 0.0f || _calmTime < FLEE_REST_TIME || State == AnimalState.Flee || State == AnimalState.Startle) return;

            _threat = from;
            _panicDelay = Next(0.15f, 0.6f);
        }

        // 사람이 다가오는지 본다.
        private void WatchPlayer(Character player, float duration)
        {
            Vertex3f foot = _character.FootWorld;
            float dx = foot.x - player.FootWorld.x;
            float dy = foot.y - player.FootWorld.y;
            float distance = (float)Math.Sqrt(dx * dx + dy * dy);
            if (distance > USED_FORGET)
            {
                _isUsedToPlayer = false;
                _nearTime = 0.0f;
            }
            if (distance > _kind.FearDistance || distance < 0.001f || State == AnimalState.Startle) return;

            Vertex3f velocity = player.Motion.WalkVelocity;
            float closing = (velocity.x * dx + velocity.y * dy) / distance;     // 다가오는 빠르기
            if (closing > _kind.FearSpeed)
            {
                Frighten(player.FootWorld, false);
                return;
            }
            if (State == AnimalState.Flee)
            {
                _threat = player.FootWorld;     // 달아나는 동안에는 가까운 사람을 피한다
                return;
            }

            if (distance > _kind.AlertDistance) return;
            _nearTime += duration;
            if (_nearTime > USED_TIME) _isUsedToPlayer = true;
            if (_isUsedToPlayer) return;

            if (State != AnimalState.Alert) BeginAlert();
            _timer = Math.Max(_timer, 0.5f);        // 마음을 놓을 때까지 보고 있는다
        }

        // 다음에 할 짓을 고른다. 땅을 살펴야 하는데 차례가 아니면 다음 프레임에 다시 온다.
        private void ChooseNext()
        {
            if (!_system.TryTakeTurn())
            {
                if (State != AnimalState.Rest) BeginRest(0.0f, false);
                return;
            }

            if (_system.IsNight && _random.NextDouble() < 0.85)
            {
                BeginRest(Next(12.0f, 30.0f), true);
                return;
            }

            if (_kind.DrinkMotion != null && _thirst > _kind.ThirstTime && !IsTethered)
            {
                if (TryFindWater(out _goal))
                {
                    BeginWalk(AnimalState.Drink);
                    return;
                }
                _thirst = _kind.ThirstTime * 0.5f;      // 둘레에 물이 없다. 한참 뒤에 다시 찾는다
            }

            double pick = _random.NextDouble();
            bool canGraze = CanGraze();
            if (canGraze && State != AnimalState.Graze && pick < 0.3) BeginGraze();
            else if (pick < 0.65 && TryPickGoal(out _goal)) BeginWalk(_random.NextDouble() < 0.85 ? AnimalState.Graze : AnimalState.Rest);
            else BeginRest(Next(6.0f, 16.0f), true);
        }

        private void BeginRest(float time, bool canFidget)
        {
            Enter(AnimalState.Rest);
            _timer = time;
            if (canFidget && _kind.FidgetMotion != null && _random.NextDouble() < FIDGET_CHANCE)
                _timer = StartActivity(_kind.FidgetMotion, ACTIVITY_BLEND);
        }

        private void BeginGraze()
        {
            Enter(AnimalState.Graze);
            _lookTimer = 0.0f;
            _timer = StartActivity(_kind.GrazeMotion, ACTIVITY_BLEND) * _random.Next(3, 8);     // 한 번 고개를 숙였다 드는 것을 몇 번 되풀이한다
        }

        private void BeginDrink()
        {
            Enter(AnimalState.Drink);
            _thirst = 0.0f;
            _timer = StartActivity(_kind.DrinkMotion, ACTIVITY_BLEND) * _random.Next(2, 5);
        }

        private void BeginAlert()
        {
            Enter(AnimalState.Alert);
            _timer = ALERT_TIME;
        }

        private void BeginStartle()
        {
            Enter(AnimalState.Startle);
            _timer = StartActivity(_kind.StartleMotion, STARTLE_BLEND);
        }

        private void BeginWalk(AnimalState arrival)
        {
            Enter(AnimalState.Walk);
            _arrival = arrival;
            _lookTimer = LOOK_INTERVAL;
            _stuckTimer = STUCK_TIME;
            _stuckFrom = _character.FootWorld;
        }

        private void BeginFlee()
        {
            Enter(AnimalState.Flee);
            _fleeTime = 0.0f;
            _lookTimer = 0.0f;
            _calmTime = 0.0f;
            _character.Motion.Acceleration = _kind.FleeAcceleration;
            _character.Motion.TurnSpeed = _kind.FleeTurnSpeed;
        }

        // 하는 짓을 바꾼다. 앞의 몸짓은 그치고 걸음은 평소대로 되돌린다.
        private void Enter(AnimalState state)
        {
            _character.StopActivity();
            _character.Motion.Acceleration = _kind.Body.Acceleration;
            _character.Motion.TurnSpeed = _kind.Body.TurnSpeed;
            _character.Motion.YieldSpeed = _kind.Body.YieldSpeed;
            State = state;
        }

        // 고른 자리로 걸어간다. 앞이 막히거나 나아가지 못하면 그만둔다.
        private void UpdateWalk(float duration)
        {
            Vertex3f foot = _character.FootWorld;
            float dx = _goal.x - foot.x;
            float dy = _goal.y - foot.y;
            float distance = (float)Math.Sqrt(dx * dx + dy * dy);

            // 다 왔으면 멈춘 뒤에 할 짓을 한다. 지나쳤을 때에도 돌아가지 않는다
            bool isPast = distance < 1.5f && dx * _character.Forward.x + dy * _character.Forward.y < 0.0f;
            if (distance < ARRIVE_DISTANCE || isPast)
            {
                Stop();
                Vertex3f velocity = _character.Motion.WalkVelocity;
                if (velocity.x * velocity.x + velocity.y * velocity.y > STOPPED_SPEED * STOPPED_SPEED) return;

                if (_arrival == AnimalState.Graze && CanGraze()) BeginGraze();
                else if (_arrival == AnimalState.Drink) BeginDrink();
                else BeginRest(Next(4.0f, 10.0f), true);
                return;
            }

            _lookTimer -= duration;
            if (_lookTimer <= 0.0f)
            {
                _lookTimer = LOOK_INTERVAL;
                Vertex3f ahead = foot + _character.Forward * Math.Min(LOOK_AHEAD, distance);
                bool isBlocked = !IsWalkable(ahead) && IsWalkable(foot) && dx * _character.Forward.x + dy * _character.Forward.y > 0.7f * distance;
                if (isBlocked)
                {
                    BeginRest(Next(0.5f, 2.0f), false);
                    return;
                }
            }

            _stuckTimer -= duration;
            if (_stuckTimer <= 0.0f)
            {
                if (GetDistance(foot, _stuckFrom) < STUCK_DISTANCE)
                {
                    BeginRest(Next(1.0f, 3.0f), false);
                    return;
                }
                _stuckTimer = STUCK_TIME;
                _stuckFrom = foot;
            }
            SetVelocity(new Vertex3f(dx / distance, dy / distance, 0.0f), _kind.WalkSpeed);
        }

        // 고삐를 잡은 사람을 따라간다. 곧장 갈 수 있으면 곧장, 아니면 사람이 지나온 길로 간다.
        private void UpdateLed(float duration)
        {
            if (!_leader.IsAlive)
            {
                LetGo();
                return;
            }

            Vertex3f foot = _character.FootWorld;
            Vertex3f leader = _leader.FootWorld;
            _trail.Update(leader, foot);
            if (TryBoard(leader, foot)) return;

            _lookTimer -= duration;
            if (_lookTimer <= 0.0f)
            {
                _lookTimer = LOOK_INTERVAL;
                if (IsLeadClear(foot, leader)) _trail.Clear();
                IsAtFloor = IsFloorAhead(foot, leader);
            }

            Vertex3f next = _trail.GetNext(leader);
            float distance = GetDistance(foot, next);
            Vertex3f direction = distance > 0.01f ? new Vertex3f((next.x - foot.x) / distance, (next.y - foot.y) / distance, 0.0f) : _character.Forward;

            // 사람이 멀어지는 빠르기에, 벌어진 거리만큼 더한다
            float direct = GetDistance(foot, leader);
            float length = _trail.GetLength(foot, leader);
            Vertex3f velocity = _leader.Motion.Velocity;
            float away = direct > 0.01f ? Math.Max(0.0f, (velocity.x * (leader.x - foot.x) + velocity.y * (leader.y - foot.y)) / direct) : 0.0f;
            if (!_isFollowing && length > LEAD_GAP + LEAD_START) BeginFollow();
            else if (_isFollowing && (direct < LEAD_GAP || (length < LEAD_GAP + LEAD_STOP && away < LEAD_MIN_SPEED))) _isFollowing = false;

            if (!_isFollowing || IsAtFloor)
            {
                IsLeadStuck = false;
                _stuckTimer = LEAD_STUCK_TIME;
                _stuckFrom = foot;
                Stop();
                return;
            }

            _stuckTimer -= duration;
            if (_stuckTimer <= 0.0f)
            {
                IsLeadStuck = GetDistance(foot, _stuckFrom) < LEAD_STUCK_DISTANCE;
                _stuckTimer = LEAD_STUCK_TIME;
                _stuckFrom = foot;
            }
            float speed = away + (length - LEAD_GAP - away * LEAD_GAP_TIME) * LEAD_GAIN;
            SetVelocity(direction, Math.Max(LEAD_MIN_SPEED, Math.Min(LimitSpeed(_kind.FleeSpeed), speed)));
        }

        // 따라가기 시작한다.
        private void BeginLed()
        {
            Enter(AnimalState.Led);
            _character.Motion.Acceleration = LEAD_ACCELERATION;
            _character.Motion.TurnSpeed = LEAD_TURN_SPEED;
            _character.Motion.YieldSpeed = LEAD_YIELD_SPEED;
            _lookTimer = 0.0f;
            _isFollowing = false;
            IsLeadStuck = IsAtFloor = IsAtBoat = false;
        }

        // 사람이 배에 탔고 이물 앞에 와 있으면 오르거나 차례를 기다린다. 따로 할 것이 없으면 false.
        private bool TryBoard(Vertex3f leader, Vertex3f foot)
        {
            IsAtBoat = false;
            Boat boat = _system.Boats?.FindAboard(leader);
            if (boat == null || !BoatPassage.IsAtBow(boat, foot)) return false;

            if (BoatPassage.IsOpen(_system.Boats, boat) && BoatPassage.HasRoom(boat, leader) && _system.FindAboard(boat) == null)
            {
                _passage = new BoatPassage(_system.Boats, boat);
                BeginPassage(AnimalState.Board);
                UpdatePassage();
                return true;
            }

            boat.GetLocal(foot.x, foot.y, out float forward, out _);
            if (forward > BoatHull.END + BOARD_WAIT) return false;
            IsAtBoat = true;
            IsBoatClear = BoatPassage.HasRoom(boat, leader);
            IsLeadStuck = IsAtFloor = _isFollowing = false;
            Stop();
            return true;
        }

        // 배에 오르내리거나 서 있는다. 배가 없어지면 그 자리에 남는다.
        private void UpdatePassage()
        {
            if (!_passage.IsValid)
            {
                LeavePassage();
                if (IsLed) BeginLed();
                else BeginRest(Next(1.0f, 3.0f), false);
                return;
            }

            if (_leader != null && !_leader.IsAlive) _leader = null;
            if (IsLed) _trail.Update(_leader.FootWorld, _character.FootWorld);
            if (State == AnimalState.Aboard && IsLed && _system.Boats.FindAboard(_leader.FootWorld) != _passage.Boat && BoatPassage.IsOpen(_system.Boats, _passage.Boat))
            {
                _passage.Leave();
                BeginPassage(AnimalState.Board);
            }

            _character.Motion.DesiredVelocity = _passage.Update(_character.FootWorld, _character.Forward, out float height);
            _character.Motion.GuideHeight = height;
            if (_passage.IsResting && State == AnimalState.Board)
            {
                _leader = null;
                BeginPassage(AnimalState.Aboard);
            }
            else if (_passage.IsDone)
            {
                LeavePassage();
                _isUsedToPlayer = true;
                if (IsLed)
                {
                    BeginLed();
                    BeginFollow();
                }
                else
                {
                    Release();
                    BeginRest(Next(4.0f, 10.0f), false);
                }
            }
        }

        private void BeginPassage(AnimalState state)
        {
            Enter(state);
            _character.Motion.TurnSpeed = LEAD_TURN_SPEED;
            _character.Motion.YieldSpeed = ABOARD_YIELD_SPEED;
            IsLeadStuck = IsAtFloor = IsAtBoat = false;
        }

        // 다시 땅을 살피며 걷는다.
        private void LeavePassage()
        {
            _passage = null;
            _character.Motion.GuideHeight = null;
        }

        // 갈 길에 집의 기단이나 마루가 있는가. 멈추는 데 드는 거리만큼 미리 본다. 이미 올라와 있으면 내려가게 둔다.
        private bool IsFloorAhead(Vertex3f foot, Vertex3f leader)
        {
            const float STEP = 0.7f;            // 살피는 간격 (m)
            Vertex3f velocity = _character.Motion.WalkVelocity;
            float speed = (float)Math.Sqrt(velocity.x * velocity.x + velocity.y * velocity.y);
            float reach = LEAD_FLOOR_REACH + speed * LOOK_INTERVAL + speed * speed * 0.5f / LEAD_ACCELERATION;
            int count = (int)Math.Ceiling(reach / STEP);
            bool isAhead = false;
            for (int i = 1; i <= count && !isAhead; i++)
                isAhead = _system.GetGround(_trail.GetAhead(foot, leader, reach * i / count), _kind) == AnimalGround.Floor;
            return isAhead && _system.GetGround(foot, _kind) != AnimalGround.Floor;
        }

        private void BeginFollow()
        {
            _isFollowing = true;
            _stuckTimer = LEAD_STUCK_TIME;
            _stuckFrom = _character.FootWorld;
        }

        // 고삐가 풀린다. 그 자리가 집이 된다.
        private void Release()
        {
            _leader = null;
            _home = _character.FootWorld;
            _roamRadius = Math.Min(RELEASED_ROAM, _kind.RoamRadius);
            IsLeadStuck = IsAtFloor = IsAtBoat = false;
        }

        // 무서운 것에서 멀어진다. 막힌 쪽은 피한다.
        private void UpdateFlee(float duration)
        {
            _fleeTime += duration;
            _calmTime = 0.0f;
            bool isSafe = GetDistance(_character.FootWorld, _threat) > _kind.SafeDistance && _fleeTime > MIN_FLEE_TIME;
            bool isHeld = IsTethered && _fleeTime > 0.3f && GetDistance(_character.FootWorld, _home) > _tether - 0.1f;      // 줄이 팽팽해졌다
            if (isSafe || isHeld || _fleeTime > MAX_FLEE_TIME)
            {
                BeginAlert();
                return;
            }

            _lookTimer -= duration;
            if (_lookTimer <= 0.0f)
            {
                _lookTimer = LOOK_INTERVAL;
                _fleeDirection = PickFleeDirection();
            }
            SetVelocity(_fleeDirection, LimitSpeed(IsTethered ? Math.Min(TETHERED_FLEE_SPEED, _kind.FleeSpeed) : _kind.FleeSpeed));
        }

        // 부채꼴로 살펴 무서운 것의 반대쪽에 가까우면서 멀리 트인 쪽을 고른다.
        private Vertex3f PickFleeDirection()
        {
            const int FAN = 4;                  // 한쪽으로 살피는 방향의 수
            const float FAN_STEP = 32.0f;       // 방향 사이의 각도 (도)
            const float REACH = 6.0f;           // 살피는 거리 (m)
            const float STEP = 1.5f;            // 살피는 간격 (m)

            Vertex3f foot = _character.FootWorld;
            float awayX = foot.x - _threat.x, awayY = foot.y - _threat.y;
            float length = (float)Math.Sqrt(awayX * awayX + awayY * awayY);
            Vertex3f away = length > 0.01f ? new Vertex3f(awayX / length, awayY / length, 0.0f) : _character.Forward;

            Vertex3f best = away;
            float bestScore = float.MinValue;
            for (int i = -FAN; i <= FAN; i++)
            {
                Vertex3f direction = Rotate(away, i * FAN_STEP);
                float clear = 0.0f;
                for (float t = STEP; t <= REACH; t += STEP)
                {
                    AnimalGround ground = _system.GetGround(foot + direction * t, _kind);
                    if (ground != AnimalGround.Open && ground != AnimalGround.Bare && ground != AnimalGround.Shallow && ground != AnimalGround.Crop) break;    // 급하면 논밭과 얕은 물도 밟는다
                    clear = t;
                }

                // 트인 거리가 먼저이고, 그다음은 반대쪽과 지금 보는 쪽에 가까운 것
                float score = clear / REACH * 2.0f - Math.Abs(i) * 0.25f + (direction.x * _character.Forward.x + direction.y * _character.Forward.y) * 0.3f;
                if (score <= bestScore) continue;

                bestScore = score;
                best = direction;
            }
            return best;
        }

        // 옮겨 갈 자리를 고른다. 집에서 멀지 않고, 가는 길이 트이고, 다른 동물과 붙지 않는 곳이다.
        private bool TryPickGoal(out Vertex3f goal)
        {
            const int TRIES = 8;                // 살피는 자리의 수
            Vertex3f foot = _character.FootWorld;
            if (IsTethered) return TryPickTetheredGoal(out goal);

            float homeDistance = GetDistance(foot, _home);
            for (int i = 0; i < TRIES; i++)
            {
                // 처음 몇 번은 앞쪽에서, 그래도 없으면 둘레 모두에서 고른다. 집에서 멀어졌으면 집 쪽에서 고른다
                bool isFar = homeDistance > _roamRadius;
                Vertex3f center = isFar ? new Vertex3f((_home.x - foot.x) / homeDistance, (_home.y - foot.y) / homeDistance, 0.0f) : _character.Forward;
                Vertex3f direction = Rotate(center, Next(-1.0f, 1.0f) * (i < TRIES / 2 ? 80.0f : 180.0f));
                goal = foot + direction * Next(_kind.MinWalk, _kind.MaxWalk);
                float goalHome = GetDistance(goal, _home);
                if (goalHome > _roamRadius && goalHome > homeDistance) continue;
                if (_system.IsCrowded(this, goal) || !IsPathClear(foot, goal)) continue;
                return true;
            }
            goal = foot;
            return false;
        }

        // 줄 안에서 옮겨 갈 자리를 고른다.
        private bool TryPickTetheredGoal(out Vertex3f goal)
        {
            const int TRIES = 8;                // 살피는 자리의 수
            const float MIN_MOVE = 1.2f;        // 이보다 가까운 자리로는 옮기지 않는다 (m)
            Vertex3f foot = _character.FootWorld;
            for (int i = 0; i < TRIES; i++)
            {
                goal = _home + Rotate(new Vertex3f(1.0f, 0.0f, 0.0f), Next(0.0f, 360.0f)) * Next(STAKE_DISTANCE, _tether - TETHER_MARGIN);
                if (GetDistance(goal, foot) > MIN_MOVE && IsPathClear(foot, goal)) return true;
            }
            goal = foot;
            return false;
        }

        // 둘레를 돌아가며 살펴 가장 가까운 물가를 찾는다. goal 은 입이 물에 닿게 서는 자리이다.
        private bool TryFindWater(out Vertex3f goal)
        {
            const int DIRECTIONS = 16;          // 살피는 방향의 수
            const float STEP = 1.2f;            // 살피는 간격 (m)
            Vertex3f foot = _character.FootWorld;
            goal = foot;
            float limit = _kind.WaterSearchDistance * _roamRadius / _kind.RoamRadius;      // 고삐를 놓은 동물은 멀리 가지 않는다
            float best = limit;
            float start = Next(0.0f, 360.0f);
            for (int i = 0; i < DIRECTIONS; i++)
            {
                Vertex3f direction = Rotate(new Vertex3f(1.0f, 0.0f, 0.0f), start + i * 360.0f / DIRECTIONS);
                for (float t = _kind.DrinkReach + 1.0f; t < best; t += STEP)
                {
                    AnimalGround ground = _system.GetGround(foot + direction * t, _kind);
                    if (ground == AnimalGround.Open || ground == AnimalGround.Bare) continue;
                    if (ground != AnimalGround.Shallow && ground != AnimalGround.Deep) break;    // 물보다 먼저 막힌다

                    best = t;
                    goal = foot + direction * (t - _kind.DrinkReach);
                    break;
                }
            }
            return best < limit;
        }

        // 곧게 걸어갈 수 있는가. 논 가운데에 서 있을 때처럼 이미 막힌 곳에 있으면 거기서 나가는 길은 봐준다.
        private bool IsPathClear(Vertex3f from, Vertex3f to)
        {
            const float STEP = 0.9f;            // 살피는 간격 (m)
            float distance = GetDistance(from, to);
            int count = Math.Max(1, (int)Math.Ceiling(distance / STEP));
            bool isOut = IsWalkable(from);
            for (int i = 1; i <= count; i++)
            {
                AnimalGround ground = _system.GetGround(from + (to - from) * (i / (float)count), _kind);
                if (ground == AnimalGround.Open || ground == AnimalGround.Bare) isOut = true;
                else if (isOut || ground == AnimalGround.Solid || ground == AnimalGround.Floor || ground == AnimalGround.Deep || ground == AnimalGround.Unknown) return false;
            }
            return isOut;
        }

        // 끌려갈 때 사람에게 곧장 갈 수 있는가. 논밭과 얕은 물, 비탈은 사람을 따라 지나간다.
        private bool IsLeadClear(Vertex3f from, Vertex3f to)
        {
            const float STEP = 0.7f;            // 살피는 간격 (m)
            int count = Math.Max(1, (int)Math.Ceiling(GetDistance(from, to) / STEP));
            for (int i = 1; i <= count; i++)
            {
                AnimalGround ground = _system.GetGround(from + (to - from) * (i / (float)count), _kind);
                if (ground == AnimalGround.Solid || ground == AnimalGround.Floor || ground == AnimalGround.Deep || ground == AnimalGround.Unknown) return false;
            }
            return true;
        }

        // 평소에 다니는 땅인가.
        private bool IsWalkable(Vertex3f position)
        {
            AnimalGround ground = _system.GetGround(position, _kind);
            return ground == AnimalGround.Open || ground == AnimalGround.Bare;
        }

        // 지금 선 자리에서 풀을 뜯을 수 있는가. 매인 동물은 흙바닥에서도 주인이 준 꼴을 먹는다.
        private bool CanGraze()
        {
            if (_kind.GrazeMotion == null) return false;

            AnimalGround ground = _system.GetGround(_character.FootWorld, _kind);
            return ground == AnimalGround.Open || (IsTethered && ground == AnimalGround.Bare);
        }

        // 줄이 닿는 자리인가. 매이지 않았으면 언제나 true.
        private bool IsInTether(Vertex3f position)
        {
            return !IsTethered || GetDistance(position, _home) < _tether - TETHER_MARGIN;
        }

        // 몸짓을 시작하고 한 번의 길이를 돌려준다.
        private float StartActivity(string motionName, float blend)
        {
            float length = _character.StartActivity(motionName, blend);
            return length > 0.0f ? length : NO_MOTION_TIME;
        }

        // 짐을 실었으면 느리게 한다.
        private float LimitSpeed(float speed)
        {
            return LoadId != 0 ? Math.Min(_kind.LoadedSpeed, speed) : speed;
        }

        // 뼈의 월드 변환
        private bool TryGetBone(string name, out Matrix4x4f world)
        {
            world = Matrix4x4f.Identity;
            IAnimActor model = _character.Model;
            Bone bone = model != null && name != null ? model.AniRig.Armature[name] : null;
            if (bone == null) return false;

            world = model.ModelMatrix * model.Animator.GetRootTransform(bone);
            return true;
        }

        private void Stop()
        {
            _character.Motion.DesiredVelocity = Vertex3f.Zero;
        }

        private void SetVelocity(Vertex3f direction, float speed)
        {
            _character.Motion.DesiredVelocity = direction * speed;
        }

        private float Next(float min, float max)
        {
            return min + (max - min) * (float)_random.NextDouble();
        }

        private static float GetDistance(Vertex3f a, Vertex3f b)
        {
            float dx = a.x - b.x;
            float dy = a.y - b.y;
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }

        private static Vertex3f Rotate(Vertex3f direction, float degree)
        {
            float cos = (float)Math.Cos(degree * Math.PI / 180.0);
            float sin = (float)Math.Sin(degree * Math.PI / 180.0);
            return new Vertex3f(direction.x * cos - direction.y * sin, direction.x * sin + direction.y * cos, 0.0f);
        }
    }
}
