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
    /// 1. `UpdateForces` : 등록된 힘 발생기를 동적 강체에 적용
    /// 2. `_ballistic.Update` : 입자 갱신
    /// 3. `UpdateRigidBodies` : 동적 강체의 적분과 수명 처리
    ///   - 월드 콜라이더가 `HasData` 로 false 를 돌려주는 강체(지형이 아직 로드되지 않은 곳)는 적분하지 않고 멈춘다
    /// 4. `_grid.Update` : 공간 그리드 갱신 -> 충돌 후보 쌍 만들기 (동적 × 동적, 동적 × 정적)
    /// 5. `_collisionDetector.FineTest` : 강체쌍 미세 충돌 검출
    /// 6. `_collisionDetector.CollideWorld` : 동적 강체와 월드 콜라이더(지형 등)의 접촉 (상대 null)
    /// 7. `_collisionDetector.Resolve` : 5와 6의 접촉을 한꺼번에 해소
    ///
    /// ## 몸체 종류별 처리
    /// | 종류 | 힘 | 적분·수명 | 그리드 |
    /// |---|---|---|---|
    /// | `Dynamic` | 적용 | 함 | 동적 목록 (매 갱신) |
    /// | `Kinematic` | 건너뜀 | 건너뜀 | 동적 목록 (매 갱신) |
    /// | `Static` | 건너뜀 | 건너뜀 | 정적 목록 (등록할 때 한 번) |
    ///
    /// ## 원점 (`WorldOrigin`)
    /// 엔진 안의 좌표는 모두 `WorldOrigin` 을 기준으로 한 지역 좌표이다
    /// - 월드 좌표 = 지역 좌표 + `WorldOrigin`
    /// - 그리드 범위(`Init` 의 min, max)는 원점 기준 그대로이다
    /// - 멀리 가면 `ShiftOrigin` 으로 원점을 옮긴다 -> 엔진을 새로 만들지 않아 던진 물체가 남는다
    ///
    /// ## 사용 순서
    /// 1. `Init` 으로 월드 범위와 셀 크기 지정
    /// 2. `AddRigidBody` / `AddParticle` 로 등록
    ///   - 강체의 `BodyType` 은 등록하기 전에 정한다
    /// 3. `AddForce` 로 힘 발생기 연결 (강체를 먼저 등록해야 한다)
    /// 4. `AddWorldCollider` 로 월드 콜라이더(지형 등) 연결 (강체와 무관하게 언제든)
    /// 5. 매 프레임 `Update`
    ///
    /// ## 속성 한눈에 보기
    /// ### 개수
    /// - `RigidbodyCount` : 등록된 강체 수
    /// - `ForceCount` : 마지막 갱신에서 적용한 힘의 수
    /// - `RigidBodySlotCount` : 강체 슬롯의 개수 (`GetRigidBodyAt` 으로 훑을 때 사용)
    ///
    /// ### 월드
    /// - `WorldColliderCount` : 연결된 월드 콜라이더 수
    ///
    /// ### 원점
    /// - `WorldOrigin` : 지역 좌표 (0, 0, 0) 의 월드 좌표. `ShiftOrigin` 으로만 바뀐다
    ///
    /// ### 목록
    /// - `FirstRigidBody` : 처음 등록된 슬롯의 강체. 없으면 null
    /// - `RigidBodies` : 등록된 강체의 열거
    /// - `Particles` : 입자 목록
    /// - `Contacts` : 마지막 갱신의 접촉 목록
    ///
    /// ---
    /// > 등록할 때 강체의 `RefreshDerivedData` 를 한 번 불러 AABB 를 만든다 (정적·키네마틱은 적분하지 않으므로)
    /// ! `ShiftOrigin` 은 위치를 직접 들고 있는 바깥 객체(위치 기반 힘 발생기, 월드 콜라이더 등)는 옮기지 않는다
    /// ! `ShiftOrigin` 직후의 `Contacts` 는 옛 좌표이다 (디버그 그리기용이라 다음 `Update` 에서 다시 채워진다)
    /// ! 정적 강체의 위치·자세를 바꿨다면 `RefreshStaticBody` 를 불러야 그리드에 반영된다
    /// ! 키네마틱 강체를 옮긴 쪽(캐릭터 컨트롤러)이 `RefreshDerivedData` 를 불러야 AABB 가 따라온다
    /// ! 월드 콜라이더는 `Clear` 로 지워지지 않는다 (강체만 지운다). 빼려면 `RemoveWorldCollider`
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
        CollisionDetector _detector;                           // 미세 충돌 검출 및 접촉 해소
        int _nextRigidBody = 0;                                // 다음에 강체를 넣을 슬롯
        int _nextRigidBodyForce = 0;                           // 다음에 힘을 넣을 슬롯
        int _forceCount = 0;                                   // 마지막 갱신에서 적용한 힘의 수
        int _rigidCount = 0;                                   // 등록된 강체 수

        readonly RigidBody[] _rigidBodies
            = new RigidBody[MAX_RIGIDBODY_COUNT];               // 강체 슬롯 (빈 슬롯은 null)
        readonly RigidBodyForcePair[] _pairs
            = new RigidBodyForcePair[MAX_RIGIDBODY_FORCE_COUNT];   // 강체와 힘 생성기 쌍 슬롯 (빈 슬롯은 RigidBody 가 null)
        readonly Dictionary<RigidBody, List<int>> _forceSlotsByBody
            = new Dictionary<RigidBody, List<int>>();           // 강체별 힘 슬롯 목록
        readonly Ballistic _ballistic
            = new Ballistic();                                  // 입자 탄도 시스템
        readonly List<IWorldStaticCollider> _worldColliders
            = new List<IWorldStaticCollider>();                 // 월드 콜라이더 목록 (지형, 나무 등. 엔진 밖의 색인을 질의한다)        /// <summary>마지막 갱신에서 적용한 힘의 수</summary>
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

        /// <summary>충돌 검출기 (진단용. 같은 어셈블리의 측정 코드가 해소기 통계를 읽는다)</summary>
        internal CollisionDetector Detector => _detector;

        /// <summary>공간 그리드 (진단용. 같은 어셈블리의 측정 코드가 검사 횟수를 읽는다)</summary>
        internal SpatialGrid Grid => _grid;

        /// <summary>입자 목록</summary>
        public IReadOnlyList<Particle> Particles => _ballistic.Particles;

        /// <summary>연결된 월드 콜라이더 수</summary>
        public int WorldColliderCount => _worldColliders.Count;

        /// <summary>
        /// 엔진 안 좌표(지역 좌표)의 (0, 0, 0) 이 월드에서 어디인지 나타내는 기준점이다.
        /// 월드 좌표 = 지역 좌표 + WorldOrigin 이고, 지역 좌표 = 월드 좌표 - WorldOrigin 이다.
        /// 그리드 범위가 원점 기준으로 한정되어 있어서, 멀리 가면 엔진을 새로 만들지 않고 ShiftOrigin 으로 원점만 옮긴다.
        /// 값은 ShiftOrigin 으로만 바뀐다.
        /// </summary>
        public Vertex3f WorldOrigin { get; private set; } = Vertex3f.Zero;

        /// <summary>마지막 갱신의 접촉 목록 (다음 갱신에서 재사용되므로 참조를 보관하지 않는다)</summary>
        public IReadOnlyList<Contact> Contacts => _detector.Contacts;

        /// <summary>
        /// 물리 엔진을 초기화한다. 강체를 추가하기 전에 호출한다.
        /// </summary>
        public void Init(float min, float max, int cellSize)
        {
            _grid = new SpatialGrid(min, min, max, max);
            _grid.CellSize = new Vertex2f(cellSize, cellSize);
            _detector = new CollisionDetector();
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

            // 정적·키네마틱은 적분하지 않으므로 AABB 를 등록할 때 한 번 만들어 둔다. (그리드가 AABB 로 셀을 정한다.)
            rigidBody.RefreshDerivedData();

            rigidBody.IsRegistered = true;
            _rigidBodies[_nextRigidBody] = rigidBody;
            _nextRigidBody = (_nextRigidBody + 1) % MAX_RIGIDBODY_COUNT;
            _rigidCount++;

            if (!_forceSlotsByBody.ContainsKey(rigidBody))
                _forceSlotsByBody.Add(rigidBody, new List<int>());

            _grid.Add(rigidBody);
        }

        public void AddForce(RigidBody rigidBody, IForceGenerator fg)
        {
            if (!rigidBody.IsRegistered)
                throw new InvalidOperationException("강체를 먼저 등록해야 합니다.");

            _pairs[_nextRigidBodyForce] =
                new RigidBodyForcePair { RigidBody = rigidBody, ForceGenerator = fg };
            _forceSlotsByBody[rigidBody].Add(_nextRigidBodyForce);
            _nextRigidBodyForce = (_nextRigidBodyForce + 1) % MAX_RIGIDBODY_FORCE_COUNT;
        }

        /// <summary>
        /// 월드 콜라이더(지형, 나무 등)를 연결한다. 이미 연결되어 있으면 아무것도 하지 않는다.
        /// </summary>
        /// <param name="collider">연결할 월드 콜라이더</param>
        public void AddWorldCollider(IWorldStaticCollider collider)
        {
            if (collider == null) throw new ArgumentNullException(nameof(collider));
            if (_worldColliders.Contains(collider)) return;

            _worldColliders.Add(collider);
        }

        /// <summary>
        /// 월드 콜라이더를 뺀다. 없으면 아무것도 하지 않는다.
        /// </summary>
        /// <param name="collider">뺄 월드 콜라이더</param>
        public void RemoveWorldCollider(IWorldStaticCollider collider)
        {
            _worldColliders.Remove(collider);
        }

        /// <summary>
        /// 정적 강체의 위치·자세를 바꾼 뒤 부른다. AABB 를 다시 계산하고 그리드의 정적 목록에서 빼고 다시 넣는다.
        /// - 정적이 아니거나 등록되지 않은 강체이면 아무것도 하지 않는다
        /// </summary>
        /// <param name="rigidBody">옮긴 정적 강체</param>
        public void RefreshStaticBody(RigidBody rigidBody)
        {
            if (_grid == null || rigidBody == null) return;
            if (!rigidBody.IsRegistered || rigidBody.BodyType != BodyType.Static) return;

            rigidBody.RefreshDerivedData();
            _grid.UpdateStatic(rigidBody);
        }

        /// <summary>
        /// 원점을 delta 만큼 옮긴다. 월드에서의 위치는 그대로이고 지역 좌표만 -delta 만큼 바뀐다.
        /// 1. 모든 강체와 입자의 위치에서 delta 를 뺀다
        /// 2. 강체의 변환 행렬과 AABB 를 다시 계산한다
        /// 3. 정적 강체는 그리드의 정적 목록에서 빼고 다시 넣는다
        /// 4. `WorldOrigin` 에 delta 를 더한다
        /// - 처음 원점을 정할 때는 비어 있는 엔진에 `RebaseOrigin(원점)` 을 부르면 된다
        /// </summary>
        /// <param name="delta">원점이 움직인 양 (월드 좌표)</param>
        public void RebaseOrigin(Vertex3f delta)
        {
            for (int i = 0; i < _rigidBodies.Length; i++)
            {
                RigidBody body = _rigidBodies[i];
                if (body == null) continue;

                body.Position -= delta;
                body.RefreshDerivedData();

                if (body.BodyType == BodyType.Static) _grid.UpdateStatic(body);
            }

            IReadOnlyList<Particle> particles = _ballistic.Particles;
            for (int i = 0; i < particles.Count; i++)
            {
                particles[i].Position -= delta;
            }

            WorldOrigin += delta;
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
            _detector.FineTest(_grid.CollisedRigidBodyPaired);
            _detector.CollideWorld(_rigidBodies, _worldColliders, WorldOrigin);
            _detector.Resolve(duration);
        }

        public void DebugGridMap() => _grid?.ToMap();

        protected void RemoveRigidBody(int index)
        {
            RigidBody body = _rigidBodies[index];

            if (_forceSlotsByBody.TryGetValue(body, out List<int> slots))
            {
                foreach (int i in slots)
                    if (_pairs[i].RigidBody == body) _pairs[i] = default;
                _forceSlotsByBody.Remove(body);
            }

            _grid.Remove(body);
            body.IsRegistered = false;
            _rigidBodies[index] = null;
            _rigidCount--;
        }

        private void UpdateForces(float duration)
        {
            _forceCount = 0;

            foreach (RigidBodyForcePair item in _pairs)
            {
                if (item.RigidBody == null) continue;

                // 정적·키네마틱은 힘을 받지 않는다.
                if (item.RigidBody.BodyType != BodyType.Dynamic) continue;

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

                // 정적·키네마틱은 적분하지 않고 수명도 깎지 않는다.
                if (body.BodyType != BodyType.Dynamic) continue;

                if (HasWorldData(body))
                {
                    body.Integrate(duration);
                }
                else
                {
                    // 발밑 데이터(지형 등)가 아직 없으면 멈춰 둔다. 쌓인 힘은 버린다. (속도는 그대로 두고, 데이터가 오면 다시 움직인다.)
                    body.ClearAccumulator();
                }

                body.Life -= duration;

                if (body.Life < 0) RemoveRigidBody(i);
            }
        }

        /// <summary>
        /// 강체 둘레에 월드 데이터가 모두 있는지. 월드 콜라이더가 하나라도 없다고 하면 false.
        /// </summary>
        private bool HasWorldData(RigidBody body)
        {
            for (int i = 0; i < _worldColliders.Count; i++)
            {
                if (!_worldColliders[i].HasData(body.Position, WorldOrigin)) return false;
            }

            return true;
        }
    }
}