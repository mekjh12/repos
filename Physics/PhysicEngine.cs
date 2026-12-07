using OpenGL;
using Physics.Collision;
using System;
using System.Collections.Generic;
using static Physics.Ballistic;

namespace Physics
{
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

        /// <summary>
        /// 마지막 갱신에서 적용한 힘의 수
        /// </summary>
        public int ForceCount => _forceCount;

        /// <summary>
        /// 등록된 강체 수
        /// </summary>
        public int RigidbodyCount => _rigidCount;

        /// <summary>
        /// 강체 슬롯의 개수. 0 ~ RigidBodySlotCount-1 을 GetRigidBodyAt으로 훑으면 할당 없이 모든 강체를 순회할 수 있다.
        /// </summary>
        public int RigidBodySlotCount => MAX_RIGIDBODY_COUNT;

        /// <summary>
        /// 처음 등록된 슬롯의 강체. 없으면 null
        /// </summary>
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

        /// <summary>
        /// 등록된 강체의 열거. 호출할 때마다 열거자 객체가 만들어지므로 매 프레임 호출하는 곳에서는
        /// RigidBodySlotCount와 GetRigidBodyAt을 쓴다.
        /// </summary>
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

        /// <summary>
        /// 입자 목록
        /// </summary>
        public IReadOnlyList<Particle> Particles => _ballistic.Particles;

        /// <summary>
        /// 마지막 갱신의 접촉 목록 (다음 갱신에서 재사용되므로 참조를 보관하지 않는다)
        /// </summary>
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

            rigidBody.IsRegisty = true;
            _rigidBodies[_nextRigidBody] = rigidBody;
            _nextRigidBody = (_nextRigidBody + 1) % MAX_RIGIDBODY_COUNT;
            _rigidCount++;

            if (!_addrForceList.ContainsKey(rigidBody))
                _addrForceList.Add(rigidBody, new List<int>());

            _grid.Add(rigidBody);
        }

        public void AddForce(RigidBody rigidBody, IForceGenerator fg)
        {
            if (!rigidBody.IsRegisty)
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
            body.IsRegisty = false;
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
                if (_rigidBodies[i] == null) continue;

                RigidBody body = _rigidBodies[i];
                body.Integrate(duration);
                body.Life -= duration;

                if (body.Life < 0) RemoveRigidBody(i);
            }
        }
    }
}