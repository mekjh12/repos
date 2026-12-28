using OpenGL;
using System;
using System.Collections.Generic;

namespace Characters
{
    /// <summary>
    /// # 시험 NPC 시스템 (TestNpcSystem)
    /// 캐릭터 관리자, 등급 전환, 서로 밀기를 눈으로 확인하려고 만든 임시 코드
    ///
    /// ## 한 일
    /// 1. `Spawn()` : 플레이어 둘레에 시험 NPC 를 세운다
    /// 2. `Update(duration)` : 이리저리 걷도록 `Motion.DesiredVelocity` 를 정한다 (`CharacterManager.Update` 보다 먼저)
    /// 3. `Clear()` : 시험 NPC 를 모두 지운다
    ///
    /// ---
    /// > 지형 높이는 델리게이트로 받는다 (Characters 는 Terrain 을 모른다)
    /// > HUD 문구와 캡슐 표시는 호스트가 맡는다 (이 클래스는 화면을 모른다)
    /// ! 플레이어가 없으면 `Spawn()` 은 아무것도 하지 않는다
    /// TODO: 진짜 AI 가 정해지면 이 파일과 `TestNpc.cs` 를 지운다
    /// </summary>
    public class TestNpcSystem
    {
        private const int TEST_NPC_COUNT = 10;              // 한 번에 세우는 수
        private const float TEST_NPC_SPREAD = 40.0f;        // 플레이어 둘레 몇 m 안에 흩어 세우는가
        private const float TEST_NPC_SPEED = 1.5f;          // 걷는 속도 (m/s)
        private const float TEST_NPC_RUN_SPEED = 4.0f;      // 달리는 속도 (m/s)
        private const float TEST_NPC_RUN_CHANCE = 0.15f;    // 방향을 정할 때 달리기로 하는 비율
        private const float TEST_NPC_TURN_TIME = 4.0f;      // 이 시간(초)마다 방향을 새로 정한다
        private const float TEST_NPC_HOME_RADIUS = 80.0f;   // 세운 자리에서 이 거리(m)보다 멀어지면 돌아온다

        private readonly CharacterManager _characters;                      // 캐릭터 관리자 (플레이어는 0번)
        private readonly CharacterKind _kind;                               // 시험 NPC 의 종류 (당나귀)
        private readonly Func<float, float, float?> _sampleHeight;          // 월드 x, y 의 지형 높이 (null = 아직 모른다)
        private readonly Random _random = new Random(7);                    // 방향과 자리를 정하는 난수
        private readonly List<TestNpc> _npcs = new List<TestNpc>();         // 시험 NPC 목록

        /// <summary>지금 세워 둔 시험 NPC 수</summary>
        public int Count => _npcs.Count;

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="characters">캐릭터 관리자</param>
        /// <param name="kind">시험 NPC 로 세울 종류</param>
        /// <param name="sampleHeight">월드 x, y 의 지형 높이를 돌려주는 함수. 아직 모르면 null 을 돌려준다</param>
        public TestNpcSystem(CharacterManager characters, CharacterKind kind, Func<float, float, float?> sampleHeight)
        {
            if (characters == null) throw new ArgumentNullException(nameof(characters));
            if (kind == null) throw new ArgumentNullException(nameof(kind));
            if (sampleHeight == null) throw new ArgumentNullException(nameof(sampleHeight));

            _characters = characters;
            _kind = kind;
            _sampleHeight = sampleHeight;
        }

        /// <summary>
        /// 플레이어 둘레에 시험 NPC 를 세운다. 빈 칸이 없으면 있는 만큼만.
        /// </summary>
        /// <returns>이번에 세운 수. 플레이어가 없으면 0</returns>
        public int Spawn()
        {
            if (_characters.Player == null) return 0;

            Vertex3f center = _characters.Player.FootWorld;
            int created = 0;

            for (int i = 0; i < TEST_NPC_COUNT; i++)
            {
                float x = center.x + ((float)_random.NextDouble() * 2.0f - 1.0f) * TEST_NPC_SPREAD;
                float y = center.y + ((float)_random.NextDouble() * 2.0f - 1.0f) * TEST_NPC_SPREAD;
                float? height = _sampleHeight(x, y);
                if (height == null) continue;

                Character npc = _characters.CreateNpc(_kind, "test" + _npcs.Count, new Vertex3f(x, y, height.Value));
                if (npc == null) break;   // 빈 칸이 없다

                _npcs.Add(new TestNpc { Character = npc, Home = npc.FootWorld, Timer = 0.0f, Direction = Vertex3f.Zero });
                created++;
            }

            return created;
        }

        /// <summary>
        /// 시험 NPC 를 모두 지운다. 플레이어와 처음 세운 당나귀는 남긴다.
        /// </summary>
        public void Clear()
        {
            for (int i = 0; i < _npcs.Count; i++) _characters.Remove(_npcs[i].Character);
            _npcs.Clear();
        }

        /// <summary>
        /// 시험 NPC 가 이리저리 걷도록 원하는 속도를 정한다. 세운 자리에서 멀어지면 돌아온다.
        /// </summary>
        /// <param name="duration">지난 시간 (초)</param>
        public void Update(float duration)
        {
            for (int i = 0; i < _npcs.Count; i++)
            {
                TestNpc t = _npcs[i];
                if (!t.Character.IsAlive) continue;

                t.Timer -= duration;
                Vertex3f foot = t.Character.FootWorld;

                float hx = t.Home.x - foot.x;
                float hy = t.Home.y - foot.y;
                bool tooFar = hx * hx + hy * hy > TEST_NPC_HOME_RADIUS * TEST_NPC_HOME_RADIUS;

                if (t.Timer <= 0.0f || tooFar)
                {
                    t.Timer = TEST_NPC_TURN_TIME * (0.5f + (float)_random.NextDouble());
                    t.Speed = _random.NextDouble() < TEST_NPC_RUN_CHANCE ? TEST_NPC_RUN_SPEED : TEST_NPC_SPEED;

                    if (tooFar)
                    {
                        float length = (float)Math.Sqrt(hx * hx + hy * hy);
                        t.Direction = new Vertex3f(hx / length, hy / length, 0.0f);
                    }
                    else if (_random.NextDouble() < 0.25)
                    {
                        t.Direction = Vertex3f.Zero;   // 가끔(4분의 1) 멈춰 선다
                    }
                    else
                    {
                        double angle = _random.NextDouble() * Math.PI * 2.0;
                        t.Direction = new Vertex3f((float)Math.Cos(angle), (float)Math.Sin(angle), 0.0f);
                    }
                }

                t.Character.Motion.DesiredVelocity = t.Direction * t.Speed;
            }
        }
    }
}