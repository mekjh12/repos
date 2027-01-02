using Animate;
using AutoGenEnums;
using Characters;
using Common.Abstractions;
using Common.Theme;
using OpenGL;
using System;
using System.Collections.Generic;
using System.IO;

namespace csgl3d
{
    // 여인 세우기. 몸과 옷은 테마의 woman 이 정한다 (theme.json, Actors/actors.json)
    // 모델은 처음 세울 때 한 번만 읽고 모두가 함께 쓴다. 포즈와 치마의 흔들림은 사람마다 따로이다
    // 여기서 세우는 여인은 제자리에 서 있기만 한다. 돌아다니는 사람은 마을 사람이다 (FormTerrain2.Villager.cs)
    public partial class FormTerrain2
    {
        private const int WOMAN_MAX = 12;                       // 세울 수 있는 가장 많은 수
        private const int WOMAN_ROW = 4;                        // 한 줄에 서는 수
        private const float WOMAN_DISTANCE = 2.2f;              // 첫 줄이 캐릭터에서 떨어지는 거리 (m)
        private const float WOMAN_GAP = 1.1f;                   // 옆 사람, 뒷줄과의 간격 (m)

        /// <summary>메뉴에서 누른 것. 모델을 읽고 캐릭터를 만드는 일은 UpdateActors 에서 한다</summary>
        private enum WomanRequest
        {
            None,
            Spawn,
            Clear
        }

        private readonly List<Character> _women = new List<Character>();    // 세운 여인
        private ActorModel _womanActor;                         // 여인의 몸 (null = 아직 읽지 않음)
        private PrimateRig _womanRig;                           // 여인의 리그. 모두가 함께 쓴다
        private Dictionary<string, Garment> _womanGarments;     // 여인의 옷. 모두가 함께 쓴다
        private List<Model3d.TexturedModel> _womanFarBody;      // 여인의 가벼운 몸
        private CharacterKind _womanKind;                       // 여인의 종류
        private WomanRequest _womanRequest;                     // 메뉴에서 누른 것

        private void RequestWoman() => _womanRequest = WomanRequest.Spawn;

        private void RequestClearWomen() => _womanRequest = WomanRequest.Clear;

        /// <summary>메뉴에서 누른 것을 처리하고, 세운 여인의 눈과 치마에 카메라와 바람을 알린다. UpdateActors 가 부른다.</summary>
        private void UpdateWomen(Camera camera)
        {
            WomanRequest request = _womanRequest;
            _womanRequest = WomanRequest.None;
            if (request == WomanRequest.Spawn) SpawnWoman();
            if (request == WomanRequest.Clear) ClearWomen();

            foreach (Character woman in _women)
            {
                Human human = (Human)woman.Model;
                human.ViewerPosition = camera.Position;
                human.Wind = GetActorWind();
            }
        }

        /// <summary>캐릭터 앞에 여인 한 명을 세운다. 캐릭터를 마주 본다.</summary>
        private void SpawnWoman()
        {
            Character player = _characters?.Player;
            if (player == null) return;

            if (_women.Count >= WOMAN_MAX)
            {
                _hudGroup.SetText("culled", $"여인은 {WOMAN_MAX}명까지 세움");
                return;
            }
            if (!LoadWoman()) return;

            // 앞으로 여러 줄. 줄마다 가운데부터 좌우로 선다
            int column = _women.Count % WOMAN_ROW;
            float side = (column + 1) / 2 * (column % 2 == 0 ? -WOMAN_GAP : WOMAN_GAP);
            float ahead = WOMAN_DISTANCE + _women.Count / WOMAN_ROW * WOMAN_GAP;
            Vertex3f forward = player.Forward;
            Vertex3f foot = player.FootWorld;
            float x = foot.x + forward.x * ahead + forward.y * side;
            float y = foot.y + forward.y * ahead - forward.x * side;
            float z = Math.Max(foot.z, _terrainStreamer.SampleHeight(x, y) ?? foot.z);

            Character woman = _characters.CreateNpc(_womanKind, _womanActor.Key + _women.Count, new Vertex3f(x, y, z));
            if (woman == null) return;

            woman.SetForward(new Vertex3f(foot.x - x, foot.y - y, 0.0f));
            _women.Add(woman);
            ApplyCharacterBodyVisibility();
            _hudGroup.SetText("culled", $"{_womanActor.Title} {_women.Count}명");
        }

        /// <summary>세운 여인을 모두 지운다.</summary>
        private void ClearWomen()
        {
            foreach (Character woman in _women) _characters?.Remove(woman);
            _women.Clear();
            _hudGroup.SetText("culled", "여인을 모두 보냄");
        }

        /// <summary>여인의 몸, 모션, 옷을 읽는다. 이미 읽었으면 아무것도 하지 않는다. (GL 컨텍스트 필요)</summary>
        /// <returns>세울 수 있으면 true</returns>
        private bool LoadWoman()
        {
            if (_womanKind != null) return true;

            ActorModel actor = _theme.GetActor(ThemeProfile.WOMAN);
            string idle = HumanActions.GetActionName(HUMAN_ACTION.BREATHING_IDLE);
            string walk = HumanActions.GetActionName(HUMAN_ACTION.SLOW_RUN);
            if (actor == null || !File.Exists(actor.FilePath) || !Directory.Exists(actor.MotionFolder))
            {
                _hudGroup.SetText("culled", "이 지역의 테마에 여인이 없음");
                return false;
            }

            PrimateRig rig = new PrimateRig(actor.FilePath, actor.HipBone, isLoadAnimation: false);
            MixamoRotMotionStorage storage = new MixamoRotMotionStorage();
            foreach (string name in new[] { idle, walk, VILLAGER_WALK_MOTION, "Idle", "Standing Idle" })     // 뒤의 셋은 마을 사람이 쓴다
            {
                string file = Path.Combine(actor.MotionFolder, name + ".dae");
                if (File.Exists(file)) storage.AddMotion(MotionLoader.LoadMixamoMotion(rig, file));
                else Console.WriteLine($"[경고] 여인의 모션 누락: {file}");
            }
            storage.TransferRetargetMotions(targetAniRig: rig, sourceAniRig: rig);
            PrepareVillagerWalk(rig, actor);

            _womanActor = actor;
            _womanRig = rig;
            _womanGarments = LoadGarments(actor, rig);
            _womanFarBody = Garment.LoadFarModels(actor.FilePath, actor.HipBone);
            _womanKind = new CharacterKind
            {
                Name = actor.Key,
                Radius = ACTOR_COLLISION_RADIUS,
                Height = ACTOR_HEIGHT,
                MoveThreshold = ACTOR_MOVE_THRESHOLD,
                StopDelay = ACTOR_STOP_DELAY,
                TurnRate = ACTOR_TURN_RATE,
                IdleMotion = idle,
                WalkMotion = walk,
                RunMotion = walk,
                ModelFactory = CreateWoman
            };
            return true;
        }

        private Human CreateWoman(string name)
        {
            Human woman = new Human(name, _womanRig);
            Dress(woman, _womanActor, _womanRig, _womanGarments, _womanFarBody);
            return woman;
        }
    }
}
