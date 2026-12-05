using OpenGL;
using Physics.Collision;
using System;
using System.Collections.Generic;
using System.Linq;
using static Physics.Ballistic;

namespace Physics
{
    public class PhysicEngine
    {
        const int MAX_RIGIDBODY_COUNT = 1024;
        const int MAX_RIGIDBODY_FORCE_COUNT = 1024 * 3;

        SpatialGrid _grid;
        CollisionDetector _collisionDetector;
        int _nextRigidBody = 0;
        int _nextRigidBodyForce = 0;
        int _forceCount = 0;
        int _rigidCount = 0;

        readonly RigidBody[] _rigidBodies = new RigidBody[MAX_RIGIDBODY_COUNT];
        readonly ForceRegistration[] _forceRegistrations = new ForceRegistration[MAX_RIGIDBODY_FORCE_COUNT];
        readonly Dictionary<RigidBody, List<int>> _addrForceList = new Dictionary<RigidBody, List<int>>();
        readonly Ballistic _ballistic = new Ballistic();

        public int ForceCount => _forceCount;
        public int RigidbodyCount => _rigidCount;
        public RigidBody FirstRigidBody => RigidBodies.FirstOrDefault();
        public IEnumerable<RigidBody> RigidBodies => _rigidBodies.Where(r => r != null);
        public IReadOnlyList<Particle> Particles => _ballistic.Particles;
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

        public void DebugGridMap() => _grid?.ToMap();
    }
}