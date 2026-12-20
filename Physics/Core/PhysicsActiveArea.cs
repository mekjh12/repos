using OpenGL;
using Physics.Collision;
using System;
using System.Collections.Generic;
using static Physics.Ballistic;

namespace Physics
{
    /// <summary>
    /// # 물리 활성 영역 (PhysicsActiveArea)
    /// 강체와 입자를 등록받아 한 스텝씩 갱신하는 진입점
    ///
    /// ## 갱신 순서 (`Step`)
    /// 1. `UpdateForces` : 슬롯별 힘 발생기를 동적 강체에 적용
    /// 2. `_ballistic.Update` : 입자 갱신
    /// 3. `UpdateRigidBodies` : 동적 강체의 적분과 수명 처리
    ///   - 월드 콜라이더가 `HasData` 로 false 를 돌려주는 강체(지형이 아직 로드되지 않은 곳)는 적분하지 않고 멈춘다
    /// 4. `_grid.Update` : 공간 그리드 갱신 -> 충돌 후보 쌍 만들기 (동적 × 동적, 동적 × 정적)
    /// 5. `_detector.FineTest` : 강체쌍 미세 충돌 검출
    /// 6. `_detector.CollideWorld` : 동적 강체와 월드 콜라이더(지형 등)의 접촉 (상대 null)
    /// 7. `_detector.Resolve` : 5와 6의 접촉을 한꺼번에 해소
    ///
    /// ## 몸체 종류별 처리
    /// | 종류 | 힘 | 적분·수명 | 그리드 |
    /// |---|---|---|---|
    /// | `Dynamic` | 적용 | 함 | 동적 목록 (매 갱신) |
    /// | `Kinematic` | 건너뜀 | 건너뜀 | 동적 목록 (매 갱신) |
    /// | `Static` | 건너뜀 | 건너뜀 | 정적 목록 (등록할 때 한 번) |
    ///
    /// ## 슬롯 관리
    /// - 강체는 `_rigidBodies` 의 빈 슬롯에 들어간다 (빈 슬롯 번호는 `_freeSlots` 스택에서 꺼낸다)
    /// - 빈 슬롯이 남아 있는 한 등록된 강체를 지우지 않는다
    /// - 가득 차면 남은 수명이 가장 짧은 유한 수명의 동적 강체를 밀어내고, 없으면 등록을 거절한다
    /// - 힘 발생기는 강체 슬롯과 같은 번호의 목록(`_forces`)에 담긴다 -> 강체를 빼면 힘도 함께 지워진다
    ///
    /// ## 원점 (`WorldOrigin`)
    /// 엔진 안의 좌표는 모두 `WorldOrigin` 을 기준으로 한 지역 좌표이다
    /// - 월드 좌표 = 지역 좌표 + `WorldOrigin`
    /// - 그리드 범위(`Init` 의 min, max)는 원점 기준 그대로이다
    /// - `Follow` 가 기준점이 `FollowRadius` 보다 멀어진 것을 보고 `Recenter` 로 원점을 옮긴다 -> 엔진을 새로 만들지 않아 던진 물체가 남는다
    /// - 바깥 코드는 좌표를 직접 더하고 빼지 않고 `ToLocal` / `ToWorld` 를 쓴다
    ///
    /// ## 사용 순서
    /// 1. `Init` 으로 월드 범위, 셀 크기, 처음 중심(월드 좌표) 지정
    /// 2. `AddRigidBody` / `AddParticle` 로 등록
    ///   - 강체의 `BodyType` 은 등록하기 전에 정한다
    /// 3. `AddForce` 로 힘 발생기 연결 (강체를 먼저 등록해야 한다)
    /// 4. `AddWorldCollider` 로 월드 콜라이더(지형 등) 연결 (강체와 무관하게 언제든)
    /// 5. 매 프레임 `Follow` (기준점 따라가기) -> `Step` (고정 간격 한 스텝)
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
    /// - `WorldOrigin` : 지역 좌표 (0, 0, 0) 의 월드 좌표. `Init` 과 `Recenter` 로만 바뀐다
    /// - `FollowRadius` : 기준점이 중심에서 이보다 멀어지면 `Follow` 가 중심을 옮긴다 (기본 60 m)
    ///
    /// ### 목록
    /// - `FirstRigidBody` : 처음 등록된 슬롯의 강체. 없으면 null
    /// - `RigidBodies` : 등록된 강체의 열거
    /// - `Particles` : 입자 목록
    /// - `Contacts` : 마지막 갱신의 접촉 목록
    ///
    /// ---
    /// > 등록할 때 강체의 `RefreshDerivedData` 를 한 번 불러 AABB 를 만든다 (정적·키네마틱은 적분하지 않으므로)
    /// ! `Recenter` 는 위치를 직접 들고 있는 바깥 객체(위치 기반 힘 발생기, 월드 콜라이더 등)는 옮기지 않는다
    /// ! `Recenter` 직후의 `Contacts` 는 옛 좌표이다 (디버그 그리기용이라 다음 `Step` 에서 다시 채워진다)
    /// ! 정적 강체의 위치·자세를 바꿨다면 `RefreshStaticBody` 를 불러야 그리드에 반영된다
    /// ! 키네마틱 강체를 옮긴 쪽(캐릭터 컨트롤러)이 `RefreshDerivedData` 를 불러야 AABB 가 따라온다
    /// ! 월드 콜라이더는 `Clear` 로 지워지지 않는다 (강체만 지운다). 빼려면 `RemoveWorldCollider`
    /// ! `RigidBodies` 는 호출할 때마다 열거자 객체가 만들어진다
    ///   - 매 프레임 호출하는 곳에서는 `RigidBodySlotCount` 와 `GetRigidBodyAt` 을 쓴다
    /// ! `Contacts` 는 다음 갱신에서 재사용되므로 참조를 보관하지 않는다
    /// ! 한 강체를 엔진 두 개에 동시에 등록할 수 없다 (`IsRegistered` 와 `EngineSlot` 이 하나뿐)
    /// ! `AddRigidBody` 는 거절될 수 있다 (`false`). 거절된 강체에는 `AddForce` 를 할 수 없다
    /// ! `FollowRadius` 는 그리드 반폭(`Init` 의 min, max)보다 충분히 작아야 한다. 아니면 기준점 둘레가 그리드 밖으로 나간다
    /// </summary>
    public class PhysicsActiveArea
    {
        const int MAX_RIGIDBODY_COUNT = 1024;                  // 동시에 등록할 수 있는 최대 강체 수

        SpatialGrid _grid;                                     // 광역 충돌 검사용 공간 분할 그리드
        CollisionDetector _detector;                           // 미세 충돌 검출 및 접촉 해소
        int _freeCount = 0;                                    // 빈 슬롯 스택의 유효 개수
        int _forceCount = 0;                                   // 마지막 갱신에서 적용한 힘의 수
        int _rigidCount = 0;                                   // 등록된 강체 수

        readonly RigidBody[] _rigidBodies
            = new RigidBody[MAX_RIGIDBODY_COUNT];               // 강체 슬롯 (빈 슬롯은 null)
        readonly int[] _freeSlots
            = new int[MAX_RIGIDBODY_COUNT];                     // 빈 슬롯 번호 스택 (꺼내면 등록, 넣으면 제거)
        readonly List<IForceGenerator>[] _forces
            = new List<IForceGenerator>[MAX_RIGIDBODY_COUNT];   // 슬롯별 힘 생성기 목록 (강체 슬롯과 같은 번호, 목록은 한 번 만들어 재사용)
        readonly Ballistic _ballistic
            = new Ballistic();                                  // 입자 탄도 시스템
        readonly List<IWorldStaticCollider> _worldColliders
            = new List<IWorldStaticCollider>();                 // 월드 콜라이더 목록 (지형, 나무 등. 엔진 밖의 색인을 질의한다)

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
        /// 그리드 범위가 원점 기준으로 한정되어 있어서, 멀리 가면 엔진을 새로 만들지 않고 Recenter 로 원점만 옮긴다.
        /// 값은 Init 과 Recenter 로만 바뀐다.
        /// </summary>
        public Vertex3f WorldOrigin { get; private set; } = Vertex3f.Zero;

        /// <summary>
        /// 기준점이 영역 중심에서 수평(x, y)으로 이 거리보다 멀어지면 `Follow` 가 중심을 옮긴다. 기본 60 m.
        /// ! 그리드 반폭(`Init` 의 min, max)보다 충분히 작아야 한다
        /// </summary>
        public float FollowRadius { get; set; } = 60.0f;

        /// <summary>마지막 갱신의 접촉 목록 (다음 갱신에서 재사용되므로 참조를 보관하지 않는다)</summary>
        public IReadOnlyList<Contact> Contacts => _detector.Contacts;

        /// <summary>
        /// 생성자. 빈 슬롯 스택을 채운다.
        /// </summary>
        public PhysicsActiveArea()
        {
            FillFreeSlots();
        }

        /// <summary>
        /// 물리 엔진을 초기화한다. 강체를 추가하기 전에 호출한다.
        /// - 처음 영역의 중심을 월드 좌표로 함께 정한다 (`WorldOrigin` 이 이 값이 된다)
        /// </summary>
        /// <param name="min">그리드 영역의 최소 좌표 (x, y 공통, 원점 기준)</param>
        /// <param name="max">그리드 영역의 최대 좌표 (x, y 공통, 원점 기준)</param>
        /// <param name="cellSize">셀의 한 변 길이</param>
        /// <param name="center">처음 영역의 중심 (월드 좌표)</param>
        public void Init(float min, float max, int cellSize, Vertex3f center)
        {
            _grid = new SpatialGrid(min, min, max, max);
            _grid.CellSize = new Vertex2f(cellSize, cellSize);
            _detector = new CollisionDetector();
            WorldOrigin = center;
        }

        /// <summary>
        /// 슬롯의 강체를 가져온다. 빈 슬롯이면 null (할당 없음)
        /// </summary>
        /// <param name="slot">슬롯 번호 (0 ~ RigidBodySlotCount-1)</param>
        public RigidBody GetRigidBodyAt(int slot)
        {
            return _rigidBodies[slot];
        }

        /// <summary>
        /// 입자를 쏜다.
        /// </summary>
        /// <param name="shotType">입자 종류</param>
        /// <param name="position">시작 위치 (지역 좌표)</param>
        /// <param name="direction">발사 방향</param>
        public void AddParticle(ShotType shotType, Vertex3f position, Vertex3f direction)
        {
            _ballistic.AddParticle(shotType, position, direction);
        }

        /// <summary>
        /// 강체를 엔진에 등록한다.
        /// - 이미 등록된 강체이면 아무것도 하지 않고 `true` 를 돌려준다
        /// - 빈 슬롯이 있으면 거기에 넣는다 (기존 강체를 지우지 않는다)
        /// - 가득 차 있으면 남은 수명이 가장 짧은 유한 수명의 동적 강체를 밀어내고 넣는다
        ///
        /// ! 밀어낼 강체가 없으면 등록하지 않고 `false` 를 돌려준다
        /// </summary>
        /// <param name="rigidBody">등록할 강체 (`BodyType` 은 등록하기 전에 정한다)</param>
        /// <returns>등록되었으면 true</returns>
        public bool AddRigidBody(RigidBody rigidBody)
        {
            if (_grid == null) throw new InvalidOperationException("Init을 먼저 호출해야 합니다.");
            if (rigidBody == null) throw new ArgumentNullException(nameof(rigidBody));
            if (rigidBody.IsRegistered) return true;

            if (_freeCount == 0)
            {
                int victim = FindEvictionSlot();
                if (victim < 0) return false;

                RemoveRigidBody(victim);
            }

            // 정적·키네마틱은 적분하지 않으므로 AABB 를 등록할 때 한 번 만들어 둔다. (그리드가 AABB 로 셀을 정한다.)
            rigidBody.RefreshDerivedData();

            int slot = _freeSlots[--_freeCount];
            rigidBody.IsRegistered = true;
            rigidBody.EngineSlot = slot;
            _rigidBodies[slot] = rigidBody;
            _rigidCount++;

            _grid.Add(rigidBody);
            return true;
        }

        /// <summary>
        /// 등록된 강체를 엔진에서 뺀다. 그 강체에 연결된 힘도 함께 지운다.
        /// </summary>
        /// <param name="rigidBody">뺄 강체</param>
        /// <returns>뺐으면 true. 이 엔진에 등록된 강체가 아니면 false</returns>
        public bool RemoveRigidBody(RigidBody rigidBody)
        {
            if (rigidBody == null || !rigidBody.IsRegistered) return false;

            int slot = rigidBody.EngineSlot;
            if (slot < 0 || slot >= _rigidBodies.Length) return false;
            if (_rigidBodies[slot] != rigidBody) return false;

            RemoveRigidBody(slot);
            return true;
        }

        /// <summary>
        /// 강체에 힘 발생기를 연결한다. 강체를 먼저 등록해야 한다.
        /// </summary>
        /// <param name="rigidBody">등록된 강체</param>
        /// <param name="fg">연결할 힘 발생기</param>
        public void AddForce(RigidBody rigidBody, IForceGenerator fg)
        {
            if (rigidBody == null) throw new ArgumentNullException(nameof(rigidBody));
            if (fg == null) throw new ArgumentNullException(nameof(fg));
            if (!rigidBody.IsRegistered)
                throw new InvalidOperationException("강체를 먼저 등록해야 합니다.");

            int slot = rigidBody.EngineSlot;
            if (_forces[slot] == null) _forces[slot] = new List<IForceGenerator>();

            _forces[slot].Add(fg);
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
        /// 월드 좌표를 영역의 지역 좌표로 바꾼다. (지역 = 월드 - `WorldOrigin`)
        /// </summary>
        /// <param name="world">월드 좌표</param>
        public Vertex3f ToLocal(Vertex3f world)
        {
            return world - WorldOrigin;
        }

        /// <summary>
        /// 영역의 지역 좌표를 월드 좌표로 바꾼다. (월드 = 지역 + `WorldOrigin`)
        /// </summary>
        /// <param name="local">지역 좌표</param>
        public Vertex3f ToWorld(Vertex3f local)
        {
            return local + WorldOrigin;
        }

        /// <summary>
        /// 기준점(카메라, 캐릭터)을 따라간다. 중심에서 수평(x, y)으로 `FollowRadius` 보다 멀어졌으면 중심을 기준점으로 옮긴다.
        /// - 가까우면 아무것도 하지 않는다
        /// </summary>
        /// <param name="focusWorld">기준점 (월드 좌표)</param>
        /// <returns>중심을 옮겼으면 true</returns>
        public bool Follow(Vertex3f focusWorld)
        {
            Vertex3f far = focusWorld - WorldOrigin;
            if (far.x * far.x + far.y * far.y <= FollowRadius * FollowRadius) return false;

            Recenter(focusWorld);
            return true;
        }

        /// <summary>
        /// 영역의 중심을 월드 좌표 newCenterWorld 로 옮긴다. 월드에서의 위치는 그대로이고 지역 좌표만 바뀐다.
        /// 1. 모든 강체와 입자의 위치에서 (새 중심 - 옛 중심) 을 뺀다
        /// 2. 강체의 변환 행렬과 AABB 를 다시 계산한다
        /// 3. 정적 강체는 그리드의 정적 목록에서 빼고 다시 넣는다
        /// 4. `WorldOrigin` 을 새 중심으로 바꾼다
        /// </summary>
        /// <param name="newCenterWorld">새 중심 (월드 좌표)</param>
        public void Recenter(Vertex3f newCenterWorld)
        {
            if (_grid == null) throw new InvalidOperationException("Init을 먼저 호출해야 합니다.");

            Vertex3f delta = newCenterWorld - WorldOrigin;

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

            WorldOrigin = newCenterWorld;
        }

        /// <summary>
        /// 등록된 강체를 모두 뺀다. 힘도 함께 지워지고, 다음 등록은 0번 슬롯부터 시작한다.
        /// ! 입자와 월드 콜라이더는 그대로 둔다
        /// </summary>
        public void Clear()
        {
            for (int i = 0; i < _rigidBodies.Length; i++)
                if (_rigidBodies[i] != null) RemoveRigidBody(i);

            FillFreeSlots();   // 0번 칸부터 다시 쓰도록 스택을 되돌린다
            _forceCount = 0;
        }

        /// <summary>
        /// 엔진을 고정 간격으로 한 스텝 진행한다. 순서는 클래스 주석의 갱신 순서를 따른다.
        /// </summary>
        /// <param name="duration">시간 간격(초). 0 이하이면 아무것도 하지 않는다</param>
        public void Update(float duration)
        {
            if (_grid == null || duration <= 0.0f) return;

            // 힘 발생기 적용 -> 입자 갱신 -> 동적 강체 적분과 수명 처리 -> 그리드 갱신 -> 충돌 검출과 해소
            UpdateForces(duration);

            // 입자 갱신
            _ballistic.Update(duration);

            // 동체 적분과 수명 처리
            UpdateRigidBodies(duration);

            // 광역 충돌 검출용 공간 분할 그리드 갱신
            _grid.Update(duration);

            // 미세 충돌 테스트
            _detector.FineTest(_grid.CollisedRigidBodyPaired);

            // 월드 콜라이더와 접촉 처리
            _detector.CollideWorld(_rigidBodies, _worldColliders, WorldOrigin);

            // 접촉 해소
            _detector.Resolve(duration);
        }

        /// <summary>
        /// 그리드의 셀별 강체 수를 콘솔에 찍는다. 디버그 전용
        /// </summary>
        public void DebugGridMap() => _grid?.ToMap();

        /// <summary>
        /// 슬롯의 강체를 뺀다. 그리드에서 빼고, 힘을 지우고, 슬롯 번호를 빈 슬롯 스택에 돌려준다.
        /// </summary>
        /// <param name="index">슬롯 번호 (비어 있지 않아야 한다)</param>
        private void RemoveRigidBody(int index)
        {
            RigidBody body = _rigidBodies[index];

            if (_forces[index] != null) _forces[index].Clear();   // 목록 객체는 남겨 두고 재사용한다

            _grid.Remove(body);
            body.IsRegistered = false;
            body.EngineSlot = -1;
            _rigidBodies[index] = null;
            _freeSlots[_freeCount++] = index;
            _rigidCount--;
        }

        /// <summary>
        /// 슬롯마다 등록된 힘 발생기를 동적 강체에 적용한다.
        /// - 정적·키네마틱은 힘을 받지 않는다
        /// </summary>
        /// <param name="duration">시간 간격(초)</param>
        private void UpdateForces(float duration)
        {
            _forceCount = 0;

            for (int i = 0; i < _rigidBodies.Length; i++)
            {
                RigidBody body = _rigidBodies[i];
                if (body == null) continue;

                // 정적·키네마틱은 힘을 받지 않는다.
                if (body.BodyType != BodyType.Dynamic) continue;

                List<IForceGenerator> forces = _forces[i];
                if (forces == null) continue;

                for (int k = 0; k < forces.Count; k++)
                {
                    forces[k].UpdateForce(body, duration);
                    _forceCount++;
                }
            }
        }

        /// <summary>
        /// 동적 강체를 적분하고 수명을 깎는다. 수명이 0 보다 작아지면 뺀다.
        /// - 정적·키네마틱은 적분하지 않고 수명도 깎지 않는다
        /// - 발밑 월드 데이터가 없는 강체는 적분하지 않고 쌓인 힘만 버린다
        /// </summary>
        /// <param name="duration">시간 간격(초)</param>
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
                if (!_worldColliders[i].HasHeightData(body.Position, WorldOrigin)) return false;
            }

            return true;
        }

        /// <summary>
        /// 빈 슬롯 스택을 모든 슬롯으로 채운다. 0번 칸이 먼저 나오도록 큰 번호부터 쌓는다.
        /// </summary>
        private void FillFreeSlots()
        {
            for (int i = 0; i < MAX_RIGIDBODY_COUNT; i++)
            {
                _freeSlots[i] = MAX_RIGIDBODY_COUNT - 1 - i;
            }

            _freeCount = MAX_RIGIDBODY_COUNT;
        }

        /// <summary>
        /// 가득 찼을 때 밀어낼 슬롯을 고른다. 동적이면서 수명이 유한한 강체 중 남은 수명이 가장 짧은 것.
        /// - 정적·키네마틱, 수명이 무한한 강체는 밀어내지 않는다
        /// </summary>
        /// <returns>밀어낼 슬롯 번호. 없으면 -1</returns>
        private int FindEvictionSlot()
        {
            int victim = -1;
            float shortest = float.MaxValue;   // 수명이 무한한 강체(Life == float.MaxValue)는 이보다 작지 않아 걸러진다

            for (int i = 0; i < _rigidBodies.Length; i++)
            {
                RigidBody body = _rigidBodies[i];
                if (body == null) continue;
                if (body.BodyType != BodyType.Dynamic) continue;

                if (body.Life < shortest)
                {
                    shortest = body.Life;
                    victim = i;
                }
            }

            return victim;
        }
    }
}