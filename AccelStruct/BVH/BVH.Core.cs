//------------------------------------------------------------------------------
//
// 설명:
//    Bounding Volume Hierarchy (BVH) 동적 트리 구조를 구현합니다.
//    AABB3f 구조체 사용으로 메모리 효율 및 성능 최적화
//    이 구현의 주요 아이디어(Branch and Bound 기반 삽입/최적화)는
//    Box2D 물리 엔진의 개발자인 에린 카토(Erin Catto)의 연구를 기반으로 합니다.
//    오클루전 컬링, 충돌 광역 탐색 등 공간 질의(Spatial Query)에 사용됩니다.
//
//------------------------------------------------------------------------------
//
// == 주요 참고 자료 (Primary Reference) ==
//
//    저자:    Erin Catto (에린 카토)
//    제목:    "Dynamic Bounding Volume Hierarchies" (동적 경계 볼륨 계층 구조)
//    발표:    Game Developers Conference (GDC) 2019
//    영상/자료: https://www.gdcvault.com/play/1026481/Dynamic-Bounding-Volume-Hierarchies
//
// == 코드 구현 참고 (C++ 원본) ==
//
//    프로젝트: Box2D (b2_dynamic_tree.cpp 파일 참고)
//    URL:     https://github.com/erincatto/box2d
//
//------------------------------------------------------------------------------

using Common;
using System;
using System.Collections.Generic;

namespace AccelStruct
{
    /// <summary>
    /// Bounding Volume Hierarchy 트리 구조 (AABB3f 구조체 사용)
    /// Node를 이용하여 메모리 효율과 성능 최적화
    /// 삽입/삭제/최적화는 이 파일, 순회/컬링 질의는 BVH.cs
    /// </summary>
    public partial class BVH
    {
        private const string STRING_NODE_ISNOT_LEAF = "현재 선택한 노드 ({0})는 leaf가 아닙니다.";   // 잎이 아닌 노드를 제거할 때 메시지
        private const int DEFAULT_VISIBLE_CAPACITY = 1000;      // 가시 AABB 배열의 기본 크기
        private const float DEPTH_PENALTY_WEIGHT = 0.1f;        // BALANCED 삽입에서 깊이 1당 비용 가중치
        private const float CONVERGE_THRESHOLD = 0.01f;         // 반복 최적화의 수렴 판정 임계치

        /// <summary>
        /// 삽입 위치 탐색 알고리즘
        /// </summary>
        public enum INSERT_ALGORITHM_METHOD
        {
            GLOBAL_SEARCH,
            BRANCH_AND_BOUND,
            BRANCH_AND_BOUND_BALANCED
        }

        Node _root;                       // 루트 노드
        Node _recentNode;                 // 최근에 삽입된 노드
        uint _countLeafByBB;                // 삽입된 잎노드의 개수 (검사용으로만 사용)

        int _linkLeafCount;                 // 링크된 잎 노드 카운터
        int _finalLeafCount;                // 최종(배열에 담긴) 잎 노드 카운터
        int _recentTravNodeCount;           // 최근 순회한 노드 카운터

        AABB3f[] _visibleAABBs;             // 컬링을 통과한 AABB 배열
        Queue<Node> _queue;               // 순회용 재사용 큐 (GC 방지)

        /// <summary>
        /// 링크된 잎 노드 카운터
        /// </summary>
        public int LinkLeafCount => _linkLeafCount;

        /// <summary>
        /// 최종(배열에 담긴) 잎 노드 카운터
        /// </summary>
        public int FinalLeafCount => _finalLeafCount;

        /// <summary>
        /// 최근 순회한 노드 개수
        /// </summary>
        public int RecentTravNodeCount => _recentTravNodeCount;

        /// <summary>
        /// 최근에 삽입된 노드
        /// </summary>
        public Node RecentNode => _recentNode;

        /// <summary>
        /// 루트 노드
        /// </summary>
        public Node Root
        {
            get => _root;
            set => _root = value;
        }

        /// <summary>
        /// 트리가 비어있는지 여부
        /// </summary>
        public bool IsEmpty => (_root == null);

        /// <summary>
        /// 컬링을 통과한 AABB 배열
        /// </summary>
        public ref AABB3f[] VisibleAABBs => ref _visibleAABBs;

        /// <summary>
        /// [순회비용 발생] 노드의 전체 개수를 반환한다.
        /// <code>
        /// 전체 트리를 순회하여 노드의 개수를 센다.
        /// N이 leaf의 개수이면, 노드의 전체 수는 2N-1이다.
        /// </code>
        /// </summary>
        public uint TotalNodeCount
        {
            get
            {
                if (IsEmpty) return 0;

                uint count = 0;
                Queue<Node> queue = new Queue<Node>();
                queue.Enqueue(_root);
                while (queue.Count > 0)
                {
                    Node node = queue.Dequeue();
                    count++;
                    if (node.Child1 != null) queue.Enqueue(node.Child1);
                    if (node.Child2 != null) queue.Enqueue(node.Child2);
                }
                return count;
            }
        }

        /// <summary>
        /// [순회비용 발생] 트리의 최대 깊이를 반환한다. 각 노드의 Depth도 함께 갱신한다.
        /// </summary>
        public int MaxDepth
        {
            get
            {
                if (IsEmpty) return 0;

                uint maxDepth = 0;
                Queue<Node> queue = new Queue<Node>();
                queue.Enqueue(_root);
                while (queue.Count > 0)
                {
                    Node node = queue.Dequeue();
                    node.Depth = node.IsRoot ? 0u : node.Parent.Depth + 1u;
                    if (node.Depth > maxDepth) maxDepth = node.Depth;
                    if (node.Child1 != null) queue.Enqueue(node.Child1);
                    if (node.Child2 != null) queue.Enqueue(node.Child2);
                }
                return (int)maxDepth;
            }
        }

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="capacity">컬링 결과를 담을 AABB 배열의 크기</param>
        public BVH(int capacity = DEFAULT_VISIBLE_CAPACITY)
        {
            _visibleAABBs = new AABB3f[capacity];
            _queue = new Queue<Node>();
        }

        /// <summary>
        /// 노드를 재삽입한다. 새 노드가 만들어지며 UserData는 유지된다.
        /// </summary>
        public Node ReInsert(Node node, INSERT_ALGORITHM_METHOD mode = INSERT_ALGORITHM_METHOD.BRANCH_AND_BOUND)
        {
            AABB3f box = node.AABB;
            object userData = node.UserData;

            RemoveLeaf(node);

            Node inserted = InsertLeaf(in box, mode);
            inserted.UserData = userData;
            return inserted;
        }

        /// <summary>
        /// 삽입 알고리즘에 따라 AABB를 트리에 삽입한다. 기본 알고리즘은 Branch And Bound.
        /// 반환된 노드의 UserData에 연결할 객체를 넣는다.
        /// </summary>
        public Node InsertLeaf(in AABB3f box, INSERT_ALGORITHM_METHOD mode = INSERT_ALGORITHM_METHOD.BRANCH_AND_BOUND)
        {
            Node insertNode = new Node(in box, useEnhanceBox: true);

            // Stage 0: 트리가 비어있으면 루트로 설정
            if (IsEmpty)
            {
                _root = insertNode;
                _countLeafByBB++;
                _recentNode = insertNode;
                return insertNode;
            }

            // Stage 1: 최적의 형제 노드 찾기
            Node bestSibling;
            if (mode == INSERT_ALGORITHM_METHOD.GLOBAL_SEARCH)
            {
                bestSibling = PickBestGlobalSearch(in box);
            }
            else if (mode == INSERT_ALGORITHM_METHOD.BRANCH_AND_BOUND)
            {
                bestSibling = PickBestBranchAndBound(in box);
            }
            else
            {
                bestSibling = PickBestBranchAndBoundBalanced(in box);
            }

            // Stage 2: 새로운 부모 생성
            Node newParent;
            if (bestSibling.IsRoot)
            {
                // [변경 전] root(b)
                // [변경 후] root(n) -- (b, i)
                newParent = Union(bestSibling, insertNode);
                _root = newParent;
            }
            else
            {
                // [변경 전] o -- b
                // [변경 후] o -- n -- (b, i)
                Node oldParent = bestSibling.Parent;
                newParent = Union(bestSibling, insertNode);
                oldParent.ReplaceChild(bestSibling, newParent);
            }

            // Stage 3: 트리를 거슬러 올라가며 AABB 재계산 (필요시 RotateNode(tourNode) 적용)
            Node tourNode = newParent;
            while (tourNode != null)
            {
                tourNode.Refit(in box);
                tourNode = tourNode.Parent;
            }

            _countLeafByBB++;
            _recentNode = insertNode;

            return insertNode;
        }

        /// <summary>
        /// 잎 노드를 제거한다. 내부 노드는 제거할 수 없다.
        /// </summary>
        public bool RemoveLeaf(Node node)
        {
            if (node == null) return false;

            if (!node.IsLeaf)
            {
                Console.WriteLine(string.Format(STRING_NODE_ISNOT_LEAF, node.Guid));
                return false;
            }

            if (node.IsRoot)
            {
                NodeGuid.ReleaseGuid(_root.Guid);
                _root = null;
            }
            else
            {
                Node parent = node.Parent;
                Node restNode = (parent.Child1 == node) ? parent.Child2 : parent.Child1;

                NodeGuid.ReleaseGuid(parent.Guid);
                NodeGuid.ReleaseGuid(node.Guid);

                if (parent.IsRoot)
                {
                    _root = restNode;
                    restNode.Parent = null;
                }
                else
                {
                    Node grandParent = parent.Parent;
                    if (grandParent.Child1 == parent) grandParent.Child1 = restNode;
                    if (grandParent.Child2 == parent) grandParent.Child2 = restNode;
                    restNode.Parent = grandParent;
                }
            }

            if (_countLeafByBB > 0) _countLeafByBB--;
            return true;
        }

        /// <summary>
        /// 노드의 guid를 이용하여 노드를 찾는다.
        /// </summary>
        public Node FindNode(uint guid)
        {
            if (IsEmpty) return null;

            _queue.Clear();
            _queue.Enqueue(_root);
            while (_queue.Count > 0)
            {
                Node node = _queue.Dequeue();

                if (node.Guid == guid) return node;

                if (node.Child1 != null) _queue.Enqueue(node.Child1);
                if (node.Child2 != null) _queue.Enqueue(node.Child2);
            }

            return null;
        }

        /// <summary>
        /// 불균형 지수 계산 (0에 가까울수록 균형)
        /// </summary>
        public float GetImbalanceFactor()
        {
            if (IsEmpty) return 0.0f;

            int maxDepth = MaxDepth;
            int leafCount = (int)_countLeafByBB;
            float idealDepth = (float)Math.Log(leafCount, 2);

            return (maxDepth - idealDepth) / Math.Max(idealDepth, 1.0f);
        }

        /// <summary>
        /// 반복적으로 회전 최적화 (수렴할 때까지)
        /// </summary>
        public void OptimizeTreeIterative(int maxIterations = 10)
        {
            if (IsEmpty) return;

            float prevImbalance = GetImbalanceFactor();

            for (int iter = 0; iter < maxIterations; iter++)
            {
                int rotationCount = OptimizeTree();

                float currentImbalance = GetImbalanceFactor();
                float improvement = prevImbalance - currentImbalance;

                Console.WriteLine($"[BVH] 반복 {iter + 1}: Imbalance={currentImbalance:F3}, " +
                                  $"Improvement={improvement:F3}, MaxDepth={MaxDepth}, Rotation={rotationCount}");

                // 개선이 미미하면 중단
                if (improvement < CONVERGE_THRESHOLD)
                {
                    Console.WriteLine($"[BVH] 수렴 완료 (반복 {iter + 1}회)");
                    break;
                }

                prevImbalance = currentImbalance;
            }
        }

        /// <summary>
        /// 전체 트리를 순회하며 회전 최적화하고, 회전한 횟수를 반환한다.
        /// </summary>
        public int OptimizeTree()
        {
            if (IsEmpty) return 0;

            int rotationCount = 0;

            _queue.Clear();
            _queue.Enqueue(_root);
            while (_queue.Count > 0)
            {
                Node node = _queue.Dequeue();
                if (node.IsLeaf) continue;

                if (RotateNode(node)) rotationCount++;

                if (node.Child1 != null) _queue.Enqueue(node.Child1);
                if (node.Child2 != null) _queue.Enqueue(node.Child2);
            }

            return rotationCount;
        }

        /// <summary>
        /// 지정한 노드부터 하위 트리를 최적화 (회전 적용)
        /// </summary>
        public void Optimize(Node node)
        {
            if (node == null) return;

            Console.WriteLine("* Optimize start!");

            _queue.Clear();
            _queue.Enqueue(node);
            while (_queue.Count > 0)
            {
                Node tourNode = _queue.Dequeue();

                RotateNode(tourNode);
                if (tourNode.Child1 != null) _queue.Enqueue(tourNode.Child1);
                if (tourNode.Child2 != null) _queue.Enqueue(tourNode.Child2);
            }

            Console.WriteLine("* Optimize finished!");
        }

        /// <summary>
        /// 트리의 전체 노드를 삭제한다. 링크를 해제하면 GC가 메모리를 정리한다.
        /// 주의: NodeGuid가 정적이므로 다른 BVH의 GUID도 함께 초기화된다.
        /// </summary>
        public void Clear()
        {
            _root = null;
            _recentNode = null;
            _countLeafByBB = 0;
            NodeGuid.Reset();
        }

        /// <summary>
        /// 트리의 구조를 콘솔에 출력한다.
        /// </summary>
        public void Print()
        {
            if (IsEmpty)
            {
                Console.WriteLine("BVH is empty.");
                return;
            }

            _queue.Clear();
            _queue.Enqueue(_root);
            while (_queue.Count > 0)
            {
                Node node = _queue.Dequeue();
                if (node == null) continue;

                if (node.ExistParent)
                {
                    node.Depth = node.Parent.Depth + 1;
                    node.Txt = node.Parent.Txt + $"->[{node.Depth}]" + node.Guid;
                }
                else
                {
                    node.Depth = 0;
                    node.Txt = $"[{node.Depth}]" + node.Guid;
                }

                if (node.IsLeaf)
                {
                    Console.WriteLine(node.Txt);
                }
                else
                {
                    if (node.Child1 != null) _queue.Enqueue(node.Child1);
                    if (node.Child2 != null) _queue.Enqueue(node.Child2);
                }
            }
        }

        /// <summary>
        /// 삽입할 자리에 드는 전체 비용을 반환한다.
        /// <code>
        /// 비용 = sum{부모의 변화량} + area(T ∪ L)
        /// L = 삽입하는 노드
        /// T = 삽입할 자리의 노드
        /// </code>
        /// </summary>
        private float Cost(Node targetNode, in AABB3f insertBox)
        {
            AABB3f unionBox = AABB3f.Union(in targetNode.AABB, in insertBox);
            float cost = unionBox.Area;

            Node tourNode = targetNode.Parent;
            while (tourNode != null)
            {
                AABB3f parentUnion = AABB3f.Union(in tourNode.AABB, in insertBox);
                cost += parentUnion.Area - tourNode.AABB.Area;
                tourNode = tourNode.Parent;
            }

            return cost;
        }

        /// <summary>
        /// SAH + 깊이 페널티를 고려한 비용 함수
        /// </summary>
        private float CostWithBalance(Node targetNode, in AABB3f insertBox)
        {
            float sahCost = Cost(targetNode, in insertBox);
            float depthPenalty = targetNode.Depth * DEPTH_PENALTY_WEIGHT;
            return sahCost * (1.0f + depthPenalty);
        }

        /// <summary>
        /// Best Global Search 알고리즘으로 최적의 삽입 위치를 찾는다.
        /// Branch and Bound보다 느리지만 전체 탐색한다.
        /// </summary>
        private Node PickBestGlobalSearch(in AABB3f insertBox)
        {
            Node bestSibling = _root;
            float bestCost = float.MaxValue;

            _queue.Clear();
            _queue.Enqueue(_root);
            while (_queue.Count > 0)
            {
                Node node = _queue.Dequeue();

                float cost = Cost(node, in insertBox);
                if (cost < bestCost)
                {
                    bestCost = cost;
                    bestSibling = node;
                }

                if (node.Child1 != null) _queue.Enqueue(node.Child1);
                if (node.Child2 != null) _queue.Enqueue(node.Child2);
            }

            return bestSibling;
        }

        /// <summary>
        /// Branch And Bound 알고리즘으로 최적의 삽입 위치를 찾는다.
        /// </summary>
        private Node PickBestBranchAndBound(in AABB3f insertBox)
        {
            Node bestSibling = _root;
            AABB3f rootUnion = AABB3f.Union(in bestSibling.AABB, in insertBox);
            float bestCost = rootUnion.Area + 1.0f;

            _queue.Clear();
            _queue.Enqueue(_root);

            // C_low < C_best 인 경우에만 하위 트리를 탐색
            while (_queue.Count > 0)
            {
                Node node = _queue.Dequeue();

                AABB3f currentUnion = AABB3f.Union(in node.AABB, in insertBox);
                float directedCost = currentUnion.Area;
                float prevInheritedCost = (node.Parent == null) ? 0.0f : node.Parent.InheritedCost;
                node.InheritedCost = prevInheritedCost + (directedCost - node.AABB.Area);
                float costLow = directedCost + prevInheritedCost;

                if (costLow < bestCost)
                {
                    bestSibling = node;
                    bestCost = costLow;

                    if (node.Child1 != null) _queue.Enqueue(node.Child1);
                    if (node.Child2 != null) _queue.Enqueue(node.Child2);
                }
            }

            return bestSibling;
        }

        /// <summary>
        /// 깊이 페널티를 반영한 Branch And Bound.
        /// Node.Depth는 삽입 시 유지되지 않으므로 탐색하면서 갱신한다.
        /// </summary>
        private Node PickBestBranchAndBoundBalanced(in AABB3f insertBox)
        {
            Node bestSibling = _root;
            float bestCost = float.MaxValue;

            _queue.Clear();
            _queue.Enqueue(_root);
            while (_queue.Count > 0)
            {
                Node node = _queue.Dequeue();

                node.Depth = node.IsRoot ? 0u : node.Parent.Depth + 1u;
                float cost = CostWithBalance(node, in insertBox);

                if (cost < bestCost)
                {
                    bestSibling = node;
                    bestCost = cost;

                    if (node.Child1 != null) _queue.Enqueue(node.Child1);
                    if (node.Child2 != null) _queue.Enqueue(node.Child2);
                }
            }

            return bestSibling;
        }

        /// <summary>
        /// SAH cost를 줄이기 위한 트리 재배치. 회전했으면 true.
        /// node의 자식, 형제의 자식 4개 후보와 삼촌을 맞바꿔 부모의 표면적이 줄면 회전한다.
        /// </summary>
        private bool RotateNode(Node node)
        {
            if (node.Parent == null) return false;
            if (node.IsLeaf) return false;

            Node brother = node.Brother;

            List<Node> candidates = new List<Node>(4);
            candidates.Add(node.Child1);
            candidates.Add(node.Child2);
            if (brother.HasChild1) candidates.Add(brother.Child1);
            if (brother.HasChild2) candidates.Add(brother.Child2);

            foreach (Node me in candidates)
            {
                Node parent = me.Parent;
                Node grandParent = me.GrandParent;
                Node anotherChild = me.Brother;
                Node uncle = parent.Brother;

                if (grandParent == null || anotherChild == null || uncle == null) continue;

                // 새 부모(anotherChild + uncle)의 표면적이 기존 부모보다 작으면 회전
                if (UnionArea(anotherChild, uncle) < parent.AABB.Area)
                {
                    grandParent.ReplaceChild(uncle, me);
                    uncle.Parent = parent;

                    if (parent.Child1 == anotherChild)
                    {
                        parent.Child2 = uncle;
                    }
                    else
                    {
                        parent.Child1 = uncle;
                    }

                    // 자식이 바뀐 부모의 AABB를 다시 계산한다 (누락 시 컬링 오류 발생)
                    parent.RefitFromChildren();

                    // 후보 목록이 더 이상 유효하지 않으므로 한 번만 회전한다.
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 두 노드의 AABB 합집합의 표면적을 반환한다.
        /// </summary>
        private static float UnionArea(Node A, Node B)
        {
            AABB3f unionBox = AABB3f.Union(in A.AABB, in B.AABB);
            return unionBox.Area;
        }

        /// <summary>
        /// 두 노드를 자식으로 갖는 합집합 부모 노드를 생성하여 반환한다.
        /// </summary>
        private static Node Union(Node A, Node B)
        {
            AABB3f unionBox = AABB3f.Union(in A.AABB, in B.AABB);
            Node C = new Node(in unionBox);
            C.Child1 = A;
            C.Child2 = B;
            A.Parent = C;
            B.Parent = C;
            return C;
        }
    }
}