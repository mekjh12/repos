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
        private const int MAx_BONES_COUNT = 160;
        private const float MIN_FADE_TIME = 0.005f;     // 전환 시간이 이보다 짧으면 섞지 않고 바로 바꾼다 (초)
        private const float MIN_AXIS_LENGTH = 1.0e-6f;  // 축이 이보다 짧으면 방향이 없다고 본다

        // 멤버 변수 (Update함수를 통해서 행렬이 업데이트되어서 임시로 수정하지 않는다.)
        private Matrix4x4f[] _animatedTransforms;       // 애니메이션된 행렬
        private Matrix4x4f[] _rootTransforms;           // 뼈대의 캐릭터공간 변환 행렬들

        private float _motionTime = 0.0f;               // 현재 모션 시간
        private bool _isPlaying = true;                 // 재생 상태
        private float _playSpeed = 1.0f;                // 재생 속도 

        // 모션 관련 변수
        private Motionable _currentMotion;              // 현재 모션 (전환 중이면 넘어가는 쪽)
        private bool _holdsEnd;                         // 되풀이하지 않고 끝 자세에서 멈추는가
        private bool _isOnceEnding;                     // 한 번 실행 완료 콜백을 부르는 중인가

        // 전환 변수 (앞 모션에서 현재 모션으로 넘어가는 동안)
        private float _fadeLength;                      // 전환 시간 (초). 0 이면 전환 중이 아니다
        private float _fadeTime;                        // 전환을 시작한 뒤 지난 시간 (초)
        private Motionable _fadeMotion;                 // 앞 모션. 전환하는 동안에도 재생한다 (null = 멈춘 자세 `_fadePose` 에서 넘어간다)
        private float _fadeMotionTime;                  // 앞 모션의 재생 시간 (초)
        private bool _isInStep;                         // 앞 모션의 박자를 현재 모션에 맞추는가 (걷기 <-> 달리기)
        private float _stepOffset;                      // 현재 모션의 박자에서 앞 모션의 박자를 뺀 값 (한 바퀴의 비율)
        private Matrix4x4f[] _fadePose;                 // 전환 중에 다시 바꿨을 때 그 순간 보이던 자세 (`BoneTraversalOrder` 순서)
        private Matrix4x4f[] _localPose;                // 마지막으로 보인 자세 (`BoneTraversalOrder` 순서, 부모 뼈 공간)
        private bool _hasPose;                          // `_localPose` 가 채워졌는가

        private Bone _rootBone;                         // 루트 본

        // 모션의 자세표에서 뼈마다 몇째를 읽는지
        private struct TrackMap
        {
            public PoseTracks Tracks;   // 번호를 찾은 자세표
            public int[] Indices;       // `BoneTraversalOrder` 순서의 번호 (-1 = 모션에 없는 뼈)
        }

        // 클래스내 처리 변수
        private Action _actionOnceFinished = null;      // 한번 실행 완료 콜백
        private Action _animatorLoopFinished = null;    // 애니메이터 루프 완료 콜백

        // 최적화용 변수
        Dictionary<string, Matrix4x4f> _currentPose;    // 현재 모션의 자세
        Dictionary<string, Matrix4x4f> _previousPose;   // 앞 모션의 자세 (전환 중에만 쓴다)
        private readonly Dictionary<Motion, TrackMap> _trackMaps = new Dictionary<Motion, TrackMap>();   // 모션마다 찾아 둔 번호
        private Matrix4x4f[] _previousLocalPose;        // 앞 모션의 자세 (`BoneTraversalOrder` 순서, 전환 중에만 쓴다)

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

        /// <summary>
        /// 현재 모션. 전환 중이면 넘어가는 쪽의 모션이다.
        /// </summary>
        public Motionable CurrentMotion => _currentMotion;

        /// <summary>
        /// 전환 중인가 (앞 모션과 현재 모션을 섞는 중인가)
        /// </summary>
        public bool IsFading => _fadeLength > 0.0f;

        /// <summary>
        /// 되풀이하지 않고 끝 자세에서 멈출지 여부. 모션을 바꾸면 false 로 돌아간다. (공중에 떠 있는 점프 자세 등)
        /// </summary>
        public bool HoldsEnd
        {
            get => _holdsEnd;
            set => _holdsEnd = value;
        }

        public bool IsPlaying => _isPlaying;

        /// <summary>
        /// 계산한 로컬 변환을 뼈(`BoneMatrixSet.LocalTransform`)에도 적는가. 기본 true
        /// - 뼈대는 같은 몸의 모든 캐릭터가 함께 쓴다. IK 처럼 뼈의 로컬 변환을 이어서 읽는 캐릭터만 적으면 된다
        /// ! 여러 스레드에서 함께 `Update` 하려면 false 여야 한다
        /// </summary>
        public bool WritesBones { get; set; } = true;

        /// <summary>
        /// 모션 위에 얹는 몸짓 (null = 없음)
        /// ! `WritesBones` 가 쓰는 로컬 변환에는 들어가지 않는다
        /// </summary>
        public BodyGesture Gesture { get; set; }

        /// <summary>
        /// 다른 캐릭터와 함께 여러 스레드에서 `Update` 해도 되는가
        /// - 섞는 모션(`BlendMotion` 등)은 계산하는 자리를 함께 써서 안 된다
        /// - 모션이 끝날 때 부를 콜백이 있으면 안 된다
        /// </summary>
        public bool CanUpdateInParallel => _actionOnceFinished == null && _animatorLoopFinished == null
            && (_currentMotion == null || _currentMotion is Motion) && (_fadeMotion == null || _fadeMotion is Motion);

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
            _previousPose = new Dictionary<string, Matrix4x4f>();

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
            _localPose = new Matrix4x4f[_boneTraversalOrder.Length];
            _fadePose = new Matrix4x4f[_boneTraversalOrder.Length];
            _previousLocalPose = new Matrix4x4f[_boneTraversalOrder.Length];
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
        /// 모션을 바꾼다. 현재 모션이 있으면 `transitionDuration` 동안 두 모션을 함께 재생하며 섞는다
        ///
        /// ## 동작
        /// - 새 모션은 바로 처음부터 재생한다. 전환이 끝나도 멈칫하지 않고 이어진다
        /// - 앞 모션도 전환이 끝날 때까지 계속 재생한다
        /// - 전환 중에 다시 바꾸면 그 순간 보이던 자세에서 넘어간다. 자세가 튀지 않는다
        /// - 한쪽 모션에 없는 뼈는 바인드 자세로 본다
        /// - 현재 모션이 없거나 `transitionDuration` 이 0.005 초 미만이면 섞지 않고 바로 바꾼다
        ///
        /// ---
        /// > 같은 모션으로 바꿔도 처음부터 다시 시작한다. 막으려면 부르는 쪽에서 같은 모션인지 먼저 확인한다
        /// > 전환 모션을 따로 만들지 않으므로 캐시가 필요 없다
        /// </summary>
        /// <param name="motion">다음 모션</param>
        /// <param name="transitionDuration">전환 시간 (초)</param>
        public void SetMotion(Motionable motion, float transitionDuration = 0.2f)
        {
            if (motion == null) throw new ArgumentNullException(nameof(motion));

            if (_currentMotion == null || !_hasPose || transitionDuration < MIN_FADE_TIME)
            {
                _fadeLength = 0.0f;
                _fadeMotion = null;
            }
            else
            {
                // 이미 섞는 중이거나 한 번 실행이 끝난 자세에서 바꾸면 지금 보이는 자세를 그대로 잡아 둔다
                bool isFrozen = IsFading || _isOnceEnding || _holdsEnd;
                if (isFrozen) Array.Copy(_localPose, _fadePose, _localPose.Length);

                _fadeMotion = isFrozen ? null : _currentMotion;
                _fadeMotionTime = _motionTime;
                _fadeLength = transitionDuration;
                _fadeTime = 0.0f;
            }

            _currentMotion = motion;
            _motionTime = 0.0f;
            _holdsEnd = false;
            _isInStep = false;
        }

        /// <summary>
        /// 걸음의 박자를 이으며 모션을 바꾼다. 걷기와 달리기처럼 되풀이하는 모션끼리 쓴다
        /// - 지금 땅을 딛은 발이 새 모션에서도 딛은 때부터 시작한다
        /// - 섞는 동안 앞 모션의 빠르기를 새 모션에 맞춰, 두 모션의 발이 함께 움직인다
        /// </summary>
        /// <param name="motion">다음 모션</param>
        /// <param name="stepOffset">같은 발이 땅을 딛는 때의 차이. 다음 모션에서 현재 모션을 뺀 값 (한 바퀴의 비율)</param>
        /// <param name="transitionDuration">전환 시간 (초)</param>
        public void SetMotionInStep(Motionable motion, float stepOffset, float transitionDuration = 0.2f)
        {
            float period = _currentMotion != null ? _currentMotion.PeriodTime : 0.0f;
            float phase = period > 0.0f ? _motionTime / period + stepOffset : 0.0f;

            SetMotion(motion, transitionDuration);
            _motionTime = Fraction(phase) * motion.PeriodTime;
            _isInStep = true;
            _stepOffset = stepOffset;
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
        /// - 한 바퀴를 넘친 시간은 버리지 않고 이어서 쓴다. `HoldsEnd` 이면 끝에서 멈춘다
        /// - 전환 중이면 앞 모션의 시간도 함께 늘린다
        /// </summary>
        /// <param name="deltaTime">지난 시간 (초)</param>
        public void Update(float deltaTime)
        {
            // 현재 모션이 없으면 업데이트를 하지 않는다.
            if (_currentMotion == null) return;

            // 모션이 재생중이 아니면 시간을 업데이트하지 않는다.
            if (_isPlaying)
            {
                float step = _playSpeed * Math.Max(0.0f, deltaTime);
                AdvanceFade(Math.Max(0.0f, deltaTime), step);
                AdvanceMotion(step);
            }

            // 모션의 현재 시간에 맞는 애니메이션 최종 행렬을 루트본에 의하여 계층적으로 업데이트한다.
            UpdateAnimationTransforms(_motionTime);
        }

        /// <summary>
        /// 전환 시간과 앞 모션의 시간을 늘린다. 전환 시간이 다 되면 전환을 끝낸다.
        /// </summary>
        /// <param name="deltaTime">지난 시간 (초)</param>
        /// <param name="step">재생 속도를 곱한 시간 (초)</param>
        private void AdvanceFade(float deltaTime, float step)
        {
            if (!IsFading) return;

            _fadeTime += deltaTime;
            if (_fadeTime >= _fadeLength)
            {
                _fadeLength = 0.0f;
                _fadeMotion = null;
            }
            else if (_fadeMotion != null)
            {
                _fadeMotionTime = _isInStep && _currentMotion.PeriodTime > 0.0f
                    ? Fraction((_motionTime + step) / _currentMotion.PeriodTime - _stepOffset) * _fadeMotion.PeriodTime
                    : Wrap(_fadeMotionTime + step, _fadeMotion.PeriodTime);
            }
        }

        /// <summary>
        /// 현재 모션의 시간을 늘린다. 끝에 닿으면 되풀이하거나 멈추고 콜백을 부른다.
        /// </summary>
        /// <param name="step">재생 속도를 곱한 시간 (초)</param>
        private void AdvanceMotion(float step)
        {
            float period = _currentMotion.PeriodTime;
            _motionTime += step;
            if (_motionTime < period) return;

            // 한 번만 실행하는 모션이면 콜백을 부른다. 콜백에서 모션을 바꾸면 끝 자세에서 넘어간다
            if (_actionOnceFinished != null)
            {
                Motionable finished = _currentMotion;
                _isOnceEnding = true;
                _actionOnceFinished();
                _isOnceEnding = false;
                if (_currentMotion == finished && _motionTime >= period) _motionTime = Wrap(_motionTime, period);
            }
            else
            {
                // 한 바퀴를 넘친 시간은 버리지 않고 이어서 쓴다 (버리면 반복할 때마다 한 프레임씩 느려진다)
                _motionTime = _holdsEnd ? period : Wrap(_motionTime, period);
            }

            // 루프 완료 콜백 호출
            _animatorLoopFinished?.Invoke();
        }

        /// <summary>
        /// 매 프레임마다 실행 - 순회 순서에 따라 빠르게 처리
        /// - 전환 중이면 뼈마다 앞 자세와 현재 자세를 섞는다
        /// - 모션에 없는 뼈는 바인드 자세를 쓴다
        /// </summary>
        /// <param name="motionTime">모션 시간</param>
        private void UpdateAnimationTransforms(float motionTime)
        {
            // 키프레임으로부터 현재의 로컬 자세를 가져온다.
            if (!ReadPose(_currentMotion, motionTime, ref _currentPose, _localPose)) return;

            // 전환 중이면 앞 모션의 자세도 가져온다. 처음과 끝에서 부드럽게 섞는다.
            bool isFading = IsFading;
            float weight = 1.0f;
            Matrix4x4f[] previous = _fadePose;
            if (isFading)
            {
                float t = _fadeTime / _fadeLength;
                weight = t * t * (3.0f - 2.0f * t);
                if (_fadeMotion != null)
                {
                    previous = _previousLocalPose;
                    isFading = ReadPose(_fadeMotion, _fadeMotionTime, ref _previousPose, previous);
                }
            }

            bool isGesturing = Gesture != null && Gesture.IsActive;
            for (int i = 0; i < _boneTraversalOrder.Length; i++)
            {
                if (isFading) _localPose[i] = Blend(previous[i], _localPose[i], weight);

                Bone bone = _boneTraversalOrder[i];
                int boneIndex = bone.Index;
                if (boneIndex < 0 || boneIndex >= _rootTransforms.Length) continue;

                int parentIndex = _parentIndices[i] < 0 ? -1 : _boneTraversalOrder[_parentIndices[i]].Index;
                if (parentIndex >= _rootTransforms.Length) continue;

                BoneMatrixSet set = bone.BoneMatrixSet;
                if (WritesBones) set.LocalTransform = _localPose[i];

                // 캐릭터 공간에서의 변환 = 부모의 변환 * 로컬 변환
                if (parentIndex < 0) _rootTransforms[boneIndex] = _localPose[i];
                else PoseMath.Multiply(_rootTransforms[parentIndex], _localPose[i], out _rootTransforms[boneIndex]);
                if (isGesturing) Gesture.Turn(boneIndex, ref _rootTransforms[boneIndex]);

                // 애니메이션된 최종 행렬 (스키닝 행렬)
                PoseMath.Multiply(_rootTransforms[boneIndex], set.InverseBindPoseTransform, out _animatedTransforms[boneIndex]);
            }
            _hasPose = true;
        }

        /// <summary>
        /// 모션의 그 시각의 자세를 `BoneTraversalOrder` 순서로 읽는다. 모션에 없는 뼈는 바인드 자세이다.
        /// - 보통 모션은 자세표에서 번호로 읽는다. 섞는 모션은 이름으로 읽는다
        /// </summary>
        private bool ReadPose(Motionable motion, float time, ref Dictionary<string, Matrix4x4f> named, Matrix4x4f[] pose)
        {
            if (motion is Motion plain)
            {
                PoseTracks tracks = plain.GetTracks();
                if (tracks == null) return false;

                int[] indices = FindTracks(plain, tracks);
                for (int i = 0; i < pose.Length; i++)
                    if (indices[i] < 0) pose[i] = _boneTraversalOrder[i].BoneMatrixSet.LocalBindTransform;
                tracks.Sample(time, indices, pose);
                return true;
            }

            if (!motion.InterpolatePoseAtTime(time, ref named)) return false;
            for (int i = 0; i < pose.Length; i++) pose[i] = GetLocalPose(named, _boneTraversalOrder[i]);
            return true;
        }

        private int[] FindTracks(Motion motion, PoseTracks tracks)
        {
            if (_trackMaps.TryGetValue(motion, out TrackMap map) && map.Tracks == tracks) return map.Indices;

            map = new TrackMap { Tracks = tracks, Indices = tracks.FindTracks(_boneTraversalOrder) };
            _trackMaps[motion] = map;
            return map.Indices;
        }

        /// <summary>자세에서 뼈의 로컬 변환을 읽는다. 자세에 없는 뼈는 바인드 자세이다.</summary>
        private static Matrix4x4f GetLocalPose(Dictionary<string, Matrix4x4f> pose, Bone bone)
        {
            return pose != null && pose.TryGetValue(bone.Name, out Matrix4x4f transform) ? transform : bone.BoneMatrixSet.LocalBindTransform;
        }

        /// <summary>
        /// 두 로컬 변환을 섞는다
        /// - 위치와 크기는 곧은 비율로, 방향은 축을 섞은 뒤 다시 직각으로 세운다
        /// > 전환처럼 짧은 동안 섞는 데 쓴다. 쿼터니언으로 바꾸지 않아서 크기가 든 행렬(0.01배 등)에도 안전하다
        /// </summary>
        /// <param name="from">앞 변환</param>
        /// <param name="to">현재 변환</param>
        /// <param name="weight">현재 변환의 비율 (0 ~ 1)</param>
        private static Matrix4x4f Blend(Matrix4x4f from, Matrix4x4f to, float weight)
        {
            float keep = 1.0f - weight;
            Vertex3f ax = GetAxis(from, 0, out float asx), ay = GetAxis(from, 1, out float asy), az = GetAxis(from, 2, out float asz);
            Vertex3f bx = GetAxis(to, 0, out float bsx), by = GetAxis(to, 1, out float bsy), bz = GetAxis(to, 2, out float bsz);

            Vertex3f x = ax * keep + bx * weight;
            Vertex3f y = ay * keep + by * weight;
            float lengthX = x.Length();
            if (lengthX > MIN_AXIS_LENGTH) x = x * (1.0f / lengthX);
            y = y - x * x.Dot(y);
            float lengthY = y.Length();

            // 정반대로 도는 뼈는 섞을 수 없다. 현재 방향을 그대로 쓴다
            bool isValid = lengthX > MIN_AXIS_LENGTH && lengthY > MIN_AXIS_LENGTH;
            Vertex3f z;
            if (isValid)
            {
                y = y * (1.0f / lengthY);
                z = x.Cross(y);
                if (z.Dot(az * keep + bz * weight) < 0.0f) z = z * -1.0f;     // 좌우를 뒤집은 뼈
            }
            else
            {
                x = bx;
                y = by;
                z = bz;
            }

            x = x * (asx * keep + bsx * weight);
            y = y * (asy * keep + bsy * weight);
            z = z * (asz * keep + bsz * weight);
            Vertex3f position = from.Position * keep + to.Position * weight;
            return new Matrix4x4f(x.x, x.y, x.z, 0.0f, y.x, y.y, y.z, 0.0f, z.x, z.y, z.z, 0.0f, position.x, position.y, position.z, 1.0f);
        }

        /// <summary>변환의 축 하나를 단위 길이로 읽고 원래 길이를 돌려준다.</summary>
        private static Vertex3f GetAxis(Matrix4x4f transform, uint column, out float length)
        {
            Vertex3f axis = new Vertex3f(transform[column, 0], transform[column, 1], transform[column, 2]);
            length = axis.Length();
            return length > MIN_AXIS_LENGTH ? axis * (1.0f / length) : axis;
        }

        /// <summary>소수 부분 (0 ~ 1)</summary>
        private static float Fraction(float value)
        {
            return value - (float)Math.Floor(value);
        }

        /// <summary>시간을 모션의 길이 안으로 되돌린다.</summary>
        private static float Wrap(float time, float period)
        {
            return period > 0.0f ? time % period : 0.0f;
        }
    }
}