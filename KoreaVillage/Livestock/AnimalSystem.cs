using OpenGL;
using System;
using System.Collections.Generic;
using Characters;

namespace KoreaVillage
{
    /// <summary>
    /// # 동물 시스템 (AnimalSystem)
    /// 동물들이 무엇을 할지 정한다. 풀을 뜯고, 쉬고, 옮겨 다니고, 물을 마시고, 놀라면 달아난다
    ///
    /// ## 쓰는 법
    /// 1. `Add` : 이미 만든 NPC 에 동물의 행동을 붙인다. `Spawn` 은 플레이어 둘레에 여러 마리를 세운다
    /// 2. `Update` : 프레임마다 `CharacterManager.Update` 보다 먼저 부른다. 원하는 속도(`Motion.DesiredVelocity`)를 정한다
    /// 3. `Frighten` : 빨리 날아가는 물체의 자리를 알린다
    ///
    /// ---
    /// > 땅의 종류는 델리게이트로 받는다 (Characters 는 Terrain 을 모른다)
    /// > 땅을 많이 살피는 일은 한 프레임에 한 마리만 한다 (`TryTakeTurn`)
    /// > 삭제된 캐릭터는 다음 `Update` 에서 저절로 빠진다
    /// </summary>
    public class AnimalSystem
    {
        private const float SPAWN_SPREAD = 25.0f;           // 플레이어 둘레 몇 m 안에 흩어 세우는가
        private const int SPAWN_TRIES = 12;                 // 한 마리를 세울 자리를 찾는 횟수
        private const float BODY_MARGIN = 0.2f;             // 땅을 살필 때 몸 반지름에 더하는 여유 (m)
        private const float HIT_DISTANCE = 0.45f;           // 물체가 몸에서 이 안에 있으면 맞은 것으로 본다 (m)

        private readonly CharacterManager _characters;                      // 캐릭터 관리자 (플레이어는 0번)
        private readonly AnimalGroundQuery _groundQuery;                    // 땅의 종류
        private readonly Func<float, float, float?> _sampleHeight;          // 땅의 높이 (null = 아직 모른다)
        private readonly Random _random = new Random(7);                    // 세울 자리와 동물마다의 난수 씨앗
        private readonly List<Animal> _animals = new List<Animal>();        // 모든 동물
        private readonly List<Animal> _spawned = new List<Animal>();        // `Spawn` 으로 세운 동물
        private bool _hasTurn;                                              // 이번 프레임에 땅을 살필 차례가 남아 있는가
        private int _first;                                                 // 이번 프레임에 먼저 갱신할 동물 (차례를 고르게 나눈다)

        /// <summary>동물의 수</summary>
        public int Count => _animals.Count;

        /// <summary>밤인가. 밤에는 거의 서서 쉰다. 기본 false.</summary>
        public bool IsNight { get; set; }

        /// <summary>배. 끌려가는 동물이 배에 오른다. 없으면 null</summary>
        public BoatField Boats { get; set; }

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="characters">캐릭터 관리자</param>
        /// <param name="groundQuery">땅의 종류를 돌려주는 함수</param>
        /// <param name="sampleHeight">월드 x, y 의 땅 높이를 돌려주는 함수. 아직 모르면 null 을 돌려준다</param>
        public AnimalSystem(CharacterManager characters, AnimalGroundQuery groundQuery, Func<float, float, float?> sampleHeight)
        {
            if (characters == null) throw new ArgumentNullException(nameof(characters));
            if (groundQuery == null) throw new ArgumentNullException(nameof(groundQuery));
            if (sampleHeight == null) throw new ArgumentNullException(nameof(sampleHeight));

            _characters = characters;
            _groundQuery = groundQuery;
            _sampleHeight = sampleHeight;
        }

        /// <summary>
        /// 이미 만든 NPC 에 동물의 행동을 붙인다. 지금 선 자리가 집이 된다.
        /// </summary>
        /// <param name="character">NPC</param>
        /// <param name="kind">동물 종류</param>
        /// <returns>동물. `character` 가 null 이면 null</returns>
        public Animal Add(Character character, AnimalKind kind)
        {
            if (kind == null) throw new ArgumentNullException(nameof(kind));
            if (character == null) return null;

            Animal animal = new Animal(character, kind, this, _random.Next());
            _animals.Add(animal);
            return animal;
        }

        /// <summary>
        /// 동물과 그 몸을 지운다.
        /// </summary>
        public void Remove(Animal animal)
        {
            if (animal == null) return;

            _characters.Remove(animal.Character);
            _animals.Remove(animal);
            _spawned.Remove(animal);
        }

        /// <summary>
        /// 플레이어 둘레의 다닐 수 있는 땅에 동물을 세운다. 빈 칸이나 자리가 없으면 있는 만큼만.
        /// </summary>
        /// <param name="kind">동물 종류</param>
        /// <param name="count">세울 수</param>
        /// <returns>이번에 세운 수. 플레이어가 없으면 0</returns>
        public int Spawn(AnimalKind kind, int count)
        {
            if (kind == null) throw new ArgumentNullException(nameof(kind));
            if (_characters.Player == null) return 0;

            Vertex3f center = _characters.Player.FootWorld;
            int created = 0;
            for (int i = 0; i < count; i++)
            {
                Vertex3f place;
                if (!TryFindPlace(center, kind, out place)) continue;

                Character npc = _characters.CreateNpc(kind.Body, kind.Body.Name + _spawned.Count, place);
                if (npc == null) break;   // 빈 칸이 없다

                double angle = _random.NextDouble() * Math.PI * 2.0;
                npc.SetForward(new Vertex3f((float)Math.Cos(angle), (float)Math.Sin(angle), 0.0f));
                _spawned.Add(Add(npc, kind));
                created++;
            }
            return created;
        }

        /// <summary>
        /// `Spawn` 으로 세운 동물을 모두 지운다.
        /// </summary>
        public void ClearSpawned()
        {
            for (int i = 0; i < _spawned.Count; i++)
            {
                _characters.Remove(_spawned[i].Character);
                _animals.Remove(_spawned[i]);
            }
            _spawned.Clear();
        }

        /// <summary>
        /// 모든 동물이 할 짓과 원하는 속도를 정한다.
        /// </summary>
        /// <param name="duration">지난 시간 (초)</param>
        public void Update(float duration)
        {
            for (int i = _animals.Count - 1; i >= 0; i--)
                if (!_animals[i].Character.IsAlive) _animals.RemoveAt(i);
            if (_animals.Count == 0) return;

            _hasTurn = true;
            _first = (_first + 1) % _animals.Count;
            for (int i = 0; i < _animals.Count; i++) _animals[(_first + i) % _animals.Count].Update(duration, _characters.Player);
        }

        /// <summary>
        /// 빨리 움직이는 물체가 있다고 알린다. 가까운 동물이 놀란다.
        /// </summary>
        /// <param name="position">물체의 자리 (월드)</param>
        /// <param name="velocity">물체의 속도 (m/s). 날아온 쪽의 반대로 달아난다</param>
        /// <param name="size">물체의 크기 (반지름, m)</param>
        /// <param name="distance">이 거리(m) 안의 동물이 놀란다</param>
        public void Frighten(Vertex3f position, Vertex3f velocity, float size, float distance)
        {
            for (int i = 0; i < _animals.Count; i++)
            {
                Animal animal = _animals[i];
                float gap = GetGap(animal, position);
                if (gap > distance) continue;

                // 물체는 이미 곁을 지나갔을 수 있으므로 날아온 쪽을 무서워한다
                animal.Frighten(animal.Character.FootWorld - velocity, gap < size + HIT_DISTANCE);
            }
        }

        /// <summary>
        /// 고삐를 잡을 수 있는 가장 가까운 동물을 찾는다. 달아나거나 놀란 동물은 잡을 수 없다.
        /// </summary>
        /// <param name="position">사람의 자리 (월드)</param>
        /// <param name="direction">보는 쪽 (수평 단위 벡터)</param>
        /// <param name="reach">몸 둘레에서 이 거리(m) 안</param>
        /// <returns>없으면 null</returns>
        public Animal FindNear(Vertex3f position, Vertex3f direction, float reach)
        {
            const float MIN_FACING = 0.35f;     // 보는 쪽과 동물 쪽 사이 각의 코사인이 이보다 커야 한다
            Animal nearest = null;
            float best = reach;
            for (int i = 0; i < _animals.Count; i++)
            {
                Animal animal = _animals[i];
                if (!animal.Character.IsAlive || animal.IsLed || animal.State == AnimalState.Board || animal.State == AnimalState.Flee || animal.State == AnimalState.Startle) continue;

                float gap = GetGap(animal, position);
                if (gap > best) continue;

                Vertex3f foot = animal.Character.FootWorld;
                Vertex3f head = foot + animal.Character.Forward * animal.Kind.Body.HeadOffset;
                if (Math.Max(GetFacing(position, direction, foot), GetFacing(position, direction, head)) < MIN_FACING) continue;

                best = gap;
                nearest = animal;
            }
            return nearest;
        }

        /// <summary>
        /// 짐을 실은 동물 가운데 이번 프레임에 그리는 것을 모은다. `CharacterManager.PrepareRender` 다음에 부른다.
        /// </summary>
        /// <param name="output">채울 목록 (먼저 비운다)</param>
        public void CollectLoaded(List<Animal> output)
        {
            output.Clear();
            for (int i = 0; i < _animals.Count; i++)
                if (_animals[i].LoadId != 0 && _animals[i].Character.Lod != CharacterLod.Hidden) output.Add(_animals[i]);
        }

        /// <summary>그 배에 타고 있거나 오르내리는 동물. 없으면 null</summary>
        public Animal FindAboard(Boat boat)
        {
            for (int i = 0; i < _animals.Count; i++)
                if (boat != null && _animals[i].Boat == boat) return _animals[i];
            return null;
        }

        /// <summary>그 짓을 하고 있는 동물의 수</summary>
        public int CountOf(AnimalState state)
        {
            int count = 0;
            for (int i = 0; i < _animals.Count; i++)
                if (_animals[i].State == state) count++;
            return count;
        }

        /// <summary>땅을 많이 살피는 일을 해도 되는가. 한 프레임에 한 번만 true.</summary>
        internal bool TryTakeTurn()
        {
            bool hasTurn = _hasTurn;
            _hasTurn = false;
            return hasTurn;
        }

        /// <summary>그 자리의 땅의 종류</summary>
        internal AnimalGround GetGround(Vertex3f position, AnimalKind kind)
        {
            return _groundQuery(position.x, position.y, kind.Body.Radius + BODY_MARGIN);
        }

        /// <summary>그 자리가 다른 동물과 너무 가까운가</summary>
        internal bool IsCrowded(Animal self, Vertex3f position)
        {
            for (int i = 0; i < _animals.Count; i++)
            {
                if (_animals[i] == self) continue;

                Vertex3f foot = _animals[i].Character.FootWorld;
                float dx = foot.x - position.x;
                float dy = foot.y - position.y;
                if (dx * dx + dy * dy < self.Kind.Spacing * self.Kind.Spacing) return true;
            }
            return false;
        }

        /// <summary>가까운 다른 동물도 놀라게 한다. 따라 놀란 동물은 더 퍼뜨리지 않는다.</summary>
        internal void SpreadPanic(Animal source, Vertex3f from)
        {
            Vertex3f center = source.Character.FootWorld;
            float distance = source.Kind.PanicDistance;
            for (int i = 0; i < _animals.Count; i++)
            {
                if (_animals[i] == source) continue;

                Vertex3f foot = _animals[i].Character.FootWorld;
                float dx = foot.x - center.x;
                float dy = foot.y - center.y;
                if (dx * dx + dy * dy < distance * distance) _animals[i].Panic(from);
            }
        }

        // 다닐 수 있고 다른 동물과 붙지 않는 자리를 찾는다.
        private bool TryFindPlace(Vertex3f center, AnimalKind kind, out Vertex3f place)
        {
            for (int i = 0; i < SPAWN_TRIES; i++)
            {
                float x = center.x + ((float)_random.NextDouble() * 2.0f - 1.0f) * SPAWN_SPREAD;
                float y = center.y + ((float)_random.NextDouble() * 2.0f - 1.0f) * SPAWN_SPREAD;
                float? height = _sampleHeight(x, y);
                if (!height.HasValue) continue;

                place = new Vertex3f(x, y, height.Value);
                AnimalGround ground = GetGround(place, kind);
                if (ground != AnimalGround.Open && ground != AnimalGround.Bare) continue;

                bool isFree = true;
                for (int j = 0; j < _animals.Count && isFree; j++)
                {
                    Vertex3f foot = _animals[j].Character.FootWorld;
                    isFree = (foot.x - x) * (foot.x - x) + (foot.y - y) * (foot.y - y) > kind.Spacing * kind.Spacing;
                }
                if (isFree) return true;
            }
            place = center;
            return false;
        }

        // 보는 쪽과 그 자리 쪽 사이 각의 코사인
        private static float GetFacing(Vertex3f position, Vertex3f direction, Vertex3f target)
        {
            float dx = target.x - position.x;
            float dy = target.y - position.y;
            float length = (float)Math.Sqrt(dx * dx + dy * dy);
            return length > 0.01f ? (dx * direction.x + dy * direction.y) / length : 1.0f;
        }

        // 물체에서 동물의 몸까지의 거리 (m). 몸통은 앞뒤로 뻗은 막대로 본다.
        private static float GetGap(Animal animal, Vertex3f position)
        {
            Vertex3f foot = animal.Character.FootWorld;
            Vertex3f forward = animal.Character.Forward;
            CharacterKind body = animal.Kind.Body;
            float dx = position.x - foot.x;
            float dy = position.y - foot.y;
            float front = Math.Max(body.HalfLength, body.HeadOffset);
            float along = Math.Max(-body.HalfLength, Math.Min(front, dx * forward.x + dy * forward.y));
            float sideX = dx - forward.x * along;
            float sideY = dy - forward.y * along;
            float height = Math.Max(0.0f, Math.Max(foot.z - position.z, position.z - foot.z - Math.Max(body.Height, body.HeadTop)));
            return Math.Max(0.0f, (float)Math.Sqrt(sideX * sideX + sideY * sideY + height * height) - body.Radius);
        }
    }
}
