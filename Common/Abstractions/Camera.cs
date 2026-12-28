using OpenGL;
using System;
using ZetaExt;

namespace Common.Abstractions
{
    /// <summary>
    /// 3D 카메라의 기본 기능을 제공하는 추상 클래스입니다.
    /// 좌표계는 Z-up이며 위치, 방향, 뷰/투영 행렬을 처리합니다.
    /// </summary>
    /// <remarks>
    /// 수직 FOV 60도 기준의 수평 FOV (aspect ratio에 따라 자동 조정):
    /// * 4:3  → 약 75도
    /// * 16:9 → 약 91도
    /// * 21:9 → 약 107도
    /// </remarks>
    public abstract class Camera : ICamera
    {
        private static readonly string[] DirectionNames = { "동", "북동", "북", "북서", "서", "남서", "남", "남동" };

        private const float MAX_VARIANCE = 20;          // 프레임당 최대 회전 각도 (도)
        public const float CLOSE_NEAR_MIN = 0.1f;       // 가까운 패스의 가장 작은 NEAR (m). 땅 위에 서 있을 때
        public const float CLOSE_NEAR_MAX = 5.0f;       // 가까운 패스의 가장 큰 NEAR (m)
        public const float CLOSE_FAR = 10000.0f;        // 가까운 패스의 FAR (m)
        private const float CLOSE_NEAR_DISTANCE = 0.01f; // 초점까지의 거리에서 NEAR 로 쓰는 비율
        private const float CLOSE_NEAR_HEIGHT = 0.1f;   // 비어 있는 높이에서 NEAR 로 쓰는 비율
        private const float CLOSE_CLEARANCE = 45.0f;    // 땅 위로 이만큼은 나무, 집, 절벽이 있을 수 있다고 본다 (m)

        private const float SAME_FORWARD_DOT = 0.99999f; // 이보다 작으면 방향이 바뀐 것으로 간주 (0.999는 수직 이동시 업데이트가 끊김)

        protected const float SENSITIVITY = 1.0f;       // 카메라 회전 감도
        protected const float MAX_PITCH = 89;           // 최대 상하 회전 각도 (도)

        protected string _name = "";                    // 카메라 식별자

        protected float FOV_DEGREE = 60;                // 시야각 (도)
        protected float NEAR_PLANE = 0.1f;              // 근평면 거리
        protected float FAR_PLANE = 10 * 1000.0f;       // 원평면 거리(최대 10km)

        protected int _width;                           // 뷰포트 너비
        protected int _height;                          // 뷰포트 높이

        // 카메라 기저 벡터
        protected Vertex3f _cameraForward = Vertex3f.UnitZ;  // 전방 벡터
        protected Vertex3f _cameraUp = Vertex3f.UnitY;       // 상향 벡터
        protected Vertex3f _cameraRight = Vertex3f.UnitX;    // 우측 벡터
        protected Vertex3f _position;                        // 카메라 위치
        protected float _distance = 0.0f;                    // 초점까지의 거리

        protected float _pitch = 0.0f;                  // 현재 상하 회전 각도
        protected float _yaw = 0.0f;                    // 현재 좌우 회전 각도

        private Vertex3f _prevEyePosition;              // 이전 카메라(눈) 위치
        private Vertex3f _prevForward;                  // 이전 카메라 전방 벡터
        // 이전 Update 시점의 투영 설정. 렌더 중 NEAR/FAR를 잠깐 바꿨다가 되돌리는 것은 변경으로 보지 않음
        private float _prevFov, _prevNear, _prevFar;
        private int _prevWidth, _prevHeight;
        protected bool _isCameraFrameMoved = true;      // 카메라 프레임이 이동했는지 여부

        // Direction 문자열 캐시 (값이 바뀔 때만 새로 생성)
        private int _directionKey = -1;
        private string _directionText;

        // ── 타이머 ──────────────────────────────────────────
        private double _time;                           // float 누적은 장시간 실행시 정밀도가 떨어짐
        private bool _timePaused;

        /// <summary>카메라를 초기화합니다.</summary>
        protected Camera(string name, float x, float y, float z)
        {
            _name = name;
            _position = new Vertex3f(x, y, z);
        }

        public bool IsCameraFrameMoved { get => _isCameraFrameMoved; set => _isCameraFrameMoved = value; }

        public string Name => _name;
        public int Width => _width;                     // 뷰포트 너비
        public int Height => _height;                   // 뷰포트 높이
        public float Time => (float)_time;

        /// <summary>초점거리: 1/tan(fov/2)</summary>
        public float FocalLength => 1.0f / (float)Math.Tan((FOV_DEGREE * 0.5f).ToRadian());

        /// <summary>초점과의 거리 (FocalLength와 같은 값)</summary>
        public float FocusDistance => FocalLength;

        /// <summary>종횡비 (width/height)</summary>
        public float AspectRatio => (float)_width / _height;

        /// <summary>시야각 (도)</summary>
        public float FOV { get => FOV_DEGREE; set => FOV_DEGREE = value; }

        /// <summary>근평면 거리</summary>
        public float NEAR { get => NEAR_PLANE; set => NEAR_PLANE = value; }

        /// <summary>원평면 거리</summary>
        public float FAR { get => FAR_PLANE; set => FAR_PLANE = value; }

        /// <summary>상하 회전각 (도). ±89도로 제한 (90도에서는 Right 벡터를 만들 수 없음)</summary>
        public float CameraPitch { get => _pitch; set => _pitch = value.Clamp(-MAX_PITCH, MAX_PITCH); }

        /// <summary>좌우 회전각 (도)</summary>
        public float CameraYaw { get => _yaw; set => _yaw = value; }

        /// <summary>카메라(눈) 위치</summary>
        public virtual Vertex3f Position { get => _position; set => _position = value; }

        /// <summary>피봇 위치 (일반 카메라는 카메라의 위치와 같음)</summary>
        public virtual Vertex3f PivotPosition { get => _position; set => _position = value; }

        public Vertex3f Forward { get => _cameraForward; set => _cameraForward = value; }
        public Vertex3f Up { get => _cameraUp; set => _cameraUp = value; }
        public Vertex3f Right { get => _cameraRight; set => _cameraRight = value; }

        /// <summary>초점까지의 거리</summary>
        public virtual float Distance { get => _distance; set => _distance = value; }

        /// <summary>눈에서 초점까지의 실제 거리 (m). 벽에 막혀 당겨진 카메라에서는 `Distance` 보다 짧다</summary>
        public virtual float ViewDistance => Distance;

        /// <summary>
        /// 바라보는 방향의 8방위 이름. 할당이 없습니다.
        /// x축 양의 방향 = 동쪽(0°), y축 양의 방향 = 북쪽(90°)
        /// </summary>
        public string DirectionName => DirectionNames[ToSector(Heading)];

        /// <summary>8방위 이름과 각도. 0.1도 단위로 값이 바뀔 때만 문자열을 생성합니다.</summary>
        public string Direction
        {
            get
            {
                float heading = Heading;
                int key = (int)Math.Round(heading * 10.0f) % 3600;
                if (key != _directionKey)
                {
                    _directionKey = key;
                    float shown = key / 10.0f;
                    _directionText = $"{DirectionNames[ToSector(shown)]}({shown:F1}°)";
                }
                return _directionText;
            }
        }

        // 전방 벡터 기준 방위각 (0~360도)
        private float Heading
        {
            get
            {
                float angle = (float)(Math.Atan2(_cameraForward.y, _cameraForward.x) * (180.0 / Math.PI));
                return angle < 0 ? angle + 360.0f : angle;
            }
        }

        private static int ToSector(float heading) => (int)((heading + 22.5f) / 45.0f) % 8;

        /// <summary>뷰 행렬</summary>
        public virtual Matrix4x4f ViewMatrix
            => Matrix4x4F.CreateViewMatrix(Position, _cameraRight, _cameraUp, _cameraForward);

        /// <summary>투영 행렬</summary>
        public Matrix4x4f ProjectiveMatrix => Matrix4x4F.CreateProjectionMatrix(FOV, AspectRatio, NEAR, FAR);

        /// <summary>
        /// 가까운 패스(근거리 땅, 풀, 나무, 절벽, 구조물, 캐릭터)가 함께 쓰는 NEAR (m). `UpdateCloseNear` 가 정한다
        /// - 먼 곳의 깊이 눈금은 (거리 × 거리 ÷ NEAR) 에 비례해 거칠어진다. NEAR 가 0.1 이면 1,200 m 에서 한 칸이 1.7 m 라 붙어 있는 메시가 번갈아 보인다
        /// ! 이 패스들은 깊이를 서로 비교하므로 반드시 같은 값을 쓴다. 상수를 따로 두지 않는다
        /// </summary>
        public float CloseNear { get; private set; } = CLOSE_NEAR_MIN;

        /// <summary>
        /// 지금 클립에서 깊이를 구하는 두 값. 클립 z = x × (뷰 깊이) + y 이다
        /// - 뷰 투영 행렬에 월드 좌표를 곱하면 수천 m 짜리 값이 서로 지워지며 끝자리가 틀린다. 그 오차가 z 와 w 에 따로 실려, 350 m 밖에서 깊이가 몇 m 씩 어긋난다
        /// - 어긋나는 양은 카메라를 돌릴 때마다 달라져, 붙어 있는 두 메시가 번갈아 보인다. z 를 w 에서 다시 구하면 없어진다
        /// </summary>
        public Vertex2f ClipDepth
        {
            get
            {
                Matrix4x4f projection = ProjectiveMatrix;
                return new Vertex2f(projection[2, 2], projection[3, 2]);
            }
        }

        /// <summary>모델 행렬 (뷰 행렬의 역행렬)</summary>
        public virtual Matrix4x4f ModelMatrix => ViewMatrix.Inverse;

        /// <summary>뷰*투영 행렬</summary>
        public virtual Matrix4x4f VPMatrix => ProjectiveMatrix * ViewMatrix;

        /// <summary>뷰*투영 행렬의 역행렬</summary>
        public Matrix4x4f InverseViewProjectionMatrix => VPMatrix.Inversed();

        /// <summary>모델*뷰*투영 행렬</summary>
        public Matrix4x4f MVPMatrix => ProjectiveMatrix * ViewMatrix * ModelMatrix;

        /// <summary>역투영 행렬. 지원하는 카메라에서만 재정의합니다.</summary>
        public virtual Matrix4x4f ProjectiveRevMatrix
            => throw new NotSupportedException($"{GetType().Name}는 역투영 행렬을 지원하지 않습니다.");

        public virtual void Init(int width, int height) => SetResolution(width, height);

        /// <summary>뷰포트 해상도를 설정합니다. 창 최소화 등으로 0 이하가 들어오면 무시합니다.</summary>
        public virtual void SetResolution(int width, int height)
        {
            if (width <= 0 || height <= 0) return;
            _width = width;
            _height = height;
        }

        public virtual void Start() { }

        /// <summary>
        /// 이번 프레임의 `CloseNear` 를 정한다. 카메라가 자리를 잡은 뒤, 그리기 전에 한 번 부른다.
        /// 초점에서 멀고 땅에서 높이 떠 있을 때만 커진다. 그때는 카메라 바로 앞에 그릴 것이 없다
        /// </summary>
        /// <param name="height">카메라에서 둘레의 가장 높은 땅까지의 높이 (m)</param>
        public void UpdateCloseNear(float height)
        {
            float near = Math.Min(ViewDistance * CLOSE_NEAR_DISTANCE, (height - CLOSE_CLEARANCE) * CLOSE_NEAR_HEIGHT);
            CloseNear = Math.Max(CLOSE_NEAR_MIN, Math.Min(CLOSE_NEAR_MAX, near));
        }

        public virtual void Stop() => _timePaused = true;
        public virtual void Resume() => _timePaused = false;
        public virtual void ShutDown() => _time = 0.0;

        public virtual void Update(int deltaTime)
        {
            if (!_timePaused) _time += deltaTime * 0.001;

            UpdateCameraVectors();

            Vertex3f eye = Position;
            bool projectionChanged = _prevFov != FOV_DEGREE || _prevNear != NEAR_PLANE || _prevFar != FAR_PLANE
                || _prevWidth != _width || _prevHeight != _height;
            _isCameraFrameMoved = projectionChanged
                || _prevEyePosition != eye
                || _prevForward.Dot(_cameraForward) < SAME_FORWARD_DOT;

            if (_isCameraFrameMoved)
            {
                _prevFov = FOV_DEGREE;
                _prevNear = NEAR_PLANE;
                _prevFar = FAR_PLANE;
                _prevWidth = _width;
                _prevHeight = _height;
                _prevEyePosition = eye;
                _prevForward = _cameraForward;
            }
        }

        /// <summary>카메라의 기저 벡터들을 갱신합니다.</summary>
        public abstract void UpdateCameraVectors();

        /// <summary>yaw/pitch가 가리키는 단위 방향 벡터</summary>
        protected Vertex3f DirectionFromAngles()
        {
            double yaw = _yaw.ToRadian();
            double pitch = _pitch.ToRadian();
            return new Vertex3f(
                (float)(Math.Cos(yaw) * Math.Cos(pitch)),
                (float)(Math.Sin(yaw) * Math.Cos(pitch)),
                (float)Math.Sin(pitch)).Normalized;
        }

        /// <summary>전방 벡터로부터 Right, Up을 만듭니다 (월드 Z-up).</summary>
        protected void SetBasis(Vertex3f forward)
        {
            _cameraForward = forward;
            _cameraRight = forward.Cross(Vertex3f.UnitZ).Normalized;
            _cameraUp = _cameraRight.Cross(forward).Normalized;
        }

        /// <summary>좌우 회전 (도)</summary>
        public virtual void Yaw(float deltaDegree)
        {
            _yaw += SENSITIVITY * deltaDegree.Clamp(-MAX_VARIANCE, MAX_VARIANCE);
            if (_yaw < -180) _yaw += 360;
            if (_yaw > 180) _yaw -= 360;
        }

        /// <summary>상하 회전 (도)</summary>
        public virtual void Pitch(float deltaDegree)
            => CameraPitch = _pitch + SENSITIVITY * deltaDegree.Clamp(-MAX_VARIANCE, MAX_VARIANCE);

        /// <summary>z축 기준 회전 (도)</summary>
        public virtual void Roll(float deltaDegree) { }

        /// <summary>전방 이동 (거리)</summary>
        public virtual void GoForward(float deltaDistance) => _position += _cameraForward * deltaDistance;

        /// <summary>상향 이동 (거리)</summary>
        public virtual void GoUp(float deltaDistance) => _position += _cameraUp * deltaDistance;

        /// <summary>우측 이동 (거리)</summary>
        public virtual void GoRight(float deltaDistance) => _position += _cameraRight * deltaDistance;

        /// <summary>지정된 위치로 이동</summary>
        public virtual void GoTo(Vertex3f position) => _position = position;
    }
}