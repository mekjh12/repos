using OpenGL;
using System;

namespace Physics
{
    /// <summary>
    /// # 물리 엔진 (PhysicsEngine)
    /// 프레임 시간을 받아 고정시간 업데이트로 바꾸고, 물리 활성 영역(`PhysicsActiveArea`)을 기준점에 맞춰 따라가게 하는 얇은 바깥 층
    ///
    /// ## 하는 일
    /// - `BeginFrame` : 기준점을 따라 영역 중심을 옮긴다 (프레임 맨 앞에서 한 번)
    /// - `Update` : 프레임 시간을 모아 `FixedDeltaTime` 간격으로 `Area.Update` 를 부른다
    /// - 한 프레임에 최대 `MaxUpdatesPerFrame` 번만 따라잡는다 (넘치는 시간은 버린다)
    ///
    /// ## 하지 않는 일
    /// - 강체 등록, 힘, 충돌은 모두 `Area` 가 맡는다 (`Area` 를 그대로 열어 둔다)
    /// - 렌더링, 입력, 캐릭터 조작은 호스트가 맡는다
    ///
    /// ---
    /// ## 용어
    /// | 이름 | 뜻 |
    /// |---|---|
    /// | 고정시간 업데이트 | `Area.Update(FixedDeltaTime)` 을 1번 부르는 것 |
    /// | 고정 시간 | `FixedDeltaTime` (기본 1/60초) |
    /// | 대기 시간 | `PendingTime`. 아직 고정시간 업데이트에 쓰지 않고 남은 시간 |
    ///
    /// ---
    /// ## 사용 순서
    /// 1. `Init` 으로 영역 범위, 셀 크기, 처음 중심(월드 좌표) 지정
    /// 2. `Area` 에 월드 콜라이더를 붙인다
    /// 3. 매 프레임 맨 앞에서 `BeginFrame(기준점)`
    /// 4. 캐릭터 등 영역 안의 몸체를 갱신한다
    /// 5. 프레임 끝에서 `Update(프레임 시간)`
    ///
    /// ---
    /// ! `BeginFrame` 을 몸체 갱신보다 먼저 불러야 한다. 갱신 뒤에 중심이 옮겨지면 영역 가장자리의 몸체가 그리드 밖에 놓일 수 있다
    /// ! `Init` 전에 `BeginFrame` 이나 `Update` 를 부르면 예외가 난다
    /// </summary>
    public class PhysicsEngine
    {
        private const float DEFAULT_FIXED_DELTA_TIME = 1.0f / 60.0f;    // 기본 고정 시간(초)
        private const int DEFAULT_MAX_UPDATES_PER_FRAME = 2;            // 기본 한 프레임 최대 고정시간 업데이트 횟수

        private readonly PhysicsActiveArea _area = new PhysicsActiveArea();   // 물리 활성 영역 (생성 때 한 번 만든다)
        private float _pendingTime;                                           // 아직 고정시간 업데이트에 쓰지 않은 시간(초)
        private bool _initialized;                                            // Init 을 불렀는가

        /// <summary>
        /// 물리 활성 영역. 강체와 월드 콜라이더를 여기에 등록한다.
        /// </summary>
        public PhysicsActiveArea Area => _area;

        /// <summary>
        /// 고정 시간(초). 고정시간 업데이트 1번이 나아가는 시간. 0 보다 커야 한다. 기본 1/60.
        /// </summary>
        public float FixedDeltaTime { get; set; } = DEFAULT_FIXED_DELTA_TIME;

        /// <summary>
        /// 한 프레임에 따라잡는 고정시간 업데이트 최대 횟수. 1 이상이어야 한다. 기본 2.
        /// ! 프레임이 길어지면 시간이 느려 보이는 대신 업데이트 횟수가 끝없이 늘어나지 않는다
        /// </summary>
        public int MaxUpdatesPerFrame { get; set; } = DEFAULT_MAX_UPDATES_PER_FRAME;

        /// <summary>
        /// 아직 고정시간 업데이트에 쓰지 않고 남은 시간(초). 0 이상 `FixedDeltaTime` 미만이다.
        /// > 렌더링 보간에 쓰려면 `PendingTime / FixedDeltaTime` 으로 비율을 구한다
        /// </summary>
        public float PendingTime => _pendingTime;

        /// <summary>
        /// 영역을 초기화한다. 영역을 `Area.Init` 과 같은 인자로 만들고 대기 시간을 0 으로 되돌린다.
        /// </summary>
        /// <param name="min">그리드 영역의 최소 좌표 (x, y 공통, 원점 기준)</param>
        /// <param name="max">그리드 영역의 최대 좌표 (x, y 공통, 원점 기준)</param>
        /// <param name="cellSize">셀의 한 변 길이</param>
        /// <param name="center">처음 영역의 중심 (월드 좌표)</param>
        public void Init(float min, float max, int cellSize, Vertex3f center)
        {
            _area.Init(min, max, cellSize, center);
            _pendingTime = 0.0f;
            _initialized = true;
        }

        /// <summary>
        /// 프레임 맨 앞에서 부른다. 
        /// 기준점이 영역 중심에서 `Area.FollowRadius` 보다 멀어졌으면 중심을 옮긴다.
        /// </summary>
        /// <param name="focusWorld">기준점 (월드 좌표, 플레이어)</param>
        /// <returns>중심을 옮겼으면 true</returns>
        public bool FollowPhysicsAreaFocus(Vertex3f focusWorld)
        {
            if (!_initialized) throw new InvalidOperationException("Init을 먼저 호출해야 합니다.");
            return _area.Follow(focusWorld);
        }

        /// <summary>
        /// 프레임 시간을 모아 고정 시간 간격으로 `Area.Update` 를 돌린다.
        /// 1. 프레임 시간을 대기 시간에 더한다 (`FixedDeltaTime` x `MaxUpdatesPerFrame` 를 넘으면 버린다)
        /// 2. 대기 시간이 `FixedDeltaTime` 이상인 동안 `Area.Update(FixedDeltaTime)` 을 부른다
        ///
        /// ## 프레임 시간별 동작 (고정 시간 1/60, 최대 2회 기준)
        /// | 구분 | frameDt 예 | 고정시간 업데이트 | 처리 |
        /// |---|---|---|---|
        /// | 1/60 보다 작음 | 1/120 (120fps) | 0회 또는 1회 | 대기 시간만 쌓고, 고정 시간만큼 모이면 1회 |
        /// | 1/60 과 같음 | 1/60 (60fps) | 1회 | 그대로 1회 |
        /// | 1/60 보다 큼 | 1/30 (30fps) | 2회 | 밀린 만큼 몰아서 따라잡음 |
        /// | 최대치 초과 | 0.1 | 2회 | 2회분만 남기고 나머지 시간은 버림 |
        ///
        /// ! 버려진 시간만큼 물리가 실제 시간보다 느리게 흐른다 (슬로모션)
        /// </summary>
        /// <param name="frameDt">이번 프레임의 시간(초). 0 이하이면 시간은 모으지 않는다</param>
        /// <returns>이번 호출에서 한 고정시간 업데이트 횟수</returns>
        public int Update(float frameDt)
        {
            if (!_initialized) throw new InvalidOperationException("Init을 먼저 호출해야 합니다.");

            float fixedDt = FixedDeltaTime;
            if (fixedDt <= 0.0f) throw new InvalidOperationException("FixedDeltaTime 은 0 보다 커야 합니다.");

            int maxUpdates = Math.Max(1, MaxUpdatesPerFrame);   // 한 프레임에 최소 1회부터 MaxUpdatesPerFrame(기본 2)회까지
            if (frameDt > 0.0f)
            {
                // frameDt 가 고정 시간보다 작으면: 대기 시간만 쌓고 이번 프레임은 0회로 넘어갈 수 있다
                // frameDt 가 고정 시간보다 크면: 여러 번 몰아서 돌고, 최대치를 넘는 시간은 여기서 잘린다
                _pendingTime = Math.Min(_pendingTime + frameDt, fixedDt * maxUpdates);
            }

            int updateCount = 0;
            while (_pendingTime >= fixedDt)
            {
                // 항상 같은 fixedDt 를 넘기므로 프레임 속도와 상관없이 물리 결과가 같다
                _area.Update(fixedDt);
                _pendingTime -= fixedDt;
                updateCount++;
            }
            // 남은 _pendingTime (0 이상 fixedDt 미만) 은 다음 프레임으로 넘어간다
            return updateCount;
        }

        /// <summary>
        /// 모아 둔 대기 시간만 0 으로 되돌린다. 강체와 영역은 그대로 둔다. (일시정지 뒤 재개할 때)
        /// </summary>
        public void ResetTime()
        {
            _pendingTime = 0.0f;
        }
    }
}