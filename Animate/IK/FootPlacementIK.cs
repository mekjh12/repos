using FastMath;
using OpenGL;
using System;
using ZetaExt;

namespace Animate
{
    /// <summary>
    /// # 발 배치 IK (2족)
    /// 경사, 턱이 있는 지면에 두 발을 붙인다. 애니메이터가 포즈를 만든 직후 한 번 부른다
    ///
    /// ## 한 프레임 처리
    /// 1. 발목 xy 에서 지면 높이와 법선을 조회한다
    /// 2. 낮은 쪽 발만큼 골반(엉덩이 본)을 내린다. 올리지는 않는다
    /// 3. 발목 목표 = 지면점 + 법선 * 애니메이션 발목 들림 -> 두 다리 IK
    ///
    /// ## 좌표
    /// - 월드 z 가 위다
    /// - 애니메이션 속 바닥은 모델 원점 높이(`modelMatrix.Position.z`)이다. 캐릭터 위치가 지면에 붙어 있다고 본다
    ///
    /// > 모델 행렬은 건드리지 않는다. 캡슐, 이름판, 카메라는 그대로다
    /// > 애니메이터가 매 프레임 로컬 변환을 다시 쓰므로 보정이 쌓이지 않는다
    /// ! 골반을 내리면 상체도 내려간다. 팔 IK, 머리 LookAt 은 이것 뒤에 부른다
    ///
    /// ## 설계 문서 단계
    /// - [x] 폴벡터, 골반 내림, 다리 IK
    /// - [x] 발 회전, 접지 가중치
    /// - [ ] 평활화, `Reset`
    /// </summary>
    public class FootPlacementIK
    {
        // -----------------------------------------------------------------------
        // 상수
        // -----------------------------------------------------------------------

        private const float NORMAL_SAMPLE_STEP = 0.25f;     // 법선을 구할 때 좌우, 앞뒤로 떨어뜨리는 거리 (m)
        private const float MAX_PELVIS_DROP = 0.30f;        // 골반을 내릴 수 있는 최대 거리 (m)
        private const float SKIP_EPSILON = 0.001f;          // 이보다 작은 보정은 IK 를 생략한다 (m)
        private const float MAX_FOOT_TILT = 30.0f;          // 발바닥을 지면에 맞출 때 기울이는 최대 각도 (도)
        private const float FADE_HEIGHT = 0.12f;            // 발이 이만큼 들리면 접지 가중치가 0 이 된다 (m)
        private const float TILT_EPSILON = 0.05f;           // 이보다 작은 발 기울임은 생략한다 (도)
        private const float MIN_LIFT_RELAX = 0.02f;         // 기억한 가장 낮은 들림을 초당 이만큼 올려 옛 값을 잊는다 (m/s)
        private const int LEFT = 0;                         // 배열 번호: 왼발
        private const int RIGHT = 1;                        // 배열 번호: 오른발

        // -----------------------------------------------------------------------
        // 멤버 변수
        // -----------------------------------------------------------------------

        private readonly Bone _hip;                                     // 엉덩이 본 (골반을 내릴 때 움직인다)
        private readonly Bone[] _feet = new Bone[2];                    // 발목 본 (왼, 오른)
        private readonly Bone[] _toes = new Bone[2];                    // 발끝 본 (왼, 오른). 접지 판정에 쓴다
        private readonly Matrix4x4f[] _animFootRoot = new Matrix4x4f[2];    // IK 전 애니메이션 발목의 모델 공간 변환 (발 회전의 기준)
        private readonly float[] _minLift = new float[2];               // 최근 가장 낮은 발목 들림 (m). 발을 딛었을 때의 값. 천천히 올라간다
        private readonly float[] _minToeLift = new float[2];            // 최근 가장 낮은 발끝 들림 (m). 천천히 올라간다
        private readonly bool[] _hasMinLift = new bool[2];              // 위 두 값을 한 번이라도 잡았는가
        private readonly float[] _footWeight = new float[2];            // 접지 가중치 (0 = 애니메이션 그대로, 1 = 지면에 맞춤)
        private readonly float[] _footTilt = new float[2];              // 실제로 기울인 각도 (도)
        private readonly FootTwoBoneIK[] _legIK = new FootTwoBoneIK[2]; // 다리 IK (왼, 오른)
        private Func<float, float, float?> _groundHeightQuery;         // 월드 x, y 의 지면 높이 (null = 모른다)
        private bool _isPelvisEnabled = true;                           // 골반 내림을 쓰는가 (시험에서 끌 수 있다)

        // 마지막 계산값 (디버그 표시용)
        private bool _isApplied;                                        // 이번 프레임에 적용했는가
        private float _pelvisOffset;                                    // 이번 프레임 골반 오프셋 (m, 0 이하)
        private float _pelvisApplied;                                   // 이번 프레임 엉덩이 본이 실제로 움직인 월드 높이 (m). 오프셋과 같아야 한다
        private readonly bool[] _hasGround = new bool[2];               // 발 아래 지면을 찾았는가
        private readonly bool[] _isSolved = new bool[2];                // 다리 IK 를 풀었는가 (보정이 작으면 생략)
        private readonly float[] _heightDelta = new float[2];           // 애니메이션 바닥 대비 발 아래 지면 높이 (m)
        private readonly Vertex3f[] _groundPoint = new Vertex3f[2];     // 발목 아래 지면점 (월드)
        private readonly Vertex3f[] _groundNormal = new Vertex3f[2];    // 발목 아래 지면 법선 (월드, 단위)
        private readonly Vertex3f[] _footTarget = new Vertex3f[2];      // 발목 목표 (월드)
        private readonly Vertex3f[] _footResult = new Vertex3f[2];      // IK 뒤 실제 발목 (월드)
        private readonly Vertex3f[] _animAnkle = new Vertex3f[2];       // IK 전 애니메이션 발목 (월드)
        private readonly float[] _lift = new float[2];                  // 애니메이션 바닥 위 발목 높이 (m)
        private Vertex3f _rootPosition;                                 // 모델 원점 (월드)

        // -----------------------------------------------------------------------
        // 속성
        // -----------------------------------------------------------------------

        /// <summary>
        /// 월드 x, y 의 지면 높이를 주는 함수
        /// - null 이거나 null 을 돌려주면 그 발은 보정하지 않는다
        /// </summary>
        public Func<float, float, float?> GroundHeightQuery { get => _groundHeightQuery; set => _groundHeightQuery = value; }

        /// <summary>
        /// 골반 내림을 쓰는가 (끄면 다리 IK 만 한다)
        /// </summary>
        public bool IsPelvisEnabled { get => _isPelvisEnabled; set => _isPelvisEnabled = value; }

        /// <summary>
        /// 이번 프레임에 적용했는가
        /// </summary>
        public bool IsApplied => _isApplied;

        /// <summary>
        /// 이번 프레임 골반 오프셋 (m). 0 이하
        /// </summary>
        public float PelvisOffset => _pelvisOffset;

        /// <summary>
        /// 이번 프레임 엉덩이 본이 실제로 움직인 월드 높이 (m)
        /// - `PelvisOffset` 과 다르면 로컬 이동 계산이 틀린 것이다
        /// </summary>
        public float PelvisApplied => _pelvisApplied;

        /// <summary>
        /// 이번 프레임 모델 원점 (월드). 애니메이션 바닥의 기준
        /// </summary>
        public Vertex3f RootPosition => _rootPosition;

        // -----------------------------------------------------------------------
        // 생성자
        // -----------------------------------------------------------------------

        /// <summary>
        /// 발 배치 IK 를 만든다
        /// </summary>
        /// <param name="hip">엉덩이 본 (Hips)</param>
        /// <param name="leftUpLeg">왼 허벅지</param>
        /// <param name="leftLeg">왼 종아리</param>
        /// <param name="leftFoot">왼 발목</param>
        /// <param name="leftToe">왼 발끝 (ToeBase)</param>
        /// <param name="rightUpLeg">오른 허벅지</param>
        /// <param name="rightLeg">오른 종아리</param>
        /// <param name="rightFoot">오른 발목</param>
        /// <param name="rightToe">오른 발끝 (ToeBase)</param>
        public FootPlacementIK(Bone hip,
            Bone leftUpLeg, Bone leftLeg, Bone leftFoot, Bone leftToe,
            Bone rightUpLeg, Bone rightLeg, Bone rightFoot, Bone rightToe)
        {
            _hip = hip ?? throw new ArgumentNullException(nameof(hip));
            _feet[LEFT] = leftFoot;
            _feet[RIGHT] = rightFoot;
            _toes[LEFT] = leftToe ?? throw new ArgumentNullException(nameof(leftToe));
            _toes[RIGHT] = rightToe ?? throw new ArgumentNullException(nameof(rightToe));
            _legIK[LEFT] = new FootTwoBoneIK(leftUpLeg, leftLeg, leftFoot);
            _legIK[RIGHT] = new FootTwoBoneIK(rightUpLeg, rightLeg, rightFoot);
        }

        // -----------------------------------------------------------------------
        // 공개 함수
        // -----------------------------------------------------------------------

        /// <summary>
        /// 접지 판정 기준(최근 가장 낮은 들림)을 지운다
        /// - 켤 때, 순간이동 뒤에 부른다
        /// </summary>
        public void Reset()
        {
            _hasMinLift[LEFT] = false;
            _hasMinLift[RIGHT] = false;
        }

        /// <summary>
        /// 발을 지면에 맞춘다. 애니메이터가 포즈를 만든 직후에 부른다
        /// 1. 두 발 아래 지면 조회
        /// 2. 골반 내림 (`IsPelvisEnabled`)
        /// 3. 다리 IK
        /// </summary>
        /// <param name="duration">지난 시간 (초). 평활화 단계에서 쓴다</param>
        /// <param name="modelMatrix">모델 행렬</param>
        /// <param name="forward">캐릭터 정면 (월드). 무릎 방향 보조</param>
        /// <param name="animator">애니메이터</param>
        /// <returns>적용했으면 true</returns>
        public bool Apply(float duration, Matrix4x4f modelMatrix, Vertex3f forward, Animator animator)
        {
            _isApplied = false;
            _pelvisOffset = 0.0f;
            _pelvisApplied = 0.0f;
            _isSolved[LEFT] = false;
            _isSolved[RIGHT] = false;
            _footWeight[LEFT] = 0.0f;
            _footWeight[RIGHT] = 0.0f;
            _footTilt[LEFT] = 0.0f;
            _footTilt[RIGHT] = 0.0f;

            if (_groundHeightQuery == null) return false;

            _rootPosition = modelMatrix.Position;
            float rootZ = _rootPosition.z;

            // 1. 발 아래 지면
            CaptureAnimatedFoot(LEFT, duration, modelMatrix, rootZ, animator);
            CaptureAnimatedFoot(RIGHT, duration, modelMatrix, rootZ, animator);
            SampleFoot(LEFT, _animAnkle[LEFT], rootZ);
            SampleFoot(RIGHT, _animAnkle[RIGHT], rootZ);

            if (!_hasGround[LEFT] && !_hasGround[RIGHT]) return false;

            // 2. 골반 내림: 지면을 찾은 발 중 낮은 쪽만큼. 올리지 않는다
            if (_isPelvisEnabled)
            {
                float drop = 0.0f;
                if (_hasGround[LEFT]) drop = MathFast.Min(drop, _heightDelta[LEFT]);
                if (_hasGround[RIGHT]) drop = MathFast.Min(drop, _heightDelta[RIGHT]);
                _pelvisOffset = MathFast.Max(drop, -MAX_PELVIS_DROP);

                if (_pelvisOffset < -SKIP_EPSILON) ApplyPelvisOffset(_pelvisOffset, modelMatrix, animator);
            }

            // 3. 다리 IK: 발목 목표 = 지면점 + 법선 * 애니메이션 발목 들림
            SolveLeg(LEFT, _lift[LEFT], modelMatrix, forward, animator);
            SolveLeg(RIGHT, _lift[RIGHT], modelMatrix, forward, animator);

            _isApplied = true;
            return true;
        }

        /// <summary>
        /// 다리 IK 를 읽는다 (디버그 표시용)
        /// </summary>
        /// <param name="isLeft">true 면 왼다리</param>
        public TwoBoneIK LegIK(bool isLeft) => _legIK[isLeft ? LEFT : RIGHT];

        /// <summary>
        /// 발 아래 지면을 찾았는가
        /// </summary>
        /// <param name="isLeft">true 면 왼발</param>
        public bool HasGround(bool isLeft) => _hasGround[isLeft ? LEFT : RIGHT];

        /// <summary>
        /// 다리 IK 를 풀었는가 (보정이 `SKIP_EPSILON` 보다 작으면 생략한다)
        /// </summary>
        /// <param name="isLeft">true 면 왼다리</param>
        public bool IsSolved(bool isLeft) => _isSolved[isLeft ? LEFT : RIGHT];

        /// <summary>
        /// 애니메이션 바닥 대비 발 아래 지면 높이 (m). 위쪽 발은 양수, 아래쪽 발은 음수
        /// </summary>
        /// <param name="isLeft">true 면 왼발</param>
        public float HeightDelta(bool isLeft) => _heightDelta[isLeft ? LEFT : RIGHT];

        /// <summary>
        /// 접지 가중치 (0 = 들린 발, 1 = 딛은 발)
        /// </summary>
        /// <param name="isLeft">true 면 왼발</param>
        public float FootWeight(bool isLeft) => _footWeight[isLeft ? LEFT : RIGHT];

        /// <summary>
        /// 발바닥을 지면에 맞추려고 실제로 기울인 각도 (도)
        /// </summary>
        /// <param name="isLeft">true 면 왼발</param>
        public float FootTilt(bool isLeft) => _footTilt[isLeft ? LEFT : RIGHT];

        /// <summary>
        /// 발목 아래 지면점 (월드)
        /// </summary>
        /// <param name="isLeft">true 면 왼발</param>
        public Vertex3f GroundPoint(bool isLeft) => _groundPoint[isLeft ? LEFT : RIGHT];

        /// <summary>
        /// 발목 아래 지면 법선 (월드, 단위)
        /// </summary>
        /// <param name="isLeft">true 면 왼발</param>
        public Vertex3f GroundNormal(bool isLeft) => _groundNormal[isLeft ? LEFT : RIGHT];

        /// <summary>
        /// 발목 목표 (월드)
        /// </summary>
        /// <param name="isLeft">true 면 왼발</param>
        public Vertex3f FootTarget(bool isLeft) => _footTarget[isLeft ? LEFT : RIGHT];

        /// <summary>
        /// IK 전 애니메이션 발목 (월드)
        /// </summary>
        /// <param name="isLeft">true 면 왼발</param>
        public Vertex3f AnimAnkle(bool isLeft) => _animAnkle[isLeft ? LEFT : RIGHT];

        /// <summary>
        /// 애니메이션 바닥 위 발목 높이 (m)
        /// </summary>
        /// <param name="isLeft">true 면 왼발</param>
        public float Lift(bool isLeft) => _lift[isLeft ? LEFT : RIGHT];

        /// <summary>
        /// IK 뒤 실제 발목 (월드). 목표와의 차이가 오차다
        /// </summary>
        /// <param name="isLeft">true 면 왼발</param>
        public Vertex3f FootResult(bool isLeft) => _footResult[isLeft ? LEFT : RIGHT];

        // -----------------------------------------------------------------------
        // 비공개 함수
        // -----------------------------------------------------------------------

        /// <summary>
        /// 발 하나의 아래 지면을 조회해 저장한다
        /// </summary>
        /// <param name="side">`LEFT` 또는 `RIGHT`</param>
        /// <param name="ankle">애니메이션 발목 (월드)</param>
        /// <param name="rootZ">애니메이션 바닥 높이 (월드 z)</param>
        private void SampleFoot(int side, Vertex3f ankle, float rootZ)
        {
            Vertex3f point, normal;
            _hasGround[side] = SampleGround(ankle.x, ankle.y, out point, out normal);
            if (!_hasGround[side]) return;

            _groundPoint[side] = point;
            _groundNormal[side] = normal;
            _heightDelta[side] = point.z - rootZ;
        }

        /// <summary>
        /// x, y 의 지면점과 법선을 구한다
        /// - 법선은 `NORMAL_SAMPLE_STEP` 만큼 떨어진 네 점의 중심 차분이다
        /// > 지형 높이는 쌍선형 보간이라 간격이 텍셀보다 작으면 법선이 각진다
        /// </summary>
        /// <returns>다섯 점을 모두 읽었으면 true</returns>
        private bool SampleGround(float x, float y, out Vertex3f point, out Vertex3f normal)
        {
            point = Vertex3f.Zero;
            normal = Vertex3f.UnitZ;

            float s = NORMAL_SAMPLE_STEP;
            float? h = _groundHeightQuery(x, y);
            float? hx0 = _groundHeightQuery(x - s, y);
            float? hx1 = _groundHeightQuery(x + s, y);
            float? hy0 = _groundHeightQuery(x, y - s);
            float? hy1 = _groundHeightQuery(x, y + s);

            if (!h.HasValue || !hx0.HasValue || !hx1.HasValue || !hy0.HasValue || !hy1.HasValue) return false;

            float dzdx = (hx1.Value - hx0.Value) / (2.0f * s);
            float dzdy = (hy1.Value - hy0.Value) / (2.0f * s);

            point = new Vertex3f(x, y, h.Value);
            normal = new Vertex3f(-dzdx, -dzdy, 1.0f).Normalized;
            return true;
        }

        /// <summary>
        /// 엉덩이 본을 월드 아래로 `offset` 만큼 옮기고 그 아래 본을 다시 계산한다
        /// 1. 월드 (0, 0, offset) 을 모델 공간 이동량으로 바꾼다 (모델 행렬 세 축으로 3x3 연립방정식)
        /// 2. 엉덩이의 모델 공간 변환(`RootTransforms`) 이동 성분에 더하고 스키닝 행렬도 다시 쓴다
        /// 3. 엉덩이 아래 본(척추, 양다리)만 다시 계산한다
        ///
        /// ! 엉덩이 본에는 `UpdateBone`, `UpdateAnimatorTransforms(자신 포함)` 을 쓰면 안 된다
        ///   - 로더가 최상위 `Armature` 와 `mixamorig_Hips` 에 같은 인덱스 0 을 준다
        ///   - 그래서 엉덩이의 부모 변환을 읽으면 엉덩이 자신의 변환이 나와 로컬 변환이 두 번 곱해진다 (몸이 엉덩이 높이만큼 뜬다)
        /// > 엉덩이 로컬 변환은 바꾸지 않는다. 이번 프레임의 모델 공간 결과만 고친다
        /// TODO: 로더의 인덱스 겹침을 고치면 로컬 이동으로 되돌릴 수 있다
        /// </summary>
        /// <param name="offset">내릴 거리 (m, 음수)</param>
        private void ApplyPelvisOffset(float offset, Matrix4x4f modelMatrix, Animator animator)
        {
            // 1. 월드 아래 방향 -> 모델 공간 이동량 (모델 행렬에 스케일이 있어도 맞다)
            Vertex3f ax = modelMatrix.MultiplyDirection(Vertex3f.UnitX);
            Vertex3f ay = modelMatrix.MultiplyDirection(Vertex3f.UnitY);
            Vertex3f az = modelMatrix.MultiplyDirection(Vertex3f.UnitZ);
            Vertex3f w = new Vertex3f(0.0f, 0.0f, offset);

            float det = ax.Dot(ay.Cross(az));
            if (MathFast.Abs(det) < 1.0e-12f) return;

            float dx = w.Dot(ay.Cross(az)) / det;
            float dy = ax.Dot(w.Cross(az)) / det;
            float dz = ax.Dot(ay.Cross(w)) / det;

            // 2. 엉덩이의 모델 공간 변환을 옮긴다
            Matrix4x4f hipRoot = animator.GetRootTransform(_hip);
            float before = (modelMatrix * hipRoot).Position.z;

            hipRoot[3, 0] = hipRoot[3, 0] + dx;
            hipRoot[3, 1] = hipRoot[3, 1] + dy;
            hipRoot[3, 2] = hipRoot[3, 2] + dz;

            animator.SetRootTransform(_hip.Index, hipRoot);
            animator.SetAnimatedTransform(_hip.Index, hipRoot * _hip.BoneMatrixSet.InverseBindPoseTransform);

            // 3. 엉덩이 아래 본만 다시 계산한다 (자식의 부모 변환 = 방금 고친 엉덩이 변환)
            _hip.UpdateAnimatorTransforms(animator, false);

            _pelvisApplied = (modelMatrix * animator.GetRootTransform(_hip)).Position.z - before;
        }

        /// <summary>
        /// 다리 하나를 발목 목표로 푼다
        /// - 목표 = 지면점 + 법선 * 애니메이션 발목 들림
        /// - 현재 발목과 목표가 `SKIP_EPSILON` 안이면 풀지 않는다 (평지에서 포즈 불변)
        /// </summary>
        /// <param name="side">`LEFT` 또는 `RIGHT`</param>
        /// <param name="lift">애니메이션 바닥 위 발목 높이 (m)</param>
        private void SolveLeg(int side, float lift, Matrix4x4f modelMatrix, Vertex3f forward, Animator animator)
        {
            Vertex3f current = animator.GetAnimatedWorldTransform(_feet[side], modelMatrix).Position;
            _footResult[side] = current;

            if (!_hasGround[side])
            {
                _footTarget[side] = current;
                return;
            }

            Vertex3f target = _groundPoint[side] + _groundNormal[side] * lift;
            _footTarget[side] = target;

            if ((target - current).Length() >= SKIP_EPSILON)
            {
                _legIK[side].Solve(target, forward, modelMatrix, animator);
                _footResult[side] = animator.GetAnimatedWorldTransform(_feet[side], modelMatrix).Position;
                _isSolved[side] = true;
            }

            AlignFootToGround(side, modelMatrix, animator);
        }

        /// <summary>
        /// 발 하나의 애니메이션 상태를 저장한다 (IK, 골반 내림 전에 부른다)
        /// - 발목 월드 위치, 발목과 발끝의 들림, 발목의 모델 공간 변환
        /// - 최근 가장 낮은 들림을 기억한다 -> 발을 딛었을 때의 높이
        ///   - 초당 `MIN_LIFT_RELAX` 만큼 올려서 옛 모션(쪼그려 앉기 등)의 낮은 값을 잊는다
        ///
        /// ## 접지 가중치
        /// - 발목(뒤꿈치 쪽)과 발끝 중 **더 낮은 쪽**이 땅에서 얼마나 떴는가로 정한다
        /// - 뒤꿈치 딛기(발끝 들림), 발끝 떼기(뒤꿈치 들림)도 땅에 닿은 것으로 본다 -> 경사에 맞춰 눕힌다
        /// - 두 쪽이 모두 `FADE_HEIGHT` 만큼 뜨면 0 (스윙)
        /// ! 더 높은 쪽으로 정하면 발끝 떼기에서 발이 평지 각도로 돌아가 오르막에서 발끝이 땅에 박힌다
        /// </summary>
        private void CaptureAnimatedFoot(int side, float duration, Matrix4x4f modelMatrix, float rootZ, Animator animator)
        {
            Vertex3f ankle = animator.GetAnimatedWorldTransform(_feet[side], modelMatrix).Position;
            float ankleLift = ankle.z - rootZ;
            float toeLift = animator.GetAnimatedWorldTransform(_toes[side], modelMatrix).Position.z - rootZ;

            _animAnkle[side] = ankle;
            _lift[side] = ankleLift;
            _animFootRoot[side] = animator.GetRootTransform(_feet[side]);

            if (!_hasMinLift[side])
            {
                _minLift[side] = ankleLift;
                _minToeLift[side] = toeLift;
                _hasMinLift[side] = true;
            }
            else
            {
                float relax = MIN_LIFT_RELAX * MathFast.Max(duration, 0.0f);
                _minLift[side] = MathFast.Min(_minLift[side] + relax, ankleLift);
                _minToeLift[side] = MathFast.Min(_minToeLift[side] + relax, toeLift);
            }

            // 접지 가중치: 발목과 발끝 중 더 낮은 쪽 기준
            float lifted = MathFast.Min(ankleLift - _minLift[side], toeLift - _minToeLift[side]);
            float weight = 1.0f - lifted / FADE_HEIGHT;
            _footWeight[side] = MathFast.Max(0.0f, MathFast.Min(1.0f, weight));
        }

        /// <summary>
        /// 발바닥을 지면 기울기에 맞춘다
        /// 1. 발의 월드 방향을 애니메이션 포즈로 되돌린다 (IK 로 정강이가 돌면서 발이 같이 돌아간 것을 취소)
        /// 2. 위 방향 -> 지면 법선 회전을 `MAX_FOOT_TILT` 로 자르고 접지 가중치를 곱해 더한다
        /// 3. 발목 위치는 IK 결과를 그대로 둔다. 발목 아래(발끝) 본만 다시 계산한다
        ///
        /// > 회전은 모델 공간에서 계산한다 (월드 위 방향과 법선을 모델 축으로 분해)
        /// > 발 본의 로컬 변환은 바꾸지 않고 모델 공간 변환만 고친다. 다음 프레임에 애니메이터가 다시 만든다
        /// ! 그래서 이 뒤에 종아리나 그 위 본을 `UpdateBone` 으로 다시 계산하면 발 기울임이 사라진다
        /// ! 들린 발(가중치 0)은 애니메이션 방향 그대로다. 걷기의 발 들기가 살아난다
        /// </summary>
        private void AlignFootToGround(int side, Matrix4x4f modelMatrix, Animator animator)
        {
            // 모델 축이 월드에서 가리키는 방향 (스케일 제거)
            Vertex3f ex = modelMatrix.MultiplyDirection(Vertex3f.UnitX).Normalized;
            Vertex3f ey = modelMatrix.MultiplyDirection(Vertex3f.UnitY).Normalized;
            Vertex3f ez = modelMatrix.MultiplyDirection(Vertex3f.UnitZ).Normalized;

            // 월드 위 방향, 지면 법선을 모델 공간으로 바꾼다
            Vertex3f n = _groundNormal[side];
            Vertex3f upM = new Vertex3f(ex.z, ey.z, ez.z);
            Vertex3f nM = new Vertex3f(n.Dot(ex), n.Dot(ey), n.Dot(ez));

            float angle = Vertex3NoGC.AngleBetween(upM, nM);
            angle = MathFast.Min(angle, MAX_FOOT_TILT) * _footWeight[side];
            _footTilt[side] = angle;

            // 기울일 일이 없고 IK 도 안 풀었으면 포즈를 그대로 둔다
            if (!_isSolved[side] && angle < TILT_EPSILON) return;

            Matrix4x4f footRoot = animator.GetRootTransform(_feet[side]);
            Matrix4x4f aligned = _animFootRoot[side];

            if (angle >= TILT_EPSILON)
            {
                Vertex3f axis = upM.Cross(nM);
                if (axis.Length() > 1.0e-6f)
                {
                    ZetaExt.Quaternion q = new ZetaExt.Quaternion(axis.Normalized, angle);
                    q.Normalize();
                    aligned = (Matrix4x4f)q * aligned;
                }
            }

            // 방향은 애니메이션 방향에 기울임을 더한 것, 위치는 IK 결과
            aligned[3, 0] = footRoot[3, 0];
            aligned[3, 1] = footRoot[3, 1];
            aligned[3, 2] = footRoot[3, 2];

            animator.SetRootTransform(_feet[side].Index, aligned);
            animator.SetAnimatedTransform(_feet[side].Index, aligned * _feet[side].BoneMatrixSet.InverseBindPoseTransform);
            _feet[side].UpdateAnimatorTransforms(animator, false);
        }
    }
}