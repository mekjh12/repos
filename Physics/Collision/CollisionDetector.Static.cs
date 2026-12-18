using FastMath;
using OpenGL;
using Physics.Collision;
using ZetaExt;

namespace Physics
{
    /// <summary>
    /// # 정적 충돌 함수 (CollisionDetector.Static)
    /// 원형 쌍마다 접촉을 만드는 충돌 함수와, 그것들이 함께 쓰는 공용 함수
    ///
    /// ## 충돌 함수 규약
    /// 1. 접촉 법선은 항상 두번째 강체(body[1])에서 첫번째 강체(body[0])를 향한다
    /// 2. 반환값은 추가한 접촉 수이다
    /// 3. 버퍼가 가득 차면(`Remaining == 0`) 검사 없이 곧바로 0 을 돌려준다
    /// 4. 접촉은 `AddContact` 로 추가한다. 빌린 접촉은 곧바로 해소 대상이 되므로 모든 검사를 끝낸 뒤에 부른다
    ///
    /// ## 충돌 함수
    /// | 함수 | 방식 | 접촉 수 |
    /// |---|---|---|
    /// | `BoxAndBox` | 분리축 검사 (SAT) 15축 | 1 |
    /// | `BoxAndSphere` | 해석식 (상자 위 최근접점) | 1 |
    /// | `BoxAndHalfPlane` | 꼭짓점 8개 중 평면 뒤쪽인 것 | 0~8 |
    /// | `SphereAndSphere` | 해석식 | 1 |
    /// | `SphereAndTruePlane` | 해석식 (양면 평면) | 1 |
    /// | `SphereAndHalfPlane` | 해석식 (반평면) | 1 |
    /// | `SphereAndCylinder` | 해석식 (정확한 최근접점) | 1 |
    /// | `SphereAndCone` | 해석식 (정확한 최근접점) | 1 |
    /// | `CylinderAndHalfPlane` | 밑면 테두리의 최저점 | 0~4 |
    /// | `ConeAndHalfPlane` | 꼭짓점과 밑면 테두리의 최저점 | 0~4 |
    ///
    /// ## 공용 함수
    /// | 함수 | 설명 |
    /// |---|---|
    /// | `AddContact` | 버퍼에서 접촉을 빌려 값을 채운다. 가득 차 있으면 false |
    /// | `AddPlaneContact` | 점이 평면 뒤쪽에 있으면 접촉을 추가한다 |
    /// | `AddDebugContact` | 접촉점과 법선을 디버그로 그린다 (디버그 전용) |
    /// | `Clamp` | 값을 [min, max] 범위로 고정한다 |
    ///
    /// ---
    /// > 원형 쌍을 이 함수들에 연결하는 것은 `CollisionDetector.Dispatch.cs` 의 테이블이다
    /// ! 원기둥·원뿔-평면은 축이 평면 법선과 거의 평행하면(`PARALLEL_EPSILON`) 선 자세로 보고 밑면 테두리 4점을 쓴다
    /// ! 접촉점과 법선이 일치해 방향을 정할 수 없는 경우(`MIN_LENGTH` 이하)는 별도 처리 또는 충돌 제외이다
    /// ! `ref ContactBuffer` 는 클래스라서 사실 필요 없다. `IntersectionTest.FillPointFaceBoxBox` 와 시그니처를 맞춰 둔 것이다
    /// TODO: `IntersectionTest` 를 정리할 때 `ref` 를 함께 없앤다
    /// </summary>
    public partial class CollisionDetector
    {
        const float PARALLEL_EPSILON = 0.01f;   // 원기둥·원뿔의 축이 평면 법선과 평행하다고 볼 한계 (축 성분 |n - (n·a)a| 가 이보다 작으면 선 자세)
        const float MIN_LENGTH = 1.0e-6f;       // 이보다 짧은 벡터는 방향을 정할 수 없다고 본다

        // 박스의 8개 꼭짓점 부호 (BoxAndHalfPlane에서 호출마다 만들지 않도록 한 번만 만든다)
        static readonly Vertex3f[] BOX_CORNER_SIGNS = new Vertex3f[8]
        {
            new Vertex3f(1, 1, 1), new Vertex3f(-1, 1, 1), new Vertex3f(1,-1, 1), new Vertex3f(-1,-1, 1),
            new Vertex3f(1, 1,-1), new Vertex3f(-1, 1,-1), new Vertex3f(1,-1,-1), new Vertex3f(-1,-1,-1),
        };

        /// <summary>
        /// 박스와 박스의 충돌을 검사하고 접촉을 추가한다.
        /// </summary>
        /// <param name="one">첫번째 원형</param>
        /// <param name="two">두번째 원형</param>
        /// <param name="buffer">접촉을 담을 버퍼</param>
        /// <returns>추가된 접촉 수</returns>
        public static uint BoxAndBox(CollisionBox one, CollisionBox two, ref ContactPoolBuffer buffer)
        {
            // 두 중심 사이의 벡터 (one ---> two)
            Vertex3f toCenter = two.Position - one.Position;

            float penetration = float.MaxValue;
            int best = -1;

            // 0-2: 첫번째 상자의 면축, 3-5: 두번째 상자의 면축, 6-14: 두 상자의 축끼리 외적한 선-선 축
            // 각각의 축에 대하여 가장 작은 관통을 가진 축을 찾는다. (한 축이라도 떨어져 있으면 충돌하지 않는다.)
            bool intersected = true;
            for (int i = 0; i < 3; i++)
                intersected &= BoxIntersection.TryAxis(one, two, one.Axis(i), i, ref best, ref penetration);
            for (int i = 0; i < 3; i++)
                intersected &= BoxIntersection.TryAxis(one, two, two.Axis(i), 3 + i, ref best, ref penetration);

            int bestSingleAxis = best;

            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    intersected &= BoxIntersection.TryAxis(one, two, one.Axis(i).Cross(two.Axis(j)), 6 + i * 3 + j, ref best, ref penetration);

            // 충돌이 일어나지 않으면 반환한다.
            if (!intersected) return 0;

            if (best < 3)
            {
                // 첫번째 강체의 면 법선이 최적인 경우
                BoxIntersection.FillPointFaceBoxBox(one, two, toCenter, ref buffer, best, penetration);
                return 1;
            }
            else if (best < 6)
            {
                // 두번째 강체의 면 법선이 최적인 경우
                BoxIntersection.FillPointFaceBoxBox(two, one, -toCenter, ref buffer, best - 3, penetration);
                return 1;
            }
            else
            {
                // 선-선 접촉에 따른 최소 관통 두 축을 찾는다. (best 는 6~14)
                // 3의 배수로 이루어진 위 검사의 순서에 따라 지정된 것이다.
                best -= 6;
                int oneAxisIndex = best / 3;
                int twoAxisIndex = best % 3;
                Vertex3f oneAxis = one.Axis(oneAxisIndex);
                Vertex3f twoAxis = two.Axis(twoAxisIndex);
                Vertex3f axis = oneAxis.Cross(twoAxis);

                // 두 박스의 중심을 이은 축(axis)은 2번 박스의 중심에서 1번 박스의 중심을 향하는 벡터이다.
                if (axis * toCenter > 0) axis *= -1.0f;

                Vertex3f ptOnOneEdge = one.HalfSize; // 1박스의 모서리의 중점
                Vertex3f ptOnTwoEdge = two.HalfSize; // 2박스의 모서리의 중점
                for (int i = 0; i < 3; i++)
                {
                    if (i == oneAxisIndex)
                        ptOnOneEdge = ptOnOneEdge.SetValue(i, 0);
                    else if (one.Axis(i) * axis > 0)
                        ptOnOneEdge = ptOnOneEdge.SetValue(i, -ptOnOneEdge.GetValue(i));

                    if (i == twoAxisIndex)
                        ptOnTwoEdge = ptOnTwoEdge.SetValue(i, 0);
                    else if (two.Axis(i) * axis < 0)
                        ptOnTwoEdge = ptOnTwoEdge.SetValue(i, -ptOnTwoEdge.GetValue(i));
                }

                ptOnOneEdge = one.Transform.Transform(ptOnOneEdge);
                ptOnTwoEdge = two.Transform.Transform(ptOnTwoEdge);

                Vertex3f vertex = BoxIntersection.ContactPoint(
                    ptOnOneEdge, oneAxis, one.HalfSize.GetValue(oneAxisIndex),
                    ptOnTwoEdge, twoAxis, two.HalfSize.GetValue(twoAxisIndex), bestSingleAxis > 2);

                // 디버깅 표시는 켠 경우에만 만든다.
                if (VisibleContactPoint)
                {
                    Debug.AddPoint(ptOnOneEdge, Color4f.Blue, 0.03f);
                    Debug.AddPoint(ptOnTwoEdge, Color4f.Blue, 0.03f);
                    Debug.AddVector(ptOnOneEdge - oneAxis, oneAxis * 2.0f, Color4f.Yellow, 0.5f);
                    Debug.AddVector(ptOnTwoEdge - twoAxis, twoAxis * 2.0f, Color4f.Yellow, 0.5f);
                    Debug.AddVector(vertex, axis, Color4f.Green, 0.5f);
                }

                return AddContact(buffer, one.RigidBody, two.RigidBody, axis.Normalized, vertex, penetration) ? 1u : 0u;
            }
        }

        /// <summary>
        /// 박스와 구의 접촉점을 가져온다. 접촉점은 단 한개이다.
        /// </summary>
        /// <param name="box">상자</param>
        /// <param name="sphere">구</param>
        /// <param name="buffer">접촉을 담을 버퍼</param>
        /// <returns>추가된 접촉 수</returns>
        public static uint BoxAndSphere(CollisionBox box, CollisionSphere sphere, ref ContactPoolBuffer buffer)
        {
            // 접촉이 발생했는지 확인한다.
            if (buffer.Remaining == 0) return 0;

            // 구의 중심을 박스 좌표로 역변환한다.
            Vertex3f center = sphere.Position;
            Vertex3f relCenter = (box.Transform.Inverse * center).xyz();

            // 접촉을 제외할 수 있는지 알아보기 위해 얼리아웃 체크를 한다.
            if (relCenter.x.Abs() - sphere.Radius > box.HalfSize.x ||
                relCenter.y.Abs() - sphere.Radius > box.HalfSize.y ||
                relCenter.z.Abs() - sphere.Radius > box.HalfSize.z)
            {
                return 0;
            }

            // 각 좌표를 박스에 고정시켜 박스 위에서 구의 중심에 가장 가까운 점을 구한다.
            Vertex3f half = box.HalfSize;
            Vertex3f closestPt = new Vertex3f(
                Clamp(relCenter.x, -half.x, half.x),
                Clamp(relCenter.y, -half.y, half.y),
                Clamp(relCenter.z, -half.z, half.z));

            // 접촉이 발생하는지 확인한다.
            float dist = (closestPt - relCenter).SquareMagnitude();
            if (dist > sphere.Radius * sphere.Radius) return 0;

            // 가장 가까운 점을 월드 좌표로 되돌린다.
            Vertex3f closestPtWorld = box.Transform.Transform(closestPt);

            // 접촉점과 구의 중심이 일치하는 경우, 흔한 경우가 아니므로 충돌로 간주하지 않는다.
            // (풀에서 접촉을 빌리기 전에 검사한다. 빌린 접촉은 곧바로 목록에 올라가기 때문이다.)
            Vertex3f normal = (closestPtWorld - center).Normalized;
            if (normal == Vertex3f.Zero) return 0;

            return AddContact(buffer, box.RigidBody, sphere.RigidBody, normal, closestPtWorld, sphere.Radius - (float)MathFast.Sqrt(dist)) ? 1u : 0u;
        }

        /// <summary>
        /// 박스와 반평면의 접촉점을 가져온다. 접촉점은 여러 개일 수 있다.
        /// </summary>
        /// <param name="box">상자</param>
        /// <param name="plane">평면</param>
        /// <param name="buffer">접촉을 담을 버퍼</param>
        /// <returns>추가된 접촉 수</returns>
        public static uint BoxAndHalfPlane(CollisionBox box, CollisionPlane plane, ref ContactPoolBuffer buffer)
        {
            // 접촉이 발생했는지 확인한다.
            if (buffer.Remaining == 0) return 0;

            // 교차를 체크한다.
            if (!BoxIntersection.BoxAndHalfSpace(box, plane)) return 0;

            uint contactUsed = 0;
            for (int i = 0; i < 8; i++)
            {
                Vertex3f vertexPos = BOX_CORNER_SIGNS[i];
                vertexPos = vertexPos.ComponentProduct(box.HalfSize);
                vertexPos = box.Transform.Multiply(vertexPos);

                // 점이 평면의 뒷면에 위치해 있으면
                float distance = plane.SignedDistance(vertexPos);
                if (distance <= 0.0f)
                {
                    if (!AddContact(buffer, box.RigidBody, plane.RigidBody, plane.Normal, vertexPos - plane.Normal * distance, -distance)) return contactUsed;

                    contactUsed++;
                }
            }

            return contactUsed;
        }

        /// <summary>
        /// 두 개의 구가 충돌하는지 검사한 후 충돌데이터를 삽입한다.
        /// </summary>
        /// <param name="one">첫번째 원형</param>
        /// <param name="two">두번째 원형</param>
        /// <param name="buffer">접촉을 담을 버퍼</param>
        /// <returns>추가된 접촉 수</returns>
        public static uint SphereAndSphere(CollisionSphere one, CollisionSphere two, ref ContactPoolBuffer buffer)
        {
            // 접촉이 발생했는지 확인한다.
            if (buffer.Remaining == 0) return 0;

            // 구의 위치를 가져온다.
            Vertex3f midline = one.Position - two.Position;
            float size = midline.Magnitude();

            // 충분히 큰지 확인한다.
            if (size <= 0.0f || size >= one.Radius + two.Radius) return 0;

            // 충돌법선을 계산한다.
            Vertex3f normal = midline.Normalized;
            float penetration = (one.Radius + two.Radius) - size;

            return AddContact(buffer, one.RigidBody, two.RigidBody, normal, one.Position - midline * 0.5f, penetration) ? 1u : 0u;
        }

        /// <summary>
        /// 구와 (양면) 평면의 접촉점을 가져온다. 접촉점은 한 개이다.
        /// - 구의 중심이 평면의 어느 쪽에 있든, 법선은 평면에서 구 쪽을 향한다
        /// </summary>
        /// <param name="sphere">구</param>
        /// <param name="plane">평면</param>
        /// <param name="buffer">접촉을 담을 버퍼</param>
        /// <returns>추가된 접촉 수</returns>
        public static uint SphereAndTruePlane(CollisionSphere sphere, CollisionPlane plane, ref ContactPoolBuffer buffer)
        {
            // 접촉이 발생했는지 확인한다.
            if (buffer.Remaining == 0) return 0;

            // 구의 위치를 저장한다.
            Vertex3f position = sphere.Position;

            // 평면으로부터의 거리를 측정한다.
            float centerDistance = plane.SignedDistance(position);

            // 접촉이 발생하지 않으면 반환한다.
            if (centerDistance * centerDistance > sphere.Radius * sphere.Radius) return 0;

            // 구가 평면의 뒤쪽에 있으면 법선을 뒤집어 항상 구 쪽을 향하게 한다.
            Vertex3f normal = plane.Normal;
            float penetration = -centerDistance;
            if (centerDistance < 0)
            {
                normal *= -1.0f;
                penetration = -penetration;
            }
            penetration += sphere.Radius;

            return AddContact(buffer, sphere.RigidBody, plane.RigidBody, normal, position - plane.Normal * centerDistance, penetration) ? 1u : 0u;
        }

        /// <summary>
        /// 구와 반평면이 충돌하는지 검사한 후 충돌데이터를 삽입한다.
        /// - 반평면은 법선 뒤쪽이 모두 고체이므로, 구의 아래쪽 끝이 평면보다 아래이면 중심이 얼마나 깊든 접촉이다
        /// </summary>
        /// <param name="sphere">구</param>
        /// <param name="plane">평면</param>
        /// <param name="buffer">접촉을 담을 버퍼</param>
        /// <returns>추가된 접촉 수</returns>
        public static uint SphereAndHalfPlane(CollisionSphere sphere, CollisionPlane plane, ref ContactPoolBuffer buffer)
        {
            // 접촉이 발생했는지 확인한다.
            if (buffer.Remaining == 0) return 0;

            // 구의 위치를 저장한다.
            Vertex3f position = sphere.Position;

            // 평면으로부터 구의 아래쪽 끝까지의 거리를 측정한다. (음수이면 파고든 것이다.)
            float ballDistance = plane.Normal.Dot(position) - sphere.Radius - plane.Distance;

            // 접촉이 발생하지 않으면 반환한다.
            if (ballDistance >= 0.0f) return 0;

            return AddContact(buffer, sphere.RigidBody, plane.RigidBody, plane.Normal, position - plane.Normal * (ballDistance + sphere.Radius), -ballDistance) ? 1u : 0u;
        }

        /// <summary>
        /// 구와 원기둥의 접촉점을 가져온다. 접촉점은 한 개이다. (정확한 최근접점)
        /// > 법선은 원기둥(body[1])에서 구(body[0]) 쪽이다
        /// </summary>
        /// <param name="sphere">구</param>
        /// <param name="cylinder">원기둥</param>
        /// <param name="buffer">접촉을 담을 버퍼</param>
        /// <returns>추가된 접촉 수</returns>
        public static uint SphereAndCylinder(CollisionSphere sphere, CollisionCylinder cylinder, ref ContactPoolBuffer buffer)
        {
            // 접촉이 발생했는지 확인한다.
            if (buffer.Remaining == 0) return 0;

            Vertex3f axis = cylinder.Axis;
            float radius = cylinder.Radius;
            float halfHeight = cylinder.HalfHeight;

            // 구의 중심을 원기둥의 (축 방향 높이, 축에서의 반경방향 벡터)로 나눈다.
            Vertex3f toSphere = sphere.Position - cylinder.Position;
            float height = toSphere * axis;
            Vertex3f radial = toSphere - axis * height;
            float rho = radial.Magnitude();

            // 접촉을 제외할 수 있는지 알아보기 위해 얼리아웃 체크를 한다.
            if (rho - radius > sphere.Radius || MathFast.Abs(height) - halfHeight > sphere.Radius) return 0;

            Vertex3f normal = Vertex3f.Zero;
            Vertex3f point = Vertex3f.Zero;
            float penetration = 0.0f;
            bool inside = MathFast.Abs(height) <= halfHeight && rho <= radius;

            if (!inside)
            {
                // 바깥: 원기둥에서 구의 중심에 가장 가까운 점
                float clamped = height > halfHeight ? halfHeight : (height < -halfHeight ? -halfHeight : height);
                Vertex3f closest = cylinder.Position + axis * clamped + (rho > radius ? radial * (radius / rho) : radial);
                Vertex3f diff = sphere.Position - closest;
                float distance = diff.Magnitude();

                if (distance >= sphere.Radius) return 0;

                if (distance > MIN_LENGTH)
                {
                    normal = diff * (1.0f / distance);
                    point = closest;
                    penetration = sphere.Radius - distance;
                }
                else
                {
                    inside = true;   // 표면 위에 정확히 놓인 경우는 안쪽 처리로 넘긴다.
                }
            }

            if (inside)
            {
                // 안쪽: 옆면과 뚜껑 중 가까운 쪽으로 밀어낸다.
                float toSide = radius - rho;
                float toCap = halfHeight - MathFast.Abs(height);
                if (toSide < 0.0f) toSide = 0.0f;
                if (toCap < 0.0f) toCap = 0.0f;

                if (toSide < toCap)
                {
                    Vertex3f direction = rho > MIN_LENGTH ? radial * (1.0f / rho) : cylinder.AxisX;
                    normal = direction;
                    point = cylinder.Position + axis * height + direction * radius;
                    penetration = sphere.Radius + toSide;
                }
                else
                {
                    float sign = height >= 0.0f ? 1.0f : -1.0f;
                    normal = axis * sign;
                    point = cylinder.Position + axis * (sign * halfHeight) + radial;
                    penetration = sphere.Radius + toCap;
                }
            }

            return AddContact(buffer, sphere.RigidBody, cylinder.RigidBody, normal, point, penetration) ? 1u : 0u;
        }

        /// <summary>
        /// 구와 원뿔의 접촉점을 가져온다. 접촉점은 한 개이다. (정확한 최근접점)
        /// - 원뿔은 축 둘레로 대칭이므로 (축에서의 반경, 밑면에서의 높이) 평면의 직각삼각형 (0,0), (r,0), (0,h) 에서 구 중심의 최근접점을 구해 3차원으로 되돌린다
        /// > 법선은 원뿔(body[1])에서 구(body[0]) 쪽이다
        /// </summary>
        /// <param name="sphere">구</param>
        /// <param name="cone">원뿔</param>
        /// <param name="buffer">접촉을 담을 버퍼</param>
        /// <returns>추가된 접촉 수</returns>
        public static uint SphereAndCone(CollisionSphere sphere, CollisionCone cone, ref ContactPoolBuffer buffer)
        {
            // 접촉이 발생했는지 확인한다.
            if (buffer.Remaining == 0) return 0;

            Vertex3f axis = cone.Axis;
            float radius = cone.Radius;
            float height = cone.Height;
            Vertex3f baseCenter = cone.Position + axis * cone.BaseZ;

            // 구의 중심을 (밑면에서의 높이 z, 축에서의 반경 rho)로 나눈다.
            Vertex3f toSphere = sphere.Position - baseCenter;
            float z = toSphere * axis;
            Vertex3f radial = toSphere - axis * z;
            float rho = radial.Magnitude();

            // 접촉을 제외할 수 있는지 알아보기 위해 얼리아웃 체크를 한다.
            if (z > height + sphere.Radius || z < -sphere.Radius || rho > radius + sphere.Radius) return 0;

            // 반경방향 단위벡터 (축 위에 있으면 임의의 수직 방향)
            Vertex3f direction = rho > MIN_LENGTH ? radial * (1.0f / rho) : cone.AxisX;

            Vertex3f normal = Vertex3f.Zero;
            Vertex3f point = Vertex3f.Zero;
            float penetration = 0.0f;

            // 빗변의 바깥 법선 (2차원에서 (h, r) / L)
            float slant = cone.SlantLength;
            float slantNormalRho = height / slant;
            float slantNormalZ = radius / slant;

            // 빗변까지의 부호 거리: 양수면 원뿔 안쪽
            float insideSlant = (radius * height - rho * height - z * radius) / slant;
            bool inside = z >= 0.0f && z <= height && insideSlant >= 0.0f;

            if (inside)
            {
                // 안쪽: 밑면과 빗변 중 가까운 쪽으로 밀어낸다.
                if (z <= insideSlant)
                {
                    normal = axis * -1.0f;
                    point = baseCenter + direction * rho;
                    penetration = sphere.Radius + z;
                }
                else
                {
                    normal = direction * slantNormalRho + axis * slantNormalZ;
                    point = baseCenter + direction * (rho + slantNormalRho * insideSlant) + axis * (z + slantNormalZ * insideSlant);
                    penetration = sphere.Radius + insideSlant;
                }
            }
            else
            {
                // 바깥: 밑면 선분 (0,0)-(r,0) 과 빗변 선분 (r,0)-(0,h) 중 가까운 점
                float baseRho = rho < 0.0f ? 0.0f : (rho > radius ? radius : rho);
                float baseDz = z;
                float baseDr = rho - baseRho;
                float baseDistance2 = baseDr * baseDr + baseDz * baseDz;

                float t = ((rho - radius) * -radius + z * height) / (radius * radius + height * height);
                t = t < 0.0f ? 0.0f : (t > 1.0f ? 1.0f : t);
                float slantRho = radius - t * radius;
                float slantZ = t * height;
                float slantDr = rho - slantRho;
                float slantDz = z - slantZ;
                float slantDistance2 = slantDr * slantDr + slantDz * slantDz;

                float closestRho, closestZ, dr, dz, distance2;
                if (baseDistance2 <= slantDistance2)
                {
                    closestRho = baseRho; closestZ = 0.0f; dr = baseDr; dz = baseDz; distance2 = baseDistance2;
                }
                else
                {
                    closestRho = slantRho; closestZ = slantZ; dr = slantDr; dz = slantDz; distance2 = slantDistance2;
                }

                if (distance2 >= sphere.Radius * sphere.Radius) return 0;

                float distance = (float)MathFast.Sqrt(distance2);
                if (distance > MIN_LENGTH)
                {
                    float inv = 1.0f / distance;
                    normal = direction * (dr * inv) + axis * (dz * inv);
                }
                else
                {
                    // 표면 위에 정확히 놓인 경우: 빗변 바깥 법선을 쓴다.
                    normal = direction * slantNormalRho + axis * slantNormalZ;
                }

                point = baseCenter + direction * closestRho + axis * closestZ;
                penetration = sphere.Radius - distance;
            }

            return AddContact(buffer, sphere.RigidBody, cone.RigidBody, normal, point, penetration) ? 1u : 0u;
        }

        /// <summary>
        /// 원기둥과 반평면의 접촉점을 가져온다. 접촉점은 여러 개일 수 있다.
        /// - 기울어져 있으면 두 밑면 테두리의 평면 쪽 최저점 2개 중 평면 아래에 있는 것 (눕힌 원기둥은 접촉선의 양 끝)
        /// - 똑바로 서 있으면(축이 평면 법선과 거의 평행) 평면 쪽 밑면 테두리의 4점
        /// > 법선은 평면(body[1])에서 원기둥(body[0]) 쪽이다
        /// </summary>
        /// <param name="cylinder">원기둥</param>
        /// <param name="plane">평면</param>
        /// <param name="buffer">접촉을 담을 버퍼</param>
        /// <returns>추가된 접촉 수</returns>
        public static uint CylinderAndHalfPlane(CollisionCylinder cylinder, CollisionPlane plane, ref ContactPoolBuffer buffer)
        {
            // 접촉이 발생했는지 확인한다.
            if (buffer.Remaining == 0) return 0;

            Vertex3f normal = plane.Normal;
            Vertex3f axis = cylinder.Axis;
            Vertex3f center = cylinder.Position;
            float radius = cylinder.Radius;
            float halfHeight = cylinder.HalfHeight;

            // 법선 중 축에 수직인 성분 (원기둥 단면의 원 위에서 평면에 가장 가까운 방향을 정한다)
            float axisDot = normal * axis;
            Vertex3f side = normal - axis * axisDot;
            float sideLength = side.Magnitude();

            // 원기둥이 법선 방향으로 뻗은 반길이로 먼저 걸러낸다.
            float extent = halfHeight * MathFast.Abs(axisDot) + radius * sideLength;
            if (plane.SignedDistance(center) - extent > 0.0f) return 0;

            uint used = 0;
            if (sideLength > PARALLEL_EPSILON)
            {
                // 기울어진 자세: 두 밑면의 평면 쪽 최저점
                Vertex3f rim = side * (-radius / sideLength);
                Vertex3f topAxis = axis * halfHeight;
                if (AddPlaneContact(buffer, cylinder.RigidBody, plane, center + topAxis + rim)) used++;
                if (AddPlaneContact(buffer, cylinder.RigidBody, plane, center - topAxis + rim)) used++;
            }
            else
            {
                // 똑바로 선 자세: 평면 쪽 밑면의 테두리 4점. 방향은 강체의 로컬 x, y축을 써서 프레임마다 흔들리지 않게 한다.
                float sign = axisDot > 0.0f ? -1.0f : 1.0f;
                Vertex3f cap = center + axis * (sign * halfHeight);
                Vertex3f e1 = cylinder.AxisX * radius;
                Vertex3f e2 = cylinder.AxisY * radius;
                if (AddPlaneContact(buffer, cylinder.RigidBody, plane, cap + e1)) used++;
                if (AddPlaneContact(buffer, cylinder.RigidBody, plane, cap - e1)) used++;
                if (AddPlaneContact(buffer, cylinder.RigidBody, plane, cap + e2)) used++;
                if (AddPlaneContact(buffer, cylinder.RigidBody, plane, cap - e2)) used++;
            }

            return used;
        }

        /// <summary>
        /// 원뿔과 반평면의 접촉점을 가져온다. 접촉점은 여러 개일 수 있다.
        /// - 기울어져 있으면 꼭짓점과 밑면 테두리의 평면 쪽 최저점 (눕힌 원뿔은 접촉선의 양 끝)
        /// - 밑면이 평면 쪽으로 똑바로 서 있으면 밑면 테두리 4점
        /// - 꼭짓점이 평면 쪽이면 꼭짓점 1점
        /// > 법선은 평면(body[1])에서 원뿔(body[0]) 쪽이다
        /// </summary>
        /// <param name="cone">원뿔</param>
        /// <param name="plane">평면</param>
        /// <param name="buffer">접촉을 담을 버퍼</param>
        /// <returns>추가된 접촉 수</returns>
        public static uint ConeAndHalfPlane(CollisionCone cone, CollisionPlane plane, ref ContactPoolBuffer buffer)
        {
            // 접촉이 발생했는지 확인한다.
            if (buffer.Remaining == 0) return 0;

            Vertex3f normal = plane.Normal;
            Vertex3f axis = cone.Axis;
            Vertex3f baseCenter = cone.Position + axis * cone.BaseZ;
            Vertex3f apex = cone.Position + axis * cone.ApexZ;
            float radius = cone.Radius;

            float axisDot = normal * axis;
            Vertex3f side = normal - axis * axisDot;
            float sideLength = side.Magnitude();

            uint used = 0;
            if (sideLength > PARALLEL_EPSILON)
            {
                // 기울어진 자세: 꼭짓점과 밑면 테두리의 최저점
                if (AddPlaneContact(buffer, cone.RigidBody, plane, apex)) used++;
                if (AddPlaneContact(buffer, cone.RigidBody, plane, baseCenter + side * (-radius / sideLength))) used++;
            }
            else if (axisDot > 0.0f)
            {
                // 꼭짓점이 위, 밑면이 평면 쪽: 밑면 테두리 4점
                Vertex3f e1 = cone.AxisX * radius;
                Vertex3f e2 = cone.AxisY * radius;
                if (AddPlaneContact(buffer, cone.RigidBody, plane, baseCenter + e1)) used++;
                if (AddPlaneContact(buffer, cone.RigidBody, plane, baseCenter - e1)) used++;
                if (AddPlaneContact(buffer, cone.RigidBody, plane, baseCenter + e2)) used++;
                if (AddPlaneContact(buffer, cone.RigidBody, plane, baseCenter - e2)) used++;
            }
            else
            {
                // 꼭짓점이 평면 쪽
                if (AddPlaneContact(buffer, cone.RigidBody, plane, apex)) used++;
            }

            return used;
        }

        /// <summary>
        /// 접촉점과 법선을 디버그 렌더링 목록에 추가한다. (디버그 전용, 힙 할당이 생긴다.)
        /// </summary>
        public static void AddDebugContact(Contact contact)
        {
            Debug.RenderPoints.Add(new RenderPont(contact.ContactPoint, Color4f.Red, 0.02f));
            Debug.RenderLines.Add(new RenderLine(contact.ContactPoint, contact.ContactPoint + contact.ContactNormal * 0.5f, Color4f.Red, 0.1f));
        }

        /// <summary>
        /// 풀에서 접촉을 빌려 값을 채운다. 마찰과 반발계수는 두 강체의 물질에서 구한다.
        /// - 디버그 표시가 켜져 있으면 접촉점도 그린다
        /// </summary>
        /// <param name="buffer">접촉을 담을 버퍼</param>
        /// <param name="one">첫번째 강체 (body[0])</param>
        /// <param name="two">두번째 강체 (body[1])</param>
        /// <param name="normal">접촉 법선 (두번째에서 첫번째를 향함)</param>
        /// <param name="point">접촉점 (월드)</param>
        /// <param name="penetration">관통깊이</param>
        /// <returns>접촉을 추가했으면 true, 풀이 가득 차 있으면 false</returns>
        private static bool AddContact(ContactPoolBuffer buffer, RigidBody one, RigidBody two, Vertex3f normal, Vertex3f point, float penetration)
        {
            Contact contact = buffer.Acquire();
            if (contact == null) return false;

            contact.ContactNormal = normal;
            contact.ContactPoint = point;
            contact.Penetration = penetration;
            contact.SetBodyData(one, two);

            // 디버깅을 위한 접촉점 보이기
            if (VisibleContactPoint) AddDebugContact(contact);

            return true;
        }

        /// <summary>
        /// 점이 평면 뒤쪽에 있으면 접촉을 추가한다.
        /// > 법선은 평면(body[1])에서 물체(body[0]) 쪽이다
        /// </summary>
        /// <param name="buffer">접촉을 담을 버퍼</param>
        /// <param name="body">평면과 접촉하는 강체</param>
        /// <param name="plane">평면</param>
        /// <param name="point">물체 위의 후보점</param>
        /// <returns>접촉을 추가했으면 true</returns>
        private static bool AddPlaneContact(ContactPoolBuffer buffer, RigidBody body, CollisionPlane plane, Vertex3f point)
        {
            float distance = plane.SignedDistance(point);
            if (distance > 0.0f) return false;

            return AddContact(buffer, body, plane.RigidBody, plane.Normal, point - plane.Normal * distance, -distance);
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