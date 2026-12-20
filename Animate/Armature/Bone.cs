using OpenGL;
using System;
using System.Collections.Generic;
using Ui3d;

namespace Animate
{
    /// <summary>
    /// 3D 애니메이션 시스템의 뼈대(Bone) 클래스
    /// 캐릭터의 골격을 구성하는 기본 요소로, 계층 구조를 형성하여 애니메이션을 구현한다.
    /// </summary>
    public partial class Bone
    {
        // 기본 정보
        private int _index;                     // 뼈대의 고유 인덱스
        private string _name;                   // 뼈대의 이름
        private string _id;                     // 뼈대의 고유 ID (외부 시스템과의 연동용)
        private float _length = 1.0f;     // 뼈대의 길이        

        // 계층 구조
        private List<Bone> _children;           // 자식 뼈대들
        private Bone _parent;                   // 부모 뼈대 (null이면 루트 뼈대)
        private bool _isHipBone = false;        // 힙본 여부 (캐릭터의 중심 뼈대인지 여부)
        private BoneMatrixSet _boneMatrixSet;   // 뼈대의 변환 정보 (애니메이션 및 바인딩 포즈 변환 행렬들)
        private JointAngle _jointAngle;         // 관절 각도 제한 (옵션)
        private OBBMat _obb;                    // 본의 OBB      

        // 캐릭터 공간 변환 행렬(성능 최적화용)
        Matrix4x4f _rootTransform;              // 캐릭터 공간의 본 변환 행렬
        Matrix4x4f _parentRootTransform;        // 부모 뼈대의 캐릭터 공간 본 변환 행렬(**자신의 본 변환 행렬 계산에 사용**)

        // 캐시된 BFS 순회 리스트 (자신 포함 / 자식만을 따로 둔다. 하나만 두면 처음 부른 쪽 결과를 계속 돌려준다)
        private List<Bone> _cachedBFSListWithSelf = null;
        private List<Bone> _cachedBFSListChildren = null;

        // 속성
        public BoneMatrixSet BoneMatrixSet => _boneMatrixSet;
        public JointAngle JointAngle { get => _jointAngle; set => _jointAngle = value; }
        public bool IsHipBone { get => _isHipBone; set => _isHipBone = value; }
        public string ID { get => _id; set => _id = value; }
        public int Index { get => _index; set => _index = value; }
        public string Name { get => _name; set => _name = value; }
        public Bone Parent { get => _parent; set => _parent = value; }
        public IReadOnlyList<Bone> Children => _children.AsReadOnly();
        public bool IsLeaf => _children.Count == 0;
        public bool IsRoot => _parent == null;
        public float Length { get => _length; set => _length = value; }
        public TextNamePlate TextNamePlate { get; set; } = null;
        public OBBMat OBB { get => _obb; set => _obb = value; }

        /// <summary>
        /// 새로운 뼈대를 생성한다
        /// </summary>
        /// <param name="name">뼈대 이름</param>
        /// <param name="index">뼈대 인덱스</param>
        /// <exception cref="ArgumentException">이름이 null 또는 빈 문자열인 경우</exception>
        /// <exception cref="ArgumentOutOfRangeException">인덱스가 음수인 경우</exception>
        public Bone(string name, int index)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("뼈대 이름은 null이거나 빈 문자열일 수 없습니다.", nameof(name));

            if (index < 0)
                throw new ArgumentOutOfRangeException(nameof(index), "뼈대 인덱스는 0 이상이어야 합니다.");

            _children = new List<Bone>();
            _name = name;
            _index = index;
            _boneMatrixSet = new BoneMatrixSet();
            _jointAngle = null;
        }

        /// <summary>
        /// 이 뼈대부터 아래로 너비 우선(BFS) 순서의 뼈대 목록을 캐시해 두고 돌려준다
        /// - `includeSelf` 가 true 이면 자신 포함, false 이면 자식들만
        /// - 두 경우를 따로 캐시한다
        /// ! 계층 구조가 바뀌어도 캐시는 갱신되지 않는다 (무효화 함수가 없다)
        /// TODO: `AddChild` / `RemoveChild` 에서 캐시를 비운다
        /// </summary>
        /// <param name="includeSelf">자신을 목록에 넣을지 여부</param>
        public List<Bone> GetCachedBFSList(bool includeSelf = true)
        {
            if (includeSelf)
            {
                if (_cachedBFSListWithSelf == null) _cachedBFSListWithSelf = this.ToBFSList(null);
                return _cachedBFSListWithSelf;
            }

            if (_cachedBFSListChildren == null) _cachedBFSListChildren = this.ToBFSList(this);
            return _cachedBFSListChildren;
        }

        public void AttachJointAngle(JointAngle jointAngle)
        {
            _jointAngle = jointAngle;
        }

        /// <summary>
        /// 자식 뼈대를 추가한다
        /// 부모-자식 관계를 양방향으로 설정한다
        /// </summary>
        /// <param name="child">추가할 자식 뼈대</param>
        /// <exception cref="ArgumentNullException">자식 뼈대가 null인 경우</exception>
        /// <exception cref="InvalidOperationException">자식 뼈대가 이미 다른 부모를 가진 경우</exception>
        public void AddChild(Bone child)
        {
            if (child == null)
                throw new ArgumentNullException(nameof(child));

            if (child.Parent != null && child.Parent != this)
                throw new InvalidOperationException("자식 뼈대가 이미 다른 부모를 가지고 있습니다.");

            if (!_children.Contains(child))
            {
                _children.Add(child);
                child.Parent = this;
            }
        }

        /// <summary>
        /// 자식 뼈대를 제거한다
        /// </summary>
        /// <param name="child">제거할 자식 뼈대</param>
        /// <returns>성공적으로 제거되었으면 true, 그렇지 않으면 false</returns>
        public bool RemoveChild(Bone child)
        {
            if (child == null) return false;

            if (_children.Remove(child))
            {
                child.Parent = null;
                return true;
            }
            return false;
        }

        /// <summary>
        /// 이 뼈대의 로컬 변환을 정하고 캐릭터 공간 변환을 아래 뼈대까지 다시 계산한다
        /// - 관절 제약이 켜져 있으면 먼저 적용한다 (`finalLocalTransform` 이 제약 결과로 바뀐다)
        /// ! 이 뼈대 아래 전체를 다시 계산하므로 IK 에서 여러 번 부르면 비용이 커진다
        /// </summary>
        /// <param name="finalLocalTransform">새 로컬 변환</param>
        /// <param name="animator">결과를 쓸 애니메이터</param>
        /// <param name="isSelfIncluded">자신도 다시 계산할지 여부 (false 이면 자식들만)</param>
        public void UpdateBone(ref Matrix4x4f finalLocalTransform, Animator animator, bool isSelfIncluded = true)
        {
            // ★ 제약 적용 ★
            if (HasConstraint && JointConstraint.Enabled)
            {
                finalLocalTransform = JointConstraint.ApplyConstraint(finalLocalTransform);
            }

            // 본에 적용
            _boneMatrixSet.LocalTransform = finalLocalTransform;

            UpdateAnimatorTransforms(animator, isSelfIncluded);
        }

        /// <summary>
        /// 이미 정해 둔 로컬 변환(`BoneMatrixSet.LocalTransform`)으로 캐릭터 공간 변환과 스키닝 행렬을 다시 계산한다
        /// - 이 뼈대 아래를 너비 우선(BFS) 순서로 모두 계산한다
        /// - 아래 뼈대들의 로컬 변환만 바꾸고 이 함수를 한 번 부르면 된다 (손가락 접기처럼 여러 뼈대를 한꺼번에 바꿀 때)
        /// ! 애니메이터가 포즈를 만든 뒤에 불러야 한다. 다음 갱신에서는 모션이 포즈를 다시 만든다
        /// </summary>
        /// <param name="animator">결과를 쓸 애니메이터</param>
        /// <param name="isSelfIncluded">현재 뼈대부터 업데이트할지 여부 (true: 자신 포함, false: 자식들만)</param>
        public void UpdateAnimatorTransforms(Animator animator, bool isSelfIncluded = true)
        {
            foreach (Bone bone in GetCachedBFSList(isSelfIncluded))
            {
                int index = bone.Index;

                // 부모와 자신의 본 변환 행렬을 가져온다
                _parentRootTransform = animator.GetRootTransform(bone.Parent);
                _rootTransform = animator.GetRootTransform(bone);

                // 자신의 본 변환 행렬을 계산한다
                if (bone.Parent == null)
                {
                    animator.SetRootTransform(index, Matrix4x4f.Identity);
                }
                else
                {
                    animator.SetRootTransform(index, _parentRootTransform * bone.BoneMatrixSet.LocalTransform);
                }

                // 자신의 애니메이션 변환 행렬을 계산한다
                _rootTransform = animator.GetRootTransform(bone);
                animator.SetAnimatedTransform(index, _rootTransform * bone.BoneMatrixSet.InverseBindPoseTransform);
            }
        }


    }
}