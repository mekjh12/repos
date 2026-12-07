using OpenGL;
using Physics.Collision;
using System;
using System.Collections.Generic;
using ZetaExt;

namespace Physics
{
    public class ContactResolver
    {
        float _velocityEpsilon = 0.001f;  // 속도 해소를 멈추는 기준 (이보다 작은 목표 속도 변화는 무시한다)
        float _positionEpsilon = 0.01f;   // 위치 해소를 멈추는 기준 (이보다 얕은 관통은 무시한다)
        int _iterationsPerContact = 4;    // 접촉 하나당 반복 횟수 (총 반복 = 접촉 수 × 이 값)
        int _maxIterations = 2000;        // 위치, 속도 해소 각각의 반복 상한

        // 접촉 하나를 해소할 때 쓰는 임시 배열. 접촉마다 새로 만들지 않고 재사용하며, 쓰기 전에 0으로 지운다.
        readonly Vertex3f[] _linearChange = new Vertex3f[2];     // 강체별 선형 이동량
        readonly Vertex3f[] _angularChange = new Vertex3f[2];    // 강체별 각 이동량
        readonly Vertex3f[] _velocityChange = new Vertex3f[2];   // 강체별 속도 변화량
        readonly Vertex3f[] _rotationChange = new Vertex3f[2];   // 강체별 각속도 변화량

        public ContactResolver(float positionEpsilon = 0.01f, float velocityEpsilon = 0.001f, int iterationsPerContact = 4, int maxIterations = 2000)
        {
            _positionEpsilon = positionEpsilon;
            _velocityEpsilon = velocityEpsilon;
            _iterationsPerContact = iterationsPerContact;
            _maxIterations = maxIterations;
        }

        public void ResolveContacts(List<Contact> data, float duration)
        {
            // 접촉데이터가 없으면 반환한다.
            if (data.Count == 0) return;

            // 접촉 처리를 위해 데이터를 준비한다.
            PrepareContacts(data, duration);

            // 접촉에 따른 관통된 깊이를 처리한다.
            AdjustPositions(data, duration);

            // 접촉에 따른 속도를 처리한다.
            AdjustVelocities(data, duration);
        }

        /// <summary>
        /// 1. 접촉점의 로컬좌표계<br/>
        /// 2. 강체의 접근속도의 합<br/>
        /// 3. 접촉점의 두 강체의 상대좌표<br/>
        /// 4. 반발계수에 따른 강체의 분리를 위한 속도의 합<br/>
        /// </summary>
        /// <param name="data"></param>
        /// <param name="duration"></param>
        private void PrepareContacts(List<Contact> data, float duration)
        {
            foreach (Contact contact in data)
            {
                if (contact == null) continue;

                if (contact.ContactNormal == Vertex3f.Zero)
                    throw new System.Exception("");

                // 접촉데이터의 내부자료를 처리한다.
                contact.CalculateInternals(duration);
            }
        }

        /// <summary>
        /// 관통이 가장 깊은 접촉부터 하나씩 풀고, 같은 강체를 가진 다른 접촉의 관통깊이를 갱신하며 반복한다.
        /// </summary>
        private void AdjustPositions(List<Contact> data, float duration)
        {
            Vertex3f[] linearChange = _linearChange;
            Vertex3f[] angularChange = _angularChange;

            int maxIterations = Math.Min(data.Count * _iterationsPerContact, _maxIterations);

            for (int used = 0; used < maxIterations; used++)
            {
                // 최대관통깊이를 갖는 접촉을 찾는다.
                float max = _positionEpsilon;
                int index = -1;
                for (int i = 0; i < data.Count; i++)
                {
                    Contact c = data[i];
                    if (c == null) continue;
                    if (c.Penetration > max)
                    {
                        max = c.Penetration;
                        index = i;
                    }
                }

                // 풀어야 할 관통이 없으면 끝낸다.
                if (index < 0) break;

                // 최대관통 접촉에 대하여 두 강체의 위치를 조정한다. (배열은 함수 안에서 0으로 지워진다.)
                Contact worstContact = data[index];
                worstContact.ApplyPositionChange(linearChange, angularChange);

                // 위치 조정으로 움직인 강체를 가진 접촉의 관통깊이를 갱신한다.
                for (int i = 0; i < data.Count; i++)
                {
                    Contact c = data[i];
                    if (c == null) continue;

                    for (int b = 0; b < 2; b++)
                    {
                        if (c.RigidBodies[b] == null) continue;

                        for (int d = 0; d < 2; d++)
                        {
                            if (c.RigidBodies[b] == worstContact.RigidBodies[d])
                            {
                                Vertex3f deltaPosition = linearChange[d] + angularChange[d].Cross(c.RelativeContactPosition[b]);

                                // 첫 번째 강체가 법선 방향으로 움직이면 관통은 줄고, 두 번째 강체는 반대이다.
                                c.Penetration += (deltaPosition * c.ContactNormal) * (b == 0 ? -1.0f : 1.0f);
                            }
                        }
                    }
                }
            }
        }

        /// <summary>
        /// 목표 속도 변화가 가장 큰 접촉부터 하나씩 풀고, 같은 강체를 가진 다른 접촉의 접근속도를 갱신하며 반복한다.
        /// </summary>
        private void AdjustVelocities(List<Contact> data, float duration)
        {
            Vertex3f[] velocityChange = _velocityChange;
            Vertex3f[] rotationChange = _rotationChange;

            int maxIterations = Math.Min(data.Count * _iterationsPerContact, _maxIterations);

            for (int used = 0; used < maxIterations; used++)
            {
                // 가장 크게 분리되어야 하는 접촉을 찾는다. (음수는 이미 벌어지는 중이므로 대상이 아니다.)
                float max = _velocityEpsilon;
                int index = -1;
                for (int i = 0; i < data.Count; i++)
                {
                    Contact c = data[i];
                    if (c == null) continue;
                    if (c.DesiredDeltaVelocity > max)
                    {
                        max = c.DesiredDeltaVelocity;
                        index = i;
                    }
                }

                // 풀어야 할 속도가 없으면 끝낸다.
                if (index < 0) break;

                // 최대 속력을 갖는 접촉점에서의 두 강체의 속도를 조정한다.
                Contact bestContact = data[index];
                bestContact.ApplyVelocityChange(velocityChange, rotationChange);

                // 속도 조정으로 바뀐 강체를 가진 접촉의 접근속도와 목표 속도 변화를 갱신한다.
                for (int i = 0; i < data.Count; i++)
                {
                    Contact c = data[i];
                    if (c == null) continue;

                    for (int b = 0; b < 2; b++)
                    {
                        if (c.RigidBodies[b] == null) continue;

                        for (int d = 0; d < 2; d++)
                        {
                            if (c.RigidBodies[b] == bestContact.RigidBodies[d])
                            {
                                Vertex3f deltaVelocity = velocityChange[d] + rotationChange[d].Cross(c.RelativeContactPosition[b]);

                                // 접근속도는 첫 번째 강체 속도에서 두 번째 강체 속도를 뺀 값이다.
                                c.AddClosedVelocity(deltaVelocity, b == 0 ? 1.0f : -1.0f);
                                c.CalculateDesiredDeltaVelocity(duration);
                            }
                        }
                    }
                }
            }
        }
    }
}