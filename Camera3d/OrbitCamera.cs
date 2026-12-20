using Common.Abstractions;
using OpenGL;
using ZetaExt;

namespace Camera3d
{
    /// <summary>
    /// 피봇을 중심으로 도는 카메라.
    /// _position은 피봇, Position(눈 위치)은 피봇에서 Forward 반대로 Distance만큼 떨어진 점입니다.
    /// </summary>
    public class OrbitCamera : Camera
    {
        // ═══════════════════════════════════════════════════════════════════
        // 고도 참고값 (지구 반경 기준 오프셋, 단위: m)
        // ═══════════════════════════════════════════════════════════════════
        // 지구 반경                 :   6,356,000 m
        //
        // ── 구름 고도 ──────────────────────────────────────────────────────
        // 하층운 (층운, 층적운)     :       0 ~  2,000 m   ← atmosphereInnerRadius
        // 중층운 (고층운, 고적운)   :   2,000 ~  6,000 m
        // 상층운 (권운, 권적운)     :   6,000 ~ 12,000 m
        // 적란운 (뇌우)             :   0     ~ 18,000 m   ← atmosphereOuterRadius
        //
        // ── 비행기 순항 고도 ───────────────────────────────────────────────
        // 일반 여객기               :   9,000 ~ 12,000 m   ← 상층운과 겹침
        // 저가항공 / 단거리         :   7,000 ~  9,000 m
        // 전투기                    :  15,000 ~ 20,000 m
        // 콩코드 (초음속)           :  18,000 m
        //
        // ── 셰이더 권장 설정값 ─────────────────────────────────────────────
        // atmosphereInnerRadius = 6,356,000 + 1,500   = 6,357,500 m  (구름 하단)
        // atmosphereOuterRadius = 6,356,000 + 12,000  = 6,368,000 m  (구름 상단)
        //
        // ── 고도별 분기 기준 ───────────────────────────────────────────────
        // camHeight < atmosphereInnerRadius  → 지표 시점 (구름이 위에 있음)
        // camHeight < atmosphereOuterRadius  → 구름 속 비행 (비행기 순항 구간 포함)
        // camHeight > atmosphereOuterRadius  → 우주 시점 (구름을 아래로 내려다봄)
        // ═══════════════════════════════════════════════════════════════════

        public static float Epsilon = 0.5f;
        private const float MIN_FARAWAY_DISTANCE = 0.1f;
        private const float MAX_FARAWAY_DISTANCE = 200_000.0f;
        private int _deltaTime;                              // 마지막 Update의 경과 시간 (ms)

        public OrbitCamera(string name, float x, float y, float z, float distance) : base(name, x, y, z)
        {
            Distance = distance;
            UpdateCameraVectors();
        }

        /// <summary>눈 위치. 설정하면 눈이 그 위치에 오도록 피봇을 옮깁니다.</summary>
        public override Vertex3f Position
        {
            get => _position - _cameraForward * _distance;
            set => _position = value + _cameraForward * _distance;
        }

        public override Vertex3f PivotPosition
        {
            get => _position;
            set => _position = value;
        }

        public override float Distance
        {
            get => _distance;
            set => _distance = value.Clamp(MIN_FARAWAY_DISTANCE, MAX_FARAWAY_DISTANCE);
        }

        /// <summary>눈 위치의 모델 행렬 (ModelMatrix와 같음)</summary>
        public Matrix4x4f OrbitModelMatrix => ModelMatrix;

        /// <summary>피봇 위치의 모델 행렬</summary>
        public Matrix4x4f CameraModelMatrix
            => Matrix4x4F.CreateViewMatrix(_position, _cameraRight, _cameraUp, _cameraForward).Inverse;

        public override void Update(int deltaTime)
        {
            _deltaTime = deltaTime;
            base.Update(deltaTime);
        }

        // yaw/pitch는 피봇에서 카메라를 향하는 방향이므로, 전방 벡터는 그 반대입니다.
        public override void UpdateCameraVectors() => SetBasis(-DirectionFromAngles());

        public void FarAway(float deltaDistance) => Distance = _distance + deltaDistance;

        /// <summary>
        /// 수평면 위에서 카메라가 보는 쪽으로 피봇을 옮긴다
        /// - `speed` 는 거리가 아니라 속도(m/s)이다
        /// - 이동량은 `speed` × 이번 프레임 시간(`FramePerSecond.DeltaSeconds`)이다
        /// ! 캐릭터가 같은 프레임 시간으로 속도를 나누므로 다른 시간을 쓰면 속도가 튄다
        /// </summary>
        /// <param name="speed">속도 (m/s)</param>
        public override void GoForward(float speed)
        {
            Vertex3f forward = new Vertex3f(_cameraForward.x, _cameraForward.y, 0.0f);
            _position += forward.Normalized * speed * FramePerSecond.DeltaSeconds;
        }

        /// <summary>수평면 위에서 카메라의 오른쪽으로 피봇을 옮긴다. `speed` 는 속도(m/s)이다.</summary>
        public override void GoRight(float speed)
        {
            Vertex3f right = new Vertex3f(_cameraRight.x, _cameraRight.y, 0.0f);
            _position += right.Normalized * speed * FramePerSecond.DeltaSeconds;
        }

        /// <summary>피봇을 위(+z)로 옮긴다. `speed` 는 속도(m/s)이다.</summary>
        public override void GoUp(float speed) => _position.z += speed * FramePerSecond.DeltaSeconds;
    }
}