using System;
using System.Collections.Generic;
using Characters;
using OpenGL;

namespace KoreaVillage
{
    /// <summary>
    /// # 마을 사람 (VillagerSystem)
    /// 집에 사는 사람(`VillagerHome`)을 가까이 가면 세우고 멀어지면 치운다
    ///
    /// - 한 번에 `MAX_COUNT` 명까지, 가까운 집부터 세운다
    /// - 다 찼는데 더 가까운 집이 기다리면, 보이지 않는 먼 사람을 치워 자리를 낸다
    /// - 눈앞에서 솟아나지 않게, 보이는 자리면 `HIDDEN_DISTANCE` 안에는 세우지 않는다
    /// - 사람마다 정한 시각에 집에 들어간다. 집 앞까지 걸어가고, 보지 않거나 `ENTER_HOME_DISTANCE` 밖이면 들어간 것으로 친다
    /// - 마주친 사람끼리 인사하고 이야기한다 (`VillagerTalks`)
    /// - {주황:시험} `GatherPoint` 를 주면 `GATHER_COUNT` 명이 거기 모여 따라온다. null 이면 제 집 둘레에 있다
    /// - 한 프레임에 땅을 살피는 일은 한 번만 한다 (세울 자리 또는 갈 곳)
    ///
    /// ---
    /// > 저장하지 않는다. 같은 집의 사람은 언제나 같은 사람이다
    /// ! 메인 스레드 전용이다
    /// </summary>
    public sealed class VillagerSystem
    {
        private const int MAX_COUNT = 60;                   // 한 번에 두는 사람의 최대 수
        private const float ENTER_DISTANCE = 180.0f;        // 이 거리(m) 안의 집의 사람이 나타난다
        private const float LEAVE_DISTANCE = 215.0f;        // 이 거리(m) 밖이면 사라진다
        private const float HIDDEN_DISTANCE = 40.0f;        // 보이는 자리면 이 안에는 세우지 않는다 (m)
        private const float SWAP_MARGIN = 30.0f;            // 다 찼을 때 이만큼(m) 더 가까운 집이 기다리면 먼 사람과 바꾼다
        private const int GATHER_COUNT = 60;                // 시험: 모이는 곳이 정해졌을 때 거기 모으는 사람 수
        private const float GATHER_RANGE = 8.0f;            // 모인 사람이 모이는 곳에서 벗어나지 않는 거리 (m)
        private const float GATHER_RADIUS = 1.0f;           // 모이는 곳에서 이만큼 밖부터 세울 자리를 찾는다 (m)
        private const float GATHER_LOST = 30.0f;            // 모이는 곳에서 이보다 뒤처지면 치우고 다시 세운다 (m)
        private const float VILLAGE_RADIUS = 250.0f;        // 모이는 곳에서 이 안의 집 사람을 부른다 (m)
        private const float REFRESH_TIME = 0.5f;            // 사라질 사람을 살피는 간격 (초)
        private const float SPAWN_GAP = 2.0f;               // 집의 둘레에서 이만큼 밖부터 세울 자리를 찾는다 (m)
        private const float SPAWN_RANGE = 7.0f;             // 거기서 이만큼 안에서 찾는다 (m)
        private const int SPAWN_TRIES = 24;                 // 한 집에서 세울 자리를 찾는 횟수
        private const float BODY_RADIUS = 0.35f;            // 세울 자리를 살필 때의 몸 반지름 (m)
        private const float ENTER_HOME_DISTANCE = 15.0f;    // 집 앞에 온 사람이 이보다 멀면 보고 있어도 집에 들어간다 (m)
        private const float MORNING_TIME = 1.0f;            // 일어난 뒤 이 시간(시간) 동안은 보고 있어도 집에서 나온다

        private readonly CharacterManager _characters;                  // 캐릭터 관리자
        private readonly VillagerHomeList _homes;                       // 사는 사람
        private readonly VillagerMind _mind;                            // 행동을 고르는 곳
        private readonly AnimalGroundQuery _ground;                     // 땅의 종류
        private readonly Func<float, float, float?> _sampleHeight;      // 땅의 높이
        private readonly Func<VillagerKind, CharacterKind> _body;       // 종류의 몸 (읽을 수 없으면 null)
        private readonly List<Villager> _villagers = new List<Villager>();              // 지금 있는 사람
        private readonly Dictionary<long, int> _tries = new Dictionary<long, int>();   // 사람마다 세울 자리를 찾은 횟수
        private readonly HashSet<long> _present = new HashSet<long>();                 // 지금 있는 사람의 번호
        private readonly HashSet<long> _wanted = new HashSet<long>();                  // 있어도 되는 번호 (재사용)
        private readonly HashSet<long> _later = new HashSet<long>();                   // 지금은 세울 수 없어 다음 차례에 다시 볼 사람
        private readonly List<VillagerHome> _residents = new List<VillagerHome>();     // 이번에 머무는 곳을 정한 사람
        private readonly List<int> _nearby = new List<int>();                          // 가운데에서 가까운 순서 (재사용)
        private readonly VillagerTalks _talks = new VillagerTalks();    // 인사와 이야기
        private float _timer;                                           // 다시 살피기까지 남은 시간 (초)
        private int _first;                                             // 이번 프레임에 먼저 차례를 받는 사람

        /// <summary>지금 있는 사람</summary>
        public IReadOnlyList<Villager> Villagers => _villagers;

        /// <summary>사람을 세울 때마다 부른다. 옷을 물들이는 것처럼 모습을 정한다</summary>
        public Action<Villager> Spawned { get; set; }

        /// <summary>몸짓을 할 때마다 부른다. 몸짓과 숙이는 각도(도)를 넘긴다</summary>
        public Action<Villager, VillagerGesture, float> Gestured { get; set; }

        /// <summary>지금 만나고 있는 짝의 수</summary>
        public int MeetingCount => _talks.Count;

        /// <summary>시험: 사람을 모으는 곳 (월드). null 이면 모두 제 집 둘레에 있다</summary>
        public Vertex3f? GatherPoint { get; set; }

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="characters">캐릭터 관리자</param>
        /// <param name="homes">사는 사람의 목록</param>
        /// <param name="mind">행동을 고르는 곳</param>
        /// <param name="ground">땅의 종류를 돌려주는 함수</param>
        /// <param name="sampleHeight">월드 x, y 의 땅 높이. 아직 모르면 null</param>
        /// <param name="body">종류의 몸을 돌려주는 함수. 읽을 수 없으면 null</param>
        public VillagerSystem(CharacterManager characters, VillagerHomeList homes, VillagerMind mind, AnimalGroundQuery ground,
            Func<float, float, float?> sampleHeight, Func<VillagerKind, CharacterKind> body)
        {
            _characters = characters ?? throw new ArgumentNullException(nameof(characters));
            _homes = homes ?? throw new ArgumentNullException(nameof(homes));
            _mind = mind ?? throw new ArgumentNullException(nameof(mind));
            _ground = ground ?? throw new ArgumentNullException(nameof(ground));
            _sampleHeight = sampleHeight ?? throw new ArgumentNullException(nameof(sampleHeight));
            _body = body ?? throw new ArgumentNullException(nameof(body));
        }

        /// <summary>
        /// 사람을 세우고 치우고, 할 일을 이어 간다. `CharacterManager.Update` 보다 먼저 부른다.
        /// </summary>
        /// <param name="duration">지난 시간 (초)</param>
        /// <param name="center">주인공의 발 자리 (월드)</param>
        /// <param name="hour">시각 (0 ~ 24)</param>
        /// <param name="isVisible">그 발 자리에 선 사람이 화면에 보이는가</param>
        public void Update(float duration, Vertex3f center, float hour, Func<Vertex3f, bool> isVisible)
        {
            _timer -= duration;
            if (_timer <= 0.0f)
            {
                _timer = REFRESH_TIME;
                if (_homes.Refresh()) _tries.Clear();
                Gather();
                _later.Clear();
                RemoveGone(center, hour, isVisible);
                if (_villagers.Count >= MAX_COUNT) MakeRoom(center, hour, isVisible);
            }

            bool canProbe = true;
            if (_villagers.Count < MAX_COUNT) TrySpawn(center, hour, isVisible, ref canProbe);

            int count = _villagers.Count;
            if (count == 0) return;

            _talks.Update(duration, _villagers, ref canProbe);
            _first = (_first + 1) % count;
            for (int i = 0; i < count; i++)
            {
                Villager villager = _villagers[(_first + i) % count];
                if (villager.Character.IsAlive) villager.Update(duration, center, hour, ref canProbe);
            }
        }

        /// <summary>
        /// 모두 치운다.
        /// </summary>
        public void Clear()
        {
            foreach (Villager villager in _villagers) _characters.Remove(villager.Character);
            _villagers.Clear();
            _present.Clear();
            _tries.Clear();
            _later.Clear();
            _residents.Clear();
            _talks.Clear();
            _timer = 0.0f;
        }

        private void RemoveGone(Vertex3f center, float hour, Func<Vertex3f, bool> isVisible)
        {
            _wanted.Clear();
            for (int i = 0; i < _residents.Count; i++) _wanted.Add(_residents[i].Key);

            for (int i = _villagers.Count - 1; i >= 0; i--)
            {
                Villager villager = _villagers[i];
                Vertex3f foot = villager.Character.FootWorld;
                bool isGone = !villager.Character.IsAlive
                    || !_wanted.Contains(villager.Home.Key)
                    || GetDistance(foot, center) > LEAVE_DISTANCE
                    || (GatherPoint.HasValue && GetDistance(foot, GatherPoint.Value) > GATHER_LOST)
                    || (villager.IsAtDoor && GetDistance(foot, center) > ENTER_HOME_DISTANCE)
                    || ((villager.Home.IsHomeTime(hour) || villager.IsTrapped) && !villager.IsMeeting && !isVisible(foot));
                if (isGone) RemoveAt(i);
                else if (GatherPoint.HasValue) villager.MoveHome(GatherPoint.Value.x, GatherPoint.Value.y, GATHER_RANGE);
            }
        }

        private void RemoveAt(int index)
        {
            Villager villager = _villagers[index];
            _talks.Cancel(villager);
            _characters.Remove(villager.Character);
            _present.Remove(villager.Home.Key);
            _villagers.RemoveAt(index);
        }

        // 다 찼을 때, 더 가까운 집이 기다리면 보이지 않는 가장 먼 사람 하나를 치운다.
        private void MakeRoom(Vertex3f center, float hour, Func<Vertex3f, bool> isVisible)
        {
            float waiting = float.MaxValue;
            for (int i = 0; i < _residents.Count; i++)
            {
                VillagerHome home = _residents[i];
                if (home.IsHomeTime(hour)) continue;
                if (_present.Contains(home.Key)) continue;
                if (_tries.TryGetValue(home.Key, out int used) && used >= SPAWN_TRIES) continue;

                float dx = home.X - center.x, dy = home.Y - center.y;
                waiting = Math.Min(waiting, (float)Math.Sqrt(dx * dx + dy * dy));
            }
            if (waiting >= ENTER_DISTANCE) return;

            float farthest = waiting + SWAP_MARGIN;
            int found = -1;
            for (int i = 0; i < _villagers.Count; i++)
            {
                Vertex3f foot = _villagers[i].Character.FootWorld;
                float distance = GetDistance(foot, center);
                if (distance <= farthest || isVisible(foot)) continue;

                farthest = distance;
                found = i;
            }
            if (found >= 0) RemoveAt(found);
        }

        // 가장 가까운 집의 사람 하나를 세워 본다.
        private void TrySpawn(Vertex3f center, float hour, Func<Vertex3f, bool> isVisible, ref bool canProbe)
        {
            float nearest = ENTER_DISTANCE;
            int found = -1;
            for (int i = 0; i < _residents.Count; i++)
            {
                VillagerHome home = _residents[i];
                if (home.IsHomeTime(hour)) continue;
                if (_present.Contains(home.Key) || _later.Contains(home.Key)) continue;

                float dx = home.X - center.x, dy = home.Y - center.y;
                float distance = (float)Math.Sqrt(dx * dx + dy * dy);
                if (distance >= nearest) continue;
                if (_tries.TryGetValue(home.Key, out int used) && used >= SPAWN_TRIES) continue;

                nearest = distance;
                found = i;
            }
            if (found < 0) return;

            VillagerHome next = _residents[found];
            _tries.TryGetValue(next.Key, out int tries);

            // 집마다 다른 쪽부터 돌아가며 살핀다
            double angle = (next.Key & 0xFF) / 256.0 * Math.PI * 2.0 + tries * 2.4;
            float gap = next.Radius + SPAWN_GAP + (tries * 0.618f % 1.0f) * SPAWN_RANGE;
            float x = next.X + (float)Math.Cos(angle) * gap;
            float y = next.Y + (float)Math.Sin(angle) * gap;

            float? height = _sampleHeight(x, y);
            if (!height.HasValue)
            {
                _later.Add(next.Key);       // 땅을 아직 모른다. 횟수를 세지 않고 다른 집부터 본다
                return;
            }

            canProbe = false;
            _tries[next.Key] = tries + 1;
            AnimalGround ground = _ground(x, y, BODY_RADIUS);
            if (ground != AnimalGround.Open && ground != AnimalGround.Bare) return;

            Vertex3f foot = new Vertex3f(x, y, height.Value);
            bool isMorning = hour - next.WakeHour < MORNING_TIME;       // 집에 있던 사람이 나오는 때
            float hidden = isMorning ? ENTER_HOME_DISTANCE : HIDDEN_DISTANCE;
            if (next.Range > GATHER_RANGE && GetDistance(foot, center) < hidden && isVisible(foot))
            {
                _tries[next.Key] = tries;       // 자리는 좋다. 보지 않을 때 다시 본다
                _later.Add(next.Key);
                return;
            }

            CharacterKind kind = _body(next.Kind);
            if (kind == null) return;

            Character character = _characters.CreateNpc(kind, next.Kind.Key + (next.Key & 0xFFFF), foot);
            if (character == null) return;

            character.ModelScale = next.Scale;
            character.SetForward(new Vertex3f((float)Math.Cos(angle), (float)Math.Sin(angle), 0.0f));
            Villager villager = new Villager(character, next, _mind, _ground)
            {
                Gestured = Gestured,
                FindNeighbor = who => _talks.FindNeighbor(who, _villagers),
                Invite = _talks.Invite
            };
            _villagers.Add(villager);
            Spawned?.Invoke(villager);
            _present.Add(next.Key);
            _tries.Remove(next.Key);
        }

        // 이번에 볼 사람을 정한다. 모이는 곳이 있으면 지금 있는 사람과 가까운 집 사람 GATHER_COUNT 명만 두고,
        // 그들의 집 자리를 모이는 곳으로 바꾼다.
        private void Gather()
        {
            IReadOnlyList<VillagerHome> homes = _homes.Homes;
            _residents.Clear();
            if (!GatherPoint.HasValue)
            {
                for (int i = 0; i < homes.Count; i++) _residents.Add(homes[i]);
                return;
            }

            Vertex3f point = GatherPoint.Value;
            _nearby.Clear();
            for (int i = 0; i < homes.Count; i++)
                if (GetDistance(new Vertex3f(homes[i].X, homes[i].Y, 0.0f), point) <= VILLAGE_RADIUS) _nearby.Add(i);

            // 이미 나와 있는 사람이 먼저다. 걸을 때마다 사람이 바뀌지 않게
            _nearby.Sort((a, b) =>
            {
                int order = _present.Contains(homes[b].Key).CompareTo(_present.Contains(homes[a].Key));
                if (order != 0) return order;
                return GetDistance(new Vertex3f(homes[a].X, homes[a].Y, 0.0f), point)
                    .CompareTo(GetDistance(new Vertex3f(homes[b].X, homes[b].Y, 0.0f), point));
            });

            for (int i = 0; i < Math.Min(GATHER_COUNT, _nearby.Count); i++)
            {
                VillagerHome home = homes[_nearby[i]];
                home.X = point.x;
                home.Y = point.y;
                home.Radius = GATHER_RADIUS;
                home.Range = GATHER_RANGE;
                home.BedHour = 24.0f;
                home.WakeHour = 0.0f;
                _residents.Add(home);
            }
        }

        private static float GetDistance(Vertex3f a, Vertex3f b)
        {
            float dx = a.x - b.x, dy = a.y - b.y;
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }
    }
}
