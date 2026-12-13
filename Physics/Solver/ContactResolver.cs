using OpenGL;
using Physics.Collision;
using System;
using System.Collections.Generic;
using ZetaExt;

namespace Physics
{
    /// <summary>
    /// # 접촉 해소기 (ContactResolver)
    /// 접촉을 아래쪽부터 차례로 훑으며(sweep) 관통과 속도를 해소한다
    ///
    /// ## 해소 순서
    /// 1. 준비: 접촉 내부자료 계산, 강체 → 접촉 인접표, 해소 순서 정렬
    /// 2. 위치 해소: 관통된 접촉을 밀어낸다
    /// 3. 속도 해소: 접근 중인 접촉의 속도를 바꾼다
    ///
    /// ## 정렬 키
    /// 값이 작은 접촉부터 푼다. $z$ 는 접촉점의 높이이다.
    ///
    /// $$ key = z - b, \quad b = 1000 \text{ (움직일 수 없는 상대가 있음)}, \ 0 \text{ (그 외)} $$
    ///
    /// ## 움직일 수 없는 몸체
    /// 역질량이 0 인 몸체(평면 같은 정적, 키네마틱, 상대가 없는 월드)는 인접표에 넣지 않는다
    /// - 풀어도 속도와 위치가 변하지 않으므로, 넣으면 접촉을 풀 때마다 그 몸체에 붙은 접촉을 헛되이 다시 계산한다
    /// - 평면에 닿은 접촉이 많을수록 비용이 제곱으로 늘던 원인이었다 (측정 P0)
    ///
    /// ## 비용
    /// 접촉 하나를 푼 뒤에는 같은 강체에 붙은 접촉만 갱신한다.
    /// $S$ 는 훑기 횟수, $C$ 는 접촉 수, $k$ 는 강체당 접촉 수이다.
    ///
    /// $$ O(S \cdot C \cdot (1 + k)) $$
    ///
    /// ---
    /// ! 접촉점 높이 차이가 1000m를 넘으면 움직일 수 없는 상대의 접촉이 먼저라는 보장이 없다
    /// ! 여러 해소기가 같은 강체를 다루면 `SolverIndex` 가 잘못될 수 있다
    /// ! 역질량이 0 이 아닌 몸체가 풀어도 안 변하는 경우는 없다고 가정한다 (역질량 0 이면 항상 인접표에서 뺀다)
    /// </summary>
    public class ContactResolver
    {
        const float ORDER_STATIC_BIAS = 1000.0f;   // 움직일 수 없는 상대(지면, 정적, 키네마틱)와의 접촉이 먼저 풀리도록 정렬 키에서 빼는 값

        readonly float _positionEpsilon;   // 위치 해소 기준 (이보다 얕은 관통은 건너뛴다)
        readonly float _velocityEpsilon;   // 속도 해소 기준 (이보다 작은 목표 속도 변화는 건너뛴다)
        readonly int _positionSweeps;      // 위치 해소 훑기 최대 횟수
        readonly int _velocitySweeps;      // 속도 해소 훑기 최대 횟수

        // 접촉 하나를 해소할 때 쓰는 임시 배열. 접촉마다 새로 만들지 않고 재사용하며, 쓰기 전에 0으로 지운다.
        readonly Vertex3f[] _linearChange = new Vertex3f[2];     // 강체별 선형 이동량
        readonly Vertex3f[] _angularChange = new Vertex3f[2];    // 강체별 각 이동량
        readonly Vertex3f[] _velocityChange = new Vertex3f[2];   // 강체별 속도 변화량
        readonly Vertex3f[] _rotationChange = new Vertex3f[2];   // 강체별 각속도 변화량

        // 강체 → 접촉 인접표 (스텝마다 계수 정렬로 다시 만든다. 모자랄 때만 키운다.)
        int _stamp;                                // 스텝 번호. 강체의 SolverStamp와 비교해 이번 스텝에 등록됐는지 판단한다
        int _bodyCount;                            // 이번 스텝에 접촉이 있는 강체 수
        int[] _bodyStart = new int[130];           // 강체 i의 접촉은 _bodyContacts[_bodyStart[i] .. _bodyStart[i+1])
        int[] _bodyFill = new int[130];            // 인접표를 채우는 쓰기 위치
        int[] _bodyContacts = new int[128];        // 접촉 번호
        int[] _order = new int[64];                // 해소 순서 (접촉 번호)
        float[] _orderKey = new float[64];         // 정렬 키 (접촉점 높이)

        #region 진단용 속성

        /// <summary>이번 스텝의 접촉 수</summary>
        public int ContactCount { get; private set; }

        /// <summary>이번 스텝에 접촉이 있는 강체 수</summary>
        public int BodyCount => _bodyCount;

        /// <summary>위치 해소에서 실제로 훑은 횟수</summary>
        public int PositionSweepsUsed { get; private set; }

        /// <summary>속도 해소에서 실제로 훑은 횟수</summary>
        public int VelocitySweepsUsed { get; private set; }

        /// <summary>위치 해소에서 접촉을 실제로 적용한 횟수</summary>
        public int PositionApplied { get; private set; }

        /// <summary>속도 해소에서 접촉을 실제로 적용한 횟수</summary>
        public int VelocityApplied { get; private set; }

        #endregion

        public ContactResolver(float positionEpsilon = 0.01f, float velocityEpsilon = 0.005f,
                               int positionSweeps = 3, int velocitySweeps = 6)
        {
            _positionEpsilon = positionEpsilon;
            _velocityEpsilon = velocityEpsilon;
            _positionSweeps = positionSweeps;
            _velocitySweeps = velocitySweeps;
        }

        /// <summary>
        /// 이번 스텝의 접촉들을 해소한다. (위치 → 속도)
        /// </summary>
        /// <param name="contacts">이번 스텝에 검출된 접촉 목록 (내용이 갱신된다)</param>
        /// <param name="duration">스텝 시간 (초)</param>
        public void ResolveContacts(List<Contact> contacts, float duration)
        {
            ResetStatistics(contacts.Count);

            if (contacts.Count == 0) return;

            PrepareContacts(contacts, duration);
            AdjustPositions(contacts);
            AdjustVelocities(contacts, duration);
        }

        private void ResetStatistics(int contactCount)
        {
            ContactCount = contactCount;
            PositionSweepsUsed = 0;
            VelocitySweepsUsed = 0;
            PositionApplied = 0;
            VelocityApplied = 0;
            _bodyCount = 0;
        }

        #region 준비

        /// <summary>
        /// 접촉 내부자료를 계산하고, 인접표와 해소 순서를 만든다.
        /// </summary>
        private void PrepareContacts(List<Contact> contacts, float duration)
        {
            int count = contacts.Count;
            EnsureCapacity(count);

            _stamp++;

            for (int i = 0; i < count; i++)
            {
                Contact contact = contacts[i];

                if (contact.ContactNormal == Vertex3f.Zero)
                    throw new InvalidOperationException("접촉 법선이 0 입니다.");

                // 첫 강체가 null이면 여기서 두 강체가 교환되므로 인덱스는 그 뒤에 정한다.
                contact.CalculateInternals(duration);

                contact.SolverIndex0 = BodyIndex(contact.RigidBodies[0]);
                contact.SolverIndex1 = BodyIndex(contact.RigidBodies[1]);
            }

            BuildAdjacency(contacts);
            SortContacts(contacts);
        }

        /// <summary>
        /// 계수 정렬로 강체별 접촉 목록을 만든다.
        /// </summary>
        private void BuildAdjacency(List<Contact> contacts)
        {
            int count = contacts.Count;

            // 1. 강체별 접촉 수를 센다.
            Array.Clear(_bodyStart, 0, _bodyCount + 1);

            for (int i = 0; i < count; i++)
            {
                Contact contact = contacts[i];
                if (contact.SolverIndex0 >= 0) _bodyStart[contact.SolverIndex0 + 1]++;
                if (contact.SolverIndex1 >= 0) _bodyStart[contact.SolverIndex1 + 1]++;
            }

            // 2. 누적합으로 강체별 시작 위치를 구한다.
            for (int k = 0; k < _bodyCount; k++)
            {
                _bodyStart[k + 1] += _bodyStart[k];
                _bodyFill[k] = _bodyStart[k];
            }

            // 3. 접촉 번호를 채운다.
            for (int i = 0; i < count; i++)
            {
                Contact contact = contacts[i];
                if (contact.SolverIndex0 >= 0) _bodyContacts[_bodyFill[contact.SolverIndex0]++] = i;
                if (contact.SolverIndex1 >= 0) _bodyContacts[_bodyFill[contact.SolverIndex1]++] = i;
            }
        }

        /// <summary>
        /// 접촉점이 낮은 것부터 풀도록 정렬한다. 움직일 수 없는 상대(지면, 정적, 키네마틱)와의 접촉이 가장 먼저다.
        /// </summary>
        private void SortContacts(List<Contact> contacts)
        {
            int count = contacts.Count;

            for (int i = 0; i < count; i++)
            {
                Contact contact = contacts[i];
                bool anchored = IsImmovable(contact.RigidBodies[0]) || IsImmovable(contact.RigidBodies[1]);
                float bias = anchored ? ORDER_STATIC_BIAS : 0.0f;

                _order[i] = i;
                _orderKey[i] = contact.ContactPoint.z - bias;
            }

            // 기본형 배열 정렬이라 할당이 없다.
            Array.Sort(_orderKey, _order, 0, count);
        }

        #endregion

        #region 위치 해소

        /// <summary>
        /// 관통이 있는 접촉을 차례로 푼다. 적용된 접촉이 없으면 끝낸다.
        /// </summary>
        private void AdjustPositions(List<Contact> contacts)
        {
            int count = contacts.Count;

            for (int sweep = 0; sweep < _positionSweeps; sweep++)
            {
                int applied = 0;

                for (int o = 0; o < count; o++)
                {
                    Contact contact = contacts[_order[o]];
                    if (contact.Penetration <= _positionEpsilon) continue;

                    // 두 강체의 위치를 조정한다. (배열은 함수 안에서 0으로 지워진다.)
                    contact.ApplyPositionChange(_linearChange, _angularChange);
                    UpdatePenetrations(contacts, contact);
                    applied++;
                }

                PositionSweepsUsed = sweep + 1;
                PositionApplied += applied;
                if (applied == 0) break;
            }
        }

        /// <summary>
        /// 위치 조정으로 움직인 두 강체에 붙은 접촉의 관통깊이만 갱신한다.
        /// </summary>
        private void UpdatePenetrations(List<Contact> contacts, Contact solved)
        {
            for (int d = 0; d < 2; d++)
            {
                int body = SolverIndexOf(solved, d);
                if (body < 0) continue;

                int end = _bodyStart[body + 1];
                for (int k = _bodyStart[body]; k < end; k++)
                {
                    Contact c = contacts[_bodyContacts[k]];

                    for (int b = 0; b < 2; b++)
                    {
                        if (SolverIndexOf(c, b) != body) continue;

                        Vertex3f deltaPosition = _linearChange[d] + _angularChange[d].Cross(c.RelativeContactPosition[b]);

                        // 첫 번째 강체가 법선 방향으로 움직이면 관통은 줄고, 두 번째 강체는 반대이다.
                        float sign = b == 0 ? -1.0f : 1.0f;
                        c.Penetration += (deltaPosition * c.ContactNormal) * sign;
                    }
                }
            }
        }

        #endregion

        #region 속도 해소

        /// <summary>
        /// 분리되어야 하는 접촉(목표 속도 변화가 양수)을 차례로 푼다. 적용된 접촉이 없으면 끝낸다.
        /// </summary>
        private void AdjustVelocities(List<Contact> contacts, float duration)
        {
            int count = contacts.Count;

            for (int sweep = 0; sweep < _velocitySweeps; sweep++)
            {
                int applied = 0;

                for (int o = 0; o < count; o++)
                {
                    Contact contact = contacts[_order[o]];

                    // 음수는 이미 벌어지는 중이므로 대상이 아니다.
                    if (contact.DesiredDeltaVelocity <= _velocityEpsilon) continue;

                    contact.ApplyVelocityChange(_velocityChange, _rotationChange);
                    UpdateVelocities(contacts, contact, duration);
                    applied++;
                }

                VelocitySweepsUsed = sweep + 1;
                VelocityApplied += applied;
                if (applied == 0) break;
            }
        }

        /// <summary>
        /// 속도 조정으로 바뀐 두 강체에 붙은 접촉의 접근속도와 목표 속도 변화만 갱신한다.
        /// </summary>
        private void UpdateVelocities(List<Contact> contacts, Contact solved, float duration)
        {
            for (int d = 0; d < 2; d++)
            {
                int body = SolverIndexOf(solved, d);
                if (body < 0) continue;

                int end = _bodyStart[body + 1];
                for (int k = _bodyStart[body]; k < end; k++)
                {
                    Contact c = contacts[_bodyContacts[k]];

                    for (int b = 0; b < 2; b++)
                    {
                        if (SolverIndexOf(c, b) != body) continue;

                        Vertex3f deltaVelocity = _velocityChange[d] + _rotationChange[d].Cross(c.RelativeContactPosition[b]);

                        // 접근속도는 첫 번째 강체 속도에서 두 번째 강체 속도를 뺀 값이다.
                        float sign = b == 0 ? 1.0f : -1.0f;
                        c.AddClosedVelocity(deltaVelocity, sign);
                        c.CalculateDesiredDeltaVelocity(duration);
                    }
                }
            }
        }

        #endregion

        #region 보조

        /// <summary>
        /// 접촉의 i번째(0 또는 1) 강체의 해소기 번호
        /// </summary>
        private static int SolverIndexOf(Contact contact, int i)
        {
            return i == 0 ? contact.SolverIndex0 : contact.SolverIndex1;
        }

        /// <summary>
        /// 풀어도 속도·위치가 변하지 않는 몸체인지 (null, 또는 역질량 0 인 정적·키네마틱)
        /// </summary>
        private static bool IsImmovable(RigidBody body)
        {
            return body == null || body.InverseMass <= 0.0f;
        }

        /// <summary>
        /// 강체의 해소기 번호를 돌려준다. 이번 스텝에 처음 보는 강체면 새 번호를 준다.
        /// - null 이거나 움직일 수 없는 몸체(역질량 0)는 인접표에 넣지 않으므로 -1
        /// </summary>
        private int BodyIndex(RigidBody body)
        {
            if (IsImmovable(body)) return -1;

            if (body.SolverStamp != _stamp)
            {
                body.SolverStamp = _stamp;
                body.SolverIndex = _bodyCount++;
            }
            return body.SolverIndex;
        }

        /// <summary>
        /// 접촉 수에 맞게 작업 배열을 키운다. (모자랄 때만 키우므로 정상 상태에서는 할당이 없다.)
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

        #endregion
    }
}