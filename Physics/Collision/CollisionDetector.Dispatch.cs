using FastMath;
using OpenGL;
using Physics.Collision;
using System;
using System.Collections.Generic;
using ZetaExt;

namespace Physics
{
    /// <summary>
    /// # 충돌 함수 디스패치 (CollisionDetector.Dispatch)
    /// 원형 종류 쌍으로 알맞은 충돌 함수를 고르는 테이블
    ///
    /// ## 동작
    /// 1. 정적 초기화 때 `BuildDispatchTable` 이 `DISPATCH[작은 종류, 큰 종류]` 를 한 번만 만든다
    /// 2. `FineCollisionTest` 가 두 원형을 종류 값이 작은 쪽이 먼저 오도록 정렬한 뒤 칸의 함수를 부른다
    /// 3. 연결 함수 `Collide*` 가 형변환을 하고 실제 충돌 함수(`BoxAndBox` 등)를 부른다
    ///
    /// ## 테이블
    /// | 원형 쌍 | 실제 충돌 함수 |
    /// |---|---|
    /// | 구-구 | `SphereAndSphere` |
    /// | 구-상자 | `BoxAndSphere` (인자 순서를 바꿔 부른다) |
    /// | 구-원기둥, 구-원뿔 | `SphereAndCylinder`, `SphereAndCone` |
    /// | 구-평면 | `SphereAndHalfPlane` / `SphereAndTruePlane` (`IsHalfPlane` 로 고른다) |
    /// | 구-캡슐 | `CapsuleAndSphere` (인자 순서를 바꿔 부른다) |
    /// | 상자-캡슐 | `CapsuleAndBox` (인자 순서를 바꿔 부른다) |
    /// | 원기둥-캡슐, 원뿔-캡슐 | `CapsuleAndBox` (원기둥·원뿔은 `Proxy` 외접 상자) |
    /// | 캡슐-캡슐 | `CapsuleAndCapsule` |
    /// | 캡슐-평면 | `CapsuleAndHalfPlane` |
    /// | 상자-상자 | `BoxAndBox` |
    /// | 상자-원기둥, 상자-원뿔 | `BoxAndBox` (원기둥·원뿔은 `Proxy` 외접 상자) |
    /// | 원기둥-원기둥, 원기둥-원뿔, 원뿔-원뿔 | `BoxAndBox` (둘 다 `Proxy`) |
    /// | 상자-평면 | `BoxAndHalfPlane` |
    /// | 원기둥-평면, 원뿔-평면 | `CylinderAndHalfPlane`, `ConeAndHalfPlane` |
    /// | 평면-평면 | 없음 (칸이 비어 있다) |
    ///
    /// ## 바깥에서 부르는 통로
    /// - `CollideWithPlane` : 원형과 평면 칸의 함수를 바로 부른다 (월드 콜라이더가 임시 평면으로 땅을 표현할 때)
    ///
    /// ---
    /// > 구-상자는 `BoxAndSphere` 가 상자를 앞에 두므로 접촉의 body[0] 이 상자가 된다. 법선 규약(body[1] -> body[0])은 접촉 안에서 그대로 지켜진다
    /// > 캡슐이 들어간 쌍은 항상 캡슐이 body[0] 이 된다
    /// ! 테이블은 `a.Type <= b.Type` 인 칸만 채운다. 호출 쪽에서 반드시 정렬해야 한다
    /// ! 빈 칸은 null 이므로 호출 쪽에서 null 검사를 해야 한다
    /// ! 원형 종류를 추가하면 `CollisionPrimitive.TYPE_COUNT` 와 `BuildDispatchTable` 을 함께 고쳐야 한다
    /// ! `Plane` 은 종류 값이 가장 커야 한다 (`CollideWithPlane` 이 평면 열을 쓴다)
    /// TODO: 상자·원기둥·원뿔끼리는 ④단계(MPR) 전까지 외접 상자로 근사한다
    /// </summary>
    public partial class CollisionDetector
    {
        /// <summary>
        /// 두 원형의 충돌 함수. 접촉 법선은 항상 두번째 강체에서 첫번째 강체를 향한다.
        /// </summary>
        /// <param name="a">종류 값이 작거나 같은 원형</param>
        /// <param name="b">종류 값이 크거나 같은 원형</param>
        /// <param name="buffer">접촉을 담을 버퍼</param>
        /// <returns>추가된 접촉 수</returns>
        delegate uint CollideFunc(CollisionPrimitive a, CollisionPrimitive b, ContactPoolBuffer buffer);

        // 원형 종류별 충돌 함수 테이블 [작은 종류, 큰 종류]. 델리게이트는 한 번만 만든다.
        static readonly CollideFunc[,] DISPATCH = BuildDispatchTable();

        /// <summary>
        /// 원형과 평면의 충돌 함수를 부른다. 월드 콜라이더가 임시 평면(강체 없음)으로 땅을 표현할 때 쓴다.
        /// - 평면의 강체가 null 이면 접촉의 두 번째 강체가 null 이 된다
        /// - 평면과 평면은 충돌하지 않으므로 0
        /// </summary>
        /// <param name="primitive">구, 상자, 원기둥, 원뿔 중 하나인 원형</param>
        /// <param name="plane">평면</param>
        /// <param name="buffer">접촉을 담을 버퍼</param>
        /// <returns>추가된 접촉 수</returns>
        public static uint CollideWithPlane(CollisionPrimitive primitive, CollisionPlane plane, ContactPoolBuffer buffer)
        {
            if (primitive == null || plane == null) return 0;

            CollideFunc func = DISPATCH[(int)primitive.Type, (int)PrimitiveType.Plane];
            return func == null ? 0u : func(primitive, plane, buffer);
        }

        /// <summary>
        /// 원형 종류 쌍마다 호출할 충돌 함수 테이블을 만든다. (정적 초기화 때 한 번만 호출된다.)
        /// - 원기둥·원뿔은 평면·구와는 해석식을 쓴다
        /// - 상자·원기둥·원뿔끼리는 ④단계(MPR) 전까지 외접 상자 근사를 쓴다
        /// </summary>
        private static CollideFunc[,] BuildDispatchTable()
        {
            CollideFunc[,] table = new CollideFunc[CollisionPrimitive.TYPE_COUNT, CollisionPrimitive.TYPE_COUNT];

            const int S = (int)PrimitiveType.Sphere;
            const int B = (int)PrimitiveType.Box;
            const int Y = (int)PrimitiveType.Cylinder;
            const int C = (int)PrimitiveType.Cone;
            const int K = (int)PrimitiveType.Capsule;
            const int P = (int)PrimitiveType.Plane;

            table[S, S] = CollideSphereSphere;
            table[S, B] = CollideSphereBox;
            table[S, Y] = CollideSphereCylinder;
            table[S, C] = CollideSphereCone;
            table[S, K] = CollideSphereCapsule;
            table[S, P] = CollideSpherePlane;

            table[B, B] = CollideBoxBox;
            table[B, Y] = CollideBoxCylinder;
            table[B, C] = CollideBoxCone;
            table[B, K] = CollideBoxCapsule;
            table[B, P] = CollideBoxPlane;

            table[Y, Y] = CollideCylinderCylinder;
            table[Y, C] = CollideCylinderCone;
            table[Y, K] = CollideCylinderCapsule;
            table[Y, P] = CollideCylinderPlane;

            table[C, C] = CollideConeCone;
            table[C, K] = CollideConeCapsule;

            table[K, K] = CollideCapsuleCapsule;
            table[K, P] = CollideCapsulePlane;
            table[C, P] = CollideConePlane;

            // 평면끼리는 충돌하지 않는다. (table[P, P]는 비워 둔다.)
            return table;
        }

        private static uint CollideSphereSphere(CollisionPrimitive a, CollisionPrimitive b, ContactPoolBuffer buffer)
        {
            return SphereAndSphere((CollisionSphere)a, (CollisionSphere)b, ref buffer);
        }

        private static uint CollideSphereBox(CollisionPrimitive a, CollisionPrimitive b, ContactPoolBuffer buffer)
        {
            return BoxAndSphere((CollisionBox)b, (CollisionSphere)a, ref buffer);
        }

        private static uint CollideSphereCylinder(CollisionPrimitive a, CollisionPrimitive b, ContactPoolBuffer buffer)
        {
            return SphereAndCylinder((CollisionSphere)a, (CollisionCylinder)b, ref buffer);
        }

        private static uint CollideSphereCone(CollisionPrimitive a, CollisionPrimitive b, ContactPoolBuffer buffer)
        {
            return SphereAndCone((CollisionSphere)a, (CollisionCone)b, ref buffer);
        }

        private static uint CollideSphereCapsule(CollisionPrimitive a, CollisionPrimitive b, ContactPoolBuffer buffer)
        {
            return CapsuleAndSphere((CollisionCapsule)b, (CollisionSphere)a, ref buffer);
        }

        private static uint CollideBoxCapsule(CollisionPrimitive a, CollisionPrimitive b, ContactPoolBuffer buffer)
        {
            return CapsuleAndBox((CollisionCapsule)b, (CollisionBox)a, ref buffer);
        }

        private static uint CollideCylinderCapsule(CollisionPrimitive a, CollisionPrimitive b, ContactPoolBuffer buffer)
        {
            return CapsuleAndBox((CollisionCapsule)b, ((CollisionCylinder)a).Proxy, ref buffer);
        }

        private static uint CollideConeCapsule(CollisionPrimitive a, CollisionPrimitive b, ContactPoolBuffer buffer)
        {
            return CapsuleAndBox((CollisionCapsule)b, ((CollisionCone)a).Proxy, ref buffer);
        }

        private static uint CollideCapsuleCapsule(CollisionPrimitive a, CollisionPrimitive b, ContactPoolBuffer buffer)
        {
            return CapsuleAndCapsule((CollisionCapsule)a, (CollisionCapsule)b, ref buffer);
        }

        private static uint CollideCapsulePlane(CollisionPrimitive a, CollisionPrimitive b, ContactPoolBuffer buffer)
        {
            return CapsuleAndHalfPlane((CollisionCapsule)a, (CollisionPlane)b, ref buffer);
        }

        private static uint CollideSpherePlane(CollisionPrimitive a, CollisionPrimitive b, ContactPoolBuffer buffer)
        {
            CollisionSphere sphere = (CollisionSphere)a;
            CollisionPlane plane = (CollisionPlane)b;

            if (plane.IsHalfPlane)
                return SphereAndHalfPlane(sphere, plane, ref buffer);
            else
                return SphereAndTruePlane(sphere, plane, ref buffer);
        }

        private static uint CollideBoxBox(CollisionPrimitive a, CollisionPrimitive b, ContactPoolBuffer buffer)
        {
            return BoxAndBox((CollisionBox)a, (CollisionBox)b, ref buffer);
        }

        private static uint CollideBoxCylinder(CollisionPrimitive a, CollisionPrimitive b, ContactPoolBuffer buffer)
        {
            return BoxAndBox((CollisionBox)a, ((CollisionCylinder)b).Proxy, ref buffer);
        }

        private static uint CollideBoxCone(CollisionPrimitive a, CollisionPrimitive b, ContactPoolBuffer buffer)
        {
            return BoxAndBox((CollisionBox)a, ((CollisionCone)b).Proxy, ref buffer);
        }

        private static uint CollideBoxPlane(CollisionPrimitive a, CollisionPrimitive b, ContactPoolBuffer buffer)
        {
            return BoxAndHalfPlane((CollisionBox)a, (CollisionPlane)b, ref buffer);
        }

        private static uint CollideCylinderCylinder(CollisionPrimitive a, CollisionPrimitive b, ContactPoolBuffer buffer)
        {
            return BoxAndBox(((CollisionCylinder)a).Proxy, ((CollisionCylinder)b).Proxy, ref buffer);
        }

        private static uint CollideCylinderCone(CollisionPrimitive a, CollisionPrimitive b, ContactPoolBuffer buffer)
        {
            return BoxAndBox(((CollisionCylinder)a).Proxy, ((CollisionCone)b).Proxy, ref buffer);
        }

        private static uint CollideCylinderPlane(CollisionPrimitive a, CollisionPrimitive b, ContactPoolBuffer buffer)
        {
            return CylinderAndHalfPlane((CollisionCylinder)a, (CollisionPlane)b, ref buffer);
        }

        private static uint CollideConeCone(CollisionPrimitive a, CollisionPrimitive b, ContactPoolBuffer buffer)
        {
            return BoxAndBox(((CollisionCone)a).Proxy, ((CollisionCone)b).Proxy, ref buffer);
        }

        private static uint CollideConePlane(CollisionPrimitive a, CollisionPrimitive b, ContactPoolBuffer buffer)
        {
            return ConeAndHalfPlane((CollisionCone)a, (CollisionPlane)b, ref buffer);
        }
    }
}