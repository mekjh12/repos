using OpenGL;

namespace Physics.Characters
{
    /// <summary>
    /// 캐릭터가 영역에서 어느 쪽으로 다뤄지는지
    /// </summary>
    public enum CharacterTier
    {
        Far = 0,    // 멂: 낮은 빈도로 이동과 지형 높이만 처리한다. 캡슐이 없다
        Near = 1    // 가까움: 매 프레임 나무, 서로 밀기, 지형을 처리하고 캡슐을 영역에 올린다
    }

    /// <summary>
    /// # 캐릭터 이동 (CharacterMotion)
    /// 물리가 캐릭터에서 읽고 쓰는 부분만 모은 데이터. 게임의 `Character` 가 하나씩 들고 `CharacterSystem` 에 넘긴다
    ///
    /// ## 읽고 쓰는 쪽
    /// | 이름 | 쓰는 쪽 | 읽는 쪽 |
    /// |---|---|---|
    /// | `FootWorld` | 처음 배치는 게임, 이후는 `CharacterSystem` | 모두 (위치의 원본) |
    /// | `DesiredVelocity` | 게임 (플레이어 입력, AI) | `CharacterSystem` |
    /// | `Velocity` | `CharacterSystem` | 게임 (행동 정리) |
    /// | `IsGrounded`, `FallSpeed`, `AirTime`, `IsJumping`, `IsRolling` | `CharacterSystem` | 게임 (행동 정리) |
    /// | `WaterDepth`, `WaterSpeed`, `IsFloating` | `CharacterSystem` | 게임 (행동 정리, 물결) |
    /// | `CanRoll`, `JumpHeight` | 게임 (종류마다) | `CharacterSystem` |
    /// | `Forward` | `CharacterSystem` (`TurnSpeed` 가 있을 때), 아니면 게임 | 모두 (보는 방향의 원본) |
    /// | `WalkVelocity` | `CharacterSystem` | 게임 (행동 정리) |
    /// | `TurnSpeed`, `YieldSpeed` | 게임 (종류마다) | `CharacterSystem` |
    /// | `GuideHeight` | 게임 (배에 오르내릴 때) | `CharacterSystem` |
    /// | `Tier` | `CharacterSystem` | 게임 (필요하면) |
    ///
    /// ---
    /// > 위치의 원본은 `FootWorld` 하나이다. 모델 위치와 캡슐 위치는 여기서 베껴 간다
    /// > 몸이 긴 캐릭터는 세운 캡슐 여러 개로 나누어 올린다 (`CharacterShape`)
    /// > 캡슐은 `Tier` 가 `Near` 일 때만 영역에 등록된다
    /// ! `FootWorld` 를 직접 바꾸면 속도가 튄다. 순간이동은 `Teleport` 를 쓴다
    /// </summary>
    public class CharacterMotion
    {
        const float JUMP_BUFFER = 0.15f;         // 점프 부탁을 기억하는 시간 (초). 바닥에 닿기 조금 전에 눌러도 닿자마자 뛴다

        readonly CharacterShape _shape;          // 몸의 모양
        readonly CharacterBody[] _bodies;        // 그림자 캡슐 (Near 일 때만 영역에 등록). 몸통 뒤에서 앞으로, 머리는 맨 끝
        Vertex3f _footWorld;                     // 발 위치 (월드, 원본)
        Vertex3f _forward = new Vertex3f(0.0f, -1.0f, 0.0f);     // 보는 방향 (수평 단위 벡터, 원본)

        internal bool IsResting;                 // 가만히 서 있어 바닥과 장애물을 다시 보지 않아도 되는가
        internal Vertex3f RestFoot;              // 쉬기 시작할 때의 발 위치. 지금과 다르면 누가 옮긴 것이다
        internal float RestTime;                 // 바닥과 장애물을 본 뒤 지난 시간 (초)
        internal Vertex3f PushFoot;              // 서로 밀기 전의 발 위치
        internal Vertex3f PrevFoot;              // 이번 갱신을 시작할 때의 발 위치 (속도 계산용)
        internal Vertex3f WalkStep;              // 이번 갱신에 스스로 움직인 거리 (수평, m). 서로 밀기 전이다
        internal float Pace;                     // 앞으로 걷는 빠르기 (m/s). 서서히 바뀐다 (`TurnSpeed` 가 있는 캐릭터만)
        internal float YieldLeft;                // 이번 갱신에 더 비켜설 수 있는 거리 (m)
        internal float FarTime;                  // 멂 등급에서 아직 쓰지 않은 시간 (초)
        internal bool BodyAttached;              // 캡슐을 영역에 올리는 중인가
        internal bool TeleportPending;           // 다음 동기화에서 캡슐 속도를 0 으로 놓아야 하는가
        internal bool SnapPending = true;        // 다음 갱신에서 떨어지지 않고 바닥에 바로 붙어야 하는가 (처음 배치, 순간이동, 바닥 높이를 몰랐을 때)

        internal float JumpRequestTime;          // 점프 부탁이 살아 있는 남은 시간 (초). 0 이면 부탁이 없다
        internal Vertex3f MoveVelocity;          // 이번 갱신에 실제로 쓴 수평 속도 (원하는 속도이거나 구르는 속도)
        internal Vertex3f RollVelocity;          // 구르는 수평 속도 (m/s)
        internal float SteepTime;                // 가파른 곳에 서 있은 시간 (초)
        internal float SlowRollTime;             // 구르는 중에 느려진 채로 지난 시간 (초)
        internal float RollRest;                 // 구르기가 끝난 뒤 다시 구르지 않는 남은 시간 (초)
        internal float ImpactSpeed;              // 방금 바닥에 닿을 때의 떨어지는 속도 (m/s). 비탈에 떨어지면 구르는 속도로 바뀐다

        /// <summary>발 위치 (월드 좌표). 위치의 원본.</summary>
        public Vertex3f FootWorld => _footWorld;

        /// <summary>실제 속도 (월드, m/s). 충돌과 서로 밀기를 반영한 이번 갱신의 이동량 / 시간.</summary>
        public Vertex3f Velocity { get; internal set; } = Vertex3f.Zero;

        /// <summary>
        /// 스스로 걷는 속도 (월드, m/s, 수평). 다른 캐릭터에게 밀려난 만큼은 들어 있지 않다.
        /// - 서 있는 캐릭터를 밀면 `Velocity` 는 커지지만 이 값은 0 이다
        /// - 걷다가 막히면 막힌 만큼 줄어든다
        /// </summary>
        public Vertex3f WalkVelocity { get; internal set; } = Vertex3f.Zero;

        /// <summary>보는 방향 (수평 단위 벡터). 몸이 긴 캐릭터는 이 방향으로 몸이 놓인다. 바꿀 때는 `SetForward` 를 쓴다.</summary>
        public Vertex3f Forward => _forward;

        /// <summary>
        /// 도는 빠르기 (초당 도). 0 이면 방향을 게임이 정한다. 기본 0.
        /// - 0 보다 크면 `CharacterSystem` 이 원하는 쪽으로 이 빠르기로 돌리고, 보는 쪽으로만 걷게 한다
        /// </summary>
        public float TurnSpeed { get; set; }

        /// <summary>지금 도는 빠르기 (초당 도, 왼쪽이 양수). `TurnSpeed` 가 0 이면 언제나 0.</summary>
        public float TurningSpeed { get; internal set; }

        /// <summary>빨라지고 느려지는 정도 (m/s²). 0 이면 원하는 속도가 바로 된다. `TurnSpeed` 가 있는 캐릭터만 쓴다. 기본 0.</summary>
        public float Acceleration { get; set; }

        /// <summary>매인 자리 (월드). `TetherLength` 가 0 보다 클 때 쓴다.</summary>
        public Vertex3f TetherCenter { get; set; }

        /// <summary>매인 자리에서 몸 가운데가 벗어날 수 있는 거리 (m, 수평). 0 이면 매이지 않았다. 기본 0.</summary>
        public float TetherLength { get; set; }

        /// <summary>몸이 앞으로 들린 기울기 (앞으로 1 m 에 올라가는 높이). 몸이 긴 캐릭터가 비탈에 설 때 쓴다. 평지는 0.</summary>
        public float BodySlope { get; internal set; }

        /// <summary>앞발과 뒷발이 딛은 땅의 가운데 높이에서 발 위치의 높이를 뺀 값 (m). 우묵한 곳은 양수이다.</summary>
        public float BodyLift { get; internal set; }

        /// <summary>
        /// 밀리지 않는 캐릭터(플레이어)가 밀 때 비켜서는 빠르기 (m/s). 0 이하이면 겹친 만큼 바로 비켜선다. 기본 0.
        /// - 다 비켜서지 못한 만큼은 미는 쪽이 막힌다
        /// </summary>
        public float YieldSpeed { get; set; }

        /// <summary>원하는 속도 (월드, m/s). 수평 성분만 쓴다. 게임이 매 프레임 정한다. 기본 0 (제자리).</summary>
        public Vertex3f DesiredVelocity { get; set; } = Vertex3f.Zero;

        /// <summary>
        /// 이끌려 가는 발 높이 (월드). 값이 있으면 바닥과 장애물을 살피지 않고 이 높이로 걷는다. 기본 null.
        /// - 말이 배에 오르내리거나 배에 실려 있을 때처럼, 게임이 안전한 길을 정해 줄 때 쓴다
        /// - 서로 밀기는 그대로 한다
        /// </summary>
        public float? GuideHeight { get; set; }

        /// <summary>바닥에 서 있는가. 떨어지는 동안 false. 멂 등급은 언제나 true.</summary>
        public bool IsGrounded { get; internal set; } = true;

        /// <summary>가파른 비탈에서 구를 수 있는가. 기본 false.</summary>
        public bool CanRoll { get; set; }

        /// <summary>구르는 중인가. 구르는 동안에는 `DesiredVelocity` 로 방향만 조금 바꿀 수 있다.</summary>
        public bool IsRolling { get; internal set; }

        /// <summary>제자리에서 뛰어오르는 높이 (m). 0 이면 뛰지 못한다. 기본 0.</summary>
        public float JumpHeight { get; set; }

        /// <summary>점프해서 공중에 있는가. 바닥에 닿으면 false. 끝에서 벗어나 떨어지는 것은 점프가 아니다.</summary>
        public bool IsJumping { get; internal set; }

        /// <summary>떨어지는 속도 (m/s, 아래쪽이 양수. 점프해서 올라가는 동안은 음수). 바닥에 있으면 0.</summary>
        public float FallSpeed { get; internal set; }

        /// <summary>바닥에서 떨어진 뒤 지난 시간 (초). 바닥에 있으면 0.</summary>
        public float AirTime { get; internal set; }

        /// <summary>발이 수면 밑으로 잠긴 깊이 (m). 물 밖이면 0.</summary>
        public float WaterDepth { get; internal set; }

        /// <summary>물에서 느려진 정도. 원하는 속도에 곱하는 값이다. 물 밖이면 1.</summary>
        public float WaterSpeed { get; internal set; } = 1.0f;

        /// <summary>발이 닿지 않는 깊은 물에 떠 있는가</summary>
        public bool IsFloating { get; internal set; }

        /// <summary>몸의 모양</summary>
        public CharacterShape Shape => _shape;

        /// <summary>몸통의 반지름</summary>
        public float Radius => _shape.Radius;

        /// <summary>몸통의 높이</summary>
        public float Height => _shape.Height;

        /// <summary>
        /// 서로 밀 때 밀리는가. 기본 true.
        /// - false 이면 상대가 비켜난다 (플레이어에 쓴다). 상대에게 `YieldSpeed` 가 있으면 남은 만큼은 이쪽이 막힌다
        /// </summary>
        public bool IsPushable { get; set; } = true;

        /// <summary>지금 등급. `CharacterSystem` 이 정한다. 처음은 멂.</summary>
        public CharacterTier Tier { get; internal set; } = CharacterTier.Far;

        /// <summary>그림자 캡슐을 디버그로 그릴지 여부. 충돌은 그대로 처리된다.</summary>
        public bool IsBodyVisible
        {
            get => _bodies[0].Visible;
            set
            {
                for (int i = 0; i < _bodies.Length; i++) _bodies[i].Visible = value;
            }
        }

        /// <summary>
        /// 생성자. 사람처럼 원 하나인 몸이다.
        /// </summary>
        /// <param name="radius">캡슐 반지름</param>
        /// <param name="height">캡슐 전체 높이 (반구 포함)</param>
        /// <param name="footWorld">처음 발 위치 (월드)</param>
        public CharacterMotion(float radius, float height, Vertex3f footWorld)
            : this(CharacterShape.Upright(radius, height), footWorld)
        {
        }

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="shape">몸의 모양</param>
        /// <param name="footWorld">처음 발 위치 (월드)</param>
        public CharacterMotion(CharacterShape shape, Vertex3f footWorld)
        {
            _shape = shape;
            _footWorld = footWorld;
            PrevFoot = footWorld;

            int trunkCount = shape.TrunkCount;
            _bodies = new CharacterBody[trunkCount + (shape.HasHead ? 1 : 0)];
            for (int i = 0; i < trunkCount; i++) _bodies[i] = new CharacterBody(shape.Radius, shape.Height);
            if (shape.HasHead) _bodies[trunkCount] = new CharacterBody(shape.HeadRadius, shape.HeadTop - shape.HeadBottom);
        }

        /// <summary>
        /// 보는 방향을 바로 정한다.
        /// </summary>
        /// <param name="forward">방향. 수평 성분만 쓴다. 0 이면 바꾸지 않는다</param>
        public void SetForward(Vertex3f forward)
        {
            float length = (float)System.Math.Sqrt(forward.x * forward.x + forward.y * forward.y);
            if (length < 0.001f) return;

            _forward = new Vertex3f(forward.x / length, forward.y / length, 0.0f);
        }

        /// <summary>
        /// 발 위치를 한 번에 옮긴다. 이번 갱신의 속도는 0 이 되고, 다음 갱신에서 바닥에 바로 붙는다.
        /// </summary>
        /// <param name="footWorld">새 발 위치 (월드)</param>
        public void Teleport(Vertex3f footWorld)
        {
            _footWorld = footWorld;
            PrevFoot = footWorld;
            Velocity = Vertex3f.Zero;
            WalkVelocity = Vertex3f.Zero;
            Pace = 0.0f;
            TurningSpeed = 0.0f;
            BodySlope = 0.0f;
            BodyLift = 0.0f;
            TeleportPending = true;
            SnapPending = true;
            Land();
            StopRoll();
        }

        /// <summary>
        /// 움직이는 바닥(배)이 실어 나른 만큼 발을 옮긴다. `CharacterSystem.Update` 보다 먼저 부른다.
        /// - 스스로 걸은 것이 아니므로 속도와 걷는 모션에 들어가지 않는다
        /// </summary>
        /// <param name="footWorld">옮겨진 발 위치 (월드)</param>
        /// <param name="turn">바닥이 돈 각 (라디안, 왼쪽이 양수). 보는 방향도 함께 돈다</param>
        public void Carry(Vertex3f footWorld, float turn)
        {
            _footWorld = footWorld;
            PrevFoot = footWorld;
            if (turn == 0.0f) return;

            float cos = (float)System.Math.Cos(turn), sin = (float)System.Math.Sin(turn);
            SetForward(new Vertex3f(_forward.x * cos - _forward.y * sin, _forward.x * sin + _forward.y * cos, 0.0f));
        }

        /// <summary>
        /// 점프를 부탁한다. 다음 갱신에서 뛸 수 있으면 뛴다.
        /// - 공중이면 `JUMP_BUFFER` 동안 기억했다가 바닥에 닿자마자 뛴다
        /// - 구르는 중이거나 `JumpHeight` 가 0 이면 뛰지 않는다
        /// </summary>
        public void RequestJump()
        {
            JumpRequestTime = JUMP_BUFFER;
        }

        /// <summary>
        /// `CharacterSystem` 이 충돌을 처리한 위치를 쓴다.
        /// </summary>
        internal void SetFoot(Vertex3f footWorld)
        {
            _footWorld = footWorld;
        }

        /// <summary>
        /// 캡슐을 지금 위치와 방향에 맞춘다. 엔진에서 밀려났으면 다시 등록한다.
        /// </summary>
        /// <param name="area">물리 활성 영역</param>
        /// <param name="duration">지난 시간 (초). 0 이면 속도 없이 놓는다 (처음 올릴 때, 순간이동)</param>
        internal void PlaceBodies(PhysicsActiveArea area, float duration)
        {
            for (int i = 0; i < _bodies.Length; i++)
            {
                bool isHead = _shape.HasHead && i == _bodies.Length - 1;
                float offset = isHead ? _shape.HeadOffset : _shape.GetTrunkOffset(i);
                Vertex3f foot = _footWorld + _forward * offset;
                foot.z += BodySlope * offset + (isHead ? _shape.HeadBottom : 0.0f);

                if (duration > 0.0f) _bodies[i].Place(area, foot, duration);
                else _bodies[i].Teleport(area, foot);
            }
        }

        /// <summary>
        /// 캡슐을 모두 영역에서 뺀다.
        /// </summary>
        internal void ReleaseBodies(PhysicsActiveArea area)
        {
            for (int i = 0; i < _bodies.Length; i++) _bodies[i].Release(area);
        }

        /// <summary>
        /// 바닥에 선 상태로 바꾼다.
        /// </summary>
        internal void Land()
        {
            IsGrounded = true;
            IsJumping = false;
            FallSpeed = 0.0f;
            AirTime = 0.0f;
        }

        /// <summary>
        /// 구르기를 끝낸다.
        /// </summary>
        internal void StopRoll()
        {
            IsRolling = false;
            RollVelocity = Vertex3f.Zero;
            SteepTime = 0.0f;
            SlowRollTime = 0.0f;
            ImpactSpeed = 0.0f;
        }
    }
}