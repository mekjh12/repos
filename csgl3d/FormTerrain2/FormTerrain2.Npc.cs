using Characters;
using OpenGL;
using Physics;
using System;

namespace csgl3d
{
    // 동물의 폼 쪽 연결. 무엇을 할지는 Characters.AnimalSystem 이 정하고, 여기서는 땅의 종류와 날아가는 물체를 알려 준다.
    // 메뉴(Tab)의 단추: 말 세우기 = 캐릭터 둘레에 10마리, 말 지우기 = 세운 말을 모두 지운다 (처음부터 있던 한 마리는 남는다)
    public partial class FormTerrain2
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const int ANIMAL_SPAWN_COUNT = 10;               // 한 번에 세우는 말의 수
        private const float ANIMAL_CROP_MARGIN = 0.6f;           // 논밭의 둘레에서 이만큼 떨어져 다닌다 (m)
        private const float ANIMAL_STEEP_SLOPE = 0.55f;          // 이보다 가파른 비탈로는 가지 않는다 (1 m 갈 때 바뀌는 높이. 약 29도)
        private const float ANIMAL_SLOPE_REACH = 1.0f;           // 비탈을 재는 거리 (m)
        private const float ANIMAL_DRY_DEPTH = 0.12f;            // 이보다 얕은 물은 맨땅으로 본다 (m)
        private const float ANIMAL_WADE_DEPTH = 0.5f;            // 이보다 깊은 물에는 들어가지 않는다 (m)
        private const float ANIMAL_FLOOR_HEIGHT = 0.25f;         // 땅보다 이만큼 높은 바닥(마루, 다리)으로는 가지 않는다 (m)
        private const float ANIMAL_FEAR_THROW_SPEED = 4.0f;      // 이보다 빨리 날아가는 물체를 무서워한다 (m/s)
        private const float ANIMAL_FEAR_THROW_DISTANCE = 1.5f;   // 물체가 몸에서 이 안으로 지나가면 놀란다 (m)
        private const float ANIMAL_NIGHT_BEGIN = 19.5f;          // 밤이 시작하는 시각
        private const float ANIMAL_NIGHT_END = 5.5f;             // 밤이 끝나는 시각

        /// <summary>캐릭터 둘레에 말을 세운다. 시스템이나 플레이어가 없으면 아무것도 하지 않는다.</summary>
        private void SpawnAnimals()
        {
            if (_animals == null || _characters?.Player == null) return;

            int created = _animals.Spawn(_donkeyAnimal, ANIMAL_SPAWN_COUNT);
            ApplyCharacterBodyVisibility();
            _hudGroup.SetText("culled", created > 0 ? $"말 {created}마리 세움 (전체 {_animals.Count}마리)" : "말: 세울 만한 땅이 없음 (물, 논밭, 비탈, 집은 피한다)");
        }

        /// <summary>세운 말을 모두 지운다. 처음부터 있던 한 마리는 남긴다.</summary>
        private void ClearAnimals()
        {
            if (_animals == null) return;

            _animals.ClearSpawned();
            _hudGroup.SetText("culled", $"세운 말을 지움 (남은 말 {_animals.Count}마리)");
        }

        /// <summary>동물이 할 짓과 원하는 속도를 정한다. UpdateActors 가 캐릭터 갱신보다 먼저 부른다.</summary>
        private void UpdateAnimals(float duration)
        {
            if (_animals == null) return;

            _animals.IsNight = _clock.Hour >= ANIMAL_NIGHT_BEGIN || _clock.Hour < ANIMAL_NIGHT_END;
            FrightenAnimals();
            _animals.Update(duration);
        }

        /// <summary>빨리 날아가는 물체를 동물에게 알린다.</summary>
        private void FrightenAnimals()
        {
            for (int i = 0; i < _physicsEngine.Area.RigidBodySlotCount; i++)
            {
                RigidBody body = _physicsEngine.Area.GetRigidBodyAt(i);
                if (body == null || body.BodyType != BodyType.Dynamic) continue;

                Vertex3f velocity = body.Velocity;
                if (velocity.x * velocity.x + velocity.y * velocity.y + velocity.z * velocity.z < ANIMAL_FEAR_THROW_SPEED * ANIMAL_FEAR_THROW_SPEED) continue;

                _animals.Frighten(_physicsEngine.Area.ToWorld(body.Position), velocity, BALL_RADIUS, ANIMAL_FEAR_THROW_DISTANCE);
            }
        }

        /// <summary>
        /// 동물이 다닐 땅의 종류. 싼 것부터 살핀다
        /// 1. 논밭
        /// 2. 땅의 높이와 물의 깊이
        /// 3. 비탈
        /// 4. 집의 바닥과 다리, 나무와 벽
        /// </summary>
        private AnimalGround GetAnimalGround(float x, float y, float radius)
        {
            if (_farms != null && _farms.FindPlot(x, y, ANIMAL_CROP_MARGIN) != null) return AnimalGround.Crop;

            float? height = _terrainStreamer.SampleHeight(x, y);
            if (!height.HasValue) return AnimalGround.Unknown;

            float depth = (GetCharacterWater(x, y) ?? float.MinValue) - height.Value;
            if (depth > ANIMAL_WADE_DEPTH) return AnimalGround.Deep;

            float slopeX = (_terrainStreamer.SampleHeight(x + ANIMAL_SLOPE_REACH, y) ?? height.Value) - (_terrainStreamer.SampleHeight(x - ANIMAL_SLOPE_REACH, y) ?? height.Value);
            float slopeY = (_terrainStreamer.SampleHeight(x, y + ANIMAL_SLOPE_REACH) ?? height.Value) - (_terrainStreamer.SampleHeight(x, y - ANIMAL_SLOPE_REACH) ?? height.Value);
            float limit = ANIMAL_STEEP_SLOPE * 2.0f * ANIMAL_SLOPE_REACH;
            if (slopeX * slopeX + slopeY * slopeY > limit * limit) return AnimalGround.Steep;

            float? floor = SampleCharacterGround(x, y, height.Value);
            if (floor.HasValue && floor.Value > height.Value + ANIMAL_FLOOR_HEIGHT) return AnimalGround.Solid;
            if (ResolveCharacterObstacles(x, y, height.Value, _donkeyKind.Height, radius, out _, out _)) return AnimalGround.Solid;
            return depth > ANIMAL_DRY_DEPTH ? AnimalGround.Shallow : AnimalGround.Open;
        }
    }
}
