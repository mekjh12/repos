using OpenGL;
using System;

namespace Camera3d
{
    /// <summary>
    /// 바라보는 점에서 눈 쪽으로 막히지 않고 갈 수 있는 거리 (m). 막는 것이 없으면 distance 를 그대로 돌려준다
    /// </summary>
    /// <param name="from">바라보는 점 (월드)</param>
    /// <param name="direction">눈 쪽 방향 (길이 1)</param>
    /// <param name="distance">가려는 거리 (m)</param>
    public delegate float CameraClearQuery(Vertex3f from, Vertex3f direction, float distance);

    /// <summary>
    /// # 따라가는 카메라 (CameraFollow)
    /// 피봇(캐릭터의 자리)을 따라가는 눈의 자리를 부드럽게 정한다. 피봇은 건드리지 않는다
    ///
    /// ## 하는 일
    /// 1. **높이**: 턱과 계단을 오를 때 피봇이 갑자기 바뀌어도 눈은 천천히 따라 올라간다
    /// 2. **줌**: 휠로 바꾼 거리까지 부드럽게 간다
    /// 3. **막힘**: 벽이나 땅에 막히면 빠르게 다가오고, 트이면 잠깐 기다렸다가 천천히 물러난다
    /// 4. **눈높이**: 아주 가까워지면 몸 한가운데가 아니라 눈높이에서 본다
    /// 5. **어깨 너머**: 가까우면 바라보는 점을 오른쪽으로 옮겨 캐릭터를 왼쪽에 세운다. 멀어지면 가운데로
    /// 6. **말 끌기와 배 몰기**: `IsLeading` 이면 조금 물러나 말이나 배까지 보이게 한다 (`LeadBack`, `LeadLimit`)
    /// 7. **뒤따라 돌기**: `TurnBehind` 는 걷는 쪽의 뒤로 천천히 돈다
    ///
    /// ---
    /// > 무엇이 막는지는 모른다. `CameraClearQuery` 에 물어본다
    /// ! 피봇의 자리가 정해진 뒤, 카메라 행렬을 쓰기 전에 한 프레임에 한 번 부른다
    /// </summary>
    public sealed class CameraFollow
    {
        private const float HEIGHT_TIME = 0.07f;        // 높이를 따라가는 데 걸리는 시간 (초)
        private const float HEIGHT_MAX_LAG = 0.3f;      // 높이가 가장 많이 뒤처지는 거리 (m)
        private const float ZOOM_TIME = 0.05f;          // 줌이 따라가는 빠르기 (초). 이 시간마다 남은 차이가 37% 로 준다
        private const float PULL_TIME = 0.03f;          // 막혔을 때 다가오는 빠르기 (초)
        private const float RELEASE_TIME = 0.15f;       // 트였을 때 물러나는 빠르기 (초)
        private const float RELEASE_DELAY = 0.15f;      // 트인 뒤 물러나기까지 기다리는 시간 (초)
        private const float RAISE_FROM = 1.8f;          // 이 거리보다 가까우면 바라보는 점을 올리기 시작한다 (m)
        private const float RAISE_TO = 0.8f;            // 이 거리에서 끝까지 올라간다 (m)
        private const float RAISE_HEIGHT = 0.4f;        // 올리는 높이 (m)
        private const float FREE = float.MaxValue;      // 막히지 않은 상태의 `_reach`
        private const float SHOULDER_OFFSET = 0.45f;    // 가까울 때 바라보는 점을 오른쪽으로 옮기는 거리 (m)
        private const float SHOULDER_FULL = 3.0f;       // 이 거리까지는 끝까지 옮긴다 (m)
        private const float SHOULDER_NONE = 8.0f;       // 이 거리부터는 옮기지 않는다 (m)
        private const float SHOULDER_BODY_FROM = 1.4f;  // 이보다 가까우면 다시 가운데로 가기 시작한다 (m)
        private const float SHOULDER_BODY_TO = 0.8f;    // 이 거리에서 가운데이다 (m). 눈높이에서 보는 것과 같다
        private const float SHOULDER_TIME = 0.1f;       // 옆으로 옮기는 빠르기 (초)
        private const float LEAD_TIME = 0.3f;           // 물러나고 돌아올 때 거리가 바뀌는 빠르기 (초)
        private const float TURN_RATE = 60.0f;          // 옆으로 걸을 때 뒤로 도는 빠르기 (도/초). 비스듬하면 그만큼 느리다
        private const float TURN_MIN_SPEED = 0.5f;      // 이보다 느리게 움직이면 돌지 않는다 (m/s)
        private const float TURN_BACK_LIMIT = -0.7f;    // 이보다 뒤쪽(코사인)으로 걸으면 돌지 않는다. 뒷걸음에 화면이 돌지 않게
        private const float TURN_WAIT = 1.0f;           // 마우스로 돌린 뒤 이만큼 지나야 돈다 (초)

        private bool _isStarted;            // 한 번이라도 불렀는가. 처음에는 바로 제자리에 놓는다
        private float _height;              // 부드럽게 따라가는 피봇의 높이 (월드)
        private float _heightSpeed;         // 그 높이가 바뀌는 속도 (m/s)
        private float _zoom;                // 부드럽게 따라가는 줌 거리 (m)
        private float _reach = FREE;        // 막혀서 줄어든 거리 (m)
        private float _clearTime;           // 트인 뒤 지난 시간 (초)
        private float _wanted;              // 가려는 거리 (m). 줌에 말 끌기를 더한 것
        private float _lead;                // 말을 끌거나 배를 모는 정도 (0 = 아님, 1 = 끝까지 물러남)
        private float _side;                // 부드럽게 따라가는 옆 거리 (m)
        private float _lastYaw;             // 지난번에 본 좌우 각. 달라졌으면 마우스로 돌린 것이다
        private float _lastPitch;           // 지난번에 본 상하 각
        private float _turnWait;            // 마우스로 돌리지 않고 지난 시간 (초)
        private Vertex3f _shoulderShift;    // 이번에 옆으로 옮긴 것 (월드)

        /// <summary>지금 무엇인가에 막혀 당겨져 있는가</summary>
        public bool IsPulled => _reach < FREE;

        /// <summary>말을 끌거나 배를 모는가. 켜면 조금 물러난다</summary>
        public bool IsLeading { get; set; }

        /// <summary>그때 더 물러나는 거리 (m). 기본 2.5</summary>
        public float LeadBack { get; set; } = 2.5f;

        /// <summary>물러나도 이 거리를 넘지 않는다 (m). 기본 7</summary>
        public float LeadLimit { get; set; } = 7.0f;

        /// <summary>
        /// 바라보는 점을 옆으로 옮긴 것 (월드). 화면 가운데로 겨누려면 피봇에 이것을 더한 곳에서 쏜다
        /// </summary>
        public Vertex3f ShoulderShift => _shoulderShift;

        /// <summary>
        /// 눈의 자리를 정해 `OrbitCamera.SetView` 로 넘긴다
        /// </summary>
        /// <param name="camera">카메라. 피봇과 `Distance` 를 읽는다</param>
        /// <param name="seconds">이번 프레임 시간 (초)</param>
        /// <param name="query">막는 것을 묻는 함수. null 이면 막히지 않는다</param>
        public void Update(OrbitCamera camera, float seconds, CameraClearQuery query)
        {
            float pivotZ = camera.PivotPosition.z;
            if (!_isStarted)
            {
                _isStarted = true;
                _height = pivotZ;
                _zoom = camera.Distance;
            }
            seconds = Math.Max(seconds, 0.0f);

            FollowHeight(pivotZ, seconds);
            _zoom = camera.Distance * (float)Math.Pow(_zoom / camera.Distance, Decay(seconds, ZOOM_TIME));    // 비율로 줄여 가까이와 멀리에서 똑같이 느껴지게 한다
            FollowLead(seconds);

            Vertex3f offset = new Vertex3f(0.0f, 0.0f, _height - pivotZ + GetRaise(Math.Min(_wanted, camera.ViewDistance)));
            FollowShoulder(camera, offset, seconds, query);
            offset = offset + _shoulderShift;

            float clear = query == null ? _wanted : query(camera.PivotPosition + offset, camera.Forward * -1.0f, _wanted);
            FollowReach(clear, seconds);

            camera.SetView(Math.Min(_wanted, _reach), offset);
        }

        /// <summary>
        /// 걷는 쪽의 뒤로 천천히 돈다. `Update` 보다 먼저 부른다
        /// - 옆으로 걸을 때 가장 빠르고, 앞이나 뒤로 걸으면 돌지 않는다
        /// - 마우스로 돌린 뒤에는 `TURN_WAIT` 동안 기다린다
        /// </summary>
        /// <param name="camera">카메라</param>
        /// <param name="seconds">이번 프레임 시간 (초)</param>
        /// <param name="velocity">캐릭터의 속도 (m/s). 돌면 안 될 때는 0</param>
        public void TurnBehind(OrbitCamera camera, float seconds, Vertex3f velocity)
        {
            bool isTurnedByHand = camera.CameraYaw != _lastYaw || camera.CameraPitch != _lastPitch;
            _turnWait = isTurnedByHand ? 0.0f : _turnWait + Math.Max(seconds, 0.0f);

            float speed = (float)Math.Sqrt(velocity.x * velocity.x + velocity.y * velocity.y);
            Vertex3f forward = camera.Forward;
            float flat = (float)Math.Sqrt(forward.x * forward.x + forward.y * forward.y);
            if (_turnWait >= TURN_WAIT && speed >= TURN_MIN_SPEED && flat > 1e-3f)
            {
                float along = (forward.x * velocity.x + forward.y * velocity.y) / (flat * speed);
                float side = (forward.x * velocity.y - forward.y * velocity.x) / (flat * speed);   // 왼쪽이 +. yaw 가 늘면 왼쪽으로 돈다
                if (along > TURN_BACK_LIMIT)
                {
                    float yaw = camera.CameraYaw + TURN_RATE * side * seconds;
                    if (yaw > 180.0f) yaw -= 360.0f;
                    if (yaw < -180.0f) yaw += 360.0f;
                    camera.CameraYaw = yaw;
                    camera.UpdateCameraVectors();
                }
            }

            _lastYaw = camera.CameraYaw;
            _lastPitch = camera.CameraPitch;
        }

        /// <summary>말을 끄는 동안 가려는 거리를 늘린다.</summary>
        private void FollowLead(float seconds)
        {
            float target = IsLeading ? 1.0f : 0.0f;
            _lead = target + (_lead - target) * Decay(seconds, LEAD_TIME);
            _wanted = _zoom + _lead * Math.Max(0.0f, Math.Min(_zoom + LeadBack, LeadLimit) - _zoom);
        }

        /// <summary>바라보는 점을 옆으로 옮긴다. 벽이 있으면 바로 줄이고, 트이면 천천히 늘린다.</summary>
        private void FollowShoulder(OrbitCamera camera, Vertex3f offset, float seconds, CameraClearQuery query)
        {
            float near = Smooth((Math.Min(_wanted, camera.ViewDistance) - SHOULDER_BODY_TO) / (SHOULDER_BODY_FROM - SHOULDER_BODY_TO));
            float far = Smooth((SHOULDER_NONE - _wanted) / (SHOULDER_NONE - SHOULDER_FULL));
            float target = SHOULDER_OFFSET * near * far;
            _side = target + (_side - target) * Decay(seconds, SHOULDER_TIME);

            Vertex3f right = new Vertex3f(camera.Right.x, camera.Right.y, 0.0f).Normalized;
            if (query != null && _side > 0.001f)
                _side = Math.Max(0.0f, Math.Min(_side, query(camera.PivotPosition + offset, right, _side)));
            _shoulderShift = right * _side;
        }

        /// <summary>높이를 따라간다. 멈춰 있다가 부드럽게 움직이고, 넘치지 않고 멈춘다.</summary>
        private void FollowHeight(float target, float seconds)
        {
            if (seconds > 0.0f)
            {
                float rate = 2.0f / HEIGHT_TIME;
                float x = rate * seconds;
                float decay = 1.0f / (1.0f + x + 0.48f * x * x + 0.235f * x * x * x);
                float gap = _height - target;
                float step = (_heightSpeed + rate * gap) * seconds;
                _heightSpeed = (_heightSpeed - rate * step) * decay;
                _height = target + (gap + step) * decay;
            }

            float lag = Math.Max(-HEIGHT_MAX_LAG, Math.Min(HEIGHT_MAX_LAG, _height - target));
            _height = target + lag;
        }

        /// <summary>막힌 거리를 따라간다. 다가올 때는 빠르고 물러날 때는 느리다.</summary>
        private void FollowReach(float clear, float seconds)
        {
            const float TOLERANCE = 0.01f;      // 이만큼은 같은 거리로 본다 (m)

            if (clear < Math.Min(_wanted, _reach) - TOLERANCE)
            {
                float from = Math.Min(_wanted, _reach);
                _reach = clear + (from - clear) * Decay(seconds, PULL_TIME);
                _clearTime = 0.0f;
                return;
            }
            if (_reach == FREE) return;
            if (clear <= _reach + TOLERANCE)
            {
                _clearTime = 0.0f;
                return;
            }

            _clearTime += seconds;
            if (_clearTime < RELEASE_DELAY) return;
            _reach = clear + (_reach - clear) * Decay(seconds, RELEASE_TIME);
            if (_reach >= _wanted - TOLERANCE) _reach = FREE;
        }

        /// <summary>바라보는 점을 올리는 높이 (m)</summary>
        private static float GetRaise(float distance)
            => RAISE_HEIGHT * Smooth((RAISE_FROM - distance) / (RAISE_FROM - RAISE_TO));

        /// <summary>0 ~ 1 로 자르고 양 끝을 부드럽게 한다</summary>
        private static float Smooth(float t)
        {
            t = Math.Max(0.0f, Math.Min(1.0f, t));
            return t * t * (3.0f - 2.0f * t);
        }

        /// <summary>seconds 뒤에 남는 차이의 비율. 프레임 수가 달라도 빠르기가 같다</summary>
        private static float Decay(float seconds, float time) => (float)Math.Exp(-seconds / time);
    }
}
