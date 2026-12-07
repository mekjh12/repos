using OpenGL;
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Physics.Mathematics
{
    /// <summary>
    /// 물리 엔진 전용 축 정렬 바운딩 박스(AABB) 구조체.<br/>
    /// - 값 형식이므로 생성·갱신할 때 힙 할당이 없다.<br/>
    /// - 강체 모양별 해석식(From*)으로 회전한 물체의 AABB를 꼭짓점 배열 없이 바로 구한다.<br/>
    /// - 변환행렬은 회전과 이동만 있다고 가정한다(스케일 없음). 인덱스는 [열, 행]이다.
    /// </summary>
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct Aabb
    {
        public Vertex3f Min;   // 최소 꼭짓점
        public Vertex3f Max;   // 최대 꼭짓점

        /// <summary>
        /// 중심점
        /// </summary>
        public Vertex3f Center => new Vertex3f(
            (Min.x + Max.x) * 0.5f,
            (Min.y + Max.y) * 0.5f,
            (Min.z + Max.z) * 0.5f);

        /// <summary>
        /// 크기 (Max - Min)
        /// </summary>
        public Vertex3f Size => new Vertex3f(Max.x - Min.x, Max.y - Min.y, Max.z - Min.z);

        /// <summary>
        /// 반 크기
        /// </summary>
        public Vertex3f HalfSize => new Vertex3f(
            (Max.x - Min.x) * 0.5f,
            (Max.y - Min.y) * 0.5f,
            (Max.z - Min.z) * 0.5f);

        /// <summary>
        /// 모든 축에서 Min이 Max 이하인지 여부
        /// </summary>
        public bool IsValid => Min.x <= Max.x && Min.y <= Max.y && Min.z <= Max.z;

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="min">최소 꼭짓점</param>
        /// <param name="max">최대 꼭짓점</param>
        public Aabb(Vertex3f min, Vertex3f max)
        {
            Min = min;
            Max = max;
        }

        /// <summary>
        /// 점이 상자 안(경계 포함)에 있는지 반환한다.
        /// </summary>
        public bool Contains(Vertex3f point)
        {
            return point.x >= Min.x && point.x <= Max.x &&
                   point.y >= Min.y && point.y <= Max.y &&
                   point.z >= Min.z && point.z <= Max.z;
        }

        /// <summary>
        /// 점을 포함하도록 상자를 제자리에서 넓힌다.
        /// </summary>
        public void Expand(Vertex3f point)
        {
            if (point.x < Min.x) Min.x = point.x;
            if (point.y < Min.y) Min.y = point.y;
            if (point.z < Min.z) Min.z = point.z;
            if (point.x > Max.x) Max.x = point.x;
            if (point.y > Max.y) Max.y = point.y;
            if (point.z > Max.z) Max.z = point.z;
        }

        /// <summary>
        /// Geometry.AABB(클래스)로 변환한다. 힙 할당이 생기므로 디버그 렌더링 등 경계에서만 쓴다.
        /// </summary>
        public Geometry.AABB ToGeometryAABB()
        {
            return new Geometry.AABB(Min, Max);
        }

        /// <summary>
        /// 텍스트로 출력한다.
        /// </summary>
        public override string ToString()
        {
            return $"[({Min.x:F3}, {Min.y:F3}, {Min.z:F3}) - ({Max.x:F3}, {Max.y:F3}, {Max.z:F3})]";
        }

        /// <summary>
        /// 두 상자가 겹치는지(경계 접촉 포함) 반환한다. 비교 6번, 할당 없음.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool Overlaps(in Aabb a, in Aabb b)
        {
            return a.Min.x <= b.Max.x && a.Max.x >= b.Min.x &&
                   a.Min.y <= b.Max.y && a.Max.y >= b.Min.y &&
                   a.Min.z <= b.Max.z && a.Max.z >= b.Min.z;
        }

        /// <summary>
        /// 두 상자를 모두 감싸는 상자를 반환한다.
        /// </summary>
        public static Aabb Union(in Aabb a, in Aabb b)
        {
            return new Aabb(
                new Vertex3f(Math.Min(a.Min.x, b.Min.x), Math.Min(a.Min.y, b.Min.y), Math.Min(a.Min.z, b.Min.z)),
                new Vertex3f(Math.Max(a.Max.x, b.Max.x), Math.Max(a.Max.y, b.Max.y), Math.Max(a.Max.z, b.Max.z)));
        }

        /// <summary>
        /// 중심과 반 크기로 상자를 만든다.
        /// </summary>
        public static Aabb FromCenterHalfSize(Vertex3f center, Vertex3f halfSize)
        {
            return new Aabb(
                new Vertex3f(center.x - halfSize.x, center.y - halfSize.y, center.z - halfSize.z),
                new Vertex3f(center.x + halfSize.x, center.y + halfSize.y, center.z + halfSize.z));
        }

        /// <summary>
        /// 구의 AABB. 회전과 무관하다.
        /// </summary>
        /// <param name="center">구의 중심</param>
        /// <param name="radius">반지름</param>
        public static Aabb FromSphere(Vertex3f center, float radius)
        {
            return FromCenterHalfSize(center, new Vertex3f(radius, radius, radius));
        }

        /// <summary>
        /// 회전한 직육면체의 AABB. 월드 반폭_i = Σ_j |R_ij|·halfSize_j
        /// </summary>
        /// <param name="transform">월드 변환행렬(회전 + 이동)</param>
        /// <param name="halfSize">로컬 반 크기</param>
        public static Aabb FromBox(Matrix4x4f transform, Vertex3f halfSize)
        {
            Vertex3f extent = new Vertex3f(
                Math.Abs(transform[0, 0]) * halfSize.x + Math.Abs(transform[1, 0]) * halfSize.y + Math.Abs(transform[2, 0]) * halfSize.z,
                Math.Abs(transform[0, 1]) * halfSize.x + Math.Abs(transform[1, 1]) * halfSize.y + Math.Abs(transform[2, 1]) * halfSize.z,
                Math.Abs(transform[0, 2]) * halfSize.x + Math.Abs(transform[1, 2]) * halfSize.y + Math.Abs(transform[2, 2]) * halfSize.z);

            return FromCenterHalfSize(Translation(ref transform), extent);
        }

        /// <summary>
        /// 회전한 원기둥(축 = 로컬 Z)의 정확한 AABB.<br/>
        /// 월드 반폭_i = |a_i|·halfHeight + radius·√(1 − a_i²), a = 월드 축
        /// </summary>
        /// <param name="transform">월드 변환행렬(회전 + 이동), 원점은 원기둥 중심</param>
        /// <param name="radius">반지름</param>
        /// <param name="halfHeight">반 높이</param>
        public static Aabb FromCylinder(Matrix4x4f transform, float radius, float halfHeight)
        {
            Vertex3f axis = AxisZ(ref transform);
            Vertex3f extent = new Vertex3f(
                Math.Abs(axis.x) * halfHeight + DiskExtent(radius, axis.x),
                Math.Abs(axis.y) * halfHeight + DiskExtent(radius, axis.y),
                Math.Abs(axis.z) * halfHeight + DiskExtent(radius, axis.z));

            return FromCenterHalfSize(Translation(ref transform), extent);
        }

        /// <summary>
        /// 회전한 원뿔(축 = 로컬 Z)의 정확한 AABB. 꼭짓점과 밑면 원판을 함께 감싼다.<br/>
        /// 원뿔의 기준점을 무게중심으로 바꿔도 baseZ, apexZ만 바꾸면 된다.
        /// </summary>
        /// <param name="transform">월드 변환행렬(회전 + 이동)</param>
        /// <param name="radius">밑면 반지름</param>
        /// <param name="baseZ">로컬 밑면 중심의 z (기하 중심 기준 −h/2, 무게중심 기준 −h/4)</param>
        /// <param name="apexZ">로컬 꼭짓점의 z (기하 중심 기준 +h/2, 무게중심 기준 +3h/4)</param>
        public static Aabb FromCone(Matrix4x4f transform, float radius, float baseZ, float apexZ)
        {
            Vertex3f axis = AxisZ(ref transform);
            Vertex3f origin = Translation(ref transform);

            Vertex3f baseCenter = new Vertex3f(origin.x + axis.x * baseZ, origin.y + axis.y * baseZ, origin.z + axis.z * baseZ);
            Vertex3f apex = new Vertex3f(origin.x + axis.x * apexZ, origin.y + axis.y * apexZ, origin.z + axis.z * apexZ);

            Aabb box = FromCenterHalfSize(baseCenter, new Vertex3f(
                DiskExtent(radius, axis.x),
                DiskExtent(radius, axis.y),
                DiskExtent(radius, axis.z)));
            box.Expand(apex);
            return box;
        }

        /// <summary>
        /// 변환행렬의 이동 성분(4열)
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vertex3f Translation(ref Matrix4x4f transform)
        {
            return new Vertex3f(transform[3, 0], transform[3, 1], transform[3, 2]);
        }

        /// <summary>
        /// 변환행렬의 로컬 Z축의 월드 방향(3열)
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vertex3f AxisZ(ref Matrix4x4f transform)
        {
            return new Vertex3f(transform[2, 0], transform[2, 1], transform[2, 2]);
        }

        /// <summary>
        /// 축 성분이 axisComponent인 원판(반지름 radius)이 해당 월드 축으로 차지하는 반폭
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static float DiskExtent(float radius, float axisComponent)
        {
            float s = 1.0f - axisComponent * axisComponent;
            return s > 0.0f ? radius * (float)Math.Sqrt(s) : 0.0f;
        }
    }
}