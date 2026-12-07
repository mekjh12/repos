using Common;
using OpenGL;
using System.Collections.Generic;

namespace AccelStruct
{
    /// <summary>
    /// BVH (Bounding Volume Hierarchy) 트리의 노드
    /// AABB3f 구조체 사용으로 메모리 효율 및 성능 최적화
    /// </summary>
    public class Node
    {
        int _guid;                      // 노드 고유 식별자
        Node _parent;                 // 부모 노드
        Node _child1;                 // 첫 번째 자식 노드
        Node _child2;                 // 두 번째 자식 노드
        bool _left = true;              // child1 연결 유무 (복사본 순회용 플래그)
        bool _right = true;             // child2 연결 유무 (복사본 순회용 플래그)

        AABB3f _aabb;                   // 노드의 AABB (구조체 값 보관)
        AABB3f _enhanceBox;             // margin을 더한 확장 AABB
        bool _useEnhanceBox;            // EnhanceBox 사용 여부

        List<Node> _lowerNodeList;    // 하위 노드 목록 (사용자 확장용)

        float _inheritedCost;           // 루트에서 현재 노드까지의 SAH 누적 변화량
        string _txt;                    // 디버깅용 경로 문자열
        uint _depth;                    // 루트로부터의 깊이
        object _userData;               // 사용자 연결 객체 (Entity 등)

        /// <summary>
        /// 원본 링크를 손상하지 않기 위한 왼쪽(child1) 연결 유무
        /// </summary>
        public bool Left
        {
            get => _left;
            set => _left = value;
        }

        /// <summary>
        /// 원본 링크를 손상하지 않기 위한 오른쪽(child2) 연결 유무
        /// </summary>
        public bool Right
        {
            get => _right;
            set => _right = value;
        }

        /// <summary>
        /// 하위 노드 목록 (사용자 확장용)
        /// </summary>
        public List<Node> LowerNodeList
        {
            get => _lowerNodeList;
            set => _lowerNodeList = value;
        }

        /// <summary>
        /// 하위 노드 목록의 존재 유무
        /// </summary>
        public bool HasLowerNodeList => _lowerNodeList != null;

        /// <summary>
        /// 디버깅용 경로 문자열
        /// </summary>
        public string Txt
        {
            get => _txt;
            set => _txt = value;
        }

        /// <summary>
        /// 루트로부터의 깊이
        /// </summary>
        public uint Depth
        {
            get => _depth;
            set => _depth = value;
        }

        /// <summary>
        /// 노드에 연결할 사용자 객체 (Entity, OccluderEntity 등).
        /// AccelStruct는 이 객체의 타입을 알지 못하며, 사용하는 쪽에서 캐스팅한다.
        /// </summary>
        public object UserData
        {
            get => _userData;
            set => _userData = value;
        }

        /// <summary>
        /// 부모 노드의 존재 유무
        /// </summary>
        public bool ExistParent => _parent != null;

        /// <summary>
        /// 노드 고유 식별자
        /// </summary>
        public int Guid => _guid;

        /// <summary>
        /// AABB의 Min, Max를 문자열로 반환
        /// </summary>
        public string Value => $"{_aabb.Min} {_aabb.Max}";

        /// <summary>
        /// child1의 GUID (없으면 -1)
        /// </summary>
        public int Child1_GUID => (_child1 == null) ? -1 : _child1.Guid;

        /// <summary>
        /// child2의 GUID (없으면 -1)
        /// </summary>
        public int Child2_GUID => (_child2 == null) ? -1 : _child2.Guid;

        /// <summary>
        /// 루트노드에서 현재 노드까지의 ∑{△SA(P_i)}
        /// </summary>
        public float InheritedCost
        {
            get => _inheritedCost;
            set => _inheritedCost = value;
        }

        /// <summary>
        /// AABB 구조체 (읽기 전용 참조 반환)
        /// </summary>
        public ref readonly AABB3f AABB => ref _aabb;

        /// <summary>
        /// EnhanceBox 구조체 (읽기 전용 참조 반환)
        /// </summary>
        public ref readonly AABB3f EnhanceBox => ref _enhanceBox;

        /// <summary>
        /// EnhanceBox 사용 여부
        /// </summary>
        public bool UseEnhanceBox => _useEnhanceBox;

        /// <summary>
        /// 루트 노드 여부
        /// </summary>
        public bool IsRoot => (_parent == null);

        /// <summary>
        /// 잎 노드 여부
        /// </summary>
        public bool IsLeaf => (_child1 == null && _child2 == null);

        /// <summary>
        /// 자식이 하나라도 있는지 여부
        /// </summary>
        public bool HasChild => (_child1 != null || _child2 != null);

        /// <summary>
        /// child1의 존재 유무
        /// </summary>
        public bool HasChild1 => (_child1 != null);

        /// <summary>
        /// child2의 존재 유무
        /// </summary>
        public bool HasChild2 => (_child2 != null);

        /// <summary>
        /// 첫 번째 자식 노드
        /// </summary>
        public Node Child1
        {
            get => _child1;
            set => _child1 = value;
        }

        /// <summary>
        /// 두 번째 자식 노드
        /// </summary>
        public Node Child2
        {
            get => _child2;
            set => _child2 = value;
        }

        /// <summary>
        /// 부모 노드
        /// </summary>
        public Node Parent
        {
            get => _parent;
            set => _parent = value;
        }

        /// <summary>
        /// 조부모 노드 (없으면 null)
        /// </summary>
        public Node GrandParent
        {
            get
            {
                if (_parent == null) return null;
                if (_parent.Parent == null) return null;
                return _parent.Parent;
            }
        }

        /// <summary>
        /// 형제 노드 (없으면 null)
        /// </summary>
        public Node Brother
        {
            get
            {
                if (_parent == null) return null;
                return (_parent.Child1 == this) ? _parent.Child2 : _parent.Child1;
            }
        }

        /// <summary>
        /// 삼촌 노드 = 부모의 형제 (없으면 null)
        /// </summary>
        public Node Uncle
        {
            get
            {
                if (_parent == null) return null;
                if (_parent.Parent == null) return null;
                return _parent.Brother;
            }
        }

        /// <summary>
        /// 부모에서 나의 노드 인덱스 (child1=0, child2=1, 없으면 -1)
        /// </summary>
        public int ChildIndex
        {
            get
            {
                if (_parent == null) return -1;
                if (_parent.Child1 == this) return 0;
                if (_parent.Child2 == this) return 1;
                return -1;
            }
        }

        /// <summary>
        /// 기본 생성자
        /// </summary>
        public Node()
        {
            _guid = NodeGuid.GetNewGuid();
            _depth = 0;
            _useEnhanceBox = false;
        }

        /// <summary>
        /// AABB3f로 노드 생성
        /// </summary>
        public Node(in AABB3f aabb, bool useEnhanceBox = false)
        {
            _guid = NodeGuid.GetNewGuid();
            _depth = 0;
            _aabb = aabb;
            _useEnhanceBox = useEnhanceBox;

            if (_useEnhanceBox)
            {
                RefitEnhanceBox();
            }
        }

        /// <summary>
        /// Min/Max 좌표로 노드 생성
        /// </summary>
        public Node(Vertex3f min, Vertex3f max, bool useEnhanceBox = false)
            : this(new AABB3f(min, max), useEnhanceBox)
        {
        }

        /// <summary>
        /// 현재 노드를 부모로부터 링크 해제
        /// </summary>
        public void UnLink()
        {
            if (ExistParent)
            {
                int childIndex = ChildIndex;
                if (childIndex == 0) Parent.Child1 = null;
                if (childIndex == 1) Parent.Child2 = null;
            }
        }

        /// <summary>
        /// 복사본 순회용 링크 해제 (원본 링크는 유지하고 Left/Right 플래그만 끈다)
        /// </summary>
        public void UnLinkBackCopy()
        {
            if (ExistParent)
            {
                int childIndex = ChildIndex;
                if (childIndex == 0) Parent.Left = false;
                if (childIndex == 1) Parent.Right = false;
            }
            else
            {
                // 최상위가 보이지 않는 경우
                Left = false;
                Right = false;
            }
        }

        /// <summary>
        /// 제거할 자식의 자리에 새 자식을 붙임
        /// </summary>
        public bool ReplaceChild(Node removeChild, Node attachNode)
        {
            if (_child1 == removeChild)
            {
                _child1 = attachNode;
                attachNode.Parent = this;
                return true;
            }

            if (_child2 == removeChild)
            {
                _child2 = attachNode;
                attachNode.Parent = this;
                return true;
            }
            return false;
        }

        /// <summary>
        /// AABB 설정 (구조체이므로 값 복사)
        /// </summary>
        public void SetAABB(in AABB3f aabb)
        {
            _aabb = aabb;

            if (_useEnhanceBox)
            {
                RefitEnhanceBox();
            }
        }

        /// <summary>
        /// AABB 수정 (ref로 직접 접근)
        /// </summary>
        public ref AABB3f GetAABBRef()
        {
            return ref _aabb;
        }

        /// <summary>
        /// 노드의 AABB와 삽입 AABB를 포함하도록 확장
        /// </summary>
        public void Refit(in AABB3f insertBox)
        {
            _aabb = AABB3f.Union(in _aabb, in insertBox);
        }

        /// <summary>
        /// 자식들의 AABB를 기반으로 현재 노드 AABB 재계산
        /// </summary>
        public void RefitFromChildren()
        {
            if (!HasChild) return;

            if (HasChild1 && HasChild2)
            {
                _aabb = AABB3f.Union(in _child1._aabb, in _child2._aabb);
            }
            else if (HasChild1)
            {
                _aabb = _child1._aabb;
            }
            else
            {
                _aabb = _child2._aabb;
            }
        }

        /// <summary>
        /// AABB보다 margin만큼 큰 EnhanceBox 조정
        /// </summary>
        public void RefitEnhanceBox(float margin = 5.0f)
        {
            if (!_useEnhanceBox) return;

            _enhanceBox = _aabb.Expand(margin);
        }

        /// <summary>
        /// AABB가 EnhanceBox 밖으로 나갔는지 확인
        /// </summary>
        public bool IsOutBoundToEnhanceBox()
        {
            if (!_useEnhanceBox) return false;

            return _aabb.Min.x < _enhanceBox.Min.x ||
                   _aabb.Max.x > _enhanceBox.Max.x ||
                   _aabb.Min.y < _enhanceBox.Min.y ||
                   _aabb.Max.y > _enhanceBox.Max.y ||
                   _aabb.Min.z < _enhanceBox.Min.z ||
                   _aabb.Max.z > _enhanceBox.Max.z;
        }

        /// <summary>
        /// 노드 복사 (AABB, EnhanceBox, UserData만 복사하고 링크는 복사하지 않는다)
        /// </summary>
        public Node Clone()
        {
            Node copy = new Node();
            copy._aabb = _aabb;
            copy._enhanceBox = _enhanceBox;
            copy._useEnhanceBox = _useEnhanceBox;
            copy._userData = _userData;
            return copy;
        }

        /// <summary>
        /// 트리 구조 출력 (디버깅용)
        /// </summary>
        public void Print(string txt = "")
        {
            if (IsLeaf)
            {
                System.Console.WriteLine($"{txt}[{Guid}] Center: {_aabb.Center}");
            }
            else
            {
                _child1?.Print($"{txt}({Guid})↗");
                _child2?.Print($"{txt}({Guid})↘");
            }
        }

        /// <summary>
        /// 광선과 교차하는지 검사
        /// </summary>
        public bool IntersectsRay(Vertex3f rayOrigin, Vertex3f rayDirection, out float tMin, out float tMax)
        {
            return _aabb.IntersectsRay(rayOrigin, rayDirection, out tMin, out tMax);
        }

        /// <summary>
        /// 표면적 계산 (SAH - Surface Area Heuristic)
        /// </summary>
        public float GetSurfaceArea()
        {
            return _aabb.Area;
        }

        /// <summary>
        /// 부피 계산
        /// </summary>
        public float GetVolume()
        {
            return _aabb.GetVolume();
        }
    }

    /// <summary>
    /// 노드의 고유 식별자 관리 (정적, 모든 BVH가 공유)
    /// </summary>
    public static class NodeGuid
    {
        static int _guid;                   // 다음에 발급할 GUID
        static Stack<int> _guidStack;       // 반납된 GUID (재사용)

        static NodeGuid()
        {
            _guid = 0;
            _guidStack = new Stack<int>();
        }

        /// <summary>
        /// 새 GUID 발급 (반납된 GUID가 있으면 재사용)
        /// </summary>
        public static int GetNewGuid()
        {
            return (_guidStack.Count > 0) ? _guidStack.Pop() : _guid++;
        }

        /// <summary>
        /// GUID 반납
        /// </summary>
        public static void ReleaseGuid(int guid)
        {
            _guidStack.Push(guid);
        }

        /// <summary>
        /// 모든 GUID 초기화
        /// </summary>
        public static void Reset()
        {
            _guid = 0;
            _guidStack.Clear();
        }
    }
}