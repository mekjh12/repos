using Common;

namespace AccelStruct
{
    /// <summary>
    /// AABB의 가시성 판정기.
    /// BVH.CullingTest에 struct로 넘기면 델리게이트 호출과 박싱 없이 판정할 수 있다.
    /// </summary>
    public interface IAABBVisibility
    {
        /// <summary>
        /// AABB가 보이면 true
        /// </summary>
        bool IsVisible(in AABB3f aabb);
    }

    /// <summary>
    /// 뷰프러스텀 평면들을 이용한 가시성 판정기
    /// </summary>
    public struct FrustumVisibility : IAABBVisibility
    {
        Plane[] _planes;     // 뷰프러스텀의 안쪽을 향하는 평면들 (Polyhedron.Planes)

        /// <summary>
        /// 뷰프러스텀 평면들로 판정기 생성
        /// </summary>
        public FrustumVisibility(Plane[] planes)
        {
            _planes = planes;
        }

        /// <summary>
        /// AABB가 뷰프러스텀 안에 있으면 true.
        /// 각 평면(ax+by+cz+d=0, 안쪽이 양수)에 대해 법선 방향으로 가장 먼 꼭짓점(positive vertex)이
        /// 평면 뒤쪽에 있으면 AABB 전체가 밖에 있으므로 컬링한다.
        /// </summary>
        public bool IsVisible(in AABB3f aabb)
        {
            if (_planes == null) return true;

            for (int i = 0; i < _planes.Length; i++)
            {
                Plane plane = _planes[i];

                float px = (plane.X >= 0.0f) ? aabb.Max.x : aabb.Min.x;
                float py = (plane.Y >= 0.0f) ? aabb.Max.y : aabb.Min.y;
                float pz = (plane.Z >= 0.0f) ? aabb.Max.z : aabb.Min.z;

                if (plane.X * px + plane.Y * py + plane.Z * pz + plane.W < 0.0f) return false;
            }

            return true;
        }
    }
}