using Characters;
using OpenGL;
using System;
using System.Collections.Generic;

namespace csgl3d
{
	// 시험용 NPC. 캐릭터 관리자, 등급 전환, 서로 밀기를 눈으로 확인하려고 만든 임시 코드이다.
	// 진짜 AI 가 정해지면 이 파일은 지운다. (키: Z = 10마리 세우기, G = 모두 지우기)
	public partial class FormTerrain2
	{
		private const int TEST_NPC_COUNT = 10;              // 한 번에 세우는 수
		private const float TEST_NPC_SPREAD = 40.0f;        // 플레이어 둘레 몇 m 안에 흩어 세우는가
		private const float TEST_NPC_SPEED = 1.5f;          // 걷는 속도 (m/s)
		private const float TEST_NPC_TURN_TIME = 4.0f;      // 이 시간(초)마다 방향을 새로 정한다
		private const float TEST_NPC_HOME_RADIUS = 80.0f;   // 세운 자리에서 이 거리(m)보다 멀어지면 돌아온다

		private readonly Random _testNpcRandom = new Random(7);                   // 방향과 자리를 정하는 난수
		private readonly List<TestNpc> _testNpcs = new List<TestNpc>();           // 시험 NPC 목록

		// 시험 NPC 하나의 임시 두뇌 상태
		private class TestNpc
		{
			public Character Character;     // 캐릭터
			public Vertex3f Home;           // 세운 자리 (월드)
			public float Timer;             // 방향을 바꾸기까지 남은 시간 (초)
			public Vertex3f Direction;      // 지금 가는 방향 (수평 단위 벡터)
		}

		/// <summary>플레이어 둘레에 시험 NPC 를 세운다. 빈 칸이 없으면 있는 만큼만.</summary>
		private void SpawnTestNpcs()
		{
			if (_characters == null || _characters.Player == null || _donkeyRig == null) return;

			Vertex3f center = _characters.Player.FootWorld;
			int created = 0;

			for (int i = 0; i < TEST_NPC_COUNT; i++)
			{
				float x = center.x + ((float)_testNpcRandom.NextDouble() * 2.0f - 1.0f) * TEST_NPC_SPREAD;
				float y = center.y + ((float)_testNpcRandom.NextDouble() * 2.0f - 1.0f) * TEST_NPC_SPREAD;
				float? height = _terrainStreamer.SampleHeight(x, y);
				if (height == null) continue;

				Character npc = _characters.CreateNpc(_donkeyKind, "test" + _testNpcs.Count, new Vertex3f(x, y, height.Value));
				if (npc == null) break;   // 빈 칸이 없다

				_testNpcs.Add(new TestNpc { Character = npc, Home = npc.FootWorld, Timer = 0.0f, Direction = Vertex3f.Zero });
				created++;
			}

			ApplyCharacterBodyVisibility();
			_hudGroup.SetText("culled", $"시험 NPC {created}마리 세움 (전체 {_characters.Count}명)");
		}

		/// <summary>시험 NPC 를 모두 지운다. 플레이어와 처음 세운 당나귀는 남긴다.</summary>
		private void ClearTestNpcs()
		{
			if (_characters == null) return;

			for (int i = 0; i < _testNpcs.Count; i++) _characters.Remove(_testNpcs[i].Character);
			_testNpcs.Clear();
			_hudGroup.SetText("culled", $"시험 NPC 삭제 (전체 {_characters.Count}명)");
		}

		/// <summary>시험 NPC 가 이리저리 걷도록 원하는 속도를 정한다. 세운 자리에서 멀어지면 돌아온다.</summary>
		private void UpdateTestNpcs(float duration)
		{
			for (int i = 0; i < _testNpcs.Count; i++)
			{
				TestNpc t = _testNpcs[i];
				if (!t.Character.IsAlive) continue;

				t.Timer -= duration;
				Vertex3f foot = t.Character.FootWorld;

				float hx = t.Home.x - foot.x;
				float hy = t.Home.y - foot.y;
				bool tooFar = hx * hx + hy * hy > TEST_NPC_HOME_RADIUS * TEST_NPC_HOME_RADIUS;

				if (t.Timer <= 0.0f || tooFar)
				{
					t.Timer = TEST_NPC_TURN_TIME * (0.5f + (float)_testNpcRandom.NextDouble());

					if (tooFar)
					{
						float length = (float)Math.Sqrt(hx * hx + hy * hy);
						t.Direction = new Vertex3f(hx / length, hy / length, 0.0f);
					}
					else
					{
						// 가끔(4분의 1) 멈춰 선다
						if (_testNpcRandom.NextDouble() < 0.25) t.Direction = Vertex3f.Zero;
						else
						{
							double angle = _testNpcRandom.NextDouble() * Math.PI * 2.0;
							t.Direction = new Vertex3f((float)Math.Cos(angle), (float)Math.Sin(angle), 0.0f);
						}
					}
				}

				t.Character.Motion.DesiredVelocity = t.Direction * TEST_NPC_SPEED;
			}
		}
	}
}