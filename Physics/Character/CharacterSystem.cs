using OpenGL;
using System;
using System.Collections.Generic;

namespace Physics.Characters
{
    /// <summary>
    /// 캐릭터가 디딜 바닥의 높이. 지형과 구조물 중 디딜 수 있는 가장 높은 면이다. 없으면 null
    /// - 발 높이를 받는 까닭: 올라설 수 없을 만큼 높은 면을 거르기 위해서이다
    /// </summary>
    /// <param name="x">캐릭터 월드 X</param>
    /// <param name="y">캐릭터 월드 Y</param>
    /// <param name="footZ">지금 발 높이</param>
    public delegate float? CharacterGroundQuery(float x, float y, float footZ);

    /// <summary>
    /// 캐릭터가 선 땅의 기울기. 구조물 위이거나 땅을 모르면 false
    /// - (downX, downY) 는 내리막 방향이고, 길이는 1 m 갈 때 내려가는 높이이다 (45도이면 1)
    /// </summary>
    /// <param name="x">캐릭터 월드 X</param>
    /// <param name="y">캐릭터 월드 Y</param>
    /// <param name="footZ">지금 발 높이</param>
    /// <param name="downX">내리막 X</param>
    /// <param name="downY">내리막 Y</param>
    public delegate bool CharacterSlopeQuery(float x, float y, float footZ, out float downX, out float downY);

    /// <summary>
    /// 머리 위에서 막는 면(위층 바닥, 마루, 지붕) 가운데 가장 낮은 것의 높이. 없으면 null
    /// </summary>
    /// <param name="x">캐릭터 월드 X</param>
    /// <param name="y">캐릭터 월드 Y</param>
    /// <param name="headZ">지금 머리 높이. 이보다 낮은 면은 보지 않는다</param>
    /// <param name="radius">캐릭터 반지름</param>
    public delegate float? CharacterCeilingQuery(float x, float y, float headZ, float radius);

    /// <summary>
    /// 그 자리의 수면의 높이. 물이 없으면 null
    /// </summary>
    /// <param name="x">캐릭터 월드 X</param>
    /// <param name="y">캐릭터 월드 Y</param>
    public delegate float? CharacterWaterQuery(float x, float y);

    /// <summary>
    /// 캐릭터를 장애물(나무, 구조물의 높은 옆면) 밖으로 민다. 부딪혔으면 true 이고 (resolvedX, resolvedY) 가 밀려난 위치이다.
    /// - 부딪히지 않았으면 false 이고 위치는 입력 그대로이다
    /// </summary>
    /// <param name="x">캐릭터 월드 X</param>
    /// <param name="y">캐릭터 월드 Y</param>
    /// <param name="footZ">발 높이</param>
    /// <param name="height">캐릭터 키</param>
    /// <param name="radius">캐릭터 반지름</param>
    /// <param name="resolvedX">밀려난 뒤 X</param>
    /// <param name="resolvedY">밀려난 뒤 Y</param>
    public delegate bool CharacterObstacleResolver(float x, float y, float footZ, float height, float radius, out float resolvedX, out float resolvedY);

    /// <summary>
    /// # 캐릭터 시스템 (CharacterSystem)
    /// 캐릭터들의 충돌을 한꺼번에 처리하고, 가까운 캐릭터만 캡슐로 영역에 올린다
    ///
    /// ## 갱신 순서 (`Update`)
    /// 1. 등급 판정: 영역 중심에서 수평 거리로 가까움/멂을 정한다 (들어올 때와 나갈 때 거리가 다르다)
    /// 2. 가까움: 원하는 속도로 이동 -> 바닥 높이 -> 장애물 밀기
    /// 3. 가까움끼리 서로 밀기 -> 장애물 밀기 -> 바닥 높이 (`PUSH_ITERATIONS` 번)
    /// 4. 멂: `FarInterval` 이 찰 때마다 모인 시간만큼 이동하고 바닥 높이만 맞춘다
    /// 5. 실제 속도 정하기 (이동량 / 시간)
    /// 6. 캡슐 동기화: 가까워진 캐릭터는 올리고, 멀어진 캐릭터는 내리고, 나머지는 위치를 갱신한다
    ///
    /// ## 몸이 긴 캐릭터 (말, 소)
    /// - 서로 밀기는 눕힌 캡슐(몸통)과 원(머리)으로 본다. 옆구리와 머리에서도 막힌다 (`CharacterShape`)
    /// - 장애물은 엉덩이, 가슴, 머리의 세 곳에서 본다
    /// - `TurnSpeed` 가 있으면 천천히 돌면서 보는 쪽으로만 걷는다. 뒤를 원하면 크게 돌아서 간다
    /// - `Acceleration` 이 있으면 서서히 출발하고 멈춘다. 막히면 다시 처음부터 빨라진다
    /// - 앞발과 뒷발의 땅 높이로 몸의 기울기(`BodySlope`)를 정한다
    /// - `YieldSpeed` 가 있으면 플레이어가 밀 때 천천히 비켜서고, 그 전까지는 플레이어가 막힌다
    /// - `TetherLength` 가 있으면 매인 자리에서 그 거리 밖으로 나가지 못한다
    /// - `GuideHeight` 가 있으면 바닥과 장애물을 살피지 않고 그 높이로 걷는다
    ///
    /// ## 떨어지기 (가까움만)
    /// - 지나온 길을 잘게 나눠 바닥을 살핀다. 한 번에 `StepHeight` 넘게 꺼진 곳이 있으면 떨어지고, 비탈이나 계단이면 붙어 내려간다
    /// - 떨어지는 동안에도 원하는 속도로 수평 이동한다. 속도는 `Gravity` 로 늘고 `MAX_FALL_SPEED` 를 넘지 않는다
    /// - 이번 갱신을 시작한 높이와 지금 높이 사이의 바닥에 내려선다. 빨리 떨어져도 바닥을 뚫지 않는다
    /// - 처음 배치, 순간이동, 바닥 높이를 몰랐던 다음, 아주 빨리 움직일 때(`MAX_FALL_MOVE`)는 떨어지지 않고 바로 붙는다
    ///
    /// ## 점프 (`JumpHeight` 가 0 보다 큰 캐릭터만)
    /// - `RequestJump` 를 받으면 바닥에서 뛴다. 끝에서 벗어난 뒤 `COYOTE_TIME` 까지도 뛸 수 있다
    /// - 공중에서 한 번 더 뛰거나, 구르는 중이거나, `RollSlope` 보다 가파른 땅에서는 뛰지 못한다
    /// - 오르막을 달리다 뛰면 올라가던 빠르기를 더한다. 비탈에 발이 걸려 점프가 사라지지 않게 한다
    /// - 공중에서는 `AIR_STEP` 까지만 올라선다. 담장과 싸리울은 뛰어넘을 수 없다
    /// - 머리가 위층 바닥이나 지붕에 닿으면 거기서 내려온다 (`CeilingQuery`)
    ///
    /// ## 구르기 (`CanRoll` 인 캐릭터만)
    /// 1. `RollSlope` 보다 가파른 땅에 `ROLL_DELAY` 동안 있거나, 떨어져서 비탈에 닿으면 구르기 시작한다
    /// 2. 내리막으로 빨라지고 굴러가는 저항으로 느려진다. 약 31도보다 가파르면 빨라지고 완만하면 느려진다
    /// 3. 나무나 벽에 막히면 막힌 만큼 느려진다. 튀어 올라도 그대로 날아간다
    /// 4. `ROLL_END_SPEED` 보다 느린 채로 `ROLL_END_TIME` 이 지나면 일어난다. 그 뒤 `ROLL_REST` 동안은 다시 구르지 않는다
    ///
    /// ## 물 (`WaterQuery` 가 있을 때, 가까움만)
    /// - 깊을수록 느려진다. 허리(`WADE_LIMIT`)까지 들어가면 원하는 속도의 `WADE_SPEED` 만큼이다
    /// - 걸어서는 허리보다 깊은 곳으로 들어가지 못하고, 그 깊이를 따라 옆으로 미끄러진다
    /// - 다리나 높은 둑에서 깊은 물에 떨어지면 가라앉지 않고 가슴(`FLOAT_LIMIT`)까지 잠겨 뜬다. 떠 있는 동안에는 어느 쪽으로든 천천히 갈 수 있다
    /// - 물속에서는 낮게 뛰고, 구르지 않는다
    ///
    /// ## 속성 한눈에 보기
    /// | 이름 | 설명 |
    /// |---|---|
    /// | `NearEnterDistance` | 이 거리 안으로 들어오면 가까움. 기본 85 m |
    /// | `NearExitDistance` | 이 거리 밖으로 나가면 멂. 기본 95 m |
    /// | `FarInterval` | 멂 등급의 갱신 간격. 기본 0.2 초 |
    /// | `StepHeight` | 떨어지지 않고 내려서는 턱의 높이. 기본 0.4 m |
    /// | `Gravity` | 떨어지는 가속도. 기본 9.8 |
    /// | `SlopeQuery` | 땅의 기울기. null 이면 아무도 구르지 않는다 |
    /// | `CeilingQuery` | 머리 위에서 막는 면. null 이면 막지 않는다 |
    /// | `WaterQuery` | 수면의 높이. null 이면 물이 없다 |
    /// | `RollSlope` | 이보다 가파르면 구른다. 기본 1 (45도) |
    ///
    /// ---
    /// > 바닥 높이와 장애물(나무, 구조물)은 델리게이트로 받는다. `Physics` 는 `Terrain` 을 모른다
    /// > 캐릭터의 위치 원본은 `CharacterMotion.FootWorld` 이다
    /// ! `PhysicsEngine.BeginFrame` 을 먼저 부른 뒤 `Update` 를 불러야 한다 (영역 중심이 정해진 뒤에 등급을 판정한다)
    /// ! `NearExitDistance` 는 영역 그리드 반폭에서 캡슐 반지름을 뺀 값보다 작아야 한다
    /// ! 멂 등급은 장애물과 서로 밀기를 처리하지 않는다. 멂에서 가까움으로 들어올 때 겹쳐 있을 수 있으니 들어온 프레임에 밀어낸다
    /// TODO: 가까운 캐릭터가 수백 명이 되면 서로 밀기를 셀 격자로 바꾼다 (지금은 전수 검사)
    /// </summary>
    public class CharacterSystem
    {
        const int PUSH_ITERATIONS = 2;              // 서로 밀기를 되풀이하는 횟수
        const float MIN_DISTANCE = 1.0e-4f;         // 이보다 가까우면 방향을 정할 수 없다고 본다 (m)
        const float MIN_DURATION = 1.0e-5f;         // 이보다 짧은 프레임은 건너뛴다 (초)
        const int INITIAL_CAPACITY = 128;           // 목록 처음 크기
        const float MAX_FALL_SPEED = 40.0f;         // 떨어지는 속도의 상한 (m/s)
        const float PATH_STRIDE = 0.25f;            // 지나온 길의 바닥을 살피는 간격 (m)
        const int MAX_PATH_SAMPLES = 8;             // 한 번에 살피는 자리의 최대 수
        const float MAX_WALK_SLOPE = 1.6f;          // 붙어서 내려갈 수 있는 가장 가파른 기울기 (약 58도)
        const float MAX_FALL_MOVE = 100.0f;         // 이보다 빨리 움직이면 떨어지지 않고 땅에 붙는다 (m/s). 월드를 날아다니거나 한 번에 옮겨 갈 때
        const float ROLL_DELAY = 0.25f;             // 가파른 곳에 이만큼 있으면 구른다 (초). 짧은 턱에서는 구르지 않게 한다
        const float ROLL_FRICTION = 0.6f;           // 굴러가는 저항. 이 값의 아크탄젠트(약 31도)보다 완만하면 느려진다
        const float ROLL_START_SPEED = 1.5f;        // 구르기 시작할 때 내리막으로 더하는 속도 (m/s)
        const float MAX_ROLL_SPEED = 12.0f;         // 구르는 속도의 상한 (m/s)
        const float ROLL_STEER = 3.0f;              // 구르는 동안 원하는 쪽으로 트는 힘 (m/s²)
        const float ROLL_END_SPEED = 1.2f;          // 이보다 느리면 멈춘 것으로 본다 (m/s)
        const float ROLL_END_TIME = 0.3f;           // 느려진 채로 이만큼 지나면 일어난다 (초)
        const float ROLL_REST = 1.0f;               // 일어난 뒤 다시 구르지 않는 시간 (초). 나무에 걸렸을 때 걸어 나올 틈을 준다
        const float MAX_ROLL_MOVE = 20.0f;          // 이보다 빨리 움직이려 하면 구르지 않는다 (m/s). 빠르게 돌아다닐 때 붙잡지 않는다
        const float ROLL_IMPACT_SPEED = 6.0f;       // 이보다 빨리 떨어져 비탈에 닿으면 바로 구른다 (m/s). 비탈에서 제자리 점프로는 구르지 않게 한다
        const float ROLL_IMPACT_KEEP = 0.5f;        // 떨어지던 속도 가운데 구르는 속도로 바뀌는 비율
        const float COYOTE_TIME = 0.1f;             // 끝에서 벗어난 뒤에도 점프할 수 있는 시간 (초)
        const float AIR_STEP = 0.15f;               // 공중에서 올라설 수 있는 턱의 높이 (m). 서 있을 때는 `StepHeight` 이다
        const float MAX_JUMP_CARRY = 6.0f;          // 오르막에서 뛸 때 더하는 속도의 상한 (m/s)
        const float HEAD_GAP = 0.01f;               // 머리와 천장 사이에 남기는 틈 (m)
        const float WADE_START = 0.10f;             // 이보다 얕은 물에서는 느려지지 않는다 (m)
        const float WADE_LIMIT = 0.55f;             // 걸어서 들어갈 수 있는 깊이 (키에 대한 비율). 허리이다
        const float WADE_SPEED = 0.40f;             // 허리까지 잠겼을 때 느려진 정도
        const float FLOAT_LIMIT = 0.68f;            // 떠 있을 때 잠기는 깊이 (키에 대한 비율). 가슴이다
        const float FLOAT_SPEED = 0.35f;            // 떠 있을 때 느려진 정도
        const float SWIM_JUMP = 0.35f;              // 이보다 깊으면 뛰지 못한다 (키에 대한 비율)
        const float ROLL_WATER = 0.30f;             // 이보다 깊은 물에 들어가면 구르기를 그친다 (m)
        const float MAX_WADE_MOVE = 20.0f;          // 이보다 빨리 움직이면 느려지지도 막히지도 않는다 (m/s). 빠르게 돌아다닐 때 강에 걸리지 않게 한다
        const float SHOAL_REACH = 0.5f;             // 물이 깊어지는 쪽을 찾을 때 둘레를 살피는 거리 (m)
        const float TURN_CREEP = 0.55f;             // 몸을 돌리는 동안에도 앞으로 가는 최소 빠르기 (원하는 속도에 대한 비율). 제자리에서 팽이처럼 돌지 않게 한다
        const float TURN_EASE = 4.0f;               // 남은 각도에 따라 도는 빠르기를 줄이는 정도 (1/초). 클수록 끝까지 빨리 돈다
        const float MIN_TURN_SPEED = 8.0f;          // 다 돌아갈 때의 가장 느린 도는 빠르기 (초당 도)
        const float TURN_RAMP = 5.0f;               // 도는 빠르기가 바뀌는 정도 (1/초). 0.2초에 `TurnSpeed` 가 된다
        const float MAX_BODY_SLOPE = 0.7f;          // 몸을 기울이는 한도 (약 35도)
        const float MAX_BODY_LIFT = 0.25f;          // 앞발과 뒷발에 맞춰 몸을 올리고 내리는 한도 (m)
        const float BODY_TILT_RATE = 8.0f;          // 몸이 비탈에 맞춰지는 빠르기 (1/초)
        const float REST_INTERVAL = 0.25f;          // 가만히 서 있는 캐릭터가 바닥과 장애물을 다시 보는 간격 (초)
        const float STAND_SPEED = 0.01f;            // 이보다 느리면 서 있는 것으로 본다 (m/s)
        const float AIR_PUSH_SPEED = 3.0f;          // 떨어지는 동안 옆면에서 밀려나는 빠르기 (m/s). 끝에서 벗어날 때 옆으로 튀지 않게 한다

        readonly PhysicsActiveArea _area;                                                 // 물리 활성 영역
        readonly CharacterGroundQuery _groundQuery;                                       // 디딜 바닥의 높이 (없으면 null)
        readonly CharacterObstacleResolver _obstacleResolver;                             // 장애물 밀기 (null 이면 장애물 없음)
        readonly List<CharacterMotion> _motions = new List<CharacterMotion>(INITIAL_CAPACITY);   // 전체 캐릭터
        readonly List<CharacterMotion> _near = new List<CharacterMotion>(INITIAL_CAPACITY);      // 이번 갱신의 가까운 캐릭터 (재사용)

        /// <summary>등록된 캐릭터 수</summary>
        public int Count => _motions.Count;

        /// <summary>이 거리(m) 안으로 들어오면 가까움 등급이 된다. 영역 중심에서 수평 거리. 기본 85.</summary>
        public float NearEnterDistance { get; set; } = 85.0f;

        /// <summary>이 거리(m) 밖으로 나가면 멂 등급이 된다. `NearEnterDistance` 보다 커야 한다. 기본 95.</summary>
        public float NearExitDistance { get; set; } = 95.0f;

        /// <summary>멂 등급을 갱신하는 간격 (초). 기본 0.2.</summary>
        public float FarInterval { get; set; } = 0.2f;

        /// <summary>떨어지지 않고 바로 내려서는 턱의 높이 (m). 올라설 수 있는 높이와 같게 둔다. 기본 0.4.</summary>
        public float StepHeight { get; set; } = 0.4f;

        /// <summary>떨어지는 가속도 (m/s²). 기본 9.8.</summary>
        public float Gravity { get; set; } = 9.8f;

        /// <summary>땅의 기울기. null 이면 아무도 구르지 않는다. 기본 null.</summary>
        public CharacterSlopeQuery SlopeQuery { get; set; }

        /// <summary>머리 위에서 막는 면. null 이면 점프할 때 위를 막지 않는다. 기본 null.</summary>
        public CharacterCeilingQuery CeilingQuery { get; set; }

        /// <summary>수면의 높이. null 이면 물이 없다. 기본 null.</summary>
        public CharacterWaterQuery WaterQuery { get; set; }

        /// <summary>이보다 가파른 땅에서 구른다 (1 m 갈 때 내려가는 높이). 기본 1 (45도).</summary>
        public float RollSlope { get; set; } = 1.0f;

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="area">물리 활성 영역</param>
        /// <param name="groundQuery">디딜 바닥의 높이. 없으면 null 을 돌려준다</param>
        /// <param name="obstacleResolver">장애물 밀기. 장애물이 없으면 null</param>
        public CharacterSystem(PhysicsActiveArea area,
            CharacterGroundQuery groundQuery,
            CharacterObstacleResolver obstacleResolver)
        {
            if (area == null) throw new ArgumentNullException(nameof(area));
            if (groundQuery == null) throw new ArgumentNullException(nameof(groundQuery));

            _area = area;
            _groundQuery = groundQuery;
            _obstacleResolver = obstacleResolver;
        }

        /// <summary>
        /// 캐릭터를 등록한다.
        /// </summary>
        /// <returns>이미 등록되어 있으면 false</returns>
        public bool Add(CharacterMotion motion)
        {
            if (motion == null) throw new ArgumentNullException(nameof(motion));
            if (_motions.Contains(motion)) return false;

            motion.Tier = CharacterTier.Far;
            motion.FarTime = 0.0f;
            motion.BodyAttached = false;
            _motions.Add(motion);
            return true;
        }

        /// <summary>
        /// 캐릭터를 뺀다. 캡슐이 올라가 있으면 영역에서도 뺀다.
        /// </summary>
        /// <returns>등록되어 있지 않았으면 false</returns>
        public bool Remove(CharacterMotion motion)
        {
            if (motion == null || !_motions.Remove(motion)) return false;

            DetachBody(motion);
            motion.Tier = CharacterTier.Far;
            return true;
        }

        /// <summary>
        /// 캐릭터를 모두 뺀다. 올라가 있던 캡슐은 영역에서도 뺀다.
        /// </summary>
        public void Clear()
        {
            for (int i = 0; i < _motions.Count; i++)
            {
                DetachBody(_motions[i]);
                _motions[i].Tier = CharacterTier.Far;
            }
            _motions.Clear();
        }

        /// <summary>
        /// 캐릭터 하나를 읽는다.
        /// </summary>
        /// <param name="index">0 이상 `Count` 미만</param>
        public CharacterMotion GetAt(int index)
        {
            return _motions[index];
        }

        /// <summary>
        /// 프레임 한 번의 캐릭터 충돌을 처리한다.
        /// </summary>
        /// <param name="duration">이번 프레임의 시간 (초)</param>
        public void Update(float duration)
        {
            if (duration < MIN_DURATION) return;

            Vertex3f origin = _area.WorldOrigin;

            // 1. 등급 판정과 이번 갱신의 시작 위치 기억
            _near.Clear();
            for (int i = 0; i < _motions.Count; i++)
            {
                CharacterMotion m = _motions[i];
                m.PrevFoot = m.FootWorld;
                UpdateTier(m, origin);
                if (m.Tier == CharacterTier.Near) _near.Add(m);
            }

            // 2. 가까움: 점프, 떨어지기, 이동, 지형, 나무
            for (int i = 0; i < _near.Count; i++)
            {
                CharacterMotion m = _near[i];
                Vertex3f foot = m.FootWorld;
                float desiredSpeed = GetHorizontalLength(m.DesiredVelocity);
                if (KeepResting(m, desiredSpeed, duration)) continue;

                TryJump(m, desiredSpeed, duration);
                float drop = 0.0f;
                if (!m.IsGrounded)
                {
                    float startSpeed = m.FallSpeed;
                    m.AirTime += duration;
                    m.FallSpeed = Math.Min(MAX_FALL_SPEED, m.FallSpeed + Gravity * duration);
                    drop = (startSpeed + m.FallSpeed) * 0.5f * duration;    // 앞뒤 속도의 평균이라 프레임 시간이 달라도 점프 높이가 같다
                }
                if (desiredSpeed > MAX_FALL_MOVE) m.SnapPending = true;
                UpdateRoll(m, desiredSpeed, duration);
                bool isWading = desiredSpeed <= MAX_WADE_MOVE;
                Vertex3f walk = Steer(m, desiredSpeed, duration);
                m.MoveVelocity = m.IsRolling ? m.RollVelocity : isWading ? walk * m.WaterSpeed : walk;
                float x = foot.x + m.MoveVelocity.x * duration, y = foot.y + m.MoveVelocity.y * duration;
                if (isWading && !m.GuideHeight.HasValue) StayInShallow(m, ref x, ref y);
                m.SetFoot(new Vertex3f(x, y, foot.z - drop));
                if (drop < 0.0f) StopAtCeiling(m, foot.z);
                ResolveGround(m, duration);

                // 서 있을 때 나무나 벽에서 밀려난 것은 걸은 것이 아니다
                m.WalkStep = GetHorizontalLength(m.MoveVelocity) > STAND_SPEED ? m.FootWorld - m.PrevFoot : Vertex3f.Zero;
                m.YieldLeft = m.YieldSpeed * duration;
                BeginResting(m, desiredSpeed);
            }

            // 3. 가까움끼리 서로 밀기 (밀린 뒤 나무에 박히지 않게 다시 나무와 지형을 처리한다)
            for (int iter = 0; iter < PUSH_ITERATIONS; iter++)
            {
                for (int i = 0; i < _near.Count; i++) _near[i].PushFoot = _near[i].FootWorld;
                if (!PushPairs(iter == 0 ? duration : 0.0f)) break;

                for (int i = 0; i < _near.Count; i++)
                    if (!IsSame(_near[i].FootWorld, _near[i].PushFoot)) ResolveGround(_near[i], duration);      // 밀린 캐릭터만
            }

            // 4. 멂: 시간을 모았다가 한꺼번에 이동한다
            for (int i = 0; i < _motions.Count; i++)
            {
                CharacterMotion m = _motions[i];
                if (m.Tier == CharacterTier.Far) MoveFar(m, duration);
            }

            // 5. 실제 속도 (가까움은 매 프레임, 멂은 이번에 움직였을 때만 MoveFar 가 정했다)
            for (int i = 0; i < _near.Count; i++)
            {
                CharacterMotion m = _near[i];
                m.Velocity = (m.FootWorld - m.PrevFoot) * (1.0f / duration);
                m.WalkVelocity = GetWalkVelocity(m, duration);
                LimitPace(m, duration);
                UpdateBodySlope(m, duration);

                // 나무나 벽에 막혔으면 구르는 속도도 막힌 만큼 줄어든다
                if (m.IsRolling && GetHorizontalLength(m.Velocity) < GetHorizontalLength(m.RollVelocity))
                    m.RollVelocity = new Vertex3f(m.Velocity.x, m.Velocity.y, 0.0f);
                if (!m.IsResting || !IsSame(m.FootWorld, m.RestFoot)) UpdateWater(m);
            }

            // 6. 캡슐 동기화
            for (int i = 0; i < _motions.Count; i++) SyncBody(_motions[i], duration);
        }

        // 가만히 서 있는 캐릭터는 REST_INTERVAL 마다 한 번만 바닥과 장애물을 본다. 이번에 쉬어도 되면 true.
        private static bool KeepResting(CharacterMotion m, float desiredSpeed, float duration)
        {
            if (!m.IsResting) return false;

            m.RestTime += duration;
            m.IsResting = m.RestTime < REST_INTERVAL && desiredSpeed <= STAND_SPEED && !m.SnapPending && !m.GuideHeight.HasValue
                && m.IsGrounded && IsSame(m.FootWorld, m.RestFoot);
            if (!m.IsResting) return false;

            m.MoveVelocity = Vertex3f.Zero;
            m.WalkStep = Vertex3f.Zero;
            m.YieldLeft = m.YieldSpeed * duration;
            return true;
        }

        // 방금 본 자리에 그대로 서 있으면 쉬게 한다. 뛰거나 서서히 도는 캐릭터(주인공, 말)는 쉬지 않는다.
        private static void BeginResting(CharacterMotion m, float desiredSpeed)
        {
            m.IsResting = desiredSpeed <= STAND_SPEED && m.IsGrounded && !m.IsRolling && !m.SnapPending && !m.GuideHeight.HasValue
                && m.JumpHeight <= 0.0f && m.TurnSpeed <= 0.0f && m.SteepTime <= 0.0f && IsSame(m.FootWorld, m.PrevFoot);
            m.RestFoot = m.FootWorld;
            m.RestTime = 0.0f;
        }

        private static bool IsSame(Vertex3f a, Vertex3f b) => a.x == b.x && a.y == b.y && a.z == b.z;

        // 거리로 등급을 정한다. 들어올 때와 나갈 때 거리를 달리해서 경계에서 왔다 갔다 하지 않게 한다.
        private void UpdateTier(CharacterMotion m, Vertex3f origin)
        {
            float dx = m.FootWorld.x - origin.x;
            float dy = m.FootWorld.y - origin.y;
            float distanceSquared = dx * dx + dy * dy;

            if (m.Tier == CharacterTier.Far)
            {
                if (distanceSquared <= NearEnterDistance * NearEnterDistance)
                {
                    m.Tier = CharacterTier.Near;
                    m.FarTime = 0.0f;
                }
            }
            else if (distanceSquared > NearExitDistance * NearExitDistance)
            {
                m.Tier = CharacterTier.Far;
                m.FarTime = 0.0f;
                m.Land();                // 멂 등급은 떨어지거나 구르지 않고 바닥에 바로 붙는다
                m.StopRoll();
                m.SnapPending = true;
                m.WaterDepth = 0.0f;     // 멂 등급은 물을 보지 않는다
                m.WaterSpeed = 1.0f;
                m.IsFloating = false;
            }
        }

        // 부탁받은 점프를 할 수 있으면 한다. 할 수 없으면 부탁이 살아 있는 동안 다음 갱신에서 다시 본다.
        private void TryJump(CharacterMotion m, float desiredSpeed, float duration)
        {
            if (m.JumpRequestTime <= 0.0f) return;

            m.JumpRequestTime -= duration;
            if (m.JumpHeight <= 0.0f || m.IsRolling || m.SnapPending || desiredSpeed > MAX_FALL_MOVE) return;
            if (!m.IsGrounded && (m.IsJumping || m.AirTime > COYOTE_TIME)) return;

            float height = m.JumpHeight * (1.0f - m.WaterDepth / (m.Height * SWIM_JUMP));       // 물이 다리를 붙잡아 낮게 뛴다
            if (height <= 0.0f) return;

            float carry = 0.0f;
            float downX, downY;
            Vertex3f foot = m.FootWorld;
            if (m.IsGrounded && SlopeQuery != null && SlopeQuery(foot.x, foot.y, foot.z, out downX, out downY))
            {
                if (downX * downX + downY * downY > RollSlope * RollSlope) return;

                float rise = -(downX * m.DesiredVelocity.x + downY * m.DesiredVelocity.y);      // 비탈을 따라 올라가던 빠르기
                carry = Math.Max(0.0f, Math.Min(MAX_JUMP_CARRY, rise));
            }

            m.JumpRequestTime = 0.0f;
            m.IsGrounded = false;
            m.IsJumping = true;
            m.AirTime = 0.0f;
            m.FallSpeed = -((float)Math.Sqrt(2.0f * Gravity * height) + carry);
        }

        // 올라가다 머리가 닿으면 그 높이에서 멈추고 떨어지기 시작한다.
        private void StopAtCeiling(CharacterMotion m, float startZ)
        {
            if (CeilingQuery == null) return;

            Vertex3f foot = m.FootWorld;
            float? ceiling = CeilingQuery(foot.x, foot.y, startZ + m.Height, m.Radius);
            if (!ceiling.HasValue) return;

            float highest = ceiling.Value - m.Height - HEAD_GAP;
            if (foot.z <= highest) return;

            m.SetFoot(new Vertex3f(foot.x, foot.y, Math.Max(startZ, highest)));
            m.FallSpeed = 0.0f;
        }

        // 디딜 바닥의 높이. 발이 닿지 않는 깊은 물에서는 떠 있는 높이이다.
        private float? QueryGround(CharacterMotion m, float x, float y, float footZ)
        {
            float? ground = _groundQuery(x, y, footZ);
            float? water = ground.HasValue && WaterQuery != null ? WaterQuery(x, y) : null;
            return water.HasValue ? Math.Max(ground.Value, water.Value - m.Height * FLOAT_LIMIT) : ground;
        }

        // 그 자리에 섰을 때 잠기는 깊이 (m). 물이 없거나 물 밖이면 0 이하이다. 징검다리와 다리 위는 물 밖이다.
        private float GetDepth(CharacterMotion m, float x, float y)
        {
            float? water = WaterQuery(x, y);
            float? ground = water.HasValue ? _groundQuery(x, y, m.FootWorld.z) : null;
            return ground.HasValue ? water.Value - ground.Value : 0.0f;
        }

        // 발이 잠긴 깊이와, 그래서 느려지는 정도를 정한다. 다음 갱신의 이동에 쓴다.
        private void UpdateWater(CharacterMotion m)
        {
            Vertex3f foot = m.FootWorld;
            float? water = WaterQuery != null ? WaterQuery(foot.x, foot.y) : null;
            m.WaterDepth = water.HasValue ? Math.Max(0.0f, water.Value - foot.z) : 0.0f;
            m.IsFloating = m.IsGrounded && m.WaterDepth > m.Height * FLOAT_LIMIT - 0.01f;

            float t = (m.WaterDepth - WADE_START) / (m.Height * WADE_LIMIT - WADE_START);
            m.WaterSpeed = m.IsFloating ? FLOAT_SPEED : 1.0f - (1.0f - WADE_SPEED) * Math.Max(0.0f, Math.Min(1.0f, t));
        }

        // 물속을 걷는 캐릭터가 허리보다 깊은 곳으로 가려 하면 깊어지는 쪽의 이동만 뺀다. 물 밖에 있거나 이미 더 깊은 곳에 떠 있으면 막지 않는다.
        private void StayInShallow(CharacterMotion m, ref float x, ref float y)
        {
            const float TOLERANCE = 0.02f;      // 이만큼 더 깊은 것은 봐준다 (m)
            float limit = m.Height * WADE_LIMIT;
            if (WaterQuery == null || m.WaterDepth <= 0.0f || m.WaterDepth > limit + TOLERANCE) return;      // 이미 더 깊으면 떠서 온 것이다. 막으면 갇힌다

            float depth = GetDepth(m, x, y);
            if (depth <= limit) return;

            Vertex3f foot = m.FootWorld;
            float slopeX = (GetDepth(m, x + SHOAL_REACH, y) - GetDepth(m, x - SHOAL_REACH, y)) / (2.0f * SHOAL_REACH);
            float slopeY = (GetDepth(m, x, y + SHOAL_REACH) - GetDepth(m, x, y - SHOAL_REACH)) / (2.0f * SHOAL_REACH);
            float slope = (float)Math.Sqrt(slopeX * slopeX + slopeY * slopeY);
            if (slope > MIN_DISTANCE)
            {
                slopeX /= slope;
                slopeY /= slope;
                float moveX = x - foot.x, moveY = y - foot.y, length = (float)Math.Sqrt(moveX * moveX + moveY * moveY);
                float into = Math.Max(0.0f, moveX * slopeX + moveY * slopeY);
                float slideX = x - slopeX * into, slideY = y - slopeY * into;

                // 물가의 선이 굽은 만큼 다시 얕은 쪽으로 물린다. 움직이려던 거리보다 많이 물리지는 않는다
                float back = Math.Min(length, Math.Max(0.0f, GetDepth(m, slideX, slideY) - limit) / slope);
                x = slideX - slopeX * back;
                y = slideY - slopeY * back;
                if (GetDepth(m, x, y) <= limit + TOLERANCE) return;
            }
            x = foot.x;
            y = foot.y;
        }

        // 구르기를 시작하거나 끝내고, 구르는 속도를 땅의 기울기로 갱신한다. 떨어지는 동안에는 구르던 속도로 날아간다.
        private void UpdateRoll(CharacterMotion m, float desiredSpeed, float duration)
        {
            if (!m.CanRoll || SlopeQuery == null) return;
            if (desiredSpeed > MAX_ROLL_MOVE || m.WaterDepth > ROLL_WATER)
            {
                m.StopRoll();
                return;
            }
            m.RollRest = Math.Max(0.0f, m.RollRest - duration);
            if (!m.IsGrounded) return;

            float impact = m.ImpactSpeed;
            m.ImpactSpeed = 0.0f;
            float downX, downY;
            Vertex3f foot = m.FootWorld;
            if (!SlopeQuery(foot.x, foot.y, foot.z, out downX, out downY)) downX = downY = 0.0f;
            float slope = (float)Math.Sqrt(downX * downX + downY * downY);
            if (slope > MIN_DISTANCE)
            {
                downX /= slope;
                downY /= slope;
            }

            float cos = 1.0f / (float)Math.Sqrt(1.0f + slope * slope);      // 기울기의 코사인과 사인
            float sin = slope * cos;
            if (impact > ROLL_IMPACT_SPEED && slope > ROLL_FRICTION)
            {
                StartRoll(m, downX, downY, impact * sin * cos * ROLL_IMPACT_KEEP);
            }
            else if (!m.IsRolling)
            {
                m.SteepTime = slope > RollSlope && m.RollRest <= 0.0f ? m.SteepTime + duration : 0.0f;
                if (m.SteepTime < ROLL_DELAY) return;

                StartRoll(m, downX, downY, ROLL_START_SPEED);
            }

            // 중력이 비탈을 따라 끄는 힘과 저항. 모두 수평 성분이다
            float pull = Gravity * sin * cos * duration;
            float vx = m.RollVelocity.x + downX * pull;
            float vy = m.RollVelocity.y + downY * pull;
            if (desiredSpeed > ROLL_END_SPEED)
            {
                // 오르막 쪽으로는 틀 수 없다. 버티면서 조금씩 올라가지 못하게 한다
                float steerX = m.DesiredVelocity.x / desiredSpeed;
                float steerY = m.DesiredVelocity.y / desiredSpeed;
                float uphill = Math.Min(0.0f, steerX * downX + steerY * downY);
                vx += (steerX - downX * uphill) * ROLL_STEER * duration;
                vy += (steerY - downY * uphill) * ROLL_STEER * duration;
            }
            float speed = (float)Math.Sqrt(vx * vx + vy * vy);
            float left = Math.Min(MAX_ROLL_SPEED, Math.Max(0.0f, speed - ROLL_FRICTION * Gravity * cos * cos * duration));
            float scale = speed > MIN_DISTANCE ? left / speed : 0.0f;
            m.RollVelocity = new Vertex3f(vx * scale, vy * scale, 0.0f);

            m.SlowRollTime = left < ROLL_END_SPEED ? m.SlowRollTime + duration : 0.0f;
            if (m.SlowRollTime < ROLL_END_TIME) return;

            m.StopRoll();
            m.RollRest = ROLL_REST;
        }

        // 구르기 시작한다. 지금 속도에서 오르막 쪽 성분을 빼고 내리막으로 push 만큼 더한다.
        private static void StartRoll(CharacterMotion m, float downX, float downY, float push)
        {
            Vertex3f velocity = m.IsRolling ? m.RollVelocity : m.Velocity;
            float along = velocity.x * downX + velocity.y * downY;
            float add = push - Math.Min(0.0f, along);
            m.RollVelocity = new Vertex3f(velocity.x + downX * add, velocity.y + downY * add, 0.0f);
            m.IsRolling = true;
            m.SteepTime = 0.0f;
            m.SlowRollTime = 0.0f;
        }

        // 수평 성분의 길이
        private static float GetHorizontalLength(Vertex3f v)
        {
            return (float)Math.Sqrt(v.x * v.x + v.y * v.y);
        }

        // 멂 등급: 모인 시간이 FarInterval 이 되면 그만큼 이동하고 지형 높이만 맞춘다.
        private void MoveFar(CharacterMotion m, float duration)
        {
            m.FarTime += duration;
            if (m.FarTime < FarInterval) return;

            float step = m.FarTime;
            m.FarTime = 0.0f;

            Vertex3f before = m.FootWorld;
            Vertex3f walk = Steer(m, GetHorizontalLength(m.DesiredVelocity), step);
            m.SetFoot(new Vertex3f(before.x + walk.x * step, before.y + walk.y * step, before.z));
            HoldTether(m);
            if (m.GuideHeight.HasValue) m.SetFoot(new Vertex3f(m.FootWorld.x, m.FootWorld.y, m.GuideHeight.Value));
            else SnapHeight(m);

            m.Velocity = (m.FootWorld - before) * (1.0f / step);
            m.WalkVelocity = new Vertex3f(m.Velocity.x, m.Velocity.y, 0.0f);
            m.BodySlope = 0.0f;
            m.BodyLift = 0.0f;
        }

        // 바닥 높이를 맞추고, 장애물에 박혔으면 밀어낸 뒤 다시 높이를 맞춘다.
        private void ResolveGround(CharacterMotion m, float duration)
        {
            if (m.GuideHeight.HasValue)
            {
                m.SetFoot(new Vertex3f(m.FootWorld.x, m.FootWorld.y, m.GuideHeight.Value));
                m.SnapPending = false;
                m.Land();
                return;
            }

            HoldTether(m);
            SettleHeight(m);

            if (_obstacleResolver == null) return;

            Vertex3f foot = m.FootWorld;
            float resolvedX, resolvedY;
            if (ResolveObstacles(m, foot, out resolvedX, out resolvedY))
            {
                if (!m.IsGrounded) LimitAirPush(m, foot, duration, ref resolvedX, ref resolvedY);
                m.SetFoot(new Vertex3f(resolvedX, resolvedY, foot.z));
                SettleHeight(m);
            }
        }

        // 줄에 매인 캐릭터가 줄 길이보다 멀리 갔으면 당겨 놓는다. 밀려나도 마찬가지이다.
        private static void HoldTether(CharacterMotion m)
        {
            if (m.TetherLength <= 0.0f) return;

            Vertex3f foot = m.FootWorld;
            float dx = foot.x - m.TetherCenter.x;
            float dy = foot.y - m.TetherCenter.y;
            float distance = (float)Math.Sqrt(dx * dx + dy * dy);
            if (distance <= m.TetherLength) return;

            float scale = m.TetherLength / distance;
            m.SetFoot(new Vertex3f(m.TetherCenter.x + dx * scale, m.TetherCenter.y + dy * scale, foot.z));
        }

        // 장애물 밖으로 민 발 위치를 구한다. 몸이 길면 가슴, 엉덩이, 머리를 차례로 민다. 부딪히지 않았으면 false.
        private bool ResolveObstacles(CharacterMotion m, Vertex3f foot, out float x, out float y)
        {
            CharacterShape shape = m.Shape;
            x = foot.x;
            y = foot.y;
            if (!shape.IsLong && !shape.HasHead) return _obstacleResolver(foot.x, foot.y, GetStepBase(m, foot.z), m.Height, m.Radius, out x, out y);

            bool isHit = ResolvePart(m, foot.z, shape.HalfLength, 0.0f, shape.Height, shape.Radius, ref x, ref y);
            if (shape.IsLong) isHit |= ResolvePart(m, foot.z, -shape.HalfLength, 0.0f, shape.Height, shape.Radius, ref x, ref y);
            if (shape.HasHead) isHit |= ResolvePart(m, foot.z, shape.HeadOffset, shape.HeadBottom, shape.HeadTop - shape.HeadBottom, shape.HeadRadius, ref x, ref y);
            return isHit;
        }

        // 몸의 한 곳(발 위치에서 앞으로 offset, 위로 lift)을 장애물 밖으로 밀고, 밀린 만큼 발 위치 (x, y) 를 옮긴다.
        private bool ResolvePart(CharacterMotion m, float footZ, float offset, float lift, float height, float radius, ref float x, ref float y)
        {
            float px = x + m.Forward.x * offset;
            float py = y + m.Forward.y * offset;

            // 비탈에서는 앞발과 뒷발의 땅 높이가 다르다. 45도보다 크게 다르면 턱이나 담이므로 발 높이를 그대로 쓴다
            float? ground = lift > 0.0f ? null : _groundQuery(px, py, footZ);
            if (ground.HasValue && Math.Abs(ground.Value - footZ) <= Math.Abs(offset)) footZ = ground.Value;

            float resolvedX, resolvedY;
            if (!_obstacleResolver(px, py, GetStepBase(m, footZ) + lift, height, radius, out resolvedX, out resolvedY)) return false;

            x += resolvedX - px;
            y += resolvedY - py;
            return true;
        }

        // 도는 빠르기가 있으면 원하는 쪽으로 몸을 조금 돌리고, 보는 쪽으로 걷는 속도를 돌려준다. 없으면 원하는 속도 그대로이다.
        private static Vertex3f Steer(CharacterMotion m, float desiredSpeed, float duration)
        {
            if (m.TurnSpeed <= 0.0f) return m.DesiredVelocity;

            // 원하는 쪽까지 남은 각도 (도, 왼쪽이 양수)
            Vertex3f before = m.Forward;
            bool isWalking = desiredSpeed >= STAND_SPEED;
            float angle = isWalking
                ? (float)(Math.Atan2(before.x * m.DesiredVelocity.y - before.y * m.DesiredVelocity.x, before.x * m.DesiredVelocity.x + before.y * m.DesiredVelocity.y) * 180.0 / Math.PI)
                : 0.0f;

            // 도는 빠르기는 서서히 붙고, 다 돌아갈 때 줄어든다
            float wantedTurn = Math.Abs(angle) < 0.01f ? 0.0f : Math.Sign(angle) * Math.Min(m.TurnSpeed, Math.Abs(angle) * TURN_EASE + MIN_TURN_SPEED);
            m.TurningSpeed = MoveToward(m.TurningSpeed, wantedTurn, m.TurnSpeed * TURN_RAMP * duration);
            float turn = m.TurningSpeed * duration;
            if (isWalking && turn * angle > 0.0f && Math.Abs(turn) > Math.Abs(angle)) turn = angle;     // 지나쳐 돌지 않는다

            float cos = (float)Math.Cos(turn * Math.PI / 180.0);
            float sin = (float)Math.Sin(turn * Math.PI / 180.0);
            m.SetForward(new Vertex3f(before.x * cos - before.y * sin, before.x * sin + before.y * cos, 0.0f));

            // 많이 돌아야 할수록 느리게 걷는다. 걷는 빠르기도 서서히 바뀐다
            float wantedPace = isWalking ? desiredSpeed * Math.Max(TURN_CREEP, (float)Math.Cos((angle - turn) * Math.PI / 180.0)) : 0.0f;
            m.Pace = m.Acceleration > 0.0f ? MoveToward(m.Pace, wantedPace, m.Acceleration * duration) : wantedPace;
            return m.Forward * m.Pace;
        }

        // 막혀서 나아가지 못했으면 걷는 빠르기도 그만큼 줄인다. 풀리면 다시 서서히 빨라진다.
        private static void LimitPace(CharacterMotion m, float duration)
        {
            if (m.TurnSpeed <= 0.0f || m.Acceleration <= 0.0f) return;

            float ahead = Math.Max(0.0f, m.WalkVelocity.x * m.Forward.x + m.WalkVelocity.y * m.Forward.y);
            m.Pace = Math.Min(m.Pace, ahead / m.WaterSpeed + m.Acceleration * duration);
        }

        // 몸이 긴 캐릭터의 앞발과 뒷발이 딛은 땅으로 몸의 기울기를 정한다. 45도보다 크게 차이 나면 턱이나 담이므로 기울이지 않는다.
        private void UpdateBodySlope(CharacterMotion m, float duration)
        {
            float half = m.Shape.HalfLength;
            if (half <= 0.0f) return;

            float slope = 0.0f, lift = 0.0f;
            if (m.IsGrounded)
            {
                Vertex3f foot = m.FootWorld;
                float? front = QueryGround(m, foot.x + m.Forward.x * half, foot.y + m.Forward.y * half, foot.z);
                float? rear = QueryGround(m, foot.x - m.Forward.x * half, foot.y - m.Forward.y * half, foot.z);
                if (front.HasValue && rear.HasValue && Math.Abs(front.Value - foot.z) <= half && Math.Abs(rear.Value - foot.z) <= half)
                {
                    slope = Clamp((front.Value - rear.Value) / (2.0f * half), MAX_BODY_SLOPE);
                    lift = Clamp((front.Value + rear.Value) * 0.5f - foot.z, MAX_BODY_LIFT);
                }
            }

            float t = Math.Min(1.0f, BODY_TILT_RATE * duration);
            m.BodySlope += (slope - m.BodySlope) * t;
            m.BodyLift += (lift - m.BodyLift) * t;
        }

        // 값을 목표 쪽으로 step 만큼만 옮긴다.
        private static float MoveToward(float value, float target, float step)
        {
            return Math.Abs(target - value) <= step ? target : value + Math.Sign(target - value) * step;
        }

        // 값을 -limit ~ limit 으로 자른다.
        private static float Clamp(float value, float limit)
        {
            return Math.Max(-limit, Math.Min(limit, value));
        }

        // 스스로 걷는 속도. 걸으려던 쪽으로 실제로 나아간 만큼만 센다. 그래서 밀려난 이동은 빠지고, 막히면 줄어든다.
        private static Vertex3f GetWalkVelocity(CharacterMotion m, float duration)
        {
            float step = GetHorizontalLength(m.WalkStep);
            if (step < MIN_DISTANCE * 0.1f) return Vertex3f.Zero;

            float nx = m.WalkStep.x / step;
            float ny = m.WalkStep.y / step;
            float moved = (m.FootWorld.x - m.PrevFoot.x) * nx + (m.FootWorld.y - m.PrevFoot.y) * ny;
            float speed = Math.Max(0.0f, Math.Min(step, moved)) / duration;
            return new Vertex3f(nx * speed, ny * speed, 0.0f);
        }

        // 바닥과 장애물을 물을 때 쓰는 발 높이. 공중에서는 올라설 수 있는 턱이 `AIR_STEP` 이 되도록 낮춰서 묻는다.
        private float GetStepBase(CharacterMotion m, float footZ)
        {
            return m.IsGrounded ? footZ : footZ - Math.Max(0.0f, StepHeight - AIR_STEP);
        }

        // 떨어지는 동안 한 프레임에 밀려나는 거리를 줄인다. 스스로 움직인 만큼은 언제나 되돌릴 수 있어서 벽을 뚫지 않는다.
        private static void LimitAirPush(CharacterMotion m, Vertex3f foot, float duration, ref float x, ref float y)
        {
            float limit = (GetHorizontalLength(m.MoveVelocity) + AIR_PUSH_SPEED) * duration;
            float dx = x - foot.x;
            float dy = y - foot.y;
            float distance = (float)Math.Sqrt(dx * dx + dy * dy);
            if (distance <= limit) return;

            x = foot.x + dx * (limit / distance);
            y = foot.y + dy * (limit / distance);
        }

        // 서 있으면 바닥에 붙이거나 떨어지기 시작하고, 떨어지는 중이면 바닥에 닿았는지 본다.
        private void SettleHeight(CharacterMotion m)
        {
            Vertex3f foot = m.FootWorld;
            float startZ = Math.Max(foot.z, m.PrevFoot.z);      // 떨어지며 지나친 바닥을 놓치지 않게 시작한 높이에서 찾는다
            float? height = QueryGround(m, foot.x, foot.y, GetStepBase(m, startZ));
            if (!height.HasValue)
            {
                // 바닥을 아직 모른다 (타일이 없다). 높이를 그대로 두고, 알게 되면 바로 붙는다
                m.SetFoot(new Vertex3f(foot.x, foot.y, m.PrevFoot.z));
                m.Land();
                m.SnapPending = true;
                return;
            }

            bool isTouching = height.Value >= foot.z || m.SnapPending;
            if (!isTouching && m.IsGrounded) isTouching = IsPathContinuous(m, foot, height.Value);
            if (!isTouching)
            {
                m.IsGrounded = false;
                return;
            }

            m.SetFoot(new Vertex3f(foot.x, foot.y, height.Value));
            if (!m.IsGrounded) m.ImpactSpeed = m.SnapPending ? 0.0f : m.FallSpeed;
            m.SnapPending = false;
            m.Land();
        }

        // 이번 갱신의 시작 자리에서 지금 자리까지 바닥이 끊기지 않고 이어지는가 (평지, 비탈, 계단). 한 번에 StepHeight 넘게 꺼지면 false.
        private bool IsPathContinuous(CharacterMotion m, Vertex3f foot, float height)
        {
            if (foot.z - height <= StepHeight) return true;

            float dx = foot.x - m.PrevFoot.x;
            float dy = foot.y - m.PrevFoot.y;
            float distance = (float)Math.Sqrt(dx * dx + dy * dy);
            int samples = Math.Max(1, Math.Min(MAX_PATH_SAMPLES, (int)Math.Ceiling(distance / PATH_STRIDE)));
            float maxDrop = Math.Max(StepHeight, distance / samples * MAX_WALK_SLOPE);

            float z = m.PrevFoot.z;
            for (int i = 1; i <= samples; i++)
            {
                float t = i / (float)samples;
                float? next = i == samples ? height : QueryGround(m, m.PrevFoot.x + dx * t, m.PrevFoot.y + dy * t, z);
                if (!next.HasValue) return true;
                if (z - next.Value > maxDrop) return false;
                z = next.Value;
            }
            return true;
        }

        // 바닥 높이가 있으면 발 높이를 거기에 맞춘다. 없으면(타일이 아직 없다) 그대로 둔다. (멂 등급)
        private void SnapHeight(CharacterMotion m)
        {
            Vertex3f foot = m.FootWorld;
            float? height = QueryGround(m, foot.x, foot.y, foot.z);
            if (height.HasValue) m.SetFoot(new Vertex3f(foot.x, foot.y, height.Value));
        }

        // 가까운 캐릭터끼리 수평으로 겹친 만큼 떼어 놓는다. 하나라도 움직였으면 true. duration 은 걸어온 만큼 되돌릴 시간 (첫 번째 되풀이에만 준다)
        private bool PushPairs(float duration)
        {
            bool moved = false;

            for (int i = 0; i < _near.Count; i++)
            {
                CharacterMotion a = _near[i];

                for (int j = i + 1; j < _near.Count; j++)
                {
                    CharacterMotion b = _near[j];
                    if (!a.IsPushable && !b.IsPushable) continue;

                    // 몸 끝까지의 거리로 먼저 거른다
                    float dx = b.FootWorld.x - a.FootWorld.x;
                    float dy = b.FootWorld.y - a.FootWorld.y;
                    float reach = a.Shape.Reach + b.Shape.Reach;
                    if (dx * dx + dy * dy >= reach * reach) continue;

                    // 몸통끼리, 머리와 몸통, 머리끼리
                    moved |= PushParts(a, false, b, false, duration);
                    if (a.Shape.HasHead) moved |= PushParts(a, true, b, false, duration);
                    if (b.Shape.HasHead) moved |= PushParts(a, false, b, true, duration);
                    if (a.Shape.HasHead && b.Shape.HasHead) moved |= PushParts(a, true, b, true, duration);
                }
            }

            return moved;
        }

        // 두 캐릭터의 한 부분(몸통이나 머리)끼리 겹친 만큼 떼어 놓는다. 겹치지 않으면 false.
        private static bool PushParts(CharacterMotion a, bool isHeadA, CharacterMotion b, bool isHeadB, float duration)
        {
            Vertex3f a0, a1, b0, b1;
            float radiusA, bottomA, topA, radiusB, bottomB, topB;
            GetPart(a, isHeadA, out a0, out a1, out radiusA, out bottomA, out topA);
            GetPart(b, isHeadB, out b0, out b1, out radiusB, out bottomB, out topB);

            // 높이 구간이 겹치지 않으면 지나간다 (한쪽이 다른 쪽 위나 아래에 있다)
            if (bottomA >= topB || bottomB >= topA) return false;

            float dx, dy;
            GetClosestOffset(a0, a1, b0, b1, out dx, out dy);
            float reach = radiusA + radiusB;
            float distanceSquared = dx * dx + dy * dy;
            if (distanceSquared >= reach * reach) return false;

            float distance = (float)Math.Sqrt(distanceSquared);
            float nx, ny;
            if (distance >= MIN_DISTANCE)
            {
                nx = dx / distance;
                ny = dy / distance;
            }
            else GetSplitDirection(a, b, out nx, out ny);

            float overlap = reach - distance;
            float shareA, shareB;
            if (a.IsPushable && b.IsPushable) shareA = shareB = overlap * 0.5f;
            else if (a.IsPushable)
            {
                shareA = Yield(a, overlap, nx, ny, duration);
                shareB = overlap - shareA;
            }
            else
            {
                shareB = Yield(b, overlap, -nx, -ny, duration);
                shareA = overlap - shareB;
            }

            Vertex3f footA = a.FootWorld, footB = b.FootWorld;
            if (shareA > 0.0f) a.SetFoot(new Vertex3f(footA.x - nx * shareA, footA.y - ny * shareA, footA.z));
            if (shareB > 0.0f) b.SetFoot(new Vertex3f(footB.x + nx * shareB, footB.y + ny * shareB, footB.z));
            return true;
        }

        // 밀리지 않는 상대에게 비켜서는 거리. 상대 쪽 (nx, ny) 으로 스스로 걸어온 만큼은 언제나 되돌리고, 나머지는 `YieldSpeed` 까지만 비켜선다.
        private static float Yield(CharacterMotion m, float overlap, float nx, float ny, float duration)
        {
            if (m.YieldSpeed <= 0.0f) return overlap;

            float approach = Math.Max(0.0f, m.MoveVelocity.x * nx + m.MoveVelocity.y * ny) * duration;
            float moved = Math.Min(overlap, approach + m.YieldLeft);
            m.YieldLeft -= Math.Max(0.0f, moved - approach);
            return moved;
        }

        // 몸의 한 부분을 위에서 본 선분(머리와 사람은 점)과 반지름, 높이 구간으로 돌려준다.
        private static void GetPart(CharacterMotion m, bool isHead, out Vertex3f start, out Vertex3f end, out float radius, out float bottom, out float top)
        {
            CharacterShape shape = m.Shape;
            Vertex3f foot = m.FootWorld;
            if (isHead)
            {
                float lift = m.BodySlope * shape.HeadOffset;
                start = end = foot + m.Forward * shape.HeadOffset;
                radius = shape.HeadRadius;
                bottom = foot.z + lift + shape.HeadBottom;
                top = foot.z + lift + shape.HeadTop;
                return;
            }

            start = foot - m.Forward * shape.HalfLength;
            end = foot + m.Forward * shape.HalfLength;
            radius = shape.Radius;
            bottom = foot.z;
            top = foot.z + shape.Height;
        }

        // 두 선분의 가장 가까운 두 점을 잇는 수평 벡터 (a 에서 b 로). 엇갈려 있으면 0.
        private static void GetClosestOffset(Vertex3f a0, Vertex3f a1, Vertex3f b0, Vertex3f b1, out float dx, out float dy)
        {
            float ux = a1.x - a0.x, uy = a1.y - a0.y;
            float vx = b1.x - b0.x, vy = b1.y - b0.y;
            float wx = b0.x - a0.x, wy = b0.y - a0.y;

            // 두 선분이 엇갈리는가
            float cross = ux * vy - uy * vx;
            if (Math.Abs(cross) > MIN_DISTANCE)
            {
                float s = (wx * vy - wy * vx) / cross;
                float t = (wx * uy - wy * ux) / cross;
                if (s >= 0.0f && s <= 1.0f && t >= 0.0f && t <= 1.0f)
                {
                    dx = dy = 0.0f;
                    return;
                }
            }

            // 엇갈리지 않으면 가장 가까운 두 점 가운데 하나는 선분의 끝이다
            dx = float.MaxValue;
            dy = 0.0f;
            float best = float.MaxValue;
            TakeCloser(b0, a0, a1, 1.0f, ref best, ref dx, ref dy);
            TakeCloser(b1, a0, a1, 1.0f, ref best, ref dx, ref dy);
            TakeCloser(a0, b0, b1, -1.0f, ref best, ref dx, ref dy);
            TakeCloser(a1, b0, b1, -1.0f, ref best, ref dx, ref dy);
        }

        // 선분 위의 가장 가까운 점에서 점 p 로 가는 벡터가 지금까지보다 짧으면 (부호를 곱해) 바꾼다.
        private static void TakeCloser(Vertex3f p, Vertex3f start, Vertex3f end, float sign, ref float best, ref float dx, ref float dy)
        {
            float ux = end.x - start.x, uy = end.y - start.y;
            float lengthSquared = ux * ux + uy * uy;
            float t = lengthSquared > 0.0f ? Math.Max(0.0f, Math.Min(1.0f, ((p.x - start.x) * ux + (p.y - start.y) * uy) / lengthSquared)) : 0.0f;
            float x = p.x - (start.x + ux * t);
            float y = p.y - (start.y + uy * t);
            float distanceSquared = x * x + y * y;
            if (distanceSquared >= best) return;

            best = distanceSquared;
            dx = x * sign;
            dy = y * sign;
        }

        // 몸이 포개져 가까운 점으로 방향을 정할 수 없을 때 a 에서 b 로 가르는 방향. 긴 몸은 옆으로 가른다.
        private static void GetSplitDirection(CharacterMotion a, CharacterMotion b, out float nx, out float ny)
        {
            float dx = b.FootWorld.x - a.FootWorld.x;
            float dy = b.FootWorld.y - a.FootWorld.y;
            CharacterMotion longer = b.Shape.HalfLength > a.Shape.HalfLength ? b : a;
            if (!longer.Shape.IsLong)
            {
                nx = 1.0f;      // 거의 같은 자리이면 한쪽 방향으로 가른다
                ny = 0.0f;
                return;
            }

            nx = -longer.Forward.y;
            ny = longer.Forward.x;
            if (dx * nx + dy * ny < 0.0f)
            {
                nx = -nx;
                ny = -ny;
            }
        }

        // 등급에 맞게 캡슐을 올리거나 내리고 위치를 갱신한다.
        private void SyncBody(CharacterMotion m, float duration)
        {
            if (m.Tier == CharacterTier.Far)
            {
                DetachBody(m);
                m.TeleportPending = false;
                return;
            }

            if (!m.BodyAttached || m.TeleportPending)
            {
                m.PlaceBodies(_area, 0.0f);   // 올릴 때와 순간이동은 속도 0 으로 놓는다
                m.BodyAttached = true;
                m.TeleportPending = false;
                return;
            }

            // 엔진이 가득 차 등록이 거절됐으면 Place 가 다시 등록을 시도한다.
            m.PlaceBodies(_area, duration);
        }

        // 캡슐이 올라가 있으면 영역에서 뺀다.
        private void DetachBody(CharacterMotion m)
        {
            if (!m.BodyAttached) return;

            m.ReleaseBodies(_area);
            m.BodyAttached = false;
        }
    }
}