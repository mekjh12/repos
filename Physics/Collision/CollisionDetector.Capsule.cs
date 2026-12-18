using FastMath;
using OpenGL;
using Physics.Collision;
using System;
using ZetaExt;

namespace Physics
{
    /// <summary>
    /// # 캡슐 충돌 함수 (CollisionDetector.Capsule)
    /// 캡슐과 구·평면·캡슐·상자의 충돌 검사. 캡슐은 항상 첫번째 강체(body[0])이다
    ///
    /// ## 함수
    /// | 함수 | 방식 |
    /// |---|---|
    /// | `CapsuleAndSphere` | 구 중심에서 중심 선분까지의 최근접점 하나 |
    /// | `CapsuleAndHalfPlane` | 양 끝 구를 각각 평면과 검사 (최대 2점) |
    /// | `CapsuleAndCapsule` | 선분-선분 최근접점. 평행하면 겹친 구간의 양 끝 (최대 2점) |
    /// | `CapsuleAndBox` | 상자 로컬 좌표에서 양 끝 구, 둘 다 닿지 않으면 선분-상자 최근접점 (최대 2점) |
    ///
    /// ---
    /// > 접촉 법선은 상대(body[1])에서 캡슐(body[0])을 향한다. 다른 충돌 함수와 같은 규약이다
    /// > 원기둥·원뿔과의 충돌은 연결 함수가 `Proxy` 상자로 `CapsuleAndBox` 를 부른다
    /// ! 평면은 반평면(앞쪽만 단단한 평면)으로만 다룬다. 양면 평면은 지원하지 않는다
    /// ! 캡슐이 상자 안으로 깊이 들어가면 가장 얕은 면으로 밀어낸다. 얇은 상자를 완전히 통과한 뒤의 복구는 하지 않는다
    /// TODO: 원기둥·원뿔 전용 캡슐 충돌 (지금은 외접 상자 근사)
    /// </summary>
    public partial class CollisionDetector
    {
        const float CAPSULE_PARALLEL = 0.9995f;   // 두 캡슐 축의 내적 절댓값이 이보다 크면 평행으로 보고 접촉을 두 점 만든다

        /// <summary>
        /// 캡슐과 구의 충돌을 검사한다. 접촉점은 하나이다.
        /// </summary>
        /// <param name="capsule">캡슐</param>
        /// <param name="sphere">구</param>
        /// <param name="buffer">접촉을 담을 버퍼</param>
        /// <returns>추가된 접촉 수</returns>
        public static uint CapsuleAndSphere(CollisionCapsule capsule, CollisionSphere sphere, ref ContactPoolBuffer buffer)
        {
            if (buffer.Remaining == 0) return 0;

            // 구의 중심에서 가장 가까운 중심 선분 위의 점을 구한다.
            Vertex3f axis = capsule.Axis;
            float s = CapsuleMath.ClosestParam(capsule.Position, axis, capsule.HalfLength, sphere.Position);
            Vertex3f onAxis = capsule.Position + axis * s;

            // 구에서 캡슐 쪽으로 향하는 벡터 (법선 방향)
            Vertex3f diff = onAxis - sphere.Position;
            float distance = diff.Magnitude();
            float total = capsule.Radius + sphere.Radius;
            if (distance >= total) return 0;

            Vertex3f normal = distance > MIN_LENGTH ? diff * (1.0f / distance) : Perpendicular(axis);

            // 접촉점은 두 표면점의 가운데이다.
            Vertex3f capsuleSurface = onAxis - normal * capsule.Radius;
            Vertex3f sphereSurface = sphere.Position + normal * sphere.Radius;
            Vertex3f point = (capsuleSurface + sphereSurface) * 0.5f;

            return AddContact(buffer, capsule.RigidBody, sphere.RigidBody, normal, point, total - distance) ? 1u : 0u;
        }

        /// <summary>
        /// 캡슐과 반평면의 충돌을 검사한다. 양 끝 구가 평면 뒤쪽으로 들어가면 각각 접촉을 만든다. (최대 2개)
        /// </summary>
        /// <param name="capsule">캡슐</param>
        /// <param name="plane">평면</param>
        /// <param name="buffer">접촉을 담을 버퍼</param>
        /// <returns>추가된 접촉 수</returns>
        public static uint CapsuleAndHalfPlane(CollisionCapsule capsule, CollisionPlane plane, ref ContactPoolBuffer buffer)
        {
            if (buffer.Remaining == 0) return 0;

            uint used = 0;
            if (AddCapsulePlaneContact(buffer, capsule, plane, capsule.Top)) used++;
            if (AddCapsulePlaneContact(buffer, capsule, plane, capsule.Bottom)) used++;
            return used;
        }

        /// <summary>
        /// 캡슐과 캡슐의 충돌을 검사한다.
        /// - 평행에 가까우면 겹친 구간의 양 끝에 접촉을 만든다 (누운 캡슐이 안정되도록). 그 밖에는 한 점이다
        /// </summary>
        /// <param name="one">첫번째 캡슐 (body[0])</param>
        /// <param name="two">두번째 캡슐 (body[1])</param>
        /// <param name="buffer">접촉을 담을 버퍼</param>
        /// <returns>추가된 접촉 수</returns>
        public static uint CapsuleAndCapsule(CollisionCapsule one, CollisionCapsule two, ref ContactPoolBuffer buffer)
        {
            if (buffer.Remaining == 0) return 0;

            float total = one.Radius + two.Radius;
            Vertex3f a1 = one.Axis;
            Vertex3f a2 = two.Axis;
            float dot = a1 * a2;

            if (MathFast.Abs(dot) > CAPSULE_PARALLEL)
            {
                // 첫 캡슐 축 위의 매개변수로 두번째 선분이 차지하는 구간을 구한다.
                float center = (two.Position - one.Position) * a1;
                float reach = two.HalfLength * MathFast.Abs(dot);
                float low = Math.Max(-one.HalfLength, center - reach);
                float high = Math.Min(one.HalfLength, center + reach);

                if (high - low > MIN_LENGTH)
                {
                    uint used = 0;
                    if (AddCapsuleCapsuleContact(buffer, one, two, low, total)) used++;
                    if (AddCapsuleCapsuleContact(buffer, one, two, high, total)) used++;
                    return used;
                }
            }

            // 일반적인 경우: 두 선분의 가장 가까운 점쌍 하나
            float s1;
            float s2;
            CapsuleMath.SegmentSegment(one.Position, a1, one.HalfLength, two.Position, a2, two.HalfLength, out s1, out s2);

            Vertex3f p1 = one.Position + a1 * s1;
            Vertex3f p2 = two.Position + a2 * s2;
            return AddCapsulePairContact(buffer, one, two, p1, p2, total) ? 1u : 0u;
        }

        /// <summary>
        /// 캡슐과 상자의 충돌을 검사한다. 접촉은 최대 2개이다.
        /// 1. 선분과 상자 사이의 최근접 거리로 먼 경우를 먼저 제외한다
        /// 2. 양 끝 구를 각각 상자와 검사한다 (누운 캡슐은 두 점으로 받친다)
        /// 3. 양 끝이 모두 닿지 않았다면 (상자 모서리에 걸친 경우) 선분 위 최근접점 하나로 검사한다
        /// </summary>
        /// <param name="capsule">캡슐 (body[0])</param>
        /// <param name="box">상자 (body[1])</param>
        /// <param name="buffer">접촉을 담을 버퍼</param>
        /// <returns>추가된 접촉 수</returns>
        public static uint CapsuleAndBox(CollisionCapsule capsule, CollisionBox box, ref ContactPoolBuffer buffer)
        {
            if (buffer.Remaining == 0) return 0;

            // 캡슐 중심 선분을 상자 로컬 좌표로 옮긴다.
            Vertex3f center = ToBoxLocal(box, capsule.Position);
            Vertex3f axis = new Vertex3f(capsule.Axis * box.AxisX, capsule.Axis * box.AxisY, capsule.Axis * box.AxisZ);
            float halfLength = capsule.HalfLength;
            float radius = capsule.Radius;
            Vertex3f half = box.HalfSize;

            // 선분과 상자 사이의 최근접 거리로 먼 경우를 먼저 제외한다.
            float s;
            Vertex3f onBox;
            CapsuleMath.SegmentBox(center, axis, halfLength, half, out s, out onBox);

            Vertex3f nearest = center + axis * s;
            float nearestDistance = (nearest - onBox).SquareMagnitude();
            if (nearestDistance >= radius * radius && nearestDistance > 0.0f) return 0;

            // 양 끝 구를 검사한다.
            uint used = 0;
            if (AddCapsuleBoxPointContact(buffer, capsule, box, center - axis * halfLength, radius)) used++;
            if (AddCapsuleBoxPointContact(buffer, capsule, box, center + axis * halfLength, radius)) used++;

            // 양 끝이 모두 닿지 않았다면 선분 위 최근접점으로 검사한다.
            if (used == 0 && AddCapsuleBoxPointContact(buffer, capsule, box, nearest, radius)) used++;

            return used;
        }

        /// <summary>
        /// 캡슐 끝 구가 평면 뒤쪽으로 들어갔으면 접촉을 추가한다.
        /// > 법선은 평면(body[1])에서 캡슐(body[0]) 쪽이다
        /// </summary>
        private static bool AddCapsulePlaneContact(ContactPoolBuffer buffer, CollisionCapsule capsule, CollisionPlane plane, Vertex3f end)
        {
            float distance = plane.SignedDistance(end);
            float depth = distance - capsule.Radius;   // 음수이면 파고든 것이다.
            if (depth >= 0.0f) return false;

            return AddContact(buffer, capsule.RigidBody, plane.RigidBody, plane.Normal, end - plane.Normal * distance, -depth);
        }

        /// <summary>
        /// 첫 캡슐 축 위 s1 지점과 그에 가장 가까운 둘째 캡슐 축 위의 점으로 접촉을 추가한다. (평행 캡슐용)
        /// </summary>
        private static bool AddCapsuleCapsuleContact(ContactPoolBuffer buffer, CollisionCapsule one, CollisionCapsule two, float s1, float total)
        {
            Vertex3f p1 = one.Position + one.Axis * s1;
            float s2 = CapsuleMath.ClosestParam(two.Position, two.Axis, two.HalfLength, p1);
            Vertex3f p2 = two.Position + two.Axis * s2;
            return AddCapsulePairContact(buffer, one, two, p1, p2, total);
        }

        /// <summary>
        /// 두 중심 선분 위의 점 p1, p2 로 캡슐-캡슐 접촉을 추가한다. 거리가 반지름의 합 이상이면 추가하지 않는다.
        /// > 법선은 p2 에서 p1 쪽이다
        /// </summary>
        private static bool AddCapsulePairContact(ContactPoolBuffer buffer, CollisionCapsule one, CollisionCapsule two, Vertex3f p1, Vertex3f p2, float total)
        {
            Vertex3f diff = p1 - p2;
            float distance = diff.Magnitude();
            if (distance >= total) return false;

            Vertex3f normal;
            if (distance > MIN_LENGTH)
            {
                normal = diff * (1.0f / distance);
            }
            else
            {
                // 두 축이 교차한다. 두 축에 모두 수직인 방향을 쓰고, 평행하면 아무 수직 방향이나 쓴다.
                Vertex3f cross = one.Axis.Cross(two.Axis);
                normal = cross.Magnitude() > MIN_LENGTH ? cross.Normalized : Perpendicular(one.Axis);
            }

            Vertex3f point = ((p1 - normal * one.Radius) + (p2 + normal * two.Radius)) * 0.5f;
            return AddContact(buffer, one.RigidBody, two.RigidBody, normal, point, total - distance);
        }

        /// <summary>
        /// 캡슐 중심 선분 위의 한 점(상자 로컬 좌표)이 반지름 안에서 상자에 닿으면 접촉을 추가한다.
        /// - 점이 상자 바깥이면 상자 위 최근접점에서 점으로 향하는 방향이 법선이다
        /// - 점이 상자 안이면 가장 얕은 면 쪽으로 밀어낸다 (관통깊이에 반지름을 더한다)
        /// </summary>
        private static bool AddCapsuleBoxPointContact(ContactPoolBuffer buffer, CollisionCapsule capsule, CollisionBox box, Vertex3f local, float radius)
        {
            Vertex3f half = box.HalfSize;
            Vertex3f closest = new Vertex3f(
                Clamp(local.x, -half.x, half.x),
                Clamp(local.y, -half.y, half.y),
                Clamp(local.z, -half.z, half.z));

            Vertex3f diff = local - closest;
            float squared = diff.SquareMagnitude();

            Vertex3f normalLocal;
            Vertex3f pointLocal;
            float penetration;

            if (squared > MIN_LENGTH * MIN_LENGTH)
            {
                // 바깥
                float distance = (float)MathFast.Sqrt(squared);
                if (distance >= radius) return false;

                normalLocal = diff * (1.0f / distance);
                pointLocal = closest;
                penetration = radius - distance;
            }
            else
            {
                // 안쪽: 면까지 거리가 가장 짧은 축을 고른다.
                float depthX = half.x - MathFast.Abs(local.x);
                float depthY = half.y - MathFast.Abs(local.y);
                float depthZ = half.z - MathFast.Abs(local.z);

                if (depthX <= depthY && depthX <= depthZ)
                {
                    float sign = local.x >= 0.0f ? 1.0f : -1.0f;
                    normalLocal = new Vertex3f(sign, 0.0f, 0.0f);
                    pointLocal = new Vertex3f(sign * half.x, local.y, local.z);
                    penetration = depthX + radius;
                }
                else if (depthY <= depthZ)
                {
                    float sign = local.y >= 0.0f ? 1.0f : -1.0f;
                    normalLocal = new Vertex3f(0.0f, sign, 0.0f);
                    pointLocal = new Vertex3f(local.x, sign * half.y, local.z);
                    penetration = depthY + radius;
                }
                else
                {
                    float sign = local.z >= 0.0f ? 1.0f : -1.0f;
                    normalLocal = new Vertex3f(0.0f, 0.0f, sign);
                    pointLocal = new Vertex3f(local.x, local.y, sign * half.z);
                    penetration = depthZ + radius;
                }
            }

            Vertex3f normal = FromBoxLocalDirection(box, normalLocal);
            Vertex3f point = box.Position + FromBoxLocalDirection(box, pointLocal);
            return AddContact(buffer, capsule.RigidBody, box.RigidBody, normal, point, penetration);
        }

        /// <summary>
        /// 월드 점을 상자 로컬 좌표로 옮긴다. (상자 중심이 원점, 축이 좌표축)
        /// </summary>
        private static Vertex3f ToBoxLocal(CollisionBox box, Vertex3f world)
        {
            Vertex3f d = world - box.Position;
            return new Vertex3f(d * box.AxisX, d * box.AxisY, d * box.AxisZ);
        }

        /// <summary>
        /// 상자 로컬 벡터를 월드 벡터로 되돌린다. (회전만 적용한다)
        /// </summary>
        private static Vertex3f FromBoxLocalDirection(CollisionBox box, Vertex3f local)
        {
            return box.AxisX * local.x + box.AxisY * local.y + box.AxisZ * local.z;
        }

        /// <summary>
        /// 주어진 단위벡터에 수직인 단위벡터 하나를 돌려준다. 법선을 정할 수 없을 때 쓴다.
        /// </summary>
        private static Vertex3f Perpendicular(Vertex3f axis)
        {
            Vertex3f other = MathFast.Abs(axis.z) < 0.9f ? new Vertex3f(0.0f, 0.0f, 1.0f) : new Vertex3f(1.0f, 0.0f, 0.0f);
            return axis.Cross(other).Normalized;
        }
    }
}