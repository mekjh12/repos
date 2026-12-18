using FastMath;
using OpenGL;
using ZetaExt;

namespace Physics.Collision
{
    /// <summary>
    /// # 상자 교차 검사 (BoxIntersection)
    /// 상자 충돌에 쓰는 정적 보조 함수 모음
    ///
    /// ## 함수 한눈에 보기
    /// | 함수 | 설명 |
    /// |---|---|
    /// | `FillPointFaceBoxBox` | 상자-상자의 점-면 접촉 1개를 버퍼에 추가한다 |
    /// | `ContactPoint` | 두 모서리(선분)의 최근접점에서 선-선 접촉점을 구한다 |
    /// | `TryAxis` | 한 축에서 두 상자의 관통을 구하고 가장 얕은 축을 기록한다 |
    /// | `BoxAndHalfSpace` | 상자가 반평면과 교차하는지 |
    /// | `BoxAndBox` | 두 상자가 교차하는지 (접촉점은 구하지 않는다) |
    /// | `PenetrationOnAxis` | (비공개) 한 축에서의 관통 깊이 |
    /// | `OverlapOnAxis` | (비공개) 한 축에서 겹치는지 |
    /// | `TransformToAxis` | (비공개) 상자를 축에 사영한 반길이 |
    ///
    /// ---
    /// > 충돌 함수(`CollisionDetector.BoxAndBox` 등)가 호출하며, 접촉 법선은 body[1] -> body[0] 규약을 따른다
    /// ! 축 벡터는 단위벡터여야 하는 함수가 있다. 각 함수의 설명을 확인한다
    /// </summary>
    public static class BoxIntersection
    {
        /// <summary>
        /// 상자-상자의 점-면 접촉 하나를 버퍼에 추가한다.
        /// - 법선은 `one` 의 최적 면축이고, 접촉점은 `two` 의 꼭짓점 중 `one` 쪽을 향한 것이다
        /// - 법선은 `two` 에서 `one` 을 향한다 (body[1] -> body[0])
        /// - 버퍼가 가득 차 있으면 아무것도 하지 않는다
        /// </summary>
        /// <param name="one">면축을 제공하는 상자 (body[0])</param>
        /// <param name="two">꼭짓점이 접촉점이 되는 상자 (body[1])</param>
        /// <param name="toCentre">`one` 의 중심에서 `two` 의 중심으로 향하는 벡터</param>
        /// <param name="data">접촉을 담을 버퍼</param>
        /// <param name="best">최적 축 번호 (`one` 의 면축은 `best % 3`)</param>
        /// <param name="penetration">관통깊이</param>
        public static void FillPointFaceBoxBox(CollisionBox one, CollisionBox two, Vertex3f toCentre, ref ContactPoolBuffer data, int best, float penetration)
        {
            // 첫번째 상자의 최적 면축이 두번째에서 첫번째 상자를 향하도록, toCentre 와 둔각을 이루게 부호를 맞춘다.
            Vertex3f normal = one.Axis(best % 3);
            if (normal * toCentre > 0) normal *= -1.0f;

            // 두번째 상자에서 normal 쪽을 향한 꼭짓점을 고른다.
            // normal 은 두번째에서 첫번째 상자를 향하므로, 상자의 각 축이 normal 과 반대(내적이 음수)이면 그 축의 부호를 뒤집는다.
            // 고른 꼭짓점을 월드 좌표로 변환한다.
            Vertex3f vertex = two.HalfSize;
            if (two.AxisX * normal < 0) vertex.x *= -1.0f;
            if (two.AxisY * normal < 0) vertex.y *= -1.0f;
            if (two.AxisZ * normal < 0) vertex.z *= -1.0f;
            Vertex3f contactPoint = two.Transform.Transform(vertex);

            // 접촉을 추가한다. 법선은 one 의 면 방향이다.
            Contact contact = data.Acquire();
            if (contact == null) return;
            contact.ContactNormal = normal;
            contact.ContactPoint = contactPoint;
            contact.Penetration = penetration;
            contact.SetBodyData(one.RigidBody, two.RigidBody);

            // 디버그 표시 (켠 경우에만)
            if (CollisionDetector.VisibleContactPoint) CollisionDetector.AddDebugContact(contact);
        }

        /// <summary>
        /// 두 모서리(선분)가 가장 가까워지는 지점에서 선-선 접촉점을 구한다.
        /// - 두 직선의 최근접점을 구해 그 중점을 접촉점으로 쓴다
        /// - 두 모서리가 평행하거나 최근접점이 모서리 밖이면 한쪽 모서리의 중점을 대신 돌려준다
        /// </summary>
        /// <param name="pOne">첫번째 모서리의 중점 (월드)</param>
        /// <param name="dOne">첫번째 모서리의 방향 (단위벡터)</param>
        /// <param name="oneSize">첫번째 모서리의 반길이</param>
        /// <param name="pTwo">두번째 모서리의 중점 (월드)</param>
        /// <param name="dTwo">두번째 모서리의 방향 (단위벡터)</param>
        /// <param name="twoSize">두번째 모서리의 반길이</param>
        /// <param name="useOne">최근접점을 쓸 수 없을 때 `pOne` 을 돌려줄지 (false 이면 `pTwo`)</param>
        /// <returns>접촉점 (월드)</returns>
        public static Vertex3f ContactPoint(Vertex3f pOne, Vertex3f dOne, float oneSize, Vertex3f pTwo, Vertex3f dTwo, float twoSize, bool useOne)
        {
            float smOne = dOne.SquareMagnitude();
            float smTwo = dTwo.SquareMagnitude();
            float dpOneTwo = dTwo * dOne;

            Vertex3f toSt = pOne - pTwo;
            float dpStaOne = dOne * toSt;
            float dpStaTwo = dTwo * toSt;

            float denom = smOne * smTwo - dpOneTwo * dpOneTwo;

            if (denom.Abs() < 0.0001f)
            {
                return useOne ? pOne : pTwo;
            }

            float mua = (dpOneTwo * dpStaTwo - smTwo * dpStaOne) / denom;
            float mub = (smOne * dpStaTwo - dpOneTwo * dpStaOne) / denom;

            if (mua > oneSize || mua < -oneSize || mub > twoSize || mub < -twoSize)
            {
                return useOne ? pOne : pTwo;
            }
            else
            {
                Vertex3f cOne = pOne + dOne * mua;
                Vertex3f cTwo = pTwo + dTwo * mub;
                return cOne * 0.5f + cTwo * 0.5f;
            }
        }

        /// <summary>
        /// 한 축에서 두 상자가 겹치는지 검사하고, 가장 얕은 관통을 기록한다.
        /// - 축이 너무 짧으면(두 상자의 축이 평행해 외적이 0 에 가까운 경우) 검사하지 않고 true 를 돌려준다
        /// - 이 축에서 떨어져 있으면 false 이다 (분리축이 있으므로 충돌하지 않는다)
        /// - 지금까지의 최소 관통보다 얕으면 `smallestCase` 와 `smallestPenetration` 을 갱신한다
        /// </summary>
        /// <param name="one">첫번째 상자</param>
        /// <param name="two">두번째 상자</param>
        /// <param name="axis">검사할 축 (단위벡터가 아니어도 된다. 안에서 정규화한다)</param>
        /// <param name="index">이 축의 번호 (0~14)</param>
        /// <param name="smallestCase">지금까지 가장 얕았던 축의 번호 (갱신된다)</param>
        /// <param name="smallestPenetration">지금까지의 최소 관통깊이 (갱신된다)</param>
        /// <returns>겹치거나 검사할 수 없는 축이면 true, 떨어져 있으면 false</returns>
        public static bool TryAxis(CollisionBox one, CollisionBox two, Vertex3f axis, int index, ref int smallestCase, ref float smallestPenetration)
        {
            if (axis.SquareMagnitude() < 0.0001f) return true;
            Vertex3f unitAxis = axis.Normalized;

            float penetration = PenetrationOnAxis(one, two, unitAxis);
            if (penetration < 0) return false;

            if (penetration < smallestPenetration)
            {
                smallestPenetration = penetration;
                smallestCase = index;
            }
            return true;
        }

        /// <summary>
        /// 상자가 반평면과 교차하는지 검사한다.
        /// - 상자를 평면 법선에 사영한 반길이만큼 중심 거리를 줄여서 0 이하이면 교차이다
        /// </summary>
        /// <param name="box">상자</param>
        /// <param name="plane">반평면</param>
        /// <returns>교차하면 true</returns>
        public static bool BoxAndHalfSpace(CollisionBox box, CollisionPlane plane)
        {
            float projectedRadius = TransformToAxis(box, plane.Normal);
            float boxDistance = plane.SignedDistance(box.Position) - projectedRadius;
            return boxDistance <= 0.0f;
        }

        /// <summary>
        /// 두 상자가 교차하는지 검사한다. 15축(면축 6 + 모서리끼리의 외적 9)을 모두 확인한다.
        /// - 교차 여부만 알 수 있고 접촉점은 구하지 못한다
        /// ? 두 상자의 축이 평행하면 외적이 영벡터가 되는데, `TryAxis` 와 달리 걸러 내지 않는다. 이때 판정이 맞는지 확인이 필요하다
        /// </summary>
        /// <param name="one">첫번째 상자</param>
        /// <param name="two">두번째 상자</param>
        /// <returns>교차하면 true</returns>
        public static bool BoxAndBox(CollisionBox one, CollisionBox two)
        {
            return
                OverlapOnAxis(one, two, one.AxisX) &&
                OverlapOnAxis(one, two, one.AxisY) &&
                OverlapOnAxis(one, two, one.AxisZ) &&

                OverlapOnAxis(one, two, two.AxisX) &&
                OverlapOnAxis(one, two, two.AxisY) &&
                OverlapOnAxis(one, two, two.AxisZ) &&

                OverlapOnAxis(one, two, one.AxisX.Cross(two.AxisX)) &&
                OverlapOnAxis(one, two, one.AxisX.Cross(two.AxisY)) &&
                OverlapOnAxis(one, two, one.AxisX.Cross(two.AxisZ)) &&
                OverlapOnAxis(one, two, one.AxisY.Cross(two.AxisX)) &&
                OverlapOnAxis(one, two, one.AxisY.Cross(two.AxisY)) &&
                OverlapOnAxis(one, two, one.AxisY.Cross(two.AxisZ)) &&
                OverlapOnAxis(one, two, one.AxisZ.Cross(two.AxisX)) &&
                OverlapOnAxis(one, two, one.AxisZ.Cross(two.AxisY)) &&
                OverlapOnAxis(one, two, one.AxisZ.Cross(two.AxisZ));
        }

        /// <summary>
        /// 한 축에서의 관통깊이를 구한다.
        /// - 두 상자를 축에 사영한 반길이의 합에서 중심 사이의 축 방향 거리를 뺀다
        /// - 양수이면 겹친 깊이, 음수이면 떨어진 거리이다
        /// ! `axis` 는 단위벡터여야 한다
        /// </summary>
        /// <param name="one">첫번째 상자</param>
        /// <param name="two">두번째 상자</param>
        /// <param name="axis">축 (단위벡터)</param>
        /// <returns>관통깊이</returns>
        private static float PenetrationOnAxis(CollisionBox one, CollisionBox two, Vertex3f axis)
        {
            float oneProjLength = one.TransformToAxis(axis);
            float twoProjLength = two.TransformToAxis(axis);

            Vertex3f unitAxis = axis.Normalized;
            float distance = ((one.Position - two.Position) * unitAxis).Abs();

            return oneProjLength + twoProjLength - distance;
        }

        /// <summary>
        /// 한 축에서 두 상자가 겹치는지 검사한다.
        /// - 중심 사이의 축 방향 거리가 두 반길이의 합보다 작으면 겹친다
        /// ! `axis` 는 단위벡터여야 한다. 반길이는 `axis` 를 그대로 쓰고 거리는 정규화한 축으로 구하므로, 단위벡터가 아니면 둘의 단위가 어긋난다
        /// ? `BoxAndBox` 는 외적 축을 정규화하지 않고 넘긴다. 확인이 필요하다
        /// </summary>
        /// <param name="one">첫번째 상자</param>
        /// <param name="two">두번째 상자</param>
        /// <param name="axis">축 (단위벡터)</param>
        /// <returns>겹치면 true</returns>
        private static bool OverlapOnAxis(CollisionBox one, CollisionBox two, Vertex3f axis)
        {
            float oneProjLength = one.BoxRadius(axis);
            float twoProjLength = two.BoxRadius(axis);

            Vertex3f unitAxis = axis.Normalized;
            float distance = ((one.Position - two.Position) * unitAxis).Abs();

            return distance < oneProjLength + twoProjLength;
        }

        /// <summary>
        /// 상자를 축에 사영했을 때의 반길이를 구한다. (정사영한 길이의 절반)
        /// ! `axis` 는 단위벡터여야 한다
        /// TODO: `CollisionBox.BoxRadius` 와 같은 계산인지 확인하고 합친다
        /// </summary>
        /// <param name="box">상자</param>
        /// <param name="axis">축 (단위벡터)</param>
        /// <returns>반길이</returns>
        private static float TransformToAxis(CollisionBox box, Vertex3f axis)
        {
            return box.HalfSize.x * MathFast.Abs(axis * box.AxisX) +
                box.HalfSize.y * MathFast.Abs(axis * box.AxisY) +
                box.HalfSize.z * MathFast.Abs(axis * box.AxisZ);
        }
    }
}