using System;
using OpenGL;
using Physics.Mathematics;
using ZetaExt;

namespace Physics.Collision
{
    public class Contact
    {
        const float VELOCITY_LIMIT = 0.25f;     // 이 접근 속도(m/s) 미만이면 반발하지 않는다
        const float ANGULAR_LIMIT = 0.002f;     // 위치 보정 시 각이동 제한 비율 (팔 길이 대비)
        const float DETERMINANT_LIMIT = 1e-10f; // 속도변화 행렬이 거의 특이하다고 보는 상대 기준

        Vertex3f _contactPoint; // 접촉점
        Vertex3f _contactNormal; // 접촉법선
        float _penetration = 0.0f; // 관통깊이
        float _desiredDeltaVelocity = 0.0f;

        /// <summary>
        /// 마찰력
        /// </summary>
        float _friction = 0.0f;

        /// <summary>
        /// 반발계수
        /// </summary>
        float _restitution = 0.0f;
        RigidBody[] _body; // 두 강체

        /// <summary>
        /// 접촉점의 월드변환행렬
        /// </summary>
        Matrix3x3f _contactWorld = Matrix3x3f.Identity;

        // 내부 계산을 위한 변수
        Vertex3f[] _relativeContactPosition = new Vertex3f[2];
        Vertex3f _contactClosedVelocity = Vertex3f.Zero;
        Vertex3f _tangent0 = Vertex3f.Zero;   // 접촉 좌표의 y축 (접선)
        Vertex3f _tangent1 = Vertex3f.Zero;   // 접촉 좌표의 z축 (접선)
        readonly float[] _deltaVelocity = new float[9];   // 마찰 충격량 계산용 속도변화 행렬 (행 우선 3x3)
        internal int SolverIndex0 = -1;   // 해소기의 강체 번호 (첫 번째 강체, 없으면 -1)
        internal int SolverIndex1 = -1;   // 해소기의 강체 번호 (두 번째 강체, 없으면 -1)

        // ApplyPositionChange 내부 계산용 임시 배열 (접촉이 풀에서 재사용되므로 생성 때 한 번만 할당한다)
        readonly float[] _angularMove = new float[2];     // 강체별 각운동 이동량
        readonly float[] _linearMove = new float[2];      // 강체별 선운동 이동량
        readonly float[] _linearInertia = new float[2];   // 강체별 선성분 관성
        readonly float[] _angularInertia = new float[2];  // 강체별 각성분 관성

        /// <summary>
        /// 접촉에 의하여 분리되어지는 분리속도(접촉점의 법선벡터가 양이다.)
        /// </summary>
        public float DesiredDeltaVelocity
        {
            get => _desiredDeltaVelocity;
        }

        /// <summary>
        /// 접촉점의 로컬공간을 월드공간으로의 변환행렬
        /// </summary>
        public Matrix3x3f ContactWorldTransform
        {
            get => _contactWorld;
        }

        /// <summary>
        /// 접근 속도의 합벡터
        /// </summary>
        public Vertex3f ContactClosedVelocity
        {
            get => _contactClosedVelocity;
            set => _contactClosedVelocity = value;
        }

        /// <summary>
        /// 두 강체의 중심으로부터의 상대적 월드좌표
        /// </summary>
        public Vertex3f[] RelativeContactPosition
        {
            get => _relativeContactPosition;
        }

        /// <summary>
        /// 반발계수
        /// </summary>
        public float Restitution
        {
            get => _restitution;
            set => _restitution = value;
        }

        /// <summary>
        /// 접촉점
        /// </summary>
        public Vertex3f ContactPoint
        {
            get => _contactPoint;
            set => _contactPoint = value;
        }

        /// <summary>
        /// 마찰계수
        /// </summary>
        public float Friction
        {
            get => _friction;
            set => _friction = value;
        }

        /// <summary>
        /// 관통깊이
        /// </summary>
        public float Penetration
        {
            get => _penetration;
            set => _penetration = value;
        }

        /// <summary>
        /// 접촉법선
        /// </summary>
        public Vertex3f ContactNormal
        {
            get => _contactNormal;
            set => _contactNormal = value;
        }

        /// <summary>
        /// 충돌한 두 개의 강체
        /// </summary>
        public RigidBody[] RigidBodies
        {
            get => _body;
        }

        /// <summary>
        /// 생성자
        /// </summary>
        public Contact()
        {
            _body = new RigidBody[2];
        }

        /// <summary>
        /// 풀에서 재사용하기 전에 모든 값을 새로 만든 접촉과 같은 상태로 되돌린다.
        /// 이전 스텝의 강체 참조도 여기서 끊는다.
        /// </summary>
        public void Reset()
        {
            _contactPoint = Vertex3f.Zero;
            _contactNormal = Vertex3f.Zero;
            _penetration = 0.0f;
            _desiredDeltaVelocity = 0.0f;
            _friction = 0.0f;
            _restitution = 0.0f;
            _body[0] = null;
            _body[1] = null;
            _contactWorld = Matrix3x3f.Identity;
            _relativeContactPosition[0] = Vertex3f.Zero;
            _relativeContactPosition[1] = Vertex3f.Zero;
            _contactClosedVelocity = Vertex3f.Zero;
            _tangent0 = Vertex3f.Zero;
            _tangent1 = Vertex3f.Zero;
            SolverIndex0 = -1;
            SolverIndex1 = -1;
        }

        /// <summary>
        /// 접촉데이터를 설정한다. (마찰과 반발계수를 직접 지정한다.)
        /// </summary>
        /// <param name="one"></param>
        /// <param name="two"></param>
        /// <param name="friction">마찰</param>
        /// <param name="restitution">반발</param>
        public void SetBodyData(RigidBody one, RigidBody two, float friction, float restitution)
        {
            if (_body == null) _body = new RigidBody[2];

            _body[0] = one;
            _body[1] = two;

            _friction = friction;
            _restitution = restitution;
        }

        /// <summary>
        /// 접촉데이터를 설정한다. 마찰과 반발계수는 두 강체의 물질에서 구한다.<br/>
        /// 마찰 = √(μ₀·μ₁), 반발 = max(e₀, e₁). two가 null이면 one의 값을 그대로 쓴다.
        /// </summary>
        /// <param name="one"></param>
        /// <param name="two"></param>
        public void SetBodyData(RigidBody one, RigidBody two)
        {
            if (_body == null) _body = new RigidBody[2];

            _body[0] = one;
            _body[1] = two;

            float friction = one.Matter.Friction;
            float restitution = one.Matter.Restitution;
            if (two != null)
            {
                friction = (float)Math.Sqrt(friction * two.Matter.Friction);
                restitution = Math.Max(restitution, two.Matter.Restitution);
            }

            _friction = friction;
            _restitution = restitution;
        }

        /// <summary>
        /// 마찰이 없을 때, 접촉법선 방향으로 desiredDeltaVelocity를 만드는 충격량(접촉 좌표)
        /// </summary>
        /// <returns></returns>
        public Vertex3f CalculateFrictionlessImpulse(float desiredDeltaVelocity)
        {
            // 단위 임펄스에 대한 접촉점에서의 접촉법선벡터방향의 속도의 변화량을 계산한다.
            float deltaVelocity = _body[0].GetVelocityPerUnitImpulse(_contactPoint, _contactNormal);
            if (_body[1] != null)
            {
                deltaVelocity += _body[1].GetVelocityPerUnitImpulse(_contactPoint, _contactNormal);
            }

            if (deltaVelocity <= 0.0f) return Vertex3f.Zero;

            // 속도에 의한 충격량의 변화로 이는 접촉점의 좌표계의 x좌표와 평행하다.
            return new Vertex3f(desiredDeltaVelocity / deltaVelocity, 0.0f, 0.0f);
        }

        /// <summary>
        /// 마찰이 있을 때의 충격량(접촉 좌표)을 계산한다.<br/>
        /// 접촉점의 접근속도 (법선은 목표값, 접선은 0)를 만드는 충격량을 구한 뒤, 마찰 원뿔을 넘으면 원뿔 위로 줄인다.
        /// </summary>
        /// <returns></returns>
        public Vertex3f CalculateFrictionImpulse()
        {
            float[] k = _deltaVelocity;

            // 접촉 좌표의 축 j 방향 단위 충격량이 접촉점 속도를 축 i로 얼마나 바꾸는가 (K[i,j])
            for (int j = 0; j < 3; j++)
            {
                Vertex3f u = Axis(j);
                Vertex3f dv = Vertex3f.Zero;
                for (int b = 0; b < 2; b++)
                {
                    if (_body[b] == null) continue;

                    // 두 번째 강체는 충격량의 방향이 반대이고 상대속도도 빼므로 부호가 같다.
                    Vertex3f r = _relativeContactPosition[b];
                    Vertex3f rotation = _body[b].InverseInertiaTensorWorld * r.Cross(u);
                    dv += u * _body[b].InverseMass + rotation.Cross(r);
                }

                for (int i = 0; i < 3; i++)
                {
                    k[i * 3 + j] = Axis(i) * dv;
                }
            }

            float a = k[0], b01 = k[1], c = k[2];
            float d = k[3], e = k[4], f = k[5];
            float g = k[6], h = k[7], i2 = k[8];

            float trace = a + e + i2;
            if (trace <= 0.0f) return Vertex3f.Zero;

            float det = a * (e * i2 - f * h) - b01 * (d * i2 - f * g) + c * (d * h - e * g);
            if (Math.Abs(det) <= DETERMINANT_LIMIT * trace * trace * trace)
            {
                // 행렬이 특이하면 마찰 없는 충격량으로 대신한다.
                return CalculateFrictionlessImpulse(_desiredDeltaVelocity);
            }

            // 없애야 할 접근속도: 법선은 목표 변화량, 접선은 현재 속도 전부
            float inv = 1.0f / det;
            float vx = _desiredDeltaVelocity;
            float vy = -_contactClosedVelocity.y;
            float vz = -_contactClosedVelocity.z;

            // K⁻¹ · v (여인수 전개)
            Vertex3f impulse = new Vertex3f(
                ((e * i2 - f * h) * vx + (c * h - b01 * i2) * vy + (b01 * f - c * e) * vz) * inv,
                ((f * g - d * i2) * vx + (a * i2 - c * g) * vy + (c * d - a * f) * vz) * inv,
                ((d * h - e * g) * vx + (b01 * g - a * h) * vy + (a * e - b01 * d) * vz) * inv);

            // 마찰 원뿔: 접선 충격량이 정지마찰이 줄 수 있는 크기를 넘으면 미끄러지는 것이므로 동마찰 크기로 줄인다.
            float planar = (float)Math.Sqrt(impulse.y * impulse.y + impulse.z * impulse.z);
            if (planar > impulse.x * _friction)
            {
                float dirY = impulse.y / planar;
                float dirZ = impulse.z / planar;

                float denominator = k[0] + k[1] * _friction * dirY + k[2] * _friction * dirZ;
                if (denominator <= 0.0f) return Vertex3f.Zero;

                float normalImpulse = _desiredDeltaVelocity / denominator;
                impulse = new Vertex3f(normalImpulse, dirY * _friction * normalImpulse, dirZ * _friction * normalImpulse);
            }

            return impulse;
        }

        /// <summary>
        /// 접촉 지점에서 관통만큼 두 강체를 밀어낸다. 관성이 큰 쪽이 적게 움직인다.<br/>
        /// 결과 이동량(선, 각)은 배열에 담아 반환한다. 접촉점은 CalculateInternals 때 저장한 상대위치를 쓴다.
        /// </summary>
        public void ApplyPositionChange(Vertex3f[] linearChange, Vertex3f[] angularChange)
        {
            float[] angularMove = _angularMove;
            float[] linearMove = _linearMove;
            float[] linearInertia = _linearInertia;
            float[] angularInertia = _angularInertia;

            // 임시 배열은 재사용되므로 이전 계산값을 지운다. (새 배열과 같은 상태)
            angularMove[0] = 0.0f; angularMove[1] = 0.0f;
            linearMove[0] = 0.0f; linearMove[1] = 0.0f;
            linearInertia[0] = 0.0f; linearInertia[1] = 0.0f;
            angularInertia[0] = 0.0f; angularInertia[1] = 0.0f;
            linearChange[0] = Vertex3f.Zero; linearChange[1] = Vertex3f.Zero;
            angularChange[0] = Vertex3f.Zero; angularChange[1] = Vertex3f.Zero;

            float totalInertia = 0.0f;

            for (int i = 0; i < 2; i++)
            {
                if (_body[i] == null) continue;
                RigidBody body = _body[i];

                // 법선 방향 단위 충격량이 만드는 접촉점의 법선 방향 속도 중 회전에 의한 몫
                Vertex3f r = _relativeContactPosition[i];
                Vertex3f angularInertiaWorld = body.InverseInertiaTensorWorld * r.Cross(_contactNormal);
                angularInertia[i] = angularInertiaWorld.Cross(r) * _contactNormal;

                // 선성분에 대한 질량의 역수를 계산한다.
                linearInertia[i] = body.InverseMass;

                // 두 강체의 선과 각성분의 관성을 모두 더한 값이다.
                totalInertia += linearInertia[i] + angularInertia[i];
            }

            // 둘 다 움직일 수 없으면 밀어낼 수 없다.
            if (totalInertia <= 0.0f) return;

            for (int i = 0; i < 2; i++)
            {
                if (_body[i] == null) continue;
                RigidBody body = _body[i];

                // 첫 번째 강체는 법선 방향, 두 번째는 반대 방향으로 이동한다.
                float sign = (i == 0) ? 1.0f : -1.0f;
                angularMove[i] = sign * _penetration * (angularInertia[i] / totalInertia);
                linearMove[i] = sign * _penetration * (linearInertia[i] / totalInertia);

                // 과회전방지: 접촉점이 중심에서 법선에 수직으로 떨어진 거리에 비례해 각이동을 제한한다.
                Vertex3f r = _relativeContactPosition[i];
                Vertex3f projection = r - _contactNormal * (r * _contactNormal);
                float maxMagnitude = ANGULAR_LIMIT * projection.Magnitude();

                if (angularMove[i] < -maxMagnitude)
                {
                    float totalMove = angularMove[i] + linearMove[i];
                    angularMove[i] = -maxMagnitude;
                    linearMove[i] = totalMove - angularMove[i];
                }
                else if (angularMove[i] > maxMagnitude)
                {
                    float totalMove = angularMove[i] + linearMove[i];
                    angularMove[i] = maxMagnitude;
                    linearMove[i] = totalMove - angularMove[i];
                }

                if (angularMove[i] == 0.0f || angularInertia[i] == 0.0f)
                {
                    angularChange[i] = Vertex3f.Zero;
                }
                else
                {
                    Vertex3f targetAngularDirection = r.Cross(_contactNormal);
                    angularChange[i] = (body.InverseInertiaTensorWorld * targetAngularDirection) * (angularMove[i] / angularInertia[i]);
                }

                linearChange[i] = _contactNormal * linearMove[i];

                // 선형 이동을 적용한다.
                body.Position += linearChange[i];

                // 각이동에 따른 방향을 적용한다. (값 형식 Quat이므로 임시 객체가 생기지 않는다.)
                Quat q = body.Orientation;
                q.AddScaledVector(angularChange[i], 1.0f);
                body.Orientation = q;
            }
        }

        /// <summary>
        /// 접촉점에서 반발과 마찰에 따른 충격량을 계산하여 두 강체의 속도와 회전을 변화시킨다.<br/>
        /// 강체별 속도 변화량과 각속도 변화량은 배열에 담아 반환한다.
        /// </summary>
        public void ApplyVelocityChange(Vertex3f[] velocityChange, Vertex3f[] rotationChange)
        {
            velocityChange[0] = Vertex3f.Zero; velocityChange[1] = Vertex3f.Zero;
            rotationChange[0] = Vertex3f.Zero; rotationChange[1] = Vertex3f.Zero;

            // 접촉점의 로컬공간에서의 충격량
            Vertex3f impulseContact;
            if (_friction == 0.0f)
                impulseContact = CalculateFrictionlessImpulse(_desiredDeltaVelocity);
            else
                impulseContact = CalculateFrictionImpulse();

            // 접촉점의 월드공간에서의 충격량
            Vertex3f impulse = _contactNormal * impulseContact.x + _tangent0 * impulseContact.y + _tangent1 * impulseContact.z;

            // 충격량을 적용하여 첫번째 강체에 선속도와 각속도를 반영한다.
            Vertex3f impulsiveTorque = _relativeContactPosition[0].Cross(impulse);
            rotationChange[0] = _body[0].InverseInertiaTensorWorld * impulsiveTorque;
            velocityChange[0] = impulse * _body[0].InverseMass;

            _body[0].Velocity += velocityChange[0];
            _body[0].Rotation += rotationChange[0];

            // 충격량을 적용하여 두번째 강체에 선속도와 각속도를 반영한다. (충격량은 반대이다.)
            if (_body[1] != null)
            {
                impulsiveTorque = impulse.Cross(_relativeContactPosition[1]);
                rotationChange[1] = _body[1].InverseInertiaTensorWorld * impulsiveTorque;
                velocityChange[1] = impulse * -_body[1].InverseMass;

                _body[1].Velocity += velocityChange[1];
                _body[1].Rotation += rotationChange[1];
            }
        }

        /// <summary>
        /// 1. 접촉점의 로컬좌표계<br/>
        /// 2. 강체의 접근속도의 합<br/>
        /// 3. 접촉점의 두 강체의 상대좌표<br/>
        /// 4. 반발계수에 따른 강체의 분리를 위한 속도의 합<br/>
        /// </summary>
        /// <param name="duration"></param>
        public void CalculateInternals(float duration)
        {
            // 첫번째 강체가 Null이면 두 강체를 교환하여 첫번째 강체가 널이 되지 않도록 한다.
            if (_body[0] == null) SwapBodies();

            // 접촉점을 접촉법선을 x축으로 정규직교기저를 만든다.
            CalculateContactBasis();

            // 두 강체의 원점으로부터 접촉점의 상대좌표를 계산한다.
            _relativeContactPosition[0] = _contactPoint - _body[0].Position;
            if (_body[1] != null)
            {
                _relativeContactPosition[1] = _contactPoint - _body[1].Position;
            }

            // 두 강체로부터 접근속도의 합을 구한다.
            _contactClosedVelocity = CalculateLocalVelocity(0, duration);
            if (_body[1] != null)
            {
                // 강체의 로컬좌표로 계산하므로 1번째 강체의 접촉법선에 반대방향이므로
                // 속도를 더하지 않고 빼주어야 한다.
                _contactClosedVelocity -= CalculateLocalVelocity(1, duration);
            }

            // 반발계수에 따른 변경되어져야 할 속도(분리속도)를 계산한다.
            CalculateDesiredDeltaVelocity(duration);
        }

        /// <summary>
        /// 충돌한 두 강체의 접근속도(법선 성분)가 반발계수에 따른 분리속도가 되기 위해 필요한 속도 변화량을 계산하여
        /// 내부 값(DesiredDeltaVelocity)에 저장한다. 접근속도가 VELOCITY_LIMIT 미만이면 반발하지 않는다.
        /// </summary>
        /// <param name="duration"></param>
        public void CalculateDesiredDeltaVelocity(float duration)
        {
            // 이번 스텝의 가속도(중력 등)만으로 생긴 접근속도는 반발 대상이 아니다.
            float velocityFromAcc = 0.0f;

            if (_body[0].IsAwake)
                velocityFromAcc += (_body[0].LastFrameAcceleration * duration) * _contactNormal;

            if (_body[1] != null && _body[1].IsAwake)
                velocityFromAcc -= (_body[1].LastFrameAcceleration * duration) * _contactNormal;

            // 접근속도가 일정 속도 이하이면 반발계수를 0으로 하여 반발하지 않도록 한다.
            float thisRestitution = _restitution;
            if (Math.Abs(_contactClosedVelocity.x) < VELOCITY_LIMIT)
            {
                thisRestitution = 0.0f;
            }

            // 반발계수에 따른 분리속도를 위한 변화를 필요로 하는 속도
            _desiredDeltaVelocity = -_contactClosedVelocity.x - thisRestitution * (_contactClosedVelocity.x - velocityFromAcc);
        }

        /// <summary>
        /// 두 강체의 속도가 바뀐 뒤 접근속도(접촉 좌표)를 갱신한다.
        /// </summary>
        /// <param name="deltaVelocityWorld">접촉점 속도의 월드 변화량</param>
        /// <param name="sign">첫 번째 강체는 +1, 두 번째 강체는 -1</param>
        public void AddClosedVelocity(Vertex3f deltaVelocityWorld, float sign)
        {
            _contactClosedVelocity += new Vertex3f(
                _contactNormal * deltaVelocityWorld,
                _tangent0 * deltaVelocityWorld,
                _tangent1 * deltaVelocityWorld) * sign;
        }

        /// <summary>
        /// 두 강체의 인덱스 위치를 교환한다.
        /// </summary>
        private void SwapBodies()
        {
            _contactNormal *= -1.0f;
            RigidBody temp = _body[0];
            _body[0] = _body[1];
            _body[1] = temp;
        }

        /// <summary>
        /// 접촉 좌표의 축을 번호(0: 법선, 1, 2: 접선)로 가져온다.
        /// </summary>
        private Vertex3f Axis(int index)
        {
            if (index == 0) return _contactNormal;
            return index == 1 ? _tangent0 : _tangent1;
        }

        /// <summary>
        /// 접촉점에서의 접촉좌표공간(접촉벡터x축의 정규직교기저)의 접근속도를 가져온다.
        /// </summary>
        /// <param name="bodyIndex"></param>
        /// <param name="duration"></param>
        /// <returns></returns>
        private Vertex3f CalculateLocalVelocity(uint bodyIndex, float duration)
        {
            RigidBody rigidBody = _body[bodyIndex % 2];

            // 접촉점에서의 회전속도와 선속도를 합하여 접촉점에서의 월드공간의 속도벡터를 계산한다.
            Vertex3f velocity = rigidBody.GetWorldVelocity(_contactPoint);

            // 강체의 업데이트를 이미 실행하였으므로, 강체에 작용한 힘을 계산하기 위하여
            // 가속도에 기인한 속도를 접촉평면 안(접선 방향)에서만 더한다. 법선 성분은 무시한다.
            Vertex3f accVelocity = rigidBody.LastFrameAcceleration * duration;

            // 월드공간의 속도벡터를 접촉점의 로컬공간의 속도벡터로 변환한다.
            return new Vertex3f(
                _contactNormal * velocity,
                _tangent0 * (velocity + accVelocity),
                _tangent1 * (velocity + accVelocity));
        }

        /// <summary>
        /// 접촉에 대하여 임의의 정규직교기저를 만든다.</br>
        /// - 각 벡터가 열의 값으로 지정되는 3x3행렬을 만든다.</br>
        /// - 로컬 공간의 좌표가 월드좌표로 변환하는 행렬을 만든다.</br>
        /// </summary>
        private void CalculateContactBasis()
        {
            //                 x-axis (contactNormal)
            //            _______|_______________
            //           /       |              /
            //          /        |____ z-axis  /
            //         /        /             /
            //        /       y-axis         /
            //       /______________________/

            Vertex3f tangent0 = Vertex3f.Zero;
            Vertex3f tangent1;

            float x = _contactNormal.x;
            float y = _contactNormal.y;
            float z = _contactNormal.z;

            if (x.Abs() > y.Abs())
            {
                float s = 1.0f / (z * z + x * x).Sqr();
                tangent0.x = z * s;
                tangent0.y = 0.0f;
                tangent0.z = -x * s;

                tangent1 = _contactNormal.Cross(tangent0);
            }
            else
            {
                float s = 1.0f / (y * y + z * z).Sqr();
                tangent0.x = 0.0f;
                tangent0.y = -z * s;
                tangent0.z = y * s;

                tangent1 = _contactNormal.Cross(tangent0);
            }

            _tangent0 = tangent0;
            _tangent1 = tangent1;

            // 최종 3개의 x,y,z축으로 월드변환행렬(정규직교기저)을 만든다.
            _contactWorld.Framed(_contactNormal, tangent0, tangent1);
        }
    }
}