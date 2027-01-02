using Animate;
using AutoGenEnums;
using Characters;
using Common.Abstractions;
using Common.Theme;
using KoreaVillage;
using OpenGL;
using System;
using System.Collections.Generic;

namespace csgl3d
{
    // 마을 사람의 폼 쪽 연결. 누가 살고 무엇을 할지는 KoreaVillage.VillagerSystem 이 정하고, 여기서는 몸과 땅을 알려 준다
    // 메뉴(Tab)의 "마을 사람" 으로 숨길 수 있다
    public partial class FormTerrain2
    {
        private const string VILLAGER_WALK_MOTION = "Walk";             // 걷기 모션의 파일 이름
        private const float VILLAGER_WALK_MOTION_SPEED = 1.68f;         // 걷기 모션의 제 빠르기 (m/s). 모션 1초 동안 엉덩이가 간 거리
        private const float VILLAGER_TURN_RATE = 6.0f;                  // 가는 쪽으로 도는 빠르기
        private const float VILLAGER_YIELD_SPEED = 0.8f;                // 사람이 밀 때 비켜서는 빠르기 (m/s)
        private const float VILLAGER_WOMAN_HEIGHT = 1.65f;              // 여인의 키 (m)
        private const float VILLAGER_FAR_DISTANCE = 8.0f;               // 이보다 먼 사람은 가벼운 모양으로 그린다 (m)
        private const float VILLAGER_FAR_SHADOW_DISTANCE = 4.0f;        // 이보다 먼 사람의 그림자는 가벼운 모양으로 그린다 (m)
        private const float VILLAGER_FAR_MARGIN = 1.0f;                 // 경계에서 왔다 갔다 하지 않게 두는 여유 (m)

        private const bool VILLAGER_GATHER_TEST = false;                // 속도 시험: 마을 사람을 내 앞에 모은다 (false = 제 집 둘레)
        private const float VILLAGER_GATHER_AHEAD = 8.0f;               // 모으는 곳은 주인공에서 카메라가 보는 쪽으로 이만큼 앞 (m)

        private VillagerSystem _villagers;                  // 마을 사람 (null = 아직 만들지 않음)
        private bool _isVillagerVisible = true;             // 마을 사람을 보이는가
        private string _villagerWalk;                       // 남자의 걷기 모션 (null = 아직 준비하지 않음)
        private bool _isVillagerWomanFailed;                // 여인의 몸을 읽지 못했는가 (매번 다시 읽지 않게)
        private List<Model3d.TexturedModel> _villagerManFarBody;   // 남자의 가벼운 몸
        private readonly Dictionary<VillagerKind, CharacterKind> _villagerKinds = new Dictionary<VillagerKind, CharacterKind>();     // 종류마다의 캐릭터 종류

        /// <summary>마을 사람을 움직인다. UpdateActors 가 캐릭터 갱신보다 먼저 부른다.</summary>
        private void UpdateVillagers(float duration, Camera camera)
        {
            Character player = _characters?.Player;
            if (player == null || _structures == null || !_isVillagerVisible) return;
            if (_animals != null && !_isAnimalWayReady) return;     // 길을 읽는 중에는 기다린다

            if (_villagers == null)
            {
                _villagers = new VillagerSystem(_characters, new VillagerHomeList(_structures), new VillagerMind(), GetAnimalGround,
                    (x, y) => _terrainStreamer.SampleHeight(x, y), GetVillagerKind);
                _villagers.Spawned = DressVillager;
                _villagers.Gestured = GestureVillager;
            }

            _villagers.GatherPoint = VILLAGER_GATHER_TEST ? GetVillagerGatherPoint(player, camera) : (Vertex3f?)null;

            int before = _villagers.Villagers.Count;
            _villagers.Update(duration, player.FootWorld, _clock.Hour, IsVillagerInView);
            if (_villagers.Villagers.Count > before) ApplyCharacterBodyVisibility();

            Vertex3f wind = GetActorWind();
            foreach (Villager villager in _villagers.Villagers)
            {
                if (!(villager.Character.Model is Human human)) continue;

                human.ViewerPosition = camera.Position;
                human.Wind = wind;
            }
        }

        /// <summary>시험: 사람을 모으는 곳. 주인공에서 카메라가 보는 쪽으로 조금 앞이다.</summary>
        private static Vertex3f GetVillagerGatherPoint(Character player, Camera camera)
        {
            Vertex3f foot = player.FootWorld;
            float dx = camera.Forward.x, dy = camera.Forward.y;
            float length = (float)Math.Sqrt(dx * dx + dy * dy);
            if (length < 0.01f) return foot;

            return new Vertex3f(foot.x + dx / length * VILLAGER_GATHER_AHEAD, foot.y + dy / length * VILLAGER_GATHER_AHEAD, foot.z);
        }

        /// <summary>
        /// 멀리 있는 사람은 가벼운 모양으로 그리게 한다. 주인공은 언제나 원래 모양이다
        /// ! `PrepareRender` 가 그릴 캐릭터를 추린 뒤에 부른다
        /// </summary>
        private void UpdateActorDetail(Vertex3f eye)
        {
            for (int i = 0; i < _characters.VisibleCount; i++)
            {
                Character character = _characters.GetVisible(i);
                if (character.IsPlayer || !(character.Model is Human human)) continue;

                Vertex3f foot = character.FootWorld;
                float dx = foot.x - eye.x, dy = foot.y - eye.y, dz = foot.z - eye.z;
                float squared = dx * dx + dy * dy + dz * dz;
                float limit = VILLAGER_FAR_DISTANCE + (human.IsFar ? -VILLAGER_FAR_MARGIN : VILLAGER_FAR_MARGIN);
                human.IsFar = squared > limit * limit;
                human.IsShadowFar = squared > VILLAGER_FAR_SHADOW_DISTANCE * VILLAGER_FAR_SHADOW_DISTANCE;
            }
        }

        // 마을 사람의 몸짓을 몸에 얹는다.
        private static void GestureVillager(Villager villager, VillagerGesture gesture, float depth)
        {
            if (!(villager.Character.Model is Human human)) return;

            switch (gesture)
            {
                case VillagerGesture.Bow: human.StartGesture(BodyGestureKind.Bow, depth); break;
                case VillagerGesture.Talk: human.StartGesture(BodyGestureKind.Talk); break;
                case VillagerGesture.Listen: human.StartGesture(BodyGestureKind.Listen); break;
                default: human.StartGesture(BodyGestureKind.None); break;
            }
        }

        // 새로 나타난 사람의 얼굴을 갈고 옷을 물들인다. 같은 집의 사람은 언제나 같은 모습이다.
        private void DressVillager(Villager villager)
        {
            if (!(villager.Character.Model is Human human) || human.Outfit == null) return;

            string face = VillagerFace.Pick(villager.Home);
            Dictionary<string, Garment> garments = villager.Home.Kind.Body == VillagerBody.Woman ? _womanGarments : _garments;
            if (face != null && garments.TryGetValue(face, out Garment garment)) human.Outfit.Wear(garment);

            foreach (KeyValuePair<string, Vertex3f> dye in VillagerDye.Pick(villager.Home))
                human.Outfit.SetDye(dye.Key, dye.Value);
        }

        private bool IsVillagerInView(Vertex3f foot)
        {
            return IsSphereInView(_vp, new Vertex3f(foot.x, foot.y, foot.z + 0.9f), 1.0f);
        }

        /// <summary>마을 사람을 보이거나 숨긴다. (메뉴)</summary>
        private void ToggleVillagers()
        {
            _isVillagerVisible = !_isVillagerVisible;
            if (!_isVillagerVisible) _villagers?.Clear();
            _hudGroup.SetText("culled", $"마을 사람 {(_isVillagerVisible ? "ON" : "OFF")}");
        }

        /// <summary>종류의 캐릭터 종류를 돌려준다. 몸을 처음 쓸 때 읽는다 (GL 컨텍스트 필요).</summary>
        /// <returns>몸을 읽을 수 없으면 null</returns>
        private CharacterKind GetVillagerKind(VillagerKind villager)
        {
            if (_villagerKinds.TryGetValue(villager, out CharacterKind kind)) return kind;

            kind = villager.Body == VillagerBody.Woman ? CreateVillagerWoman(villager) : CreateVillagerMan(villager);
            if (kind != null) _villagerKinds.Add(villager, kind);
            return kind;
        }

        // 남자는 주인공의 몸, 모션, 옷을 함께 쓴다.
        private CharacterKind CreateVillagerMan(VillagerKind villager)
        {
            ActorModel actor = _theme.GetActor(ThemeProfile.PLAYER);
            if (_human == null || actor == null || !(_human.AniRig is PrimateRig rig)) return null;

            if (_villagerWalk == null) _villagerWalk = PrepareVillagerWalk(rig, actor);

            if (_villagerManFarBody == null) _villagerManFarBody = Garment.LoadFarModels(actor.FilePath, actor.HipBone);

            CharacterKind kind = CreateVillagerBodyKind(villager, ACTOR_HEIGHT, _villagerWalk);
            kind.ModelFactory = name =>
            {
                Human human = new Human(name, rig) { Outfit = new Outfit(rig.TexturedModels, _villagerManFarBody), IsCrowd = true };
                foreach (string key in villager.Wears)
                    if (_garments.TryGetValue(key, out Garment garment)) human.Outfit.Wear(garment);
                return human;
            };
            return kind;
        }

        // 여인은 제자리에 세우는 여인의 몸과 옷을 함께 쓴다 (FormTerrain2.Woman.cs).
        private CharacterKind CreateVillagerWoman(VillagerKind villager)
        {
            if (_isVillagerWomanFailed) return null;
            if (!LoadWoman())
            {
                _isVillagerWomanFailed = true;
                return null;
            }

            string walk = _womanRig.GetMotion(VILLAGER_WALK_MOTION) != null ? VILLAGER_WALK_MOTION : _womanKind.WalkMotion;
            CharacterKind kind = CreateVillagerBodyKind(villager, VILLAGER_WOMAN_HEIGHT, walk);
            kind.ModelFactory = name =>
            {
                Human woman = CreateWoman(name);
                woman.IsCrowd = true;
                return woman;
            };
            return kind;
        }

        private static CharacterKind CreateVillagerBodyKind(VillagerKind villager, float height, string walk)
        {
            string idle = HumanActions.GetActionName(HUMAN_ACTION.BREATHING_IDLE);
            return new CharacterKind
            {
                Name = villager.Key,
                Radius = ACTOR_COLLISION_RADIUS,
                Height = height,
                MoveThreshold = ACTOR_MOVE_THRESHOLD,
                StopDelay = ACTOR_STOP_DELAY,
                TurnRate = VILLAGER_TURN_RATE,
                YieldSpeed = VILLAGER_YIELD_SPEED,
                WalkMotionSpeed = walk == VILLAGER_WALK_MOTION ? VILLAGER_WALK_MOTION_SPEED : 0.0f,
                IdleMotion = idle,
                WalkMotion = walk,
                RunMotion = walk
            };
        }

        /// <summary>걷기 모션을 제자리 모션으로 고친다. 파일이 없으면 달리기 모션을 쓴다.</summary>
        /// <returns>걸을 때 쓸 모션 이름</returns>
        private static string PrepareVillagerWalk(PrimateRig rig, ActorModel actor)
        {
            Motion walk = rig.GetMotion(VILLAGER_WALK_MOTION) as Motion;
            if (walk == null) return HumanActions.GetActionName(HUMAN_ACTION.SLOW_RUN);

            MotionShaper.MakeInPlace(rig, walk, actor.HipBone);
            return VILLAGER_WALK_MOTION;
        }
    }
}
