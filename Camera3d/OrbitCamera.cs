using Common.Abstractions;
using OpenGL;
using System;
using ZetaExt;

namespace Camera3d
{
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
        private Vertex3f _orbitPosition;
        private float _prevCameraDistance;                   // 이전 카메라 피봇 거리
        private int _deltaTime = 0;  // 필드 추가


        public override Vertex3f Position 
        {
            get => _position - _cameraForward * _distance;
            set => _orbitPosition = value;
        }

        public override Vertex3f PivotPosition
        {
            get => _position;
            set => _position = value;
        }

        public OrbitCamera(string name, float x, float y, float z, float distance) : base(name, x, y, z)
        {
            _distance = distance;
        }

        // 모델*뷰*투영 행렬

        public Matrix4x4f OrbitModelMatrix
        {
            get
            {
                return Matrix4x4F.CreateViewMatrix(_orbitPosition, _cameraRight, _cameraUp, _cameraForward).Inverse;
            }
        }

        public Matrix4x4f CameraModelMatrix
        {
            get
            {
                return Matrix4x4F.CreateViewMatrix(_position, _cameraRight, _cameraUp, _cameraForward).Inverse;
            }
        }

        public override Matrix4x4f ViewMatrix
            => Matrix4x4F.CreateViewMatrix(_orbitPosition, _cameraRight, _cameraUp, _cameraForward);


        /// <summary>
        /// 역투영 행렬을 계산합니다.
        /// </summary>
        public override Matrix4x4f ProjectiveRevMatrix
        {
            get
            {
                throw new NotImplementedException();
                return Matrix4x4f.Identity;
                float s = (float)_width / (float)_height;
                //return ProjectionMatrix4x4.MakeRevFrustumProjection(FOV, s, NEAR, FAR);
            }
        }

        public override void Update(int deltaTime)
        {
            _deltaTime = deltaTime;  // ← 추가

            base.Update(deltaTime);
            _orbitPosition = _position - _cameraForward * _distance;

            // 카메라 프레임 이동(피봇과 카메라의 거리) 체크
            if (Math.Abs(_prevCameraDistance - _distance) > 0.01f)
            {
                _isCameraFrameMoved = true;
                _prevCameraDistance = _distance;
            }
        }

        public override void UpdateCameraVectors()
        {
            Vertex3f direction = Vertex3f.Zero;
            float yawRad = _yaw.ToRadian();
            float pitchRad = _pitch.ToRadian();
            direction.x = Cos(yawRad) * Cos(pitchRad);
            direction.y = Sin(yawRad) * Cos(pitchRad);
            direction.z = Sin(pitchRad);

            // 카메라 앞 방향이 반대방향인 이유는 **카메라 위치에서 피봇 위치로 향하는 벡터**이기 때문
            _cameraForward = -direction.Normalized;
            _cameraRight = _cameraForward.Cross(Vertex3f.UnitZ).Normalized;
            _cameraUp = _cameraRight.Cross(_cameraForward).Normalized;

            float Cos(float radian) => (float)Math.Cos(radian);
            float Sin(float radian) => (float)Math.Sin(radian);
        }

        public void FarAway(float deltaDistance)
        {
            _distance += deltaDistance;
            if (_distance < MIN_FARAWAY_DISTANCE) { _distance = MIN_FARAWAY_DISTANCE; }
            else if (_distance > MAX_FARAWAY_DISTANCE) { _distance = MAX_FARAWAY_DISTANCE; }
        }

        // speed: m/s 단위, 내부에서 deltaTime 곱해 실제 이동거리 계산
        public override void GoForward(float speed)
        {
            Vertex3f forward = new Vertex3f(_cameraForward.x, _cameraForward.y, 0.0f);
            _position += forward.Normalized * speed * (_deltaTime / 1000.0f);
        }

        public override void GoRight(float speed)
        {
            Vertex3f right = new Vertex3f(_cameraRight.x, _cameraRight.y, 0.0f);
            _position += right.Normalized * speed * (_deltaTime / 1000.0f);
        }
        public override void GoUp(float speed)
        {
            _position.z += speed * (_deltaTime / 1000.0f);
        }

    }
}
