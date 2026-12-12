using OpenGL;
using Physics.Collision;
using System;
using System.Collections.Generic;
using static Physics.Ballistic;

namespace Physics
{
    /// <summary>
    /// # 물리 엔진 (PhysicEngine)
    /// 강체와 입자를 등록받아 한 스텝씩 갱신하는 진입점
    ///
    /// ## 갱신 순서 (`Update`)
    /// 1. `UpdateForces` : 등록된 힘 발생기를 모두 적용
    /// 2. `_ballistic.Update` : 입자 갱신
    /// 3. `UpdateRigidBodies` : 강체 적분과 수명 처리
    /// 4. `_grid.Update` : 공간 그리드 갱신 -> 충돌 후보 쌍 만들기
    /// 5. `_collisionDetector.Update` : 미세 충돌 검출 -> 접촉 해소
    ///
    /// ## 사용 순서
    /// 1. `Init` 으로 월드 범위와 셀 크기 지정
    /// 2. `AddRigidBody` / `AddParticle` 로 등록
    /// 3. `AddForce` 로 힘 발생기 연결 (강체를 먼저 등록해야 한다)
    /// 4. 매 프레임 `Update`
    ///
    /// ## 속성 한눈에 보기
    /// ### 개수
    /// - `RigidbodyCount` : 등록된 강체 수
    /// - `ForceCount` : 마지막 갱신에서 적용한 힘의 수
    /// - `RigidBodySlotCount` : 강체 슬롯의 개수 (`GetRigidBodyAt` 으로 훑을 때 사용)
    ///
    /// ### 목록
    /// - `FirstRigidBody` : 처음 등록된 슬롯의 강체. 없으면 null
    /// - `RigidBodies` : 등록된 강체의 열거
    /// - `Particles` : 입자 목록
    /// - `Contacts` : 마지막 갱신의 접촉 목록
    ///
    /// ---
    /// ! `RigidBodies` 는 호출할 때마다 열거자 객체가 만들어진다
    ///   - 매 프레임 호출하는 곳에서는 `RigidBodySlotCount` 와 `GetRigidBodyAt` 을 쓴다
    /// ! `Contacts` 는 다음 갱신에서 재사용되므로 참조를 보관하지 않는다
    /// ! 슬롯이 가득 차면 가장 오래된 강체부터 밀려난다 (순환 슬롯)
    /// </summary>
    public class PhysicEngine
    {
        const int MAX_RIGIDBODY_COUNT = 1024;                  // 동시에 등록할 수 있는 최대 강체 수
        const int MAX_RIGIDBODY_FORCE_COUNT = 1024 * 3;        // 동시에 등록할 수 있는 최대 힘 등록 수

        SpatialGrid _grid;                                     // 광역 충돌 검사용 공간 분할 그리드
        CollisionDetector _collisionDetector;                  // 미세 충돌 검출 및 접촉 해소
        int _nextRigidBody = 0;                                // 다음에 강체를 넣을 슬롯
        int _nextRigidBodyForce = 0;                           // 다음에 힘을 넣을 슬롯
        int _forceCount = 0;                                   // 마지막 갱신에서 적용한 힘의 수
        int _rigidCount = 0;                                   // 등록된 강체 수

        readonly RigidBody[] _rigidBodies = new RigidBody[MAX_RIGIDBODY_COUNT];                       // 강체 슬롯 (빈 슬롯은 null)
        readonly ForceRegistration[] _forceRegistrations = new ForceRegistration[MAX_RIGIDBODY_FORCE_COUNT];   // 힘 등록 슬롯
        readonly Dictionary<RigidBody, List<int>> _addrForceList = new Dictionary<RigidBody, List<int>>();   // 강체별 힘 슬롯 목록
        readonly Ballistic _ballistic = new Ballistic();       // 입자 탄도 시스템

        /// <summary>마지막 갱신에서 적용한 힘의 수</summary>
        public int ForceCount => _forceCount;

        /// <summary>등록된 강체 수</summary>
        public int RigidbodyCount => _rigidCount;

        /// <summary>강체 슬롯의 개수. 0 ~ RigidBodySlotCount-1 을 `GetRigidBodyAt` 으로 훑으면 할당 없이 순회한다</summary>
        public int RigidBodySlotCount => MAX_RIGIDBODY_COUNT;

        /// <summary>처음 등록된 슬롯의 강체. 없으면 null</summary>
        public RigidBody FirstRigidBody
        {
            get
            {
                for (int i = 0; i < _rigidBodies.Length; i++)
                {
                    if (_rigidBodies[i] != null) return _rigidBodies[i];
                }
                return null;
            }
        }

        /// <summary>등록된 강체의 열거. 호출할 때마다 열거자 객체가 만들어진다</summary>
        public IEnumerable<RigidBody> RigidBodies
        {
            get
            {
                for (int i = 0; i < _rigidBodies.Length; i++)
                {
                    if (_rigidBodies[i] != null) yield return _rigidBodies[i];
                }
            }
        }

        /// <summary>입자 목록</summary>
        public IReadOnlyList<Particle> Particles => _ballistic.Particles;

        /// <summary>마지막 갱신의 접촉 목록 (다음 갱신에서 재사용되므로 참조를 보관하지 않는다)</summary>
        public IReadOnlyList<Contact> Contacts => _collisionDetector.Contacts;

        /// <summary>
        /// 물리 엔진을 초기화한다. 강체를 추가하기 전에 호출한다.
        /// </summary>
        public void Init(float min, float max, int cellSize)
        {
            _grid = new SpatialGrid(min, min, max, max);
            _grid.CellSize = new Vertex2f(cellSize, cellSize);
            _collisionDetector = new CollisionDetector();
        }

        /// <summary>
        /// 슬롯의 강체를 가져온다. 빈 슬롯이면 null (할당 없음)
        /// </summary>
        public RigidBody GetRigidBodyAt(int slot)
        {
            return _rigidBodies[slot];
        }

        public void AddParticle(ShotType shotType, Vertex3f position, Vertex3f direction)
        {
            _ballistic.AddParticle(shotType, position, direction);
        }

        public void AddRigidBody(RigidBody rigidBody)
        {
            if (_grid == null) throw new InvalidOperationException("Init을 먼저 호출해야 합니다.");

            if (_rigidBodies[_nextRigidBody] != null) RemoveRigidBody(_nextRigidBody);

            rigidBody.IsRegistered = true;
            _rigidBodies[_nextRigidBody] = rigidBody;
            _nextRigidBody = (_nextRigidBody + 1) % MAX_RIGIDBODY_COUNT;
            _rigidCount++;

            if (!_addrForceList.ContainsKey(rigidBody))
                _addrForceList.Add(rigidBody, new List<int>());

            _grid.Add(rigidBody);
        }

        public void AddForce(RigidBody rigidBody, IForceGenerator fg)
        {
            if (!rigidBody.IsRegistered)
                throw new InvalidOperationException("강체를 먼저 등록해야 합니다.");

            _forceRegistrations[_nextRigidBodyForce] =
                new ForceRegistration { RigidBody = rigidBody, ForceGenerator = fg };
            _addrForceList[rigidBody].Add(_nextRigidBodyForce);
            _nextRigidBodyForce = (_nextRigidBodyForce + 1) % MAX_RIGIDBODY_FORCE_COUNT;
        }

        public void Clear()
        {
            for (int i = 0; i < _rigidBodies.Length; i++)
                if (_rigidBodies[i] != null) RemoveRigidBody(i);

            _nextRigidBody = 0;
            _nextRigidBodyForce = 0;
            _forceCount = 0;
        }

        public void Update(float duration)
        {
            if (_grid == null || duration <= 0.0f) return;

            UpdateForces(duration);
            _ballistic.Update(duration);
            UpdateRigidBodies(duration);
            _grid.Update(duration);
            _collisionDetector.Update(_grid.CollisedRigidBodyPaired, duration);
        }

        public void DebugGridMap() => _grid?.ToMap();

        protected void RemoveRigidBody(int index)
        {
            RigidBody body = _rigidBodies[index];

            if (_addrForceList.TryGetValue(body, out List<int> slots))
            {
                foreach (int i in slots)
                    if (_forceRegistrations[i]?.RigidBody == body) _forceRegistrations[i] = null;
                _addrForceList.Remove(body);
            }

            _grid.Remove(body);
            body.IsRegistered = false;
            _rigidBodies[index] = null;
            _rigidCount--;
        }

        private void UpdateForces(float duration)
        {
            _forceCount = 0;

            foreach (ForceRegistration item in _forceRegistrations)
            {
                if (item == null) continue;
                item.ForceGenerator.UpdateForce(item.RigidBody, duration);
                _forceCount++;
            }
        }

        private void UpdateRigidBodies(float duration)
        {
            for (int i = 0; i < _rigidBodies.Length; i++)
            {
                RigidBody body = _rigidBodies[i];
                if (body == null) continue;

                body.Integrate(duration);
                body.Life -= duration;

                if (body.Life < 0) RemoveRigidBody(i);
            }
        }
    }
}