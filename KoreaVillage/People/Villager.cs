using System;
using Characters;
using OpenGL;

namespace KoreaVillage
{
    /// <summary>
    /// # 마을 사람 하나 (Villager)
    /// `VillagerMind` 가 고른 행동을 몸으로 한다 (걷기, 돌아보기, 막히면 그만두기)
    ///
    /// ## 갈 곳 고르기
    /// 3 ~ 15 m 앞의 자리 `CANDIDATES` 곳을 견주어 고른다
    /// - 곧장 가는 길이 트인 자리만 고른다. 담을 돌아가는 길 찾기는 하지 않는다
    /// - 길과 마당의 흙바닥(`AnimalGround.Bare`)을 좋아한다
    /// - 땅을 많이 살피므로 한 프레임에 한 사람이 한 곳만 살핀다
    ///
    /// ---
    /// ! 메인 스레드 전용이다
    /// </summary>
    public sealed class Villager
    {
        private const int CANDIDATES = 6;               // 견주는 자리의 수
        private const float MIN_WALK = 3.0f;            // 가장 짧게 걷는 거리 (m)
        private const float MAX_WALK = 15.0f;           // 가장 멀리 걷는 거리 (m)
        private const float PATH_STEP = 0.6f;           // 가는 길을 살피는 간격 (m)
        private const float BODY_RADIUS = 0.35f;        // 땅을 살필 때의 몸 반지름 (m)
        private const float ARRIVE_DISTANCE = 0.35f;    // 이 안이면 다 왔다 (m)
        private const float START_TIME = 0.5f;          // 걷기 시작해 제 빠르기가 되는 시간 (초)
        private const float STUCK_TIME = 2.0f;          // 걸음이 막혔는지 보는 간격 (초)
        private const float STUCK_SHARE = 0.3f;         // 이 비율보다 못 갔으면 막혔다
        private const float PROBE_TIME = 0.5f;          // 걷는 동안 앞을 살피는 간격 (초)
        private const float PROBE_AHEAD = 0.7f;         // 앞을 살피는 거리 (m)
        private const float LOOK_NEAR = 3.0f;           // 주인공이 이 안에 오면 쳐다본다 (m)
        private const float LOOK_LEAVE = 4.5f;          // 이보다 멀어지면 그만 본다 (m)
        private const float LOOK_REST = 12.0f;          // 쳐다본 뒤 다시 보기까지의 시간 (초)
        private const float LOOK_TURN = 3.0f;           // 돌아보는 빠르기
        private const float RETRY_TIME = 4.0f;          // 갈 곳이 없을 때 서 있는 시간 (초)
        private const float GESTURE_BLEND = 0.5f;       // 몸짓으로 넘어가는 시간 (초)

        private enum State { Stand, Search, Walk, Look }

        private readonly Character _character;          // 몸
        private VillagerHome _home;                     // 누구인가
        private readonly VillagerMind _mind;            // 행동을 고르는 곳
        private readonly AnimalGroundQuery _ground;     // 땅의 종류
        private readonly Random _random;                // 난수

        private State _state = State.Stand;             // 지금 하는 일
        private VillagerActKind _last = VillagerActKind.Stand;      // 지금 행동
        private float _timer;                           // 서 있거나 보는 남은 시간 (초)
        private float _lookRest;                        // 다시 쳐다보기까지 남은 시간 (초)
        private int _tries;                             // 살펴본 자리의 수
        private bool _hasBest;                          // 갈 만한 자리를 찾았는가
        private Vertex3f _best;                         // 가장 좋은 자리
        private float _bestScore;                       // 그 자리의 점수
        private Vertex3f _goal;                         // 가는 자리
        private float _walkTime;                        // 걸은 시간 (초)
        private float _walkLimit;                       // 이보다 오래 걸리면 그만둔다 (초)
        private float _stuckTimer;                      // 막혔는지 보기까지 남은 시간 (초)
        private Vertex3f _stuckFrom;                    // 그때의 자리
        private float _probeTimer;                      // 앞을 살피기까지 남은 시간 (초)
        private int _failures;                          // 갈 곳을 못 찾은 횟수 (이어서)

        /// <summary>몸</summary>
        public Character Character => _character;

        /// <summary>누구인가</summary>
        public VillagerHome Home => _home;

        /// <summary>갈 곳을 여러 번 못 찾아 갇힌 것으로 보는가</summary>
        public bool IsTrapped => _failures >= 4;

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="character">몸</param>
        /// <param name="home">누구인가</param>
        /// <param name="mind">행동을 고르는 곳</param>
        /// <param name="ground">땅의 종류를 돌려주는 함수</param>
        public Villager(Character character, VillagerHome home, VillagerMind mind, AnimalGroundQuery ground)
        {
            _character = character ?? throw new ArgumentNullException(nameof(character));
            _home = home;
            _mind = mind ?? throw new ArgumentNullException(nameof(mind));
            _ground = ground ?? throw new ArgumentNullException(nameof(ground));
            _random = new Random(unchecked((int)home.Key));
            _timer = (float)_random.NextDouble() * 4.0f;       // 한꺼번에 움직이지 않게
        }

        /// <summary>머무는 곳을 옮긴다. 벗어나 있으면 다음에 움직일 때 돌아간다.</summary>
        public void MoveHome(float x, float y, float range)
        {
            _home.X = x;
            _home.Y = y;
            _home.Range = range;
        }

        /// <summary>
        /// 행동을 이어 가고 원하는 속도를 정한다. `CharacterManager.Update` 보다 먼저 부른다.
        /// </summary>
        /// <param name="duration">지난 시간 (초)</param>
        /// <param name="playerFoot">주인공의 발 자리 (월드)</param>
        /// <param name="hour">시각</param>
        /// <param name="canProbe">이번 프레임에 갈 곳을 살펴도 되는가. 살폈으면 false 로 바꾼다</param>
        public void Update(float duration, Vertex3f playerFoot, float hour, ref bool canProbe)
        {
            _lookRest -= duration;
            float playerDistance = GetDistance(_character.FootWorld, playerFoot);

            if (_state != State.Look && _lookRest <= 0.0f && playerDistance < LOOK_NEAR) Decide(playerDistance, hour, true);

            switch (_state)
            {
                case State.Stand:
                    _timer -= duration;
                    if (_timer <= 0.0f) Decide(playerDistance, hour, false);
                    break;

                case State.Search:
                    if (canProbe)
                    {
                        canProbe = false;
                        Search();
                    }
                    break;

                case State.Walk:
                    UpdateWalk(duration);
                    break;

                case State.Look:
                    _timer -= duration;
                    TurnToward(playerFoot, duration);
                    if (_timer <= 0.0f || playerDistance > LOOK_LEAVE)
                    {
                        _lookRest = LOOK_REST;
                        BeginStand(2.0f, null);
                    }
                    break;
            }
        }

        private void Decide(float playerDistance, float hour, bool isPlayerNear)
        {
            VillagerAct act = _mind.Choose(new VillagerView
            {
                Who = _home,
                Hour = hour,
                HomeDistance = GetHomeDistance(_character.FootWorld),
                PlayerDistance = playerDistance,
                IsPlayerNear = isPlayerNear,
                Last = _last
            });
            _last = act.Kind;

            switch (act.Kind)
            {
                case VillagerActKind.Wander:
                case VillagerActKind.GoHome:
                    Stop();
                    _state = State.Search;
                    _tries = 0;
                    _hasBest = false;
                    _bestScore = float.MinValue;
                    break;

                case VillagerActKind.Look:
                    Stop();
                    _character.StopActivity();
                    _state = State.Look;
                    _timer = act.Time;
                    break;

                default:
                    BeginStand(act.Time > 0.0f ? act.Time : RETRY_TIME, act.Gesture);
                    break;
            }
        }

        private void BeginStand(float time, string gesture)
        {
            Stop();
            _character.StopActivity();
            _state = State.Stand;
            _timer = time;
            if (gesture != null) _character.StartActivity(gesture, GESTURE_BLEND);
        }

        // 자리 하나를 살핀다. 정한 수만큼 살폈으면 가장 좋은 곳으로 간다.
        private void Search()
        {
            Vertex3f foot = _character.FootWorld;
            float homeDistance = GetHomeDistance(foot);

            double heading;
            double spread;
            if (_last == VillagerActKind.GoHome || homeDistance > _home.Range)
            {
                heading = Math.Atan2(_home.Y - foot.y, _home.X - foot.x);
                spread = _tries < CANDIDATES / 2 ? 0.7 : 1.8;
            }
            else
            {
                heading = Math.Atan2(_character.Forward.y, _character.Forward.x);
                spread = _tries < CANDIDATES / 2 ? 1.4 : Math.PI;
            }

            double angle = heading + (_random.NextDouble() * 2.0 - 1.0) * spread;
            float length = MIN_WALK + (float)_random.NextDouble() * (MAX_WALK - MIN_WALK);
            Vertex3f goal = new Vertex3f(foot.x + (float)Math.Cos(angle) * length, foot.y + (float)Math.Sin(angle) * length, foot.z);

            float goalHome = GetHomeDistance(goal);
            if ((goalHome <= _home.Range || goalHome < homeDistance) && TryRate(foot, goal, out float score) && score > _bestScore)
            {
                _hasBest = true;
                _best = goal;
                _bestScore = score;
            }

            _tries++;
            if (_tries < CANDIDATES) return;

            if (!_hasBest)
            {
                _failures++;
                BeginStand(RETRY_TIME, null);
                return;
            }
            _failures = 0;
            BeginWalk(_best);
        }

        // 곧장 갈 수 있으면 점수를 매긴다. 흙바닥을 많이 지날수록 높다.
        private bool TryRate(Vertex3f from, Vertex3f to, out float score)
        {
            score = 0.0f;
            float length = GetDistance(from, to);
            int count = (int)Math.Ceiling(length / PATH_STEP);
            int bare = 0;
            AnimalGround ground = AnimalGround.Unknown;
            for (int i = 1; i <= count; i++)
            {
                float t = i / (float)count;
                ground = _ground(from.x + (to.x - from.x) * t, from.y + (to.y - from.y) * t, BODY_RADIUS);
                if (!IsWalkable(ground)) return false;
                if (ground == AnimalGround.Bare) bare++;
            }
            score = (ground == AnimalGround.Bare ? 1.0f : 0.0f) + bare / (float)Math.Max(1, count) + (float)_random.NextDouble() * 0.5f;
            return true;
        }

        private void BeginWalk(Vertex3f goal)
        {
            _character.StopActivity();
            _state = State.Walk;
            _goal = goal;
            _walkTime = 0.0f;
            _walkLimit = GetDistance(_character.FootWorld, goal) / _home.WalkSpeed * 2.0f + 3.0f;
            _stuckTimer = STUCK_TIME;
            _stuckFrom = _character.FootWorld;
            _probeTimer = PROBE_TIME;
        }

        private void UpdateWalk(float duration)
        {
            Vertex3f foot = _character.FootWorld;
            float dx = _goal.x - foot.x, dy = _goal.y - foot.y;
            float distance = (float)Math.Sqrt(dx * dx + dy * dy);
            _walkTime += duration;
            if (distance < ARRIVE_DISTANCE || _walkTime > _walkLimit)
            {
                BeginStand(1.0f + (float)_random.NextDouble() * 3.0f, null);
                return;
            }

            _stuckTimer -= duration;
            if (_stuckTimer <= 0.0f)
            {
                bool isStuck = GetDistance(foot, _stuckFrom) < _home.WalkSpeed * STUCK_TIME * STUCK_SHARE;
                _stuckTimer = STUCK_TIME;
                _stuckFrom = foot;
                if (isStuck)
                {
                    BeginStand(RETRY_TIME, null);
                    return;
                }
            }

            Vertex3f direction = new Vertex3f(dx / distance, dy / distance, 0.0f);

            // 밀려서 길을 벗어났으면 물이나 논밭으로 들어가기 전에 멈춘다. 이미 좋지 않은 곳에 있으면 그대로 빠져나온다
            _probeTimer -= duration;
            if (_probeTimer <= 0.0f)
            {
                _probeTimer = PROBE_TIME;
                float ahead = Math.Min(PROBE_AHEAD, distance);
                if (!IsWalkable(_ground(foot.x + direction.x * ahead, foot.y + direction.y * ahead, BODY_RADIUS))
                    && IsWalkable(_ground(foot.x, foot.y, BODY_RADIUS)))
                {
                    BeginStand(1.0f, null);
                    return;
                }
            }

            float share = Math.Min(1.0f, 0.4f + 0.6f * _walkTime / START_TIME);
            _character.Motion.DesiredVelocity = direction * (_home.WalkSpeed * share);
        }

        private void Stop()
        {
            _character.Motion.DesiredVelocity = Vertex3f.Zero;
        }

        private void TurnToward(Vertex3f target, float duration)
        {
            Vertex3f foot = _character.FootWorld;
            float dx = target.x - foot.x, dy = target.y - foot.y;
            float length = (float)Math.Sqrt(dx * dx + dy * dy);
            if (length < 0.01f) return;

            float tx = dx / length, ty = dy / length;
            Vertex3f forward = _character.Forward;
            if (forward.x * tx + forward.y * ty < -0.95f)       // 등 뒤에 있으면 옆으로 먼저 돈다
            {
                float side = tx;
                tx = -ty;
                ty = side;
            }
            float t = Math.Min(1.0f, LOOK_TURN * duration);
            _character.SetForward(new Vertex3f(forward.x + (tx - forward.x) * t, forward.y + (ty - forward.y) * t, 0.0f));
        }

        private float GetHomeDistance(Vertex3f position)
        {
            float dx = position.x - _home.X, dy = position.y - _home.Y;
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }

        private static bool IsWalkable(AnimalGround ground)
        {
            return ground == AnimalGround.Open || ground == AnimalGround.Bare;
        }

        private static float GetDistance(Vertex3f a, Vertex3f b)
        {
            float dx = a.x - b.x, dy = a.y - b.y;
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }
    }
}
