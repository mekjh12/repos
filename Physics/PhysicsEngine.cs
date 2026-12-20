using OpenGL;
using System;

namespace Physics
{
    /// <summary>
    /// # 물리 엔진 (PhysicsEngine)
    /// 프레임 시간을 받아 고정 간격 스텝으로 바꾸고, 물리 활성 영역(`PhysicsActiveArea`)을 기준점에 맞춰 따라가게 하는 얇은 바깥 층
    ///
    /// ## 하는 일
    /// - `BeginFrame` : 기준점을 따라 영역 중심을 옮긴다 (프레임 맨 앞에서 한 번)
    /// - `Tick` : 프레임 시간을 모아 `FixedStep` 간격으로 `Area.Step` 을 부른다
    /// - 한 프레임에 최대 `MaxSteps` 번만 따라잡는다 (넘치는 시간은 버린다)
    ///
    /// ## 하지 않는 일
    /// - 강체 등록, 힘, 충돌은 모두 `Area` 가 맡는다 (`Area` 를 그대로 열어 둔다)
    /// - 렌더링, 입력, 캐릭터 조작은 호스트가 맡는다
    ///
    /// ---
    /// ## 사용 순서
    /// 1. `Init` 으로 영역 범위, 셀 크기, 처음 중심(월드 좌표) 지정
    /// 2. `Area` 에 월드 콜라이더를 붙인다
    /// 3. 매 프레임 맨 앞에서 `BeginFrame(기준점)`
    /// 4. 캐릭터 등 영역 안의 몸체를 갱신한다
    /// 5. 프레임 끝에서 `Tick(프레임 시간)`
    ///
    /// ---
    /// ! `BeginFrame` 을 몸체 갱신보다 먼저 불러야 한다. 갱신 뒤에 중심이 옮겨지면 영역 가장자리의 몸체가 그리드 밖에 놓일 수 있다
    /// ! `Init` 전에 `BeginFrame` 이나 `Tick` 을 부르면 예외가 난다
    /// </summary>
    public class PhysicsEngine
    {
        private const float DEFAULT_FIXED_STEP = 1.0f / 60.0f;  // 기본 고정 시간 간격(초)
        private const int DEFAULT_MAX_STEPS = 2;                // 기본 한 프레임 최대 스텝 수

        private readonly PhysicsActiveArea _area = new PhysicsActiveArea();   // 물리 활성 영역 (생성 때 한 번 만든다)
        private float _accumulator;                                          // 아직 스텝으로 쓰지 않은 시간(초)
        private bool _initialized;                                           // Init 을 불렀는가

        /// <summary>
        /// 물리 활성 영역. 강체와 월드 콜라이더를 여기에 등록한다.
        /// </summary>
        public PhysicsActiveArea Area => _area;

        /// <summary>
        /// 고정 시간 간격(초). 0 보다 커야 한다. 기본 1/60.
        /// </summary>
        public float FixedStep { get; set; } = DEFAULT_FIXED_STEP;

        /// <summary>
        /// 한 프레임에 따라잡는 최대 스텝 수. 1 이상이어야 한다. 기본 2.
        /// ! 프레임이 길어지면 시간이 느려 보이는 대신 스텝이 끝없이 늘어나지 않는다
        /// </summary>
        public int MaxSteps { get; set; } = DEFAULT_MAX_STEPS;

        /// <summary>
        /// 아직 스텝으로 쓰지 않고 남은 시간(초).
        /// </summary>
        public float Accumulator => _accumulator;

        /// <summary>
        /// 영역을 초기화한다. 영역을 `Area.Init` 과 같은 인자로 만들고 시간 누적을 0 으로 되돌린다.
        /// </summary>
        /// <param name="min">그리드 영역의 최소 좌표 (x, y 공통, 원점 기준)</param>
        /// <param name="max">그리드 영역의 최대 좌표 (x, y 공통, 원점 기준)</param>
        /// <param name="cellSize">셀의 한 변 길이</param>
        /// <param name="center">처음 영역의 중심 (월드 좌표)</param>
        public void Init(float min, float max, int cellSize, Vertex3f center)
        {
            _area.Init(min, max, cellSize, center);
            _accumulator = 0.0f;
            _initialized = true;
        }

        /// <summary>
        /// 프레임 맨 앞에서 부른다. 기준점이 영역 중심에서 `Area.FollowRadius` 보다 멀어졌으면 중심을 옮긴다.
        /// </summary>
        /// <param name="focusWorld">기준점 (월드 좌표, 플레이어)</param>
        /// <returns>중심을 옮겼으면 true</returns>
        public bool BeginFrame(Vertex3f focusWorld)
        {
            if (!_initialized) throw new InvalidOperationException("Init을 먼저 호출해야 합니다.");
            return _area.Follow(focusWorld);
        }

        /// <summary>
        /// 프레임 시간을 모아 고정 간격으로 `Area.Step` 을 돌린다.
        /// 1. 프레임 시간을 모은다 (`FixedStep` x `MaxSteps` 를 넘으면 버린다)
        /// 2. 모인 시간이 `FixedStep` 이상인 동안 `Area.Step(FixedStep)` 을 부른다
        /// </summary>
        /// <param name="frameDt">이번 프레임의 시간(초). 0 이하이면 시간은 모으지 않는다</param>
        /// <returns>이번 호출에서 돈 스텝 수</returns>
        public int Tick(float frameDt)
        {
            if (!_initialized) throw new InvalidOperationException("Init을 먼저 호출해야 합니다.");

            float step = FixedStep;
            if (step <= 0.0f) throw new InvalidOperationException("FixedStep 은 0 보다 커야 합니다.");

            int maxSteps = Math.Max(1, MaxSteps);
            if (frameDt > 0.0f) _accumulator = Math.Min(_accumulator + frameDt, step * maxSteps);

            int steps = 0;
            while (_accumulator >= step)
            {
                _area.Step(step);
                _accumulator -= step;
                steps++;
            }
            return steps;
        }

        /// <summary>
        /// 모아 둔 시간만 0 으로 되돌린다. 강체와 영역은 그대로 둔다. (일시정지 뒤 재개할 때)
        /// </summary>
        public void ResetTime()
        {
            _accumulator = 0.0f;
        }
    }
}