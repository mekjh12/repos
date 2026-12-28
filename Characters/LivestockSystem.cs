using Animate;
using OpenGL;
using System;
using System.Collections.Generic;

namespace Characters
{
    /// <summary>
    /// 가축을 매어 두는 자리 하나. 마을의 집에서 정해지며 저장하지 않는다
    /// </summary>
    public struct LivestockSpot
    {
        /// <summary>자리의 번호. 같은 집이면 언제나 같다</summary>
        public long Key;

        /// <summary>말뚝의 자리 (월드, 땅 높이)</summary>
        public Vertex3f Stake;
    }

    /// <summary>
    /// 말뚝과 고삐를 잇는 줄 하나. 그리는 쪽이 읽는다
    /// </summary>
    public struct TetherLine
    {
        /// <summary>말뚝의 자리 (월드, 땅 높이)</summary>
        public Vertex3f Stake;

        /// <summary>고삐의 자리 (월드)</summary>
        public Vertex3f Halter;

        /// <summary>동물이 선 땅의 높이 (월드). 늘어진 줄이 땅에 닿는 높이를 정한다</summary>
        public float GroundZ;

        /// <summary>줄이 말에 매여 있는가. false 이면 말뚝만 그린다</summary>
        public bool HasRope;
    }

    /// <summary>
    /// # 마을의 가축 (LivestockSystem)
    /// 집 곁의 자리(`LivestockSpot`)마다 동물을 한 마리씩 매어 둔다. 가까이 가면 나타나고 멀어지면 사라진다
    ///
    /// - 자리의 목록은 호스트가 준다. 집을 지우면 목록에서 빠지고, 매어 둔 동물도 사라진다
    /// - 같은 자리에는 언제나 다시 나타난다. 그래서 동물을 저장하지 않는다
    /// - 한 번에 `MAX_COUNT` 마리까지 가까운 것부터 둔다
    ///
    /// ---
    /// > 무엇을 할지는 `AnimalSystem` 이 정한다. 여기서는 나타나고 사라지는 것만 맡는다
    /// </summary>
    public class LivestockSystem
    {
        private const int MAX_COUNT = 24;                   // 한 번에 두는 가축의 최대 수
        private const float ENTER_DISTANCE = 170.0f;        // 이 거리(m) 안의 자리에 나타난다. 그리는 거리(150 m)보다 멀어서 갑자기 생기는 것이 보이지 않는다
        private const float LEAVE_DISTANCE = 200.0f;        // 이 거리(m) 밖이면 사라진다
        private const float REFRESH_TIME = 0.5f;            // 나타나고 사라질 것을 살피는 간격 (초)
        private const float STAND_DISTANCE = 1.6f;          // 처음에 말뚝에서 떨어져 서는 거리 (m)
        private const float MOVED_DISTANCE = 0.2f;          // 자리가 이만큼 바뀌면 옮겨 맨다 (m)

        // 매어 둔 동물 하나
        private sealed class Entry
        {
            public LivestockSpot Spot;      // 자리
            public Animal Animal;           // 동물
        }

        private readonly CharacterManager _characters;                      // 캐릭터 관리자
        private readonly AnimalSystem _animals;                             // 무엇을 할지 정하는 곳
        private readonly AnimalKind _kind;                                  // 매어 두는 동물의 종류
        private readonly float _reach;                                      // 말뚝에서 몸 가운데가 벗어날 수 있는 거리 (m)
        private readonly Dictionary<long, Entry> _entries = new Dictionary<long, Entry>();       // 자리 번호 -> 매어 둔 동물
        private readonly Dictionary<long, LivestockSpot> _wanted = new Dictionary<long, LivestockSpot>();    // 이번에 있어야 할 자리 (재사용)
        private readonly List<long> _gone = new List<long>();               // 지울 자리 (재사용)
        private float _timer;                                               // 다시 살피기까지 남은 시간 (초)

        /// <summary>지금 매어 둔 가축의 수</summary>
        public int Count => _entries.Count;

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="characters">캐릭터 관리자</param>
        /// <param name="animals">동물 시스템</param>
        /// <param name="kind">매어 두는 동물의 종류</param>
        /// <param name="reach">말뚝에서 몸 가운데가 벗어날 수 있는 거리 (m)</param>
        public LivestockSystem(CharacterManager characters, AnimalSystem animals, AnimalKind kind, float reach)
        {
            _characters = characters ?? throw new ArgumentNullException(nameof(characters));
            _animals = animals ?? throw new ArgumentNullException(nameof(animals));
            _kind = kind ?? throw new ArgumentNullException(nameof(kind));
            _reach = reach;
        }

        /// <summary>
        /// 가까운 자리에 가축을 두고 먼 것을 치운다. `AnimalSystem.Update` 보다 먼저 부른다.
        /// </summary>
        /// <param name="duration">지난 시간 (초)</param>
        /// <param name="spots">지금 있는 자리 (순서는 상관없다)</param>
        /// <param name="center">플레이어의 자리 (월드)</param>
        public void Update(float duration, IReadOnlyList<LivestockSpot> spots, Vertex3f center)
        {
            _timer -= duration;
            if (_timer > 0.0f) return;
            _timer = REFRESH_TIME;

            _wanted.Clear();
            for (int i = 0; i < spots.Count; i++)
            {
                float limit = _entries.ContainsKey(spots[i].Key) ? LEAVE_DISTANCE : ENTER_DISTANCE;
                if (GetDistance(spots[i].Stake, center) < limit) _wanted[spots[i].Key] = spots[i];
            }

            _gone.Clear();
            foreach (KeyValuePair<long, Entry> pair in _entries)
            {
                LivestockSpot spot;
                bool isKept = pair.Value.Animal.Character.IsAlive && _wanted.TryGetValue(pair.Key, out spot) && GetDistance(spot.Stake, pair.Value.Spot.Stake) < MOVED_DISTANCE;
                if (isKept) pair.Value.Spot = _wanted[pair.Key];        // 땅을 자세히 읽으면 말뚝의 높이가 바뀐다
                else _gone.Add(pair.Key);
            }
            for (int i = 0; i < _gone.Count; i++)
            {
                _animals.Remove(_entries[_gone[i]].Animal);
                _entries.Remove(_gone[i]);
            }

            // 가까운 것부터 한 번에 한 마리만 세운다
            if (_entries.Count >= MAX_COUNT) return;
            float nearest = float.MaxValue;
            LivestockSpot next = new LivestockSpot();
            foreach (LivestockSpot spot in _wanted.Values)
            {
                float distance = GetDistance(spot.Stake, center);
                if (distance >= nearest || _entries.ContainsKey(spot.Key)) continue;
                nearest = distance;
                next = spot;
            }
            if (nearest == float.MaxValue || !Place(next)) return;
            _timer = 0.0f;      // 남은 자리가 있으면 다음 프레임에 이어서 세운다
        }

        /// <summary>
        /// 매어 둔 가축을 모두 치운다.
        /// </summary>
        public void Clear()
        {
            foreach (Entry entry in _entries.Values) _animals.Remove(entry.Animal);
            _entries.Clear();
            _timer = 0.0f;
        }

        /// <summary>
        /// 그릴 줄을 모은다. 모델이 자세를 정한 뒤(`CharacterManager.PrepareRender`)에 부른다.
        /// </summary>
        /// <param name="output">채울 목록 (먼저 비운다)</param>
        /// <param name="center">보는 자리 (월드)</param>
        /// <param name="distance">이 거리(m) 안의 것만</param>
        public void CollectLines(List<TetherLine> output, Vertex3f center, float distance)
        {
            output.Clear();
            foreach (Entry entry in _entries.Values)
            {
                if (GetDistance(entry.Spot.Stake, center) > distance) continue;

                Character character = entry.Animal.Character;
                TetherLine line = new TetherLine { Stake = entry.Spot.Stake, GroundZ = character.FootWorld.z };
                line.HasRope = character.Lod != CharacterLod.Hidden && TryGetHalter(character, out line.Halter);
                output.Add(line);
            }
        }

        // 자리에 동물을 한 마리 세우고 맨다. 빈 칸이 없으면 false.
        private bool Place(LivestockSpot spot)
        {
            double angle = (spot.Key & 0xFF) / 256.0 * Math.PI * 2.0;       // 자리마다 다른 쪽을 보게 한다
            Vertex3f outward = new Vertex3f((float)Math.Cos(angle), (float)Math.Sin(angle), 0.0f);
            Character character = _characters.CreateNpc(_kind.Body, _kind.Body.Name, spot.Stake + outward * Math.Min(STAND_DISTANCE, _reach));
            if (character == null) return false;

            character.SetForward(new Vertex3f(-outward.y, outward.x, 0.0f));
            Animal animal = _animals.Add(character, _kind);
            animal.Tether(spot.Stake, _reach);
            _entries.Add(spot.Key, new Entry { Spot = spot, Animal = animal });
            return true;
        }

        // 고삐가 달린 뼈의 월드 자리
        private bool TryGetHalter(Character character, out Vertex3f halter)
        {
            halter = character.FootWorld;
            IAnimActor model = character.Model;
            Bone bone = model != null && _kind.HalterBone != null ? model.AniRig.Armature[_kind.HalterBone] : null;
            if (bone == null) return false;

            Matrix4x4f world = model.ModelMatrix * model.Animator.GetRootTransform(bone);
            halter = new Vertex3f(world[3, 0], world[3, 1], world[3, 2]);
            return true;
        }

        private static float GetDistance(Vertex3f a, Vertex3f b)
        {
            float dx = a.x - b.x;
            float dy = a.y - b.y;
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }
    }
}
