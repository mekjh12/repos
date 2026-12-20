using FastMath;
using OpenGL;
using System;
using ZetaExt;

namespace Animate
{
    /// <summary>
    /// # TwoBoneIK
    ///
    /// 본 2개로 이루어진 체인의 끝점이 목표 위치에 닿도록 푸는 IK 솔버
    ///
    /// ## 용도
    /// - 팔: 어깨 -> 팔꿈치 -> 손
    /// - 다리: 엉덩이 -> 무릎 -> 발
    ///
    /// ## 해법
    /// 1. 코사인 법칙으로 어깨 각도를 구한다
    /// 2. 폴벡터로 중간 관절이 꺾이는 방향을 정한다
    /// 3. 상완 -> 중간 관절, 하완 -> 목표를 `SingleBoneLookAt`으로 바라보게 한다
    ///
    /// ## 사용 예시
    /// ```
    /// var armIK = new ArmTwoBoneIK(arm, foreArm, hand, true);
    /// armIK.Solve(targetWorld, poleVector, modelMatrix, animator);
    /// ```
    ///
    /// > 매 프레임 애니메이션 포즈가 바뀌므로 `Solve`는 항상 처음부터 다시 계산한다
    /// ! 파생 클래스는 `SolveInternal`에서 폴벡터만 정해서 반환한다
    /// </summary>
    public abstract class TwoBoneIK
    {
        // -----------------------------------------------------------------------
        // 상수
        // -----------------------------------------------------------------------

        protected const float EPSILON = 0.0001f;      // 부동소수점 비교용 작은 값
        private const float MIN_BONE_LENGTH = 0.001f; // 허용하는 최소 본 길이

        // -----------------------------------------------------------------------
        // 멤버 변수
        // -----------------------------------------------------------------------

        private readonly Bone _upperBone;                   // 상완 본 (어깨/엉덩이)
        private readonly Bone _lowerBone;                   // 하완 본 (팔꿈치/무릎)
        private readonly Bone _endBone;                     // 끝 본 (손/발)
        private readonly SingleBoneLookAt _upperBoneLookAt; // 상완 본 LookAt 컨트롤러
        private readonly SingleBoneLookAt _lowerBoneLookAt; // 하완 본 LookAt 컨트롤러

        private bool _isLengthLoaded = false;               // 본 길이 계산 완료 여부

        protected float _upperLength;                       // 상완 길이
        protected float _lowerLength;                       // 하완 길이
        protected float _maxReach;                          // 최대 도달 거리
        protected float _minReach;                          // 최소 도달 거리

        protected Vertex3f _rootWorld;                      // 현재 포즈의 1번 관절(어깨/엉덩이) 월드 위치
        protected Vertex3f _midWorld;                       // 현재 포즈의 2번 관절(팔꿈치/무릎) 월드 위치
        protected Vertex3f _endWorld;                       // 현재 포즈의 3번 관절(손/발) 월드 위치
        protected Matrix4x4f _rootTransformWorld;           // 1번 관절의 월드 변환 행렬
        protected Vertex3f _targetWorld;                    // IK 목표 월드 위치
        protected Vertex3f _targetDir;                      // 1번 관절에서 목표로 향하는 단위벡터
        protected Vertex3f _poleVector;                     // 타겟 방향에 직교하는 단위 폴벡터
        protected Vertex3f _newMidWorld;                    // 계산된 2번 관절 위치
        protected Vertex3f _newEndWorld;                    // 계산된 3번 관절 위치
        protected float _targetDistance;                    // 1번 관절에서 목표까지의 거리 (제한 전)
        protected float _changedBoundValue = 1.0f;          // 어깨 각도 배율 (1.0 = 정확한 해)
        protected float _shoulderAngle;                     // 목표 방향과 상완 사이의 각도 (라디안)
        protected float _elbowAngle;                        // 상완과 하완 사이의 내각 (라디안)

        // -----------------------------------------------------------------------
        // 속성
        // -----------------------------------------------------------------------

        /// <summary>
        /// 상완 길이
        /// </summary>
        public float UpperLength => _upperLength;

        /// <summary>
        /// 하완 길이
        /// </summary>
        public float LowerLength => _lowerLength;

        /// <summary>
        /// 최대 도달 거리 `상완 + 하완`
        /// </summary>
        public float MaxReach => _maxReach;

        /// <summary>
        /// 최소 도달 거리 `|상완 - 하완|`
        /// </summary>
        public float MinReach => _minReach;

        /// <summary>
        /// 마지막 `Solve`의 목표 월드 위치
        /// </summary>
        public Vertex3f TargetWorld => _targetWorld;

        /// <summary>
        /// 마지막 `Solve`의 1번 관절(어깨/엉덩이) 월드 위치
        /// </summary>
        public Vertex3f RootWorld => _rootWorld;

        /// <summary>
        /// 마지막 `Solve`에서 계산된 2번 관절(팔꿈치/무릎) 월드 위치
        /// </summary>
        public Vertex3f NewMidWorld => _newMidWorld;

        /// <summary>
        /// 마지막 `Solve`에서 계산된 3번 관절(손/발) 월드 위치
        /// </summary>
        public Vertex3f NewEndWorld => _newEndWorld;

        /// <summary>
        /// 마지막 `Solve`에서 쓴 단위 폴벡터
        /// </summary>
        public Vertex3f PoleVector => _poleVector;

        /// <summary>
        /// 마지막 `Solve`의 팔꿈치 내각 (라디안)
        /// </summary>
        public float ElbowAngle => _elbowAngle;

        /// <summary>
        /// 마지막 `Solve`의 목표 거리가 도달 범위 밖인가
        /// </summary>
        public bool IsOutOfReach => _targetDistance > _maxReach || _targetDistance < _minReach;

        /// <summary>
        /// 마지막 `Solve`의 목표까지 거리 (도달 범위 제한 전)
        /// </summary>
        public float TargetDistance => _targetDistance;

        /// <summary>
        /// 상완 본 (어깨/엉덩이)
        /// </summary>
        public Bone UpperBone => _upperBone;

        /// <summary>
        /// 하완 본 (팔꿈치/무릎)
        /// </summary>
        public Bone LowerBone => _lowerBone;

        /// <summary>
        /// 끝 본 (손/발)
        /// </summary>
        public Bone EndBone => _endBone;

        // -----------------------------------------------------------------------
        // 생성자
        // -----------------------------------------------------------------------

        /// <summary>
        /// TwoBoneIK 생성자
        /// </summary>
        /// <param name="upperBone">상완 본 (상완/허벅지)</param>
        /// <param name="lowerBone">하완 본 (하완/종아리)</param>
        /// <param name="endBone">끝 본 (손/발)</param>
        public TwoBoneIK(Bone upperBone, Bone lowerBone, Bone endBone)
        {
            _upperBone = upperBone ?? throw new ArgumentNullException(nameof(upperBone));
            _lowerBone = lowerBone ?? throw new ArgumentNullException(nameof(lowerBone));
            _endBone = endBone ?? throw new ArgumentNullException(nameof(endBone));

            _upperBoneLookAt = new SingleBoneLookAt(_upperBone, LocalSpaceAxis.Y, LocalSpaceAxis.Z);
            _lowerBoneLookAt = new SingleBoneLookAt(_lowerBone, LocalSpaceAxis.Y, LocalSpaceAxis.Z);
        }

        // -----------------------------------------------------------------------
        // 공개 함수
        // -----------------------------------------------------------------------

        /// <summary>
        /// 끝 본이 목표 위치에 닿도록 두 본을 회전시킨다.
        ///
        /// ## 처리 순서
        /// 1. `PrepareSolve` -> 관절 위치와 각도 계산
        /// 2. `SolveInternal` -> 파생 클래스가 폴벡터 결정
        /// 3. 폴벡터를 타겟 방향에 직교하도록 투영 후 정규화
        /// 4. `FinishedSolve` -> 본 회전 적용
        /// </summary>
        /// <param name="targetPositionWorld">월드 공간의 목표 위치</param>
        /// <param name="poleVector">월드 공간의 폴벡터 (중간 관절이 꺾일 방향)</param>
        /// <param name="modelMatrix">모델 변환 행렬</param>
        /// <param name="animator">애니메이터 인스턴스</param>
        public void Solve(Vertex3f targetPositionWorld, Vertex3f poleVector, Matrix4x4f modelMatrix, Animator animator)
        {
            PrepareSolve(targetPositionWorld, modelMatrix, animator);

            // 파생 클래스가 폴벡터를 결정한다.
            Vertex3f pole = SolveInternal(targetPositionWorld, poleVector, modelMatrix, animator);

            // 폴벡터에서 타겟 방향 성분을 제거하여 직교 성분만 남긴다.
            _poleVector = ProjectPoleVector(pole, _targetDir);

            FinishedSolve(_poleVector, modelMatrix, animator);
        }

        // -----------------------------------------------------------------------
        // 비공개 함수
        // -----------------------------------------------------------------------

        /// <summary>
        /// 파생 클래스가 구현하는 폴벡터 결정 로직
        ///
        /// ## 구현 단계
        /// 1. 조건에 따라 폴벡터 방향을 결정한다
        /// 2. 폴벡터를 반환한다
        ///
        /// > 반환값은 정규화되지 않아도 된다. `Solve`에서 타겟 방향에 직교하게 투영 후 정규화한다
        /// > `PrepareSolve`가 먼저 호출되므로 `_targetDir` 등을 사용할 수 있다
        /// </summary>
        /// <param name="targetPositionWorld">월드 공간의 목표 위치</param>
        /// <param name="poleVector">외부에서 전달된 폴벡터</param>
        /// <param name="modelMatrix">모델 변환 행렬</param>
        /// <param name="animator">애니메이터 인스턴스</param>
        /// <returns>결정된 폴벡터</returns>
        protected abstract Vertex3f SolveInternal(Vertex3f targetPositionWorld, Vertex3f poleVector, Matrix4x4f modelMatrix, Animator animator);

        /// <summary>
        /// 현재 포즈에서 관절 위치와 어깨/팔꿈치 각도를 계산한다.
        ///
        /// ! 애니메이션 포즈는 매 프레임 바뀌므로 타겟이 같아도 항상 다시 계산한다
        /// </summary>
        protected void PrepareSolve(Vertex3f targetPositionWorld, Matrix4x4f modelMatrix, Animator animator)
        {
            // 관절의 월드 위치와 본 길이를 구한다.
            CalculateJointWorldPosition(animator, modelMatrix);
            CalculateBoneLength();

            // 최대/최소 도달 거리
            _maxReach = _upperLength + _lowerLength;
            _minReach = MathFast.Abs(_upperLength - _lowerLength);

            // 타겟 방향과 거리
            _targetWorld = targetPositionWorld;
            Vertex3f toTarget = _targetWorld - _rootWorld;
            float distance = toTarget.Length();
            _targetDistance = distance;

            if (distance > EPSILON)
            {
                _targetDir = toTarget / distance;
            }
            else
            {
                // 타겟이 1번 관절과 겹치면 방향이 없으므로 현재 포즈의 방향을 쓴다.
                Vertex3f current = _endWorld - _rootWorld;
                float currentLength = current.Length();
                _targetDir = currentLength > EPSILON ? current / currentLength : Vertex3f.UnitZ;
            }

            // 도달 가능 범위로 제한한다. (0으로 나누지 않도록 하한을 둔다)
            float clampedDistance = MathFast.Max(distance.Clamp(_minReach, _maxReach), EPSILON);

            float upperSq = _upperLength * _upperLength;
            float lowerSq = _lowerLength * _lowerLength;
            float distSq = clampedDistance * clampedDistance;

            // 팔꿈치 내각 (코사인 법칙)
            float cosElbow = (upperSq + lowerSq - distSq) / (2f * _upperLength * _lowerLength);
            _elbowAngle = (float)MathFast.Acos(cosElbow.Clamp(-1f, 1f));

            // 어깨 각도 (코사인 법칙)
            float cosShoulder = (upperSq + distSq - lowerSq) / (2f * _upperLength * clampedDistance);
            _shoulderAngle = (float)MathFast.Acos(cosShoulder.Clamp(-1f, 1f));
        }

        /// <summary>
        /// 중간 관절 위치를 구하고 두 본에 회전을 적용한다.
        /// </summary>
        /// <param name="poleVector">타겟 방향에 직교하는 단위 폴벡터</param>
        protected void FinishedSolve(Vertex3f poleVector, Matrix4x4f modelMatrix, Animator animator)
        {
            // 중간 관절 위치 = 1번 관절에서 (타겟 방향 * cos + 폴벡터 * sin) 방향으로 상완 길이만큼
            float cosAlpha = (float)MathFast.Cos(_changedBoundValue * _shoulderAngle);
            float sinAlpha = (float)MathFast.Sin(_changedBoundValue * _shoulderAngle);
            _newMidWorld = _rootWorld + (_targetDir * cosAlpha + poleVector * sinAlpha) * _upperLength;

            // 끝 관절 위치 (검증용)
            Vertex3f midToTarget = _targetWorld - _newMidWorld;
            float midToTargetLength = midToTarget.Length();
            Vertex3f lowerDir = midToTargetLength > EPSILON ? midToTarget / midToTargetLength : _targetDir;
            _newEndWorld = _newMidWorld + lowerDir * _lowerLength;

            // 본 회전 적용
            _upperBoneLookAt.Solve(_newMidWorld, modelMatrix, animator);
            _lowerBoneLookAt.Solve(_targetWorld, modelMatrix, animator);
        }

        /// <summary>
        /// 현재 애니메이션 포즈의 세 관절 월드 위치를 구한다.
        /// </summary>
        private void CalculateJointWorldPosition(Animator animator, Matrix4x4f modelMatrix)
        {
            _rootTransformWorld = animator.GetAnimatedWorldTransform(_upperBone, modelMatrix);
            _rootWorld = _rootTransformWorld.Position;
            _midWorld = animator.GetAnimatedWorldTransform(_lowerBone, modelMatrix).Position;
            _endWorld = animator.GetAnimatedWorldTransform(_endBone, modelMatrix).Position;
        }

        /// <summary>
        /// 상완과 하완의 길이를 처음 한 번만 계산한다.
        ///
        /// ! 본 길이는 포즈와 무관하므로 첫 호출 값을 계속 쓴다
        /// </summary>
        private void CalculateBoneLength()
        {
            if (_isLengthLoaded) return;

            float upper = (_midWorld - _rootWorld).Length();
            float lower = (_endWorld - _midWorld).Length();

            if (upper < MIN_BONE_LENGTH || lower < MIN_BONE_LENGTH)
                throw new ArgumentException("본의 길이가 너무 짧다.");

            _upperLength = upper;
            _lowerLength = lower;
            _isLengthLoaded = true;
        }

        // -----------------------------------------------------------------------
        // 정적 함수
        // -----------------------------------------------------------------------

        /// <summary>
        /// 폴벡터에서 타겟 방향 성분을 빼고 정규화한다.
        ///
        /// ! 폴벡터가 타겟 방향과 평행하면 직교 성분이 0이 되어 NaN이 생기므로
        ///   타겟 방향에 수직인 임의의 벡터로 대신한다
        /// </summary>
        /// <param name="pole">원래 폴벡터</param>
        /// <param name="targetDir">타겟 방향 단위벡터</param>
        /// <returns>타겟 방향에 직교하는 단위 폴벡터</returns>
        private static Vertex3f ProjectPoleVector(Vertex3f pole, Vertex3f targetDir)
        {
            Vertex3f projected = pole - targetDir * pole.Dot(targetDir);
            float length = projected.Length();

            if (length > EPSILON)
                return projected / length;

            // 타겟 방향과 가장 덜 겹치는 축을 골라 수직 벡터를 만든다.
            Vertex3f axis = MathFast.Abs(targetDir.x) < 0.9f ? Vertex3f.UnitX : Vertex3f.UnitY;
            return targetDir.Cross(axis).Normalized;
        }
    }
}