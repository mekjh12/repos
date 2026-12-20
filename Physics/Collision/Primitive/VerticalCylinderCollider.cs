using FastMath;
using OpenGL;
using Physics.Collision;
using Physics.Mathematics;
using System;

namespace Physics
{
    /// <summary>
    /// 월드 (x, y) 사각형 안의 세운 원기둥을 채워 주는 질의. 나무 스트리머가 구현을 맡는다.
    /// - 한 원기둥은 float 다섯 개로 `x, y, 아래 z, 위 z, 반지름` 순서이다 (월드 좌표)
    /// </summary>
    /// <param name="minX">사각형 최소 x (월드)</param>
    /// <param name="minY">사각형 최소 y (월드)</param>
    /// <param name="maxX">사각형 최대 x (월드)</param>
    /// <param name="maxY">사각형 최대 y (월드)</param>
    /// <param name="output">채울 배열 (한 원기둥당 `VerticalCylinderCollider.STRIDE` 칸)</param>
    /// <returns>채운 원기둥 수</returns>
    public delegate int VerticalCylinderQuery(float minX, float minY, float maxX, float maxY, float[] output);

    /// <summary>
    /// # 세운 원기둥 콜라이더 (VerticalCylinderCollider)
    /// 나무처럼 땅에 박힌 세운 원기둥들과 동적 강체의 충돌. 강체로 등록하지 않고 질의 함수로 읽는다
    ///
    /// ## 동작 (`Collide`)
    /// 1. 강체의 AABB 사각형 안의 원기둥을 질의로 가져온다 (최대 `MAX_CYLINDERS` 개)
    /// 2. 원기둥마다 강체 종류에 맞는 방식으로 접촉을 하나 만든다
    /// 3. 접촉의 마찰·반발계수를 이 콜라이더의 값으로 덮어쓴다 (두 번째 강체는 null)
    ///
    /// ## 종류별 방식
    /// | 강체 | 방식 |
    /// |---|---|
    /// | 구 | 중심에서 원기둥까지 최근접점 (옆면, 위·아래 뚜껑) |
    /// | 캡슐 | 중심 선분에서 원기둥까지 최근접점을 구한 뒤 구와 같게 |
    /// | 상자, 원기둥, 원뿔 | 수평 방향 지지 함수로 옆면만 검사 |
    ///
    /// ## 속성 한눈에 보기
    /// | 이름 | 설명 |
    /// |---|---|
    /// | `Friction` | 나무 마찰계수. 기본 0.5 |
    /// | `Restitution` | 나무 반발계수. 기본 0.4 |
    ///
    /// ---
    /// > 접촉 법선은 나무(상대)에서 강체를 향한다. 상대 강체는 null 이다
    /// > `HasData` 는 항상 true 이다. 나무 데이터가 없는 곳은 "나무 없음" 이므로 강체를 멈추지 않는다
    /// ! 상자·원기둥·원뿔은 나무와 접촉을 하나만 만든다. 나무 옆에 누운 큰 물체의 회전은 정밀하지 않다
    /// ! 상자·원기둥·원뿔은 나무 윗면과의 접촉이 없다 (옆면만). 나무 꼭대기에 올라서려면 구나 캡슐이어야 한다
    /// TODO: 위 뚜껑 접촉이 필요한 큰 몸체는 접촉점을 여러 개로 늘린다
    /// </summary>
    public class VerticalCylinderCollider : IWorldStaticCollider
    {
        /// <summary>질의 배열에서 원기둥 하나가 차지하는 칸 수</summary>
        public const int STRIDE = 5;

        const int MAX_CYLINDERS = 48;           // 강체 하나가 한 번에 검사할 최대 원기둥 수
        const float MIN_LENGTH = 1.0e-6f;       // 이보다 짧으면 방향을 정할 수 없다고 본다
        const int SEGMENT_ITERATIONS = 24;      // 선분-원기둥 최근접점을 구하는 이분법 횟수

        readonly VerticalCylinderQuery _query;                       // 원기둥 질의
        readonly float[] _buffer = new float[MAX_CYLINDERS * STRIDE]; // 질의 결과 (재사용)

        /// <summary>나무 마찰계수 (강체의 물질과 섞지 않고 이 값을 쓴다)</summary>
        public float Friction { get; set; } = 0.5f;

        /// <summary>나무 반발계수 (강체의 물질과 섞지 않고 이 값을 쓴다)</summary>
        public float Restitution { get; set; } = 0.4f;

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="query">원기둥 질의 함수</param>
        public VerticalCylinderCollider(VerticalCylinderQuery query)
        {
            if (query == null) throw new ArgumentNullException(nameof(query));
            _query = query;
        }

        /// <summary>
        /// 항상 true. 나무 데이터가 없는 곳은 나무가 없는 곳으로 본다.
        /// </summary>
        public bool HasHeightData(Vertex3f position, Vertex3f worldOrigin)
        {
            return true;
        }

        /// <summary>
        /// 강체가 나무와 닿는 접촉을 버퍼에 추가한다.
        /// </summary>
        public uint Collide(RigidBody body, Vertex3f worldOrigin, ContactPoolBuffer buffer)
        {
            if (body == null || body.Primitive == null) return 0;
            if (buffer.Remaining == 0) return 0;

            // 바운딩 박스 안의 원기둥을 질의한다. 최대 MAX_CYLINDERS 개만 가져온다
            Aabb box = body.AABB;
            int count = _query(box.Min.x + worldOrigin.x, 
                box.Min.y + worldOrigin.y, 
                box.Max.x + worldOrigin.x, 
                box.Max.y + worldOrigin.y, _buffer);

            if (count > MAX_CYLINDERS) count = MAX_CYLINDERS;

            // 버퍼에 가져온 마다 순회하면서 충돌 테스트를 하여 접촉점을 만든다.
            uint added = 0;
            for (int i = 0; i < count && buffer.Remaining > 0; i++)
            {
                int k = i * STRIDE;

                // 버퍼에서 해당 나무의 충돌 원형의 정보를 가져온다.
                float cx = _buffer[k] - worldOrigin.x;
                float cy = _buffer[k + 1] - worldOrigin.y;
                float zMin = _buffer[k + 2] - worldOrigin.z;
                float zMax = _buffer[k + 3] - worldOrigin.z;
                float radius = _buffer[k + 4];

                if (box.Max.z < zMin || box.Min.z > zMax) continue;   // 높이가 겹치지 않는다

                Vertex3f normal;
                Vertex3f point;
                float penetration;
                if (!Test(body, box, cx, cy, zMin, zMax, radius, out normal, out point, out penetration)) continue;

                // 충돌이 되었으면 접촉을 만들어 버퍼에 넣는다.
                Contact contact = buffer.Acquire();
                if (contact == null) break;

                contact.ContactNormal = normal;
                contact.ContactPoint = point;
                contact.Penetration = penetration;
                contact.SetBodyData(body, null, Friction, Restitution);
                added++;
            }

            return added;
        }

        /// <summary>
        /// 강체 하나와 원기둥 하나의 충돌을 검사한다. 종류에 따라 방식을 고른다.
        /// </summary>
        private bool Test(RigidBody body, Aabb box, float cx, float cy, float zMin, float zMax, float radius,
            out Vertex3f normal, out Vertex3f point, out float penetration)
        {
            CollisionPrimitive primitive = body.Primitive;

            switch (primitive.Type)
            {
                case PrimitiveType.Sphere:
                    return PointVsCylinder(primitive.Position, ((CollisionSphere)primitive).Radius, cx, cy, zMin, zMax, radius, out normal, out point, out penetration);

                case PrimitiveType.Capsule:
                    {
                        CollisionCapsule capsule = (CollisionCapsule)primitive;
                        float s = SegmentParam(capsule.Position, capsule.Axis, capsule.HalfLength, cx, cy, zMin, zMax, radius);
                        return PointVsCylinder(capsule.Position + capsule.Axis * s, capsule.Radius, cx, cy, zMin, zMax, radius, out normal, out point, out penetration);
                    }

                default:
                    return ConvexVsSide(primitive, box, cx, cy, zMin, zMax, radius, out normal, out point, out penetration);
            }
        }

        /// <summary>
        /// 반지름이 있는 점(구)과 세운 원기둥의 충돌. 접촉은 원기둥 위의 가장 가까운 점이다.
        /// - 점이 원기둥 안이면 옆면, 위 뚜껑, 아래 뚜껑 중 가까운 쪽으로 밀어낸다
        /// </summary>
        private static bool PointVsCylinder(Vertex3f p, float sphereRadius, float cx, float cy, float zMin, float zMax, float radius,
            out Vertex3f normal, out Vertex3f point, out float penetration)
        {
            normal = Vertex3f.Zero;
            point = Vertex3f.Zero;
            penetration = 0.0f;

            float dx = p.x - cx;
            float dy = p.y - cy;
            float rho = (float)MathFast.Sqrt(dx * dx + dy * dy);

            // 원기둥 위에서 점에 가장 가까운 점
            float ratio = rho > radius ? radius / rho : 1.0f;
            Vertex3f closest = new Vertex3f(cx + dx * ratio, cy + dy * ratio, Clamp(p.z, zMin, zMax));

            Vertex3f diff = p - closest;
            float squared = diff.x * diff.x + diff.y * diff.y + diff.z * diff.z;

            if (squared > MIN_LENGTH * MIN_LENGTH)
            {
                float distance = (float)MathFast.Sqrt(squared);
                if (distance >= sphereRadius) return false;

                normal = diff * (1.0f / distance);
                point = closest;
                penetration = sphereRadius - distance;
                return true;
            }

            // 안쪽: 가장 가까운 면으로 민다.
            float toSide = radius - rho;
            float toTop = zMax - p.z;
            float toBottom = p.z - zMin;

            if (toSide <= toTop && toSide <= toBottom)
            {
                Vertex3f side = rho > MIN_LENGTH ? new Vertex3f(dx / rho, dy / rho, 0.0f) : new Vertex3f(1.0f, 0.0f, 0.0f);
                normal = side;
                point = new Vertex3f(cx + side.x * radius, cy + side.y * radius, p.z);
                penetration = sphereRadius + toSide;
            }
            else if (toTop <= toBottom)
            {
                normal = new Vertex3f(0.0f, 0.0f, 1.0f);
                point = new Vertex3f(p.x, p.y, zMax);
                penetration = sphereRadius + toTop;
            }
            else
            {
                normal = new Vertex3f(0.0f, 0.0f, -1.0f);
                point = new Vertex3f(p.x, p.y, zMin);
                penetration = sphereRadius + toBottom;
            }
            return true;
        }

        /// <summary>
        /// 선분(캡슐 중심선) 위에서 원기둥에 가장 가까운 점의 매개변수를 구한다.
        /// - 거리의 제곱은 s 에 대해 볼록하므로 기울기 (P - Q)·축 이 0 이 되는 곳을 이분법으로 찾는다
        /// </summary>
        private static float SegmentParam(Vertex3f center, Vertex3f axis, float halfLength, float cx, float cy, float zMin, float zMax, float radius)
        {
            float lo = -halfLength;
            float hi = halfLength;

            if (Slope(center, axis, lo, cx, cy, zMin, zMax, radius) >= 0.0f) return lo;
            if (Slope(center, axis, hi, cx, cy, zMin, zMax, radius) <= 0.0f) return hi;

            for (int i = 0; i < SEGMENT_ITERATIONS; i++)
            {
                float mid = (lo + hi) * 0.5f;
                if (Slope(center, axis, mid, cx, cy, zMin, zMax, radius) < 0.0f) lo = mid; else hi = mid;
            }
            return (lo + hi) * 0.5f;
        }

        /// <summary>
        /// 선분 위 s 지점에서 (원기둥까지 거리²)/2 의 기울기: (P - 원기둥 위 최근접점)·축
        /// </summary>
        private static float Slope(Vertex3f center, Vertex3f axis, float s, float cx, float cy, float zMin, float zMax, float radius)
        {
            float px = center.x + axis.x * s;
            float py = center.y + axis.y * s;
            float pz = center.z + axis.z * s;

            float dx = px - cx;
            float dy = py - cy;
            float rho = (float)MathFast.Sqrt(dx * dx + dy * dy);
            float ratio = rho > radius ? radius / rho : 1.0f;

            return (dx - dx * ratio) * axis.x + (dy - dy * ratio) * axis.y + (pz - Clamp(pz, zMin, zMax)) * axis.z;
        }

        /// <summary>
        /// 볼록한 강체(상자, 원기둥, 원뿔)와 원기둥 옆면의 충돌. 수평으로만 검사한다.
        /// 1. 법선 n = 나무 중심 -> 강체 중심의 수평 단위벡터
        /// 2. 강체가 -n 방향으로 뻗은 길이 = 지지 함수 (종류별)
        /// 3. 겹침 = 나무 반지름 + 지지 길이 - 중심 거리. 0 이하이면 닿지 않는다
        /// 4. 접촉점은 나무 옆면 위, 높이는 두 높이 구간이 겹친 곳의 가운데
        /// </summary>
        private static bool ConvexVsSide(CollisionPrimitive primitive, Aabb box, float cx, float cy, float zMin, float zMax, float radius,
            out Vertex3f normal, out Vertex3f point, out float penetration)
        {
            normal = Vertex3f.Zero;
            point = Vertex3f.Zero;
            penetration = 0.0f;

            Vertex3f c = primitive.Position;
            float dx = c.x - cx;
            float dy = c.y - cy;
            float distance = (float)MathFast.Sqrt(dx * dx + dy * dy);

            float nx = 1.0f;
            float ny = 0.0f;
            if (distance > MIN_LENGTH)
            {
                nx = dx / distance;
                ny = dy / distance;
            }

            float reach = Support(primitive, new Vertex3f(-nx, -ny, 0.0f));
            float depth = radius + reach - distance;
            if (depth <= 0.0f) return false;

            float zLow = Math.Max(zMin, box.Min.z);
            float zHigh = Math.Min(zMax, box.Max.z);

            normal = new Vertex3f(nx, ny, 0.0f);
            point = new Vertex3f(cx + nx * radius, cy + ny * radius, (zLow + zHigh) * 0.5f);
            penetration = depth;
            return true;
        }

        /// <summary>
        /// 강체 중심에서 주어진 방향(단위벡터)으로 가장 멀리 뻗은 길이. (지지 함수)
        /// </summary>
        private static float Support(CollisionPrimitive primitive, Vertex3f d)
        {
            switch (primitive.Type)
            {
                case PrimitiveType.Box:
                    {
                        CollisionBox b = (CollisionBox)primitive;
                        Vertex3f h = b.HalfSize;
                        return h.x * MathFast.Abs(d * b.AxisX) + h.y * MathFast.Abs(d * b.AxisY) + h.z * MathFast.Abs(d * b.AxisZ);
                    }
                case PrimitiveType.Cylinder:
                    {
                        CollisionCylinder y = (CollisionCylinder)primitive;
                        float a = d * y.Axis;
                        return y.HalfHeight * MathFast.Abs(a) + y.Radius * Perp(a);
                    }
                case PrimitiveType.Cone:
                    {
                        CollisionCone k = (CollisionCone)primitive;
                        float a = d * k.Axis;
                        float apex = k.ApexZ * a;
                        float rim = k.BaseZ * a + k.Radius * Perp(a);
                        return Math.Max(apex, rim);
                    }
                case PrimitiveType.Sphere:
                    return ((CollisionSphere)primitive).Radius;
                case PrimitiveType.Capsule:
                    {
                        CollisionCapsule m = (CollisionCapsule)primitive;
                        return m.HalfLength * MathFast.Abs(d * m.Axis) + m.Radius;
                    }
                default:
                    return 0.0f;
            }
        }

        /// <summary>
        /// 축과 방향의 내적 a 에서 sqrt(1 - a²) (방향의 축에 수직인 성분 크기)
        /// </summary>
        private static float Perp(float a)
        {
            float v = 1.0f - a * a;
            return v > 0.0f ? (float)MathFast.Sqrt(v) : 0.0f;
        }

        /// <summary>
        /// 값을 [min, max] 범위로 고정한다.
        /// </summary>
        private static float Clamp(float value, float min, float max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}