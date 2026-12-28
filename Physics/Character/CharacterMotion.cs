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
    /// | `Tier` | `CharacterSystem` | 게임 (필요하면) |
    ///
    /// ---
    /// > 위치의 원본은 `FootWorld` 하나이다. 모델 위치와 캡슐 위치는 여기서 베껴 간다
    /// > 캡슐(`Body`)은 `Tier` 가 `Near` 일 때만 영역에 등록된다
    /// ! `FootWorld` 를 직접 바꾸면 속도가 튄다. 순간이동은 `Teleport` 를 쓴다
    /// </summary>
    public class CharacterMotion
    {
        const float JUMP_BUFFER = 0.15f;         // 점프 부탁을 기억하는 시간 (초). 바닥에 닿기 조금 전에 눌러도 닿자마자 뛴다

        readonly CharacterBody _body;            // 그림자 캡슐 (Near 일 때만 영역에 등록)
        Vertex3f _footWorld;                     // 발 위치 (월드, 원본)

        internal Vertex3f PrevFoot;              // 이번 갱신을 시작할 때의 발 위치 (속도 계산용)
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

        /// <summary>원하는 속도 (월드, m/s). 수평 성분만 쓴다. 게임이 매 프레임 정한다. 기본 0 (제자리).</summary>
        public Vertex3f DesiredVelocity { get; set; } = Vertex3f.Zero;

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

        /// <summary>캡슐 반지름</summary>
        public float Radius => _body.Radius;

        /// <summary>캡슐 전체 높이</summary>
        public float Height => _body.Height;

        /// <summary>
        /// 서로 밀 때 밀리는가. 기본 true.
        /// - false 이면 상대만 비켜난다 (플레이어에 쓴다)
        /// </summary>
        public bool IsPushable { get; set; } = true;

        /// <summary>지금 등급. `CharacterSystem` 이 정한다. 처음은 멂.</summary>
        public CharacterTier Tier { get; internal set; } = CharacterTier.Far;

        /// <summary>그림자 캡슐 (디버그 그리기 `Visible` 등을 켜는 데 쓴다)</summary>
        public CharacterBody Body => _body;

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="radius">캡슐 반지름</param>
        /// <param name="height">캡슐 전체 높이 (반구 포함)</param>
        /// <param name="footWorld">처음 발 위치 (월드)</param>
        public CharacterMotion(float radius, float height, Vertex3f footWorld)
        {
            _body = new CharacterBody(radius, height);
            _footWorld = footWorld;
            PrevFoot = footWorld;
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
            TeleportPending = true;
            SnapPending = true;
            Land();
            StopRoll();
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