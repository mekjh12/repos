using OpenGL;
using Physics.Characters;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Characters
{
    /// <summary>
    /// 월드 위치와 반지름의 구가 카메라 시야 안에 있는지 알려 준다. 호스트가 카메라로 구현한다.
    /// </summary>
    public delegate bool CharacterVisibilityTest(Vertex3f centerWorld, float radius);

    /// <summary>
    /// # 캐릭터 관리자 (CharacterManager)
    /// 플레이어(0번)와 NPC 의 목록을 소유하고, 한 프레임의 갱신 순서를 지휘한다
    ///
    /// ## 한 프레임
    /// 1. 호스트와 AI 가 `Motion.DesiredVelocity` 를 써 둔다
    /// 2. `Update(duration)` : 물리 충돌 -> 행동 정리 -> 모델 위치 반영
    /// 3. `PrepareRender(...)` : 거리와 시야로 그릴 캐릭터를 추리고 모델 애니메이터를 돌린다
    /// 4. 호스트가 `VisibleCount` / `GetVisible` 로 그린다
    ///
    /// ## 속성 한눈에 보기
    /// | 이름 | 설명 |
    /// |---|---|
    /// | `Player` | 0번 캐릭터 (없으면 null) |
    /// | `Count` | 살아 있는 캐릭터 수 |
    /// | `FullDistance` | 이 거리 안이면 애니메이터를 매 프레임 돌린다. 기본 40 m |
    /// | `RenderDistance` | 이 거리 밖이면 그리지 않는다. 기본 150 m |
    /// | `ReducedStride` | 낮은 단계의 애니메이터를 몇 프레임에 한 번 돌릴지. 기본 4 |
    ///
    /// ---
    /// > 물리와 렌더는 서로 다른 기준으로 추린다. 카메라 뒤의 가까운 캐릭터는 충돌은 하지만 그리지 않는다
    /// > 칸 번호는 재사용하지만 `Character` 객체는 재사용하지 않는다
    /// ! 플레이어를 만들기 전에는 0번 칸이 비어 있다. NPC 는 1번부터 쓴다
    /// TODO: 근처 캐릭터 질의를 셀 격자로 바꾼다 (지금은 전수 검사)
    /// </summary>
    public class CharacterManager
    {
        public const int CAPACITY = 128;            // 최대 캐릭터 수 (플레이어 포함)
        public const int PLAYER_SLOT = 0;           // 플레이어 칸
        const float CROWD_NEAR = 5.0f;              // 마을 사람은 이 안에서만 매 프레임 애니메이터를 돌린다 (m)
        const float CROWD_MIDDLE = 12.0f;           // 이 안은 두 프레임, 밖은 세 프레임에 한 번 (m)
        const float CROWD_FAR = 45.0f;              // 이보다 멀면 `ReducedStride` 의 두 배로 띄엄띄엄 돌린다 (m)
        const int PARALLEL_COUNT = 4;               // 이보다 적으면 스레드를 나누지 않는다

        readonly CharacterSystem _system;                                       // 물리 충돌 처리
        readonly Character[] _characters = new Character[CAPACITY];            // 칸 배열 (null = 빈 칸)
        readonly int[] _freeSlots = new int[CAPACITY];                          // 빈 칸 스택 (플레이어 칸 제외)
        readonly List<Character> _visible = new List<Character>(CAPACITY);      // 이번 프레임에 그릴 캐릭터 (재사용)
        readonly List<Character> _parallel = new List<Character>(CAPACITY);     // 이번 프레임에 여러 스레드로 애니메이터를 돌릴 캐릭터 (재사용)
        readonly ParallelOptions _parallelOptions = new ParallelOptions         // 코어를 다 쓰지 않는다. 그래픽 드라이버의 스레드가 밀리지 않게 남긴다
        {
            MaxDegreeOfParallelism = Math.Max(1, Math.Min(4, Environment.ProcessorCount / 2))
        };
        readonly Action<int> _updateParallel;                                   // `_parallel` 의 하나를 갱신한다
        int _freeCount;                                                         // 빈 칸 수
        int _aliveCount;                                                        // 살아 있는 캐릭터 수
        int _frameIndex;                                                        // 낮은 단계 애니메이터를 나누기 위한 프레임 번호

        /// <summary>플레이어 (0번). 없으면 null.</summary>
        public Character Player => _characters[PLAYER_SLOT];

        /// <summary>살아 있는 캐릭터 수</summary>
        public int Count => _aliveCount;

        /// <summary>이번 프레임에 그릴 캐릭터 수 (`PrepareRender` 뒤)</summary>
        public int VisibleCount => _visible.Count;

        /// <summary>이 거리(m) 안이면 애니메이터를 매 프레임 돌린다. 기본 40.</summary>
        public float FullDistance { get; set; } = 40.0f;

        /// <summary>이 거리(m) 밖이면 그리지 않는다. 기본 150.</summary>
        public float RenderDistance { get; set; } = 150.0f;

        /// <summary>낮은 단계의 애니메이터를 몇 프레임에 한 번 돌릴지. 1 이상. 기본 4.</summary>
        public int ReducedStride { get; set; } = 4;

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="system">물리 충돌 처리 (영역, 지형 높이, 나무 질의가 이미 연결된 것)</param>
        public CharacterManager(CharacterSystem system)
        {
            if (system == null) throw new ArgumentNullException(nameof(system));
            _system = system;
            _updateParallel = index => UpdateModel(_parallel[index]);

            // 1 ~ CAPACITY-1 번을 NPC 용 빈 칸으로 쌓는다 (작은 번호가 먼저 나오게 거꾸로)
            for (int slot = CAPACITY - 1; slot >= 1; slot--) _freeSlots[_freeCount++] = slot;
        }

        /// <summary>
        /// 플레이어를 0번에 만든다.
        /// </summary>
        /// <returns>이미 있으면 null</returns>
        public Character CreatePlayer(CharacterKind kind, string name, Vertex3f footWorld)
        {
            if (_characters[PLAYER_SLOT] != null) return null;
            return Register(new Character(kind, name, footWorld, true), PLAYER_SLOT);
        }

        /// <summary>
        /// NPC 를 만든다.
        /// </summary>
        /// <returns>빈 칸이 없으면 null</returns>
        public Character CreateNpc(CharacterKind kind, string name, Vertex3f footWorld)
        {
            if (_freeCount == 0) return null;
            int slot = _freeSlots[--_freeCount];
            return Register(new Character(kind, name, footWorld, false), slot);
        }

        /// <summary>
        /// 캐릭터를 지운다. 물리에서도 뺀다.
        /// </summary>
        /// <returns>이 관리자의 캐릭터가 아니면 false</returns>
        public bool Remove(Character character)
        {
            if (character == null || !character.IsAlive) return false;
            if (character.Slot < 0 || character.Slot >= CAPACITY || _characters[character.Slot] != character) return false;

            _system.Remove(character.Motion);
            _characters[character.Slot] = null;
            if (character.Slot != PLAYER_SLOT) _freeSlots[_freeCount++] = character.Slot;

            character.IsAlive = false;
            character.Lod = CharacterLod.Hidden;
            _aliveCount--;
            return true;
        }

        /// <summary>
        /// 칸 번호로 캐릭터를 읽는다. 빈 칸이면 null.
        /// </summary>
        public Character GetAt(int slot)
        {
            return slot < 0 || slot >= CAPACITY ? null : _characters[slot];
        }

        /// <summary>
        /// 캐릭터 한 프레임을 갱신한다. 원하는 속도(`Motion.DesiredVelocity`)는 미리 써 두어야 한다.
        /// 1. 물리 충돌 (`CharacterSystem.Update`)
        /// 2. 행동 정리 (보는 방향, 대기 / 걷기 / 달리기)
        /// 3. 모델에 위치와 방향 반영
        /// </summary>
        /// <param name="duration">지난 시간 (초)</param>
        public void Update(float duration)
        {
            // TODO: 게임 규칙(에너지 변화 등)은 여기서 `Stats` 를 갱신한다

            _system.Update(duration);

            for (int slot = 0; slot < CAPACITY; slot++)
            {
                Character c = _characters[slot];
                if (c == null) continue;

                c.UpdateAction(duration);
                c.ApplyToModel();
            }
        }

        /// <summary>
        /// 그릴 캐릭터를 추리고 모델 애니메이터를 돌린다.
        /// 1. 카메라에서 `RenderDistance` 밖이거나 시야 밖이면 숨긴다 (애니메이터도 쉰다)
        /// 2. `FullDistance` 안이면 매 프레임, 밖이면 `ReducedStride` 프레임에 한 번 애니메이터를 돌린다
        ///    - 마을 사람(`CanUpdateInParallel`)은 `CROWD_NEAR` 밖부터 두세 프레임에 한 번 돌린다
        /// 3. `CanUpdateInParallel` 인 모델은 모아서 여러 스레드로 돌린다. 끝날 때까지 기다린 뒤 돌아온다
        /// </summary>
        /// <param name="deltaSeconds">지난 시간 (초)</param>
        /// <param name="cameraWorld">카메라 위치 (월드)</param>
        /// <param name="isInView">시야 안인지 알려 주는 함수. null 이면 거리만 본다</param>
        public void PrepareRender(float deltaSeconds, Vertex3f cameraWorld, CharacterVisibilityTest isInView)
        {
            _visible.Clear();
            _parallel.Clear();
            _frameIndex++;

            int stride = Math.Max(1, ReducedStride);
            float fullSquared = FullDistance * FullDistance;
            float renderSquared = RenderDistance * RenderDistance;

            for (int slot = 0; slot < CAPACITY; slot++)
            {
                Character c = _characters[slot];
                if (c == null || c.Model == null) continue;

                Vertex3f foot = c.FootWorld;
                float dx = foot.x - cameraWorld.x;
                float dy = foot.y - cameraWorld.y;
                float dz = foot.z - cameraWorld.z;
                float distanceSquared = dx * dx + dy * dy + dz * dz;

                Vertex3f center = new Vertex3f(foot.x, foot.y, foot.z + c.Kind.Height * 0.5f);
                float extent = Math.Max(c.Kind.Height * 0.5f, c.Motion.Shape.Reach);      // 몸이 긴 말은 앞뒤로 더 넓게 본다
                bool visible = c.IsPlayer
                    || (distanceSquared <= renderSquared && (isInView == null || isInView(center, extent)));

                if (!visible)
                {
                    c.Lod = CharacterLod.Hidden;
                    c.PendingSeconds = 0.0f;
                    continue;
                }

                bool isAppearing = c.Lod == CharacterLod.Hidden;     // 안 보이던 동안의 낡은 자세를 보이지 않게 바로 돌린다
                c.Lod = distanceSquared <= fullSquared ? CharacterLod.Full : CharacterLod.Reduced;
                bool isParallel = c.Model.CanUpdateInParallel;
                int step = c.Lod == CharacterLod.Full ? 1 : stride;
                if (isParallel) step = GetCrowdStride(distanceSquared, step);
                c.PendingSeconds += deltaSeconds;
                _visible.Add(c);

                // 낮은 단계는 캐릭터마다 어긋나게 돌려 한 프레임에 몰리지 않게 한다
                if (isAppearing || (_frameIndex + slot) % step == 0)
                {
                    if (isParallel) _parallel.Add(c);
                    else UpdateModel(c);
                }
            }

            // 마을 사람처럼 서로 얽히지 않는 캐릭터는 여러 스레드로 나누어 돌린다
            if (_parallel.Count >= PARALLEL_COUNT) Parallel.For(0, _parallel.Count, _parallelOptions, _updateParallel);
            else
                for (int i = 0; i < _parallel.Count; i++) UpdateModel(_parallel[i]);
        }

        /// <summary>
        /// 이번 프레임에 그릴 캐릭터를 읽는다.
        /// </summary>
        /// <param name="index">0 이상 `VisibleCount` 미만</param>
        public Character GetVisible(int index)
        {
            return _visible[index];
        }

        /// <summary>
        /// 위치 둘레 반지름 안의 살아 있는 캐릭터를 버퍼에 채운다. (AI 용, 할당 없음)
        /// - 수평 거리 기준이다
        /// - 버퍼가 가득 차면 거기서 멈춘다
        /// </summary>
        /// <param name="centerWorld">중심 (월드)</param>
        /// <param name="radius">반지름 (m)</param>
        /// <param name="buffer">채울 배열</param>
        /// <returns>채운 수</returns>
        public int QueryNear(Vertex3f centerWorld, float radius, Character[] buffer)
        {
            if (buffer == null) return 0;

            float radiusSquared = radius * radius;
            int count = 0;

            for (int slot = 0; slot < CAPACITY && count < buffer.Length; slot++)
            {
                Character c = _characters[slot];
                if (c == null) continue;

                float dx = c.FootWorld.x - centerWorld.x;
                float dy = c.FootWorld.y - centerWorld.y;
                if (dx * dx + dy * dy <= radiusSquared) buffer[count++] = c;
            }
            return count;
        }

        // 마을 사람의 애니메이터를 몇 프레임에 한 번 돌릴지. 자리는 매 프레임 옮기므로 발만 조금 미끄러진다.
        private static int GetCrowdStride(float distanceSquared, int step)
        {
            if (distanceSquared > CROWD_FAR * CROWD_FAR) return step * 2;
            if (distanceSquared > CROWD_MIDDLE * CROWD_MIDDLE) return Math.Max(step, 3);
            return distanceSquared > CROWD_NEAR * CROWD_NEAR ? Math.Max(step, 2) : step;
        }

        private static void UpdateModel(Character character)
        {
            character.Model.UpdateSeconds(character.PendingSeconds);
            character.PendingSeconds = 0.0f;
        }

        // 칸에 넣고 물리에 등록한다.
        private Character Register(Character character, int slot)
        {
            character.Slot = slot;
            _characters[slot] = character;
            _system.Add(character.Motion);
            _aliveCount++;
            return character;
        }
    }
}