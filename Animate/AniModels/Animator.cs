using OpenGL;
using System;
using System.Collections.Generic;
using ZetaExt;

namespace Animate
{
    /// <summary>
    /// 애니메이션을 관리하고 업데이트하는 클래스
    /// </summary>
    public class Animator
    {
        /// <summary>
        /// 애니메이션 상태를 나타내는 열거형
        /// </summary>
        private enum AnimationState
        {
            Normal,     // 일반 모션 재생
            Blending    // 모션 블렌딩 중
        }

        private const int MAx_BONES_COUNT = 128;
        private const string SWITCH_MOTION_NAME = "switchMotion";
        private const float MIN_MOTION_TIME = 0.0f;
        private const float BLEND_KEY_FPS = 30.0f;      // 전환 모션 이름에 넣는 시작 시각의 단위 (키프레임 간격과 같게 1/30초)

        // 멤버 변수 (Update함수를 통해서 행렬이 업데이트되어서 임시로 수정하지 않는다.)
        private Matrix4x4f[] _animatedTransforms;       // 애니메이션된 행렬
        private Matrix4x4f[] _rootTransforms;           // 뼈대의 캐릭터공간 변환 행렬들

        private float _motionTime = 0.0f;               // 현재 모션 시간
        private bool _isPlaying = true;                 // 재생 상태
        private float _playSpeed = 1.0f;                // 재생 속도 

        // 모션 관련 변수
        private AnimationState _animationState = AnimationState.Normal; // 현재 애니메이션 상태
        private Motionable _currentMotion;              // 현재 모션
        private Motionable _blendMotion;                // 블렌딩 모션
        private Motionable _nextMotion;                 // 다음 모션

        private Bone _rootBone;                         // 루트 본

        // 클래스내 처리 변수
        private Action _actionOnceFinished = null;      // 한번 실행 완료 콜백
        private Action _animatorLoopFinished = null;    // 애니메이터 루프 완료 콜백

        // 최적화용 변수
        Dictionary<string, Matrix4x4f> _currentPose;

        /// <summary>
        /// 초기화 시 한 번만 생성되는 순회 순서 배열
        /// </summary>
        private Bone[] _boneTraversalOrder;

        /// <summary>
        /// 각 본의 부모 변환을 미리 계산해둘 배열
        /// </summary>
        private Matrix4x4f[] _parentTransforms;

        /// <summary>
        /// 각 본의 BoneTraversalOrder 배열에서 부모 인덱스 배열
        /// </summary>
        private int[] _parentIndices;

        // Identity 행렬 재사용
        private readonly Matrix4x4f _identityMatrix = Matrix4x4f.Identity;

        public Bone[] BoneTraversalOrder => _boneTraversalOrder;

        /// <summary>
        /// 애니메이션이 적용된 최종 행렬로서 스키닝행렬이다. 
        /// <code>
        /// - 이는 각 뼈대의 애니메이션 변환 행렬에 역바인드포즈를 적용한 것이다.
        /// </code>
        /// </summary>
        public Matrix4x4f[] AnimatedTransforms => _animatedTransforms;

        /// <summary>
        /// 캐릭터 공간에서 변환되는 뼈대의 애니메이션 변환 행렬들.
        /// </summary>
        public Matrix4x4f[] RootTransforms => _rootTransforms;

        /// <summary>
        /// 한번 실행 완료 시 호출될 콜백 액션을 설정한다.
        /// </summary>
        public Action OnceFinished
        {
            set => _actionOnceFinished = value;
        }

        /// <summary>
        /// 모션이 루프를 완료했을 때 호출될 콜백 액션을 설정한다.
        /// </summary>
        public Action AnimatorLoopFinished
        {
            set => _animatorLoopFinished = value;
        }

        public Motionable CurrentMotion => _currentMotion;

        public bool IsPlaying => _isPlaying;

        /// <summary>
        /// 현재 모션의 재생 시간을 가져오거나 설정한다.
        /// </summary>
        public float MotionTime
        {
            get => _motionTime;
            set => _motionTime = value;
        }
        public float PlaySpeed { get => _playSpeed; set => _playSpeed = value.Clamp(0.0001f, 10.0f); }

        /// <summary>
        /// 생성자//
        /// </summary>
        /// <param name="rootBone">루트 본</param>
        public Animator(Bone rootBone)
        {
            _rootBone = rootBone ?? throw new ArgumentNullException(nameof(rootBone));

            _currentPose = new Dictionary<string, Matrix4x4f>();

            _animatedTransforms = new Matrix4x4f[MAx_BONES_COUNT];
            _rootTransforms = new Matrix4x4f[MAx_BONES_COUNT];

            // 초기화 시 순회 순서를 미리 계산
            BuildBoneTraversalOrder(rootBone);

        }

        /// <summary>
        /// 초기화 시 한 번만 실행 - 순회 순서를 미리 계산
        /// </summary>
        private void BuildBoneTraversalOrder(Bone rootBone)
        {
            var boneList = new List<Bone>();
            var parentIndexList = new List<int>();

            // 큐를 사용하여 순회 순서 결정 (초기화 시에만)
            var queue = new Queue<(Bone bone, int parentIndex)>();
            queue.Enqueue((rootBone, -1)); // 루트는 부모가 없음

            while (queue.Count > 0)
            {
                var (bone, parentIndex) = queue.Dequeue();

                boneList.Add(bone);

                //if (bone.Name == "Knee_L") parentIndex = 0;
                parentIndexList.Add(parentIndex);

                // 자식들을 큐에 추가
                foreach (var child in bone.Children)
                {
                    queue.Enqueue((child, boneList.Count - 1)); // 현재 본이 자식의 부모
                }
            }

            // 배열로 변환 (한 번만)
            _boneTraversalOrder = boneList.ToArray();
            _parentIndices = parentIndexList.ToArray();
            _parentTransforms = new Matrix4x4f[_boneTraversalOrder.Length];
        }

        public Matrix4x4f GetRootTransform(Bone bone)
        {
            if (bone.Index < 0) return Matrix4x4f.Identity;
            return _rootTransforms[bone.Index];
        }

        /// <summary>
        /// 캐릭터 공간에서의 본을 월드 공간으로 변환한 행렬을 가져온다.
        /// </summary>
        /// <param name="bone"></param>
        /// <param name="model"></param>
        /// <returns></returns>
        public Matrix4x4f GetAnimatedWorldTransform(Bone bone, Matrix4x4f model)
        {
            if (bone.Index < 0) return Matrix4x4f.Identity;
            return model * _rootTransforms[bone.Index];
        }

        public void SetRootTransform(int index, Matrix4x4f transform)
        {
            _rootTransforms[index] = transform;
        }

        public Matrix4x4f GetAnimatedTransform(Bone bone)
        {
            return _animatedTransforms[bone.Index];
        }

        public void SetAnimatedTransform(int index, Matrix4x4f transform)
        {
            _animatedTransforms[index] = transform;
        }

        /// <summary>
        /// # 모션 바꾸기
        /// 모션을 바꾼다. 현재 모션이 있으면 `transitionDuration` 동안 섞으며 넘어간다
        ///
        /// ## 동작
        /// - 현재 모션이 없으면 바로 시작한다
        /// - `transitionDuration` 이 0.005 초 미만이면 섞지 않고 바로 바꾼다
        /// - 그 외에는 전환 모션(현재 자세 -> 다음 모션의 처음)을 만들어 재생하고, 끝나면 다음 모션으로 넘어간다
        ///
        /// ## 전환 모션 캐시
        /// - 이름은 `현재 모션`, `다음 모션`, `시작 시각(1/30초 단위)`, `전환 시간` 으로 정한다
        /// - `motionCache` 가 null 이면 캐시 없이 매번 새로 만든다
        ///
        /// ---
        /// > 같은 모션으로 바꿔도 처음부터 다시 시작한다. 막으려면 부르는 쪽에서 같은 모션인지 먼저 확인한다
        /// ! 전환 중에 다시 부르면 전환 모션 이름이 길어진다
        /// </summary>
        /// <param name="motion">다음 모션</param>
        /// <param name="motionCache">전환 모션 캐시. null 이면 쓰지 않는다</param>
        /// <param name="transitionDuration">전환 시간 (초)</param>
        public void SetMotion(Motionable motion, MotionCache motionCache = null, float transitionDuration = 0.2f)
        {
            // 모션이 null인 경우 예외를 발생시킨다.
            if (motion == null)
                throw new ArgumentNullException(nameof(motion));

            // 블렌딩 간격이 음수인 경우 0으로 설정
            if (transitionDuration < 0) transitionDuration = 0.0f;

            // 현재 모션이 null이면 새로운 모션을 설정하고,
            if (_currentMotion == null)
            {
                _currentMotion = motion;
                _animationState = AnimationState.Normal;
                _motionTime = _currentMotion.PeriodTime;
            }
            // 아니면 블렌딩 모션을 설정한다.
            else
            {
                // 블렌딩 시간이 작으면 바로 다음 모션으로
                if (transitionDuration < 0.005f)
                {
                    _currentMotion = motion;
                    _animationState = AnimationState.Normal;
                    _motionTime = _currentMotion.PeriodTime;
                }
                // 블렌딩 시간이 있으면 (블렌딩이 일어나는 경우...)
                else
                {
                    // 전환 모션은 시작 자세(현재 모션과 그 시각)와 끝 자세(다음 모션의 처음)로 정해진다.
                    // 이름에 시작 시각과 전환 시간이 없으면 처음 만든 전환 자세를 시각이 달라도 계속 재사용한다.
                    int startFrame = (int)(_motionTime * BLEND_KEY_FPS);
                    string blendMotionName = $"{_currentMotion.Name}\t{motion.Name}\t{startFrame}\t{transitionDuration:F2}";

                    // 캐시가 없으면(null) 매번 새로 만든다
                    _blendMotion = motionCache?.GetMotionFromCache(blendMotionName);
                    if (_blendMotion == null)
                    {
                        _blendMotion = MotionBlender.BlendMotion(blendMotionName, _currentMotion, _motionTime, motion, 0.0f, transitionDuration);
                        motionCache?.AddMotionToCache(_blendMotion);
                    }

                    _currentMotion = _blendMotion;
                    _nextMotion = motion;
                    _animationState = AnimationState.Blending;

                }
            }

            _motionTime = 0;
        }

        /// <summary>
        /// 애니메이션을 재생한다.
        /// </summary>
        public void Play()
        {
            _isPlaying = true;
        }

        /// <summary>
        /// 애니메이션을 정지한다.
        /// </summary>
        public void Stop()
        {
            _isPlaying = false;
        }

        /// <summary>
        /// 애니메이션을 업데이트한다
        /// - 모션 시간을 `deltaTime` × `PlaySpeed` 만큼 늘린다
        /// - 한 바퀴를 넘친 시간은 버리지 않고 이어서 쓴다
        /// - 전환 모션이 끝나면 다음 모션으로 넘어간다
        /// </summary>
        /// <param name="deltaTime">지난 시간 (초)</param>
        public void Update(float deltaTime)
        {
            // 현재 모션이 없으면 업데이트를 하지 않는다.
            if (_currentMotion == null) return;

            // 델타 타임이 음수인 경우 0으로 설정한다.
            if (deltaTime < 0) deltaTime = MIN_MOTION_TIME;

            // 현재 모션이 null인 경우 업데이트를 하지 않는다.
            if (_currentMotion == null) return;

            // 모션이 재생중이 아니면 시간을 업데이트하지 않는다.
            if (_isPlaying)
            {
                // 모션 시간을 업데이트한다.
                _motionTime += _playSpeed * deltaTime;

                // 모션의 재생이 역인 경우에 마이너스 시간을 조정한다.
                if (_motionTime < 0)
                {
                    _motionTime = _currentMotion.PeriodTime;
                }

                // 모션 완료 시
                if (_motionTime >= _currentMotion.PeriodTime)
                {
                    // 한 바퀴를 넘친 시간은 버리지 않고 이어서 쓴다 (버리면 반복할 때마다 한 프레임씩 느려진다)
                    float period = _currentMotion.PeriodTime;
                    _motionTime = period > 0.0f ? _motionTime % period : 0.0f;

                    // 모션을 한 번만 실행되는 경우 콜백을 호출한다.
                    if (_actionOnceFinished != null)
                    {
                        _actionOnceFinished();
                    }
                    else
                    {
                        // 블렌딩 모션이 완료되면
                        if (_animationState == AnimationState.Blending)
                        {
                            _animationState = AnimationState.Normal;
                            _currentMotion = _nextMotion;
                            _nextMotion = null;
                        }
                    }

                    // 루프 완료 콜백 호출
                    _animatorLoopFinished?.Invoke();
                }
            }

            // 모션의 현재 시간에 맞는 애니메이션 최종 행렬을 루트본에 의하여 계층적으로 업데이트한다.
            UpdateAnimationTransforms(_motionTime);
        }

        /// <summary>
        /// 애니메이션 변환 행렬을 업데이트한다.
        /// </summary>
        /// <param name="motionTime">모션 시간</param>
        /// <summary>
        /// 매 프레임마다 실행 - 순회 순서에 따라 빠르게 처리
        /// </summary>
        private void UpdateAnimationTransforms(float motionTime)
        {
            // 키프레임으로부터 현재의 로컬포즈행렬을 가져온다.
            if (!_currentMotion.InterpolatePoseAtTime(motionTime, ref _currentPose))
            {
                return; // 실패시 처리
            }

            // _currentPose로부터 현재 포즈를 가져온다.
            for (int i = 0; i < _boneTraversalOrder.Length; i++)
            {
                Bone bone = _boneTraversalOrder[i];
                int boneIndex = bone.Index;
                if (boneIndex < 0) continue;

                // 부모본을 가져온다.
                Bone pBone = _parentIndices[i] < 0 ? null : _boneTraversalOrder[_parentIndices[i]];

                // 본 인덱스가 범위를 벗어나면 건너뛴다.
                if (boneIndex >= _rootTransforms.Length) continue;
                if (pBone != null && pBone.Index >= _rootTransforms.Length) continue;

                // 부모 변환 가져오기
                Matrix4x4f parentTransform = pBone == null || pBone.Index < 0 ?
                    _identityMatrix : // 루트 본
                    _rootTransforms[pBone.Index]; // 부모 본의 변환

                // 현재 포즈로부터 본의 로컬 변환을 가져온다.
                Matrix4x4f localTransform =
                    (_currentPose != null && _currentPose.TryGetValue(bone.Name, out Matrix4x4f poseTransform)) ?
                    poseTransform : bone.BoneMatrixSet.LocalBindTransform;

                // 제약이 적용된 로컬 변환 설정
                bone.BoneMatrixSet.LocalTransform = localTransform;

                // 캐릭터 공간에서의 본의 변환 행렬 계산
                _rootTransforms[boneIndex] = parentTransform * bone.BoneMatrixSet.LocalTransform;

                // 애니메이션된 최종 행렬 계산 (스키닝 행렬)
                _animatedTransforms[boneIndex] = _rootTransforms[boneIndex] * bone.BoneMatrixSet.InverseBindPoseTransform;
            }
        }
    }
}