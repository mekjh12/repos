using Common;

namespace AccelStruct
{
    /// <summary>
    /// Bounding Volume Hierarchy 트리 구조 (AABB3f 구조체 사용)
    /// 순회, 컬링, 추출 등 질의 기능. 필드와 속성, 삽입/삭제는 BVH.Core.cs
    /// </summary>
    public partial class BVH
    {
        /// <summary>
        /// 판정기(IAABBVisibility)를 이용하여 트리를 컬링한다.
        /// <code>
        /// 보이지 않는 노드는 원본 링크를 손상하지 않고 Left/Right 플래그로만 끊는다.
        /// 컬링 후에는 ClearBackTreeNodeLink로 플래그를 초기화해야 한다.
        /// T가 struct이므로 델리게이트 호출과 박싱이 발생하지 않는다.
        /// </code>
        /// </summary>
        /// <param name="tester">가시성 판정기</param>
        /// <param name="isMineAABB">true이면 통과한 잎의 AABB를 VisibleAABBs에 담는다.</param>
        /// <param name="skipTestIfPartiallyCulled">true이면 자식 중 하나가 이미 끊긴 노드는 다시 판정하지 않고 하위만 순회한다. (뷰프러스텀 후 HiZ 컬링 용도)</param>
        public void CullingTest<T>(ref T tester, bool isMineAABB = false, bool skipTestIfPartiallyCulled = false)
            where T : struct, IAABBVisibility
        {
            _recentTravNodeCount = 0;
            _linkLeafCount = 0;
            _finalLeafCount = 0;

            if (IsEmpty) return;

            _queue.Clear();
            _queue.Enqueue(_root);

            while (_queue.Count > 0)
            {
                Node node = _queue.Dequeue();
                if (node == null) continue;

                // 이미 일부가 끊긴 노드는 판정을 생략하고 연결된 하위만 순회한다.
                if (skipTestIfPartiallyCulled && !(node.Left && node.Right))
                {
                    EnqueueLinkedChildren(node);
                    continue;
                }

                if (!tester.IsVisible(in node.AABB))
                {
                    node.UnLinkBackCopy();
                    continue;
                }

                _recentTravNodeCount++;

                if (node.IsLeaf)
                {
                    if (isMineAABB && _linkLeafCount < _visibleAABBs.Length)
                    {
                        _visibleAABBs[_linkLeafCount] = node.AABB;
                        _finalLeafCount++;
                    }
                    _linkLeafCount++;
                }

                EnqueueLinkedChildren(node);
            }
        }

        /// <summary>
        /// 시야절두체(View Frustum)를 사용하여 객체를 컬링한다.
        /// </summary>
        /// <param name="planes">뷰프러스텀의 안쪽을 향하는 평면들 (Polyhedron.Planes)</param>
        /// <param name="isMineAABB">true이면 통과한 잎의 AABB를 VisibleAABBs에 담는다.</param>
        public void CullingTestByViewFrustum(Plane[] planes, bool isMineAABB = false)
        {
            FrustumVisibility tester = new FrustumVisibility(planes);
            CullingTest(ref tester, isMineAABB);
        }

        /// <summary>
        /// 연결된 모든 잎의 AABB3f를 배열에 추출하고, 담은 개수를 반환한다.
        /// 배열이 부족하면 가능한 만큼만 담는다.
        /// </summary>
        public int ExtractAABB(ref AABB3f[] aabbs)
        {
            _linkLeafCount = 0;
            _recentTravNodeCount = 0;

            if (IsEmpty) return 0;

            _queue.Clear();
            _queue.Enqueue(_root);

            while (_queue.Count > 0)
            {
                Node node = _queue.Dequeue();
                if (node == null) continue;
                _recentTravNodeCount++;

                if (node.IsLeaf)
                {
                    if (_linkLeafCount < aabbs.Length)
                    {
                        aabbs[_linkLeafCount] = node.AABB;
                        _linkLeafCount++;
                    }
                }
                else
                {
                    EnqueueLinkedChildren(node);
                }
            }

            return _linkLeafCount;
        }

        /// <summary>
        /// 모든 노드의 Left/Right 플래그를 지정한 값으로 되돌린다.
        /// <code>
        /// 컬링 테스트는 원본을 손상하지 않기 위해 Left, Right 플래그로 연결 유무를 표시한다.
        /// 컬링 테스트 후에 이 플래그를 초기화해야 한다.
        /// </code>
        /// </summary>
        public void ClearBackTreeNodeLink(bool visible = true)
        {
            if (IsEmpty) return;

            _recentTravNodeCount = 0;

            _queue.Clear();
            _queue.Enqueue(_root);
            while (_queue.Count > 0)
            {
                Node node = _queue.Dequeue();

                node.Left = visible;
                node.Right = visible;
                _recentTravNodeCount++;

                if (node.Child1 != null) _queue.Enqueue(node.Child1);
                if (node.Child2 != null) _queue.Enqueue(node.Child2);
            }
        }

        /// <summary>
        /// 플래그로 연결된 자식만 큐에 넣는다.
        /// </summary>
        private void EnqueueLinkedChildren(Node node)
        {
            if (node.Left && node.Child1 != null) _queue.Enqueue(node.Child1);
            if (node.Right && node.Child2 != null) _queue.Enqueue(node.Child2);
        }
    }
}