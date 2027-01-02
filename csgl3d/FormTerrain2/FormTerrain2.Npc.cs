using Characters;
using Common;
using Common.Abstractions;
using KoreaVillage;
using OpenGL;
using Physics;
using Structures;
using System;
using System.Collections.Generic;

namespace csgl3d
{
    // 동물의 폼 쪽 연결. 무엇을 할지는 Characters.AnimalSystem 이 정하고, 여기서는 땅의 종류와 날아가는 물체를 알려 준다.
    // 메뉴(Tab)의 단추: 말 세우기 = 캐릭터 둘레에 10마리, 말 지우기 = 세운 말을 모두 지운다 (처음부터 있던 한 마리는 남는다)
    // 마을의 가축: 살림집 네다섯 채에 한 마리씩, 집 곁의 빈 땅에 말뚝을 박고 매어 둔다. 자리는 집에서 저절로 정해지므로 저장하지 않는다
    //   집이나 마을을 지우면 함께 사라진다. 메뉴의 "마을 가축" 으로 숨길 수 있다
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
        private const float ANIMAL_BARE_SOIL = 0.5f;             // 흙이 이만큼 드러난 곳은 풀이 없는 흙바닥으로 본다 (0 ~ 1)
        private const float WAY_READ_RADIUS = 300.0f;            // 길까지의 거리를 읽어 두는 범위 (m)
        private const float WAY_KEEP_DISTANCE = 900.0f;          // 이만큼 옮겨 가면 읽어 둔 길을 버리고 새로 읽는다 (m)
        private const float LIVESTOCK_REACH = 2.8f;              // 말뚝에서 가축의 몸 가운데가 벗어날 수 있는 거리 (m)
        private const float LIVESTOCK_CLEARANCE = 4.0f;          // 말뚝 둘레에 비어 있어야 하는 반지름 (m)
        private const float LIVESTOCK_BODY_RADIUS = 0.5f;        // 자리를 살필 때 쓰는 몸의 반지름 (m)
        private const float LIVESTOCK_WAY_GAP = 0.8f;            // 말뚝 둘레가 길의 가장자리에서 떨어지는 거리 (m)
        private const float LIVESTOCK_FIND_DISTANCE = 230.0f;    // 이 거리 안의 집만 자리를 찾는다 (m). 나타나는 거리(170 m)보다 멀다
        private const float TETHER_LENGTH = 4.4f;                // 줄의 길이 (m)
        private const float TETHER_DRAW_DISTANCE = 70.0f;        // 말뚝과 줄을 그리는 거리 (m)

        // ── 멤버변수 ─────────────────────────────────────────────────
        private VillageGround _animalWays;                       // 길까지의 거리
        private Vertex3f _animalWayCenter;                       // 길을 읽기 시작한 자리
        private bool _isAnimalWayReady;                          // 둘레의 길을 다 읽었는가
        private LivestockFinder _livestockFinder;                // 가축을 매어 둘 자리 찾기
        private LivestockSystem _livestock;                      // 매어 둔 가축 (null = 엔진이 아직 없거나 당나귀 리그가 없음). EnsureEngine 이 만든다
        private TetherRenderer _tetherRenderer;                  // 말뚝과 줄 그리기
        private bool _isLivestockVisible = true;                 // 마을의 가축을 보이는가
        private readonly List<LivestockSpot> _livestockSpots = new List<LivestockSpot>();      // 지금 있는 자리 (재사용)
        private readonly List<TetherLine> _tetherLines = new List<TetherLine>();               // 그릴 줄 (재사용)

        /// <summary>동물이 보는 길과, 마을의 가축을 준비한다. 구조물을 만든 뒤에 부른다. (GL 컨텍스트 필요)</summary>
        private void InitLivestock()
        {
            _animalWays = new VillageGround(_terrainStreamer, _structureStreamer.IsLoaded);
            _livestockFinder = new LivestockFinder(_structures, IsLivestockGround, LIVESTOCK_CLEARANCE);
            _tetherRenderer = new TetherRenderer(StrRes.PROJECT_PATH);
            _packPlaces = new PackPlaceFinder(_structures);
        }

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
            PrepareAnimalWays();
            UpdateLivestock(duration);
            FrightenAnimals();
            _animals.Boats = _boats;
            _animals.Update(duration);
        }

        /// <summary>둘레의 길을 읽어 둔다. 멀리 옮겨 갔으면 읽어 둔 것을 버린다 (1 km 네모마다 2 MB).</summary>
        private void PrepareAnimalWays()
        {
            _isAnimalWayReady = false;
            if (_animalWays == null || _characters.Player == null) return;

            Vertex3f center = _characters.Player.FootWorld;
            float dx = center.x - _animalWayCenter.x, dy = center.y - _animalWayCenter.y;
            if (dx * dx + dy * dy > WAY_KEEP_DISTANCE * WAY_KEEP_DISTANCE)
            {
                _animalWays.Release();
                _animalWayCenter = center;
            }
            _isAnimalWayReady = _animalWays.Prepare(center.x, center.y, WAY_READ_RADIUS);
        }

        /// <summary>둘레의 집에서 가축을 둘 자리를 찾고, 가까운 자리에 가축을 나타나게 한다.</summary>
        private void UpdateLivestock(float duration)
        {
            if (_livestock == null || _livestockFinder == null || _characters.Player == null || !_isLivestockVisible) return;

            Vertex3f center = _characters.Player.FootWorld;
            if (_isAnimalWayReady && IsLivestockAreaLoaded(center)) _livestockFinder.Update(center.x, center.y, LIVESTOCK_FIND_DISTANCE);

            _livestockSpots.Clear();
            for (int i = 0; i < _livestockFinder.Places.Count; i++)
            {
                LivestockFinder.Place place = _livestockFinder.Places[i];
                float? height = _terrainStreamer.SampleHeight(place.X, place.Y);
                if (height.HasValue) _livestockSpots.Add(new LivestockSpot { Key = place.Key, Stake = new Vertex3f(place.X, place.Y, height.Value) });
            }
            _livestock.Update(duration, _livestockSpots, center);
        }

        /// <summary>자리를 찾는 범위의 구조물을 모두 읽었는가. 덜 읽었을 때 찾으면 이웃 존의 집과 겹칠 수 있다.</summary>
        private bool IsLivestockAreaLoaded(Vertex3f center)
        {
            const float SIZE = Constants.TERRAIN_ZONE_SIZE;
            float reach = LIVESTOCK_FIND_DISTANCE + 40.0f;
            for (int y = (int)Math.Floor((center.y - reach) / SIZE); y <= (int)Math.Floor((center.y + reach) / SIZE); y++)
                for (int x = (int)Math.Floor((center.x - reach) / SIZE); x <= (int)Math.Floor((center.x + reach) / SIZE); x++)
                    if (!_structureStreamer.IsLoaded(x, y)) return false;
            return true;
        }

        /// <summary>가축을 매어 둘 수 있는 땅인가. 물, 논밭, 비탈, 집, 나무, 길을 피한다.</summary>
        private bool IsLivestockGround(float x, float y)
        {
            if (_animalWays.GetWayDistance(x, y) < LIVESTOCK_WAY_GAP) return false;

            AnimalGround ground = GetAnimalGround(x, y, LIVESTOCK_BODY_RADIUS);
            return ground == AnimalGround.Open || ground == AnimalGround.Bare;
        }

        /// <summary>마을의 가축을 보이거나 숨긴다. (메뉴)</summary>
        private void ToggleLivestock()
        {
            _isLivestockVisible = !_isLivestockVisible;
            if (!_isLivestockVisible) _livestock?.Clear();
            _hudGroup.SetText("culled", $"마을 가축 {(_isLivestockVisible ? "ON" : "OFF")}");
        }

        /// <summary>이번 프레임에 그릴 말뚝과 줄, 말 등의 짐을 모아 GPU 에 올린다. 말의 자세와 카메라가 정해진 뒤, 섀도맵을 그리기 전에 부른다.</summary>
        /// <param name="eye">카메라 자리 (월드)</param>
        private void PrepareTethers(Vertex3f eye)
        {
            if (_tetherRenderer == null) return;

            _tetherRenderer.Begin(eye);
            if (_livestock != null)
            {
                _livestock.CollectLines(_tetherLines, eye, TETHER_DRAW_DISTANCE);
                for (int i = 0; i < _tetherLines.Count; i++)
                {
                    TetherLine line = _tetherLines[i];
                    _tetherRenderer.AddStake(line.Stake);
                    if (line.HasRope) _tetherRenderer.AddRope(line.Stake, line.Halter, line.GroundZ, TETHER_LENGTH);
                }
                AddHalterRope();     // FormTerrain2.Halter.cs
                AddPackLoads();
            }
            _tetherRenderer.End();
        }

        /// <summary>말뚝과 줄, 말 등의 짐을 G-버퍼에 그린다. `RenderStructures` 가 구조물과 같은 클립을 넘긴다.</summary>
        /// <param name="viewProj">카메라의 자리를 뺀 뷰-투영 행렬</param>
        /// <param name="eye">카메라 자리 (월드)</param>
        private void RenderTethers(Matrix4x4f viewProj, Vertex3f eye)
        {
            _tetherRenderer?.Render(viewProj, eye, _structureRenderer);
        }

        private void DisposeLivestock()
        {
            _tetherRenderer?.Dispose();
            _tetherRenderer = null;
            _crowdRenderer?.Dispose();
            _crowdRenderer = null;
            _livestockFinder = null;
            _animalWays = null;
            _packPlaces = null;
            _ledAnimal = null;
            _nearAnimal = null;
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
        /// 5. 길과 마당의 흙바닥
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
            if (floor.HasValue && floor.Value > height.Value + ANIMAL_FLOOR_HEIGHT) return _structures.IsInBuilding(x, y) ? AnimalGround.Floor : AnimalGround.Solid;
            if (ResolveCharacterObstacles(x, y, height.Value, _donkeyKind.Height, radius, out _, out _)) return AnimalGround.Solid;
            if (depth > ANIMAL_DRY_DEPTH) return AnimalGround.Shallow;

            bool isBare = (_animalWays != null && _animalWays.GetWayDistance(x, y) < 0.0f) || (_structureGroundCover != null && _structureGroundCover.GetSoil(x, y) > ANIMAL_BARE_SOIL);
            return isBare ? AnimalGround.Bare : AnimalGround.Open;
        }
    }
}
