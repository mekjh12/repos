using OpenGL;
using Physics.Collision;
using System;
using System.Collections.Generic;
using ZetaExt;

namespace Physics
{
    /// <summary>
    /// 접촉 해소기. 접촉을 "가장 나쁜 것부터 하나씩" 풀던 방식을 "아래쪽부터 차례로 훑기(sweep)"로 바꿨다.<br/>
    /// 강체마다 자기 접촉 목록(인접표)을 스텝마다 만들어, 접촉 하나를 푼 뒤 관련 접촉만 갱신한다.<br/>
    /// 비용: 훑기 횟수 × 접촉 수 × (1 + 강체당 접촉 수). 접촉 수의 제곱이 아니다.
    /// </summary>
    public class ContactResolver
    {
        const float ORDER_STATIC_BIAS = 1000.0f;   // 정적 상대(지면 등)와의 접촉이 항상 먼저 풀리도록 정렬 키에서 빼는 값

        float _velocityEpsilon = 0.005f;   // 속도 해소 기준 (이보다 작은 목표 속도 변화는 건너뛴다)
        float _positionEpsilon = 0.01f;    // 위치 해소 기준 (이보다 얕은 관통은 건너뛴다)
        int _positionSweeps = 3;           // 위치 해소 훑기 최대 횟수
        int _velocitySweeps = 6;           // 속도 해소 훑기 최대 횟수

        // 접촉 하나를 해소할 때 쓰는 임시 배열. 접촉마다 새로 만들지 않고 재사용하며, 쓰기 전에 0으로 지운다.
        readonly Vertex3f[] _linearChange = new Vertex3f[2];     // 강체별 선형 이동량
        readonly Vertex3f[] _angularChange = new Vertex3f[2];    // 강체별 각 이동량
        readonly Vertex3f[] _velocityChange = new Vertex3f[2];   // 강체별 속도 변화량
        readonly Vertex3f[] _rotationChange = new Vertex3f[2];   // 강체별 각속도 변화량

        // 강체 → 접촉 인접표 (스텝마다 계수 정렬로 다시 만든다. 모자랄 때만 2배로 키운다.)
        int _stamp;                                // 스텝 번호. 강체의 SolverStamp와 비교해 이번 스텝에 등록됐는지 판단한다
        int _bodyCount;                            // 이번 스텝에 접촉이 있는 강체 수
        int[] _bodyStart = new int[130];           // 강체 i의 접촉은 _bodyContacts[_bodyStart[i] .. _bodyStart[i+1])
        int[] _bodyFill = new int[130];            // 인접표를 채우는 쓰기 위치
        int[] _bodyContacts = new int[128];        // 접촉 번호
        int[] _order = new int[64];                // 해소 순서 (접촉 번호)
        float[] _orderKey = new float[64];         // 정렬 키 (접촉점 높이)

        /// <summary>
        /// 이번 스텝의 접촉 수 (진단용)
        /// </summary>
        public int ContactCount { get; private set; }

        /// <summary>
        /// 이번 스텝에 접촉이 있는 강체 수 (진단용)
        /// </summary>
        public int BodyCount => _bodyCount;

        /// <summary>
        /// 위치 해소에서 실제로 훑은 횟수 (진단용)
        /// </summary>
        public int PositionSweepsUsed { get; private set; }

        /// <summary>
        /// 속도 해소에서 실제로 훑은 횟수 (진단용)
        /// </summary>
        public int VelocitySweepsUsed { get; private set; }

        /// <summary>
        /// 위치 해소에서 접촉을 실제로 적용한 횟수 (진단용)
        /// </summary>
        public int PositionApplied { get; private set; }

        /// <summary>
        /// 속도 해소에서 접촉을 실제로 적용한 횟수 (진단용)
        /// </summary>
        public int VelocityApplied { get; private set; }

        public ContactResolver(float positionEpsilon = 0.01f, float velocityEpsilon = 0.005f,
                    int positionSweeps = 3, int velocitySweeps = 6)
        {
            _positionEpsilon = positionEpsilon;
            _velocityEpsilon = velocityEpsilon;
            _positionSweeps = positionSweeps;
            _velocitySweeps = velocitySweeps;
        }

        public void ResolveContacts(List<Contact> data, float duration)
        {
            ContactCount = data.Count;
            PositionSweepsUsed = 0;
            VelocitySweepsUsed = 0;
            PositionApplied = 0;
            VelocityApplied = 0;

            // 접촉데이터가 없으면 반환한다.
            if (data.Count == 0)
            {
                _bodyCount = 0;
                return;
            }

            // 접촉 처리를 위해 데이터를 준비한다. (좌표계, 접근속도, 인접표, 해소 순서)
            PrepareContacts(data, duration);

            // 접촉에 따른 관통된 깊이를 처리한다.
            AdjustPositions(data, duration);

            // 접촉에 따른 속도를 처리한다.
            AdjustVelocities(data, duration);
        }

        /// <summary>
        /// 1. 접촉점의 로컬좌표계, 접근속도, 상대좌표, 반발에 따른 목표 속도 변화<br/>
        /// 2. 강체 → 접촉 인접표<br/>
        /// 3. 해소 순서 (접촉점이 낮은 것부터, 정적 상대와의 접촉이 가장 먼저)<br/>
        /// </summary>
        private void PrepareContacts(List<Contact> data, float duration)
        {
            int count = data.Count;
            EnsureCapacity(count);

            _stamp++;
            _bodyCount = 0;

            for (int i = 0; i < count; i++)
            {
                Contact contact = data[i];

                if (contact.ContactNormal == Vertex3f.Zero)
                    throw new System.Exception("접촉 법선이 0 입니다.");

                // 접촉데이터의 내부자료를 처리한다. (첫 강체가 null이면 여기서 두 강체가 교환되므로 인덱스는 그 뒤에 정한다.)
                contact.CalculateInternals(duration);

                contact.SolverIndex0 = BodyIndex(contact.RigidBodies[0]);
                contact.SolverIndex1 = BodyIndex(contact.RigidBodies[1]);

                _order[i] = i;
                _orderKey[i] = contact.ContactPoint.z - (contact.RigidBodies[1] == null ? ORDER_STATIC_BIAS : 0.0f);
            }

            // 계수 정렬로 강체별 접촉 목록을 만든다.
            int bodyCount = _bodyCount;
            for (int k = 0; k <= bodyCount; k++) _bodyStart[k] = 0;

            for (int i = 0; i < count; i++)
            {
                Contact contact = data[i];
                if (contact.SolverIndex0 >= 0) _bodyStart[contact.SolverIndex0 + 1]++;
                if (contact.SolverIndex1 >= 0) _bodyStart[contact.SolverIndex1 + 1]++;
            }

            for (int k = 0; k < bodyCount; k++)
            {
                _bodyStart[k + 1] += _bodyStart[k];
                _bodyFill[k] = _bodyStart[k];
            }

            for (int i = 0; i < count; i++)
            {
                Contact contact = data[i];
                if (contact.SolverIndex0 >= 0) _bodyContacts[_bodyFill[contact.SolverIndex0]++] = i;
                if (contact.SolverIndex1 >= 0) _bodyContacts[_bodyFill[contact.SolverIndex1]++] = i;
            }

            // 낮은 접촉부터 푼다. (기본형 배열 정렬이라 할당이 없다.)
            Array.Sort(_orderKey, _order, 0, count);
        }

        /// <summary>
        /// 관통이 있는 접촉을 낮은 것부터 차례로 풀고, 같은 강체를 가진 접촉의 관통깊이를 갱신한다. 적용된 접촉이 없으면 끝낸다.
        /// </summary>
        private void AdjustPositions(List<Contact> data, float duration)
        {
            Vertex3f[] linearChange = _linearChange;
            Vertex3f[] angularChange = _angularChange;
            int count = data.Count;

            for (int sweep = 0; sweep < _positionSweeps; sweep++)
            {
                int applied = 0;

                for (int o = 0; o < count; o++)
                {
                    Contact contact = data[_order[o]];
                    if (contact.Penetration <= _positionEpsilon) continue;

                    // 두 강체의 위치를 조정한다. (배열은 함수 안에서 0으로 지워진다.)
                    contact.ApplyPositionChange(linearChange, angularChange);
                    UpdatePenetrations(data, contact, linearChange, angularChange);
                    applied++;
                }

                PositionSweepsUsed = sweep + 1;
                PositionApplied += applied;
                if (applied == 0) break;
            }
        }

        /// <summary>
        /// 분리되어야 하는 접촉(목표 속도 변화가 양수)을 낮은 것부터 차례로 풀고,
        /// 같은 강체를 가진 접촉의 접근속도와 목표 속도 변화를 갱신한다. 적용된 접촉이 없으면 끝낸다.
        /// </summary>
        private void AdjustVelocities(List<Contact> data, float duration)
        {
            Vertex3f[] velocityChange = _velocityChange;
            Vertex3f[] rotationChange = _rotationChange;
            int count = data.Count;

            for (int sweep = 0; sweep < _velocitySweeps; sweep++)
            {
                int applied = 0;

                for (int o = 0; o < count; o++)
                {
                    Contact contact = data[_order[o]];

                    // 음수는 이미 벌어지는 중이므로 대상이 아니다.
                    if (contact.DesiredDeltaVelocity <= _velocityEpsilon) continue;

                    contact.ApplyVelocityChange(velocityChange, rotationChange);
                    UpdateVelocities(data, contact, velocityChange, rotationChange, duration);
                    applied++;
                }

                VelocitySweepsUsed = sweep + 1;
                VelocityApplied += applied;
                if (applied == 0) break;
            }
        }

        /// <summary>
        /// 위치 조정으로 움직인 두 강체에 붙은 접촉의 관통깊이만 갱신한다.
        /// </summary>
        private void UpdatePenetrations(List<Contact> data, Contact solved, Vertex3f[] linearChange, Vertex3f[] angularChange)
        {
            for (int d = 0; d < 2; d++)
            {
                int body = d == 0 ? solved.SolverIndex0 : solved.SolverIndex1;
                if (body < 0) continue;

                int end = _bodyStart[body + 1];
                for (int k = _bodyStart[body]; k < end; k++)
                {
                    Contact c = data[_bodyContacts[k]];

                    for (int b = 0; b < 2; b++)
                    {
                        int index = b == 0 ? c.SolverIndex0 : c.SolverIndex1;
                        if (index != body) continue;

                        Vertex3f deltaPosition = linearChange[d] + angularChange[d].Cross(c.RelativeContactPosition[b]);

                        // 첫 번째 강체가 법선 방향으로 움직이면 관통은 줄고, 두 번째 강체는 반대이다.
                        c.Penetration += (deltaPosition * c.ContactNormal) * (b == 0 ? -1.0f : 1.0f);
                    }
                }
            }
        }

        /// <summary>
        /// 속도 조정으로 바뀐 두 강체에 붙은 접촉의 접근속도와 목표 속도 변화만 갱신한다.
        /// </summary>
        private void UpdateVelocities(List<Contact> data, Contact solved, Vertex3f[] velocityChange, Vertex3f[] rotationChange, float duration)
        {
            for (int d = 0; d < 2; d++)
            {
                int body = d == 0 ? solved.SolverIndex0 : solved.SolverIndex1;
                if (body < 0) continue;

                int end = _bodyStart[body + 1];
                for (int k = _bodyStart[body]; k < end; k++)
                {
                    Contact c = data[_bodyContacts[k]];

                    for (int b = 0; b < 2; b++)
                    {
                        int index = b == 0 ? c.SolverIndex0 : c.SolverIndex1;
                        if (index != body) continue;

                        Vertex3f deltaVelocity = velocityChange[d] + rotationChange[d].Cross(c.RelativeContactPosition[b]);

                        // 접근속도는 첫 번째 강체 속도에서 두 번째 강체 속도를 뺀 값이다.
                        c.AddClosedVelocity(deltaVelocity, b == 0 ? 1.0f : -1.0f);
                        c.CalculateDesiredDeltaVelocity(duration);
                    }
                }
            }
        }

        /// <summary>
        /// 강체의 해소기 번호를 돌려준다. 이번 스텝에 처음 보는 강체면 새 번호를 준다. null이면 -1.
        /// </summary>
        private int BodyIndex(RigidBody body)
        {
            if (body == null) return -1;

            if (body.SolverStamp != _stamp)
            {
                body.SolverStamp = _stamp;
                body.SolverIndex = _bodyCount++;
            }
            return body.SolverIndex;
        }

        /// <summary>
        /// 접촉 수에 맞게 작업 배열을 키운다. (모자랄 때만 2배로 키우므로 정상 상태에서는 할당이 없다.)
        /// </summary>
        private void EnsureCapacity(int contactCount)
        {
            if (_order.Length < contactCount)
            {
                int size = Math.Max(contactCount, _order.Length * 2);
                _order = new int[size];
                _orderKey = new float[size];
            }

            int links = contactCount * 2;
            if (_bodyContacts.Length < links)
            {
                int size = Math.Max(links, _bodyContacts.Length * 2);
                _bodyContacts = new int[size];
                _bodyStart = new int[size + 2];
                _bodyFill = new int[size + 2];
            }
        }
    }
}