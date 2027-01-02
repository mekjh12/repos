using Animate;
using Characters;
using AutoGenEnums;
using Common;
using Common.Abstractions;
using Common.Theme;
using KoreaVillage;
using OpenGL;
using System.IO;
using Terrain.Plant;
using Terrain.Streamer;
using System.Windows.Forms;

namespace csgl3d
{
    // 캐릭터 애니메이션 부분. 캐릭터는 카메라 피봇을 따라 움직인다. 키(숫자패드): 1=BindPose 확인 켜기/끄기, 2=발밑 좌표축 켜기/끄기
    public partial class FormTerrain2
    {
        private const string ACTOR_FALL_MOTION = "Falling"; // 떨어지기 모션 (모션 폴더의 파일 이름). 파일이 없으면 하던 모션을 그대로 잇는다
        private const string ACTOR_ROLL_MOTION = "Rolling"; // 구르기 모션 (한 번 재생에 앞으로 한 바퀴). 파일이 없으면 하던 모션을 그대로 잇는다
        private const string ACTOR_JUMP_MOTION = "Jump"; // 점프 모션 (제자리, 공중에 있는 동안의 자세만). 파일이 없으면 하던 모션을 그대로 잇는다
        private const float ACTOR_JUMP_HEIGHT = 1.1f; // 뛰어오르는 높이 (m)
        private const Keys ACTOR_JUMP_KEY = Keys.Space; // 점프 키
        private const float ACTOR_CAMERA_HEIGHT = 1.2f; // 발에서 카메라 피봇까지의 높이 (m)
        private const float ACTOR_MOVE_THRESHOLD = 0.1f; // 이 속도(m/s)보다 빠르면 이동 중
        private const float ACTOR_STOP_DELAY = 0.15f; // 멈춘 뒤 대기 동작으로 바꾸기까지의 시간 (초)
        private const float ACTOR_TURN_RATE = 12f; // 이동 방향으로 도는 빠르기
        private const float ACTOR_WAIST = 0.65f; // 물살을 일으키는 몸의 굵기 (충돌 반지름에 대한 비율)
        private const float ACTOR_TRAMPLE_REACH = 0.75f; // 캐릭터의 몸 둘레에서 들풀을 눕히는 거리 (m)
        private const float ACTOR_SHADOW_MARGIN = 0.5f; // 그림자를 거를 때 몸 둘레에 두는 여유 (m). 팔, 옷자락, 손에 든 것
        private const int ACTOR_SHADOW_CASCADE_COUNT = 2; // 캐릭터 그림자를 그리는 캐스케이드 수
        private const float ACTOR_AXIS_LENGTH = 2.0f; // 발밑 좌표축 길이 (m)
        private const float ACTOR_AXIS_WIDTH = 3.0f; // 발밑 좌표축 선 두께 (픽셀)
        private const float ACTOR_COLLISION_RADIUS = 0.3f; // 나무와 부딪히는 캐릭터 반지름 (m)
        private const float ACTOR_HEIGHT = 1.8f; // 나무 충돌에 쓰는 캐릭터 키 (m)
        private const float ACTOR_DONKEY_RADIUS = 0.32f; // 당나귀 몸통의 반지름 (m)
        private const float ACTOR_DONKEY_HEIGHT = 1.5f; // 당나귀 등의 높이 (m)
        private const float ACTOR_DONKEY_HALF_LENGTH = 0.55f; // 당나귀 몸통이 가운데에서 앞뒤로 뻗은 길이 (m, 반지름은 뺀 값)
        private const float ACTOR_DONKEY_HEAD_OFFSET = 1.25f; // 몸 가운데에서 머리 가운데까지의 거리 (m)
        private const float ACTOR_DONKEY_HEAD_RADIUS = 0.30f; // 머리와 목의 반지름 (m)
        private const float ACTOR_DONKEY_HEAD_BOTTOM = 1.05f; // 머리의 아래 높이 (m). 이보다 낮은 것은 밑으로 지나간다
        private const float ACTOR_DONKEY_HEAD_TOP = 2.0f; // 머리의 위 높이 (m)
        private const float ACTOR_DONKEY_MODEL_OFFSET = -0.25f; // 몸 가운데에서 모델 원점(엉덩이)까지의 거리 (m)
        private const float ACTOR_DONKEY_TURN_SPEED = 90f; // 당나귀가 1초에 도는 각도 (도)
        private const float ACTOR_DONKEY_ACCELERATION = 2.5f; // 당나귀가 빨라지고 느려지는 정도 (m/s²)
        private const float ACTOR_DONKEY_WALK_MOTION_SPEED = 1.2f; // 걷기 모션의 제 빠르기 (m/s). 땅을 딛은 발이 뒤로 가는 속도를 잰 값
        private const float ACTOR_DONKEY_RUN_MOTION_SPEED = 4.2f; // 달리기 모션의 제 빠르기 (m/s)
        private const float ACTOR_DONKEY_RUN_PHASE = 0.86f; // 달리기 모션의 발 박자 (걷기 모션과의 차이, 한 바퀴의 비율)
        private const float ACTOR_DONKEY_TURN_MOTION_SPEED = 1.0f; // 돌기 모션의 제 빠르기 (m/s)
        private const float ACTOR_DONKEY_TURN_PHASE = 0.56f; // 돌기 모션 파일의 발 박자 (걷기 모션과의 차이). 걷기와 섞을 때 쓴다
        private const float ACTOR_DONKEY_TURN_BEND = 0.3f; // 걷기에 돌기 모션을 섞는 비율. 1 이면 몸이 반달처럼 굽는다
        private const string ACTOR_DONKEY_TURN_RIGHT_MOTION = "H_Turn_Right"; // 걸으며 오른쪽으로 도는 모션의 파일 이름. 모션 폴더의 하위 폴더에서도 찾는다
        private const string ACTOR_DONKEY_BEND_RIGHT_MOTION = "Bend_Right"; // 걷기에 돌기를 섞어 만드는 모션의 이름
        private const string ACTOR_DONKEY_BEND_LEFT_MOTION = "Bend_Left"; // 그것을 뒤집어 만드는 모션의 이름
        private const string ACTOR_DONKEY_GRAZE_MOTION = "H_Eat"; // 풀 뜯기 모션
        private const float ACTOR_DONKEY_GRAZE_SPEED = 0.076f; // 풀을 뜯으며 나아가는 속도 (m/s). 모션 한 번(4.87초)에 0.37 m 간다
        private const string ACTOR_DONKEY_HALTER_BONE = "Jaw"; // 고삐가 달린 뼈 (턱). 매어 둔 줄의 끝이다
        private const string ACTOR_DONKEY_SADDLE_BONE = "Spine1"; // 짐을 싣는 등의 뼈. 뼈의 X 는 앞, Y 는 아래, Z 는 왼쪽이고 단위는 1 cm 이다
        private const float ACTOR_DONKEY_SADDLE_RISE = 0.2f; // 그 뼈에서 등의 윗면까지의 높이 (m)
        private const float ACTOR_DONKEY_LOADED_SPEED = 2.0f; // 짐을 실었을 때의 가장 빠른 속도 (m/s)
        private const string ACTOR_DONKEY_DRINK_MOTION = "H_Drink"; // 물 마시기 모션
        private const string ACTOR_DONKEY_FIDGET_MOTION = "H_Idle_04_Step"; // 쉬면서 발을 구르는 모션
        private const string ACTOR_DONKEY_STARTLE_MOTION = "H_Neigh"; // 놀라 앞발을 드는 모션
        private const float ACTOR_DONKEY_YIELD_SPEED = 0.4f; // 사람이 밀 때 당나귀가 비켜서는 빠르기 (m/s)
        private const float ACTOR_FULL_DISTANCE = 20.0f; // 이 거리(m) 안의 캐릭터만 매 프레임 애니메이션을 풀고 그림자를 그린다
        private const float ACTOR_RENDER_DISTANCE = 150.0f; // 이 거리(m) 밖의 캐릭터는 그리지 않는다
        private const float ACTOR_WIND_SPEED = 2.5f; // 풀이 눕는 세기가 1일 때 도포 자락에 부는 바람 (m/s)
        private const int ACTOR_REDUCED_STRIDE = 4; // 먼 캐릭터의 애니메이션을 몇 프레임에 한 번 푸는가

        private AnimateShader _animateShader; // 스키닝 셰이더
        private CrowdRenderer _crowdRenderer; // 마을 사람을 한 번에 그리는 렌더러
        private AxisShader _axisShader; // 디버그 좌표축 셰이더
        private Human _human; // 캐릭터 (null = 불러오지 못함)
        private bool _isActorPlaced = false; // 플레이어를 지형 위에 배치했는가
        private bool _isJumpKeyDown = false; // 점프 키를 누르고 있는가 (누르고 있는 동안의 반복 입력을 거른다)
        private bool _isVisibleActorAxis = true; // 발밑 좌표축 표시 여부 (숫자패드 2)
        private CharacterKind _humanKind; // 사람 종류 (플레이어)
        private CharacterKind _donkeyKind; // 당나귀 종류 (NPC)
        private DonkeyRig _donkeyRig; // 당나귀 리그 (null = 불러오지 못함). 당나귀 NPC 가 모두 공유한다
        private CharacterManager _characters; // 캐릭터 관리자 (물리 영역과 같이 EnsureEngine 이 만든다. 플레이어는 0번)
        private AnimalKind _donkeyAnimal; // 당나귀가 하는 짓 (풀 뜯기, 물 마시기, 놀라기)
        private AnimalSystem _animals; // 동물 (null = 엔진이 아직 없거나 당나귀 리그가 없음). EnsureEngine 이 만든다

        /// <summary>셰이더, 모델, 모션을 불러온다. Init3d에서 한 번 부른다.</summary>
        private void InitActor()
        {
            // 셰이더를 먼저 불러야 모델이 스키닝 셰이더를 쓸 수 있다
            ShaderManager.Instance.AddShader(new AnimateShader(StrRes.PROJECT_PATH));
            _animateShader = ShaderManager.Instance.GetShader<AnimateShader>();
            _crowdRenderer = new CrowdRenderer(StrRes.PROJECT_PATH);
            ShaderManager.Instance.AddShader(new AxisShader(StrRes.PROJECT_PATH));
            _axisShader = ShaderManager.Instance.GetShader<AxisShader>();

            // 캐릭터의 모델과 모션을 불러온다.
            ActorModel player = _theme.GetActor(ThemeProfile.PLAYER);
            string actorFile = player?.FilePath;
            string motionFolder = player?.MotionFolder;

            if (!File.Exists(actorFile) || !Directory.Exists(motionFolder))
            {
                System.Console.WriteLine($"[경고] 캐릭터 리소스 누락: {actorFile} 또는 {motionFolder}");
                return;
            }

            PrimateRig rig = new PrimateRig(actorFile, player.HipBone, isLoadAnimation: false);

            MixamoRotMotionStorage storage = new MixamoRotMotionStorage();
            foreach (string fileName in Directory.GetFiles(motionFolder, "*.dae"))
            {
                storage.AddMotion(MotionLoader.LoadMixamoMotion(rig, fileName));
            }
            storage.TransferRetargetMotions(targetAniRig: rig, sourceAniRig: rig);

            _human = new Human(player.Key, rig);
            _human.Collider = new ActorCollider(ACTOR_COLLISION_RADIUS, ACTOR_HEIGHT);
            _human.SetMotion(HUMAN_ACTION.BREATHING_IDLE);
            InitClothes(player, rig);

            // 종류는 당나귀 리소스가 없어도 만든다. (당나귀 모델은 세울 때 _donkeyRig 로 만든다)
            InitCharacterKinds();

            // 당나귀 모델과 모션도 불러온다. (캐릭터와 같은 방식)
            ActorModel animal = _theme.GetActor(ThemeProfile.ANIMAL);
            string actorDonkeyFile = animal?.FilePath;
            string motionDonkeyFolder = animal?.MotionFolder;

            if (!File.Exists(actorDonkeyFile) || !Directory.Exists(motionDonkeyFolder))
            {
                System.Console.WriteLine($"[경고] 당나귀 리소스 누락: {actorDonkeyFile} 또는 {motionDonkeyFolder}");
                return;
            }

            DonkeyRig donkeyRig = new DonkeyRig(actorDonkeyFile, animal.HipBone, isLoadAnimation: false);

            MixamoRotMotionStorage donkeyStorage = new MixamoRotMotionStorage();
            foreach (string fileName in Directory.GetFiles(motionDonkeyFolder, "*.dae"))
            {
                donkeyStorage.AddMotion(MotionLoader.LoadMixamoMotion(donkeyRig, fileName));
            }
            foreach (string name in new[] { ACTOR_DONKEY_TURN_RIGHT_MOTION, ACTOR_DONKEY_GRAZE_MOTION, ACTOR_DONKEY_FIDGET_MOTION })
            {
                string[] files = Directory.GetFiles(motionDonkeyFolder, name + ".dae", SearchOption.AllDirectories);
                if (files.Length > 0) donkeyStorage.AddMotion(MotionLoader.LoadMixamoMotion(donkeyRig, files[0]));
                else System.Console.WriteLine($"[경고] 당나귀의 모션 누락: {name}.dae");
            }
            donkeyStorage.TransferRetargetMotions(targetAniRig: donkeyRig, sourceAniRig: donkeyRig);

            _donkeyRig = donkeyRig;
            InitDonkeyTurnMotions(animal.HipBone);
            InitDonkeyAnimal(animal.HipBone);

            System.Console.WriteLine($"[Actor] 로드 완료: 메시 {rig.TexturedModels.Count}개, 본 {_human.BoneCount}개");
        }

        /// <summary>사람과 당나귀의 종류를 만든다. 사람 모델은 플레이어 하나를 쓰고, 당나귀는 리그를 공유해 NPC 마다 새로 만든다.</summary>
        private void InitCharacterKinds()
        {
            _humanKind = new CharacterKind
            {
                Name = "human",
                Radius = ACTOR_COLLISION_RADIUS,
                Height = ACTOR_HEIGHT,
                MoveThreshold = ACTOR_MOVE_THRESHOLD,
                StopDelay = ACTOR_STOP_DELAY,
                TurnRate = ACTOR_TURN_RATE,
                IdleMotion = HumanActions.GetActionName(HUMAN_ACTION.BREATHING_IDLE),
                WalkMotion = HumanActions.GetActionName(HUMAN_ACTION.SLOW_RUN),   // 걷기 전용 모션이 없어 달리기와 같은 모션을 쓴다
                RunMotion = HumanActions.GetActionName(HUMAN_ACTION.SLOW_RUN),
                FallMotion = _human.AniRig.GetMotion(ACTOR_FALL_MOTION) != null ? ACTOR_FALL_MOTION : null,
                RollMotion = _human.AniRig.GetMotion(ACTOR_ROLL_MOTION) != null ? ACTOR_ROLL_MOTION : null,
                CanRoll = true,
                JumpMotion = _human.AniRig.GetMotion(ACTOR_JUMP_MOTION) != null ? ACTOR_JUMP_MOTION : null,
                JumpHeight = ACTOR_JUMP_HEIGHT,
                ModelFactory = name => _human
            };

            _donkeyKind = new CharacterKind
            {
                Name = "donkey",
                Radius = ACTOR_DONKEY_RADIUS,
                Height = ACTOR_DONKEY_HEIGHT,
                MoveThreshold = ACTOR_MOVE_THRESHOLD,
                StopDelay = ACTOR_STOP_DELAY,
                HalfLength = ACTOR_DONKEY_HALF_LENGTH,
                HeadOffset = ACTOR_DONKEY_HEAD_OFFSET,
                HeadRadius = ACTOR_DONKEY_HEAD_RADIUS,
                HeadBottom = ACTOR_DONKEY_HEAD_BOTTOM,
                HeadTop = ACTOR_DONKEY_HEAD_TOP,
                ModelOffset = ACTOR_DONKEY_MODEL_OFFSET,
                TurnSpeed = ACTOR_DONKEY_TURN_SPEED,
                YieldSpeed = ACTOR_DONKEY_YIELD_SPEED,
                Acceleration = ACTOR_DONKEY_ACCELERATION,
                WalkMotionSpeed = ACTOR_DONKEY_WALK_MOTION_SPEED,
                RunMotionSpeed = ACTOR_DONKEY_RUN_MOTION_SPEED,
                RunPhase = ACTOR_DONKEY_RUN_PHASE,
                TurnMotionSpeed = ACTOR_DONKEY_TURN_MOTION_SPEED,
                TurnLeftPhase = 0.5f,   // 오른쪽 돌기를 뒤집어 만들어 왼발과 오른발이 반 바퀴 바뀐다
                IdleMotion = DonkeyActions.GetActionName(DONKEY_ACTION.H_IDLE),
                WalkMotion = DonkeyActions.GetActionName(DONKEY_ACTION.H_AMBLE),
                RunMotion = DonkeyActions.GetActionName(DONKEY_ACTION.H_CANTER),
                ModelFactory = name => new Donkey(name, _donkeyRig)   // 리그(메시, 모션)는 공유하고 포즈와 변환은 NPC 마다 따로
            };
        }

        /// <summary>
        /// 당나귀가 돌며 걷는 모션을 만든다. 파일이 없으면 도는 동안 걷기 모션을 쓴다
        /// 1. 돌기 모션을 제자리 모션으로 고친다
        /// 2. 걷기와 섞어 몸이 조금만 굽게 한다
        /// 3. 뒤집어서 왼쪽도 만든다
        /// </summary>
        private void InitDonkeyTurnMotions(string hipBone)
        {
            Motion walk = _donkeyRig.GetMotion(_donkeyKind.WalkMotion) as Motion;
            Motion turn = _donkeyRig.GetMotion(ACTOR_DONKEY_TURN_RIGHT_MOTION) as Motion;
            if (walk == null || turn == null) return;

            MotionShaper.MakeInPlace(_donkeyRig, turn, hipBone);
            Motion right = MotionShaper.Mix(_donkeyRig, walk, turn, ACTOR_DONKEY_TURN_BEND, ACTOR_DONKEY_TURN_PHASE, ACTOR_DONKEY_BEND_RIGHT_MOTION);
            _donkeyRig.AddMotion(right);
            _donkeyRig.AddMotion(MotionShaper.Mirror(_donkeyRig, right, ACTOR_DONKEY_BEND_LEFT_MOTION));
            _donkeyKind.TurnRightMotion = ACTOR_DONKEY_BEND_RIGHT_MOTION;
            _donkeyKind.TurnLeftMotion = ACTOR_DONKEY_BEND_LEFT_MOTION;
        }

        /// <summary>당나귀가 하는 짓을 정한다. 없는 모션의 짓은 하지 않거나 서서 한다.</summary>
        private void InitDonkeyAnimal(string hipBone)
        {
            // 풀 뜯기에는 앞으로 한 걸음 가는 이동이 들어 있다. 모션에서는 빼고 물리로 나아간다
            Motion graze = _donkeyRig.GetMotion(ACTOR_DONKEY_GRAZE_MOTION) as Motion;
            if (graze != null) MotionShaper.MakeInPlace(_donkeyRig, graze, hipBone);

            _donkeyAnimal = new AnimalKind
            {
                Body = _donkeyKind,
                GrazeMotion = graze != null ? ACTOR_DONKEY_GRAZE_MOTION : null,
                GrazeSpeed = ACTOR_DONKEY_GRAZE_SPEED,
                HalterBone = ACTOR_DONKEY_HALTER_BONE,
                SaddleBone = ACTOR_DONKEY_SADDLE_BONE,
                SaddleTransform = CreateDonkeySaddle(),
                LoadedSpeed = ACTOR_DONKEY_LOADED_SPEED,
                DrinkMotion = _donkeyRig.GetMotion(ACTOR_DONKEY_DRINK_MOTION) != null ? ACTOR_DONKEY_DRINK_MOTION : null,
                FidgetMotion = _donkeyRig.GetMotion(ACTOR_DONKEY_FIDGET_MOTION) != null ? ACTOR_DONKEY_FIDGET_MOTION : null,
                StartleMotion = _donkeyRig.GetMotion(ACTOR_DONKEY_STARTLE_MOTION) != null ? ACTOR_DONKEY_STARTLE_MOTION : null
            };
        }

        /// <summary>등의 뼈에서 짐을 놓는 자리로 가는 변환</summary>
        private static Matrix4x4f CreateDonkeySaddle()
        {
            const float UNIT = 100.0f;      // 1 m 를 뼈의 단위로 바꾼 것
            Matrix4x4f saddle = Matrix4x4f.Identity;
            saddle[0, 0] = UNIT;                                        // 앞 = 뼈의 X
            saddle[1, 1] = 0.0f;
            saddle[1, 2] = UNIT;                                        // 왼쪽 = 뼈의 Z
            saddle[2, 2] = 0.0f;
            saddle[2, 1] = -UNIT;                                       // 위 = 뼈의 -Y
            saddle[3, 1] = -UNIT * ACTOR_DONKEY_SADDLE_RISE;
            return saddle;
        }

        /// <summary>
        /// 카메라 피봇을 따라 플레이어를 움직이고 캐릭터를 갱신한다.
        /// 1. 영역 중심을 피봇에 맞춘다 (캐릭터 갱신보다 먼저)
        /// 2. 피봇까지의 거리를 플레이어의 원하는 속도로 넘긴다
        /// 3. 캐릭터 관리자가 충돌(나무, 지형, 서로 밀기)을 처리한다
        /// 4. 충돌을 반영한 플레이어 위치를 카메라 피봇에 되돌려 쓴다
        ///
        /// > `duration` 은 `FramePerSecond.DeltaSeconds` 이다. 카메라 이동과 같은 값이라 속도가 맞는다
        /// </summary>
        /// <param name="duration">이번 프레임 시간 (초)</param>
        /// <param name="camera">카메라</param>
        private void UpdateActors(float duration, Camera camera)
        {
            if (_human == null) return;

            // 피봇 위치를 가져와 지형 높이를 샘플링한다. 
            Vertex3f pivot = camera.PivotPosition;
            float? height = _terrainStreamer.SampleHeight(pivot.x, pivot.y);

            // 지형 높이가 있을 때 영역과 캐릭터를 준비하고, 플레이어와 NPC 를 처음 세운다.
            if (height != null)
            {
                EnsureEngine(pivot);
                if (_characters.Player == null) SpawnCharacters(pivot, height.Value);
            }

            Character player = _characters?.Player;
            if (_glControl3.IsUi2dMode) _isJumpKeyDown = false;   // UI 모드에서는 키를 떼도 알 수 없다
            if (player != null) pivot = RideBoats(duration, player, pivot);   // 배를 옮기고 위에 선 캐릭터를 싣는다 (FormTerrain2.BoatRide.cs)

            // 피봇까지의 거리를 플레이어의 원하는 속도로 넘긴다. 캐릭터 관리자가 충돌을 처리한다.
            if (_physicsEngine != null)
            {
                _physicsEngine.FollowPhysicsAreaFocus(pivot);

                UpdateAnimals(duration);
                UpdateWomen(camera);   // 여인 세우기와 보내기 (FormTerrain2.Woman.cs)
                UpdateVillagers(duration, camera);   // 마을 사람 (FormTerrain2.Villager.cs)

                if (player != null)
                {
                    Vertex3f foot = player.FootWorld;
                    player.Motion.DesiredVelocity = duration > 0f
                        ? new Vertex3f((pivot.x - foot.x) / duration, (pivot.y - foot.y) / duration, 0f)
                        : Vertex3f.Zero;
                    HoldHalter(duration, player);   // 고삐를 잡고 있으면 줄보다 멀리 가지 못한다 (FormTerrain2.Halter.cs)
                }

                _human.ViewerPosition = camera.Position;   // 가까우면 눈을 움직이고 앞에서 보면 쳐다본다
                _human.Wind = GetActorWind();              // 도포 자락이 날린다
                _characters.Update(duration);
                if (player != null) LeanAtOar(player);     // 노를 저으며 몸을 기울인다 (FormTerrain2.BoatRide.cs)
            }

            // 카메라가 플레이어를 따라간다. 플레이어가 배치되지 않아도 부른다.
            if (player != null)
            {
                Vertex3f foot = player.FootWorld;
                camera.PivotPosition = new Vertex3f(foot.x, foot.y, foot.z + ACTOR_CAMERA_HEIGHT);   // 구조물 위에 서면 카메라도 같이 올라간다
                _isActorPlaced = true;
            }

            // 구르기 시작하면 곡괭이질을 그만둔다
            if (_isActorDigging && player != null && player.Motion.IsRolling)
            {
                StopActorDigRepeat();
                EndActorDig();
            }

            // 곡괭이질 중이면 지형 브러시를 적용한다. UpdateActorDig는 캐릭터가 배치되지 않아도 부른다.
            UpdateActorDig(duration);
        }

        /// <summary>사람의 옷자락에 부는 바람 (월드, m/s)</summary>
        private Vertex3f GetActorWind()
        {
            Vertex4f flow = _wind.Flow;
            return new Vertex3f(flow.x, flow.y, 0.0f) * (ACTOR_WIND_SPEED * _wind.PlantStrength);
        }

        /// <summary>점프 키를 누르면 플레이어를 뛰게 하고 true. 한 번 누르면 한 번만 뛴다. 폼의 KeyDown 에서 부른다.</summary>
        private bool HandleActorKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode != ACTOR_JUMP_KEY) return false;

            if (!_isJumpKeyDown && !_isActorDigging && _rowedBoat == null) _characters?.Player?.Motion.RequestJump();
            _isJumpKeyDown = true;
            return true;
        }

        /// <summary>점프 키를 떼면 다시 누를 수 있게 하고 true. 폼의 KeyUp 에서 부른다.</summary>
        private bool HandleActorKeyUp(KeyEventArgs e)
        {
            if (e.KeyCode != ACTOR_JUMP_KEY) return false;

            _isJumpKeyDown = false;
            return true;
        }

        /// <summary>플레이어(0번)와 NPC 를 처음 세운다.</summary>
        private void SpawnCharacters(Vertex3f pivot, float height)
        {
            // 플레이어를 세운다.
            _characters.CreatePlayer(_humanKind, "abe", new Vertex3f(pivot.x, pivot.y, height));

            // 당나귀 NPC를 세운다.
            float x = pivot.x + 3.0f;
            float? donkeyHeight = _terrainStreamer.SampleHeight(x, pivot.y);
            Character donkey = _characters.CreateNpc(_donkeyKind, "donkey", new Vertex3f(x, pivot.y, donkeyHeight ?? height));
            _animals?.Add(donkey, _donkeyAnimal);

            ApplyCharacterBodyVisibility();
        }

        /// <summary>
        /// 그릴 캐릭터를 추리고 모델 애니메이터를 돌린다
        /// ! 카메라 행렬(`_vp`)이 정해진 뒤에 불러야 한다
        /// </summary>
        /// <param name="duration">이번 프레임 시간 (초)</param>
        /// <param name="camera">카메라</param>
        private void PrepareCharacters(float duration, Camera camera)
        {
            if (_characters == null) return;

            _characters.FullDistance = ACTOR_FULL_DISTANCE;
            _characters.RenderDistance = ACTOR_RENDER_DISTANCE;
            _characters.ReducedStride = ACTOR_REDUCED_STRIDE;
            _characters.PrepareRender(duration, camera.Position, (center, radius) => IsSphereInView(_vp, center, radius));
            UpdateActorDetail(camera.Position);   // 먼 사람은 가벼운 모양 (FormTerrain2.Villager.cs)
            TramplePlants(duration);
            TouchWater(duration);
            UpdateHalterHand(duration);   // 고삐를 잡은 팔 (FormTerrain2.Halter.cs)
            UpdateOarHands(duration);     // 노를 잡은 두 팔 (FormTerrain2.BoatRide.cs)
            PrepareTethers(camera.Position);   // 말뚝과 줄, 말 등의 짐 (FormTerrain2.Npc.cs)

            // 마을 사람의 뼈는 한 번만 올리고 G-버퍼와 그림자에서 함께 쓴다
            _crowdRenderer.Begin();
            for (int i = 0; i < _characters.VisibleCount; i++)
                if (_characters.GetVisible(i).Model is Human human && human.IsCrowd) _crowdRenderer.Add(human);
            _crowdRenderer.Upload();
        }

        /// <summary>보이는 캐릭터 둘레의 들풀을 눕힌다. 지나간 자리는 천천히 일어선다.</summary>
        private void TramplePlants(float duration)
        {
            PlantTrample trample = _terrainRenderer.Plants.Trample;
            trample.Update(duration);
            for (int i = 0; i < _characters.VisibleCount; i++)
            {
                Character character = _characters.GetVisible(i);
                float radius = character.Kind.Radius + character.Kind.HalfLength * 0.5f + ACTOR_TRAMPLE_REACH;   // 몸이 긴 말은 조금 더 넓게 눕힌다
                trample.Press(character.FootWorld, character.Forward, radius);
            }
        }

        /// <summary>보이는 캐릭터가 물에 들어가 있으면 물결과 물보라를 일으킨다.</summary>
        private void TouchWater(float duration)
        {
            if (_river == null) return;
            TouchBoatWater(_glControl3.Camera.Position);      // 배가 가르는 물살 (FormTerrain2.BoatRide.cs)
            for (int i = 0; i < _characters.VisibleCount; i++)
            {
                Character character = _characters.GetVisible(i);
                _river.Touch(character.Slot, character.FootWorld, character.Motion.Velocity, character.Kind.Radius * ACTOR_WAIST, duration);
            }
        }

        /// <summary>
        /// 구가 카메라 시야(좌, 우, 아래, 위, 앞)와 겹치는지 본다. (뒤쪽 먼 평면은 보지 않는다)
        /// </summary>
        private static bool IsSphereInView(Matrix4x4f vp, Vertex3f center, float radius)
        {
            // 클립 공간 행 r 의 평면: (vp[0,r], vp[1,r], vp[2,r], vp[3,r]). 행렬 인덱스는 [열, 행].
            for (int plane = 0; plane < 5; plane++)
            {
                // 0: 좌(w+x) 1: 우(w-x) 2: 아래(w+y) 3: 위(w-y) 4: 앞(w+z)
                uint axis = (uint)(plane < 2 ? 0 : (plane < 4 ? 1 : 2));
                float sign = (plane % 2 == 0 || plane == 4) ? 1f : -1f;

                float a = vp[0, 3] + sign * vp[0, axis];
                float b = vp[1, 3] + sign * vp[1, axis];
                float c = vp[2, 3] + sign * vp[2, axis];
                float d = vp[3, 3] + sign * vp[3, axis];

                float length = (float)System.Math.Sqrt(a * a + b * b + c * c);
                if (length < 1.0e-6f) continue;

                float distance = (a * center.x + b * center.y + c * center.z + d) / length;
                if (distance < -radius) return false;
            }
            return true;
        }

        /// <summary>G-버퍼에 그린다. 지형·풀·나무 뒤, 원거리 지형 앞에서 G-버퍼가 바인딩된 상태로 부른다.</summary>
        private void RenderActor(Camera camera)
        {
            if (_characters == null || !_isActorPlaced || _characters.VisibleCount == 0) return;

            // 지형·풀의 하드웨어 깊이와 비교할 수 있도록 같은 클립 범위를 쓴다.
            float baseNear = camera.NEAR;
            float baseFar = camera.FAR;
            camera.NEAR = camera.CloseNear;
            camera.FAR = Camera.CLOSE_FAR;
            Matrix4x4f vp = camera.VPMatrix;
            _glControl3.CameraUBO.UpdateCameraUbo(camera);
            _glControl3.CameraUBO.Rebind();

            // 앞 패스(나무 등)가 드로우 버퍼·컬러 마스크를 바꿨을 수 있으므로 G-버퍼 3장을 다시 지정한다
            _gbuffer.Bind();
            Gl.ColorMask(true, true, true, true);

            Gl.Enable(EnableCap.DepthTest);
            Gl.DepthMask(true);
            Gl.DepthFunc(DepthFunction.Less);
            Gl.Disable(EnableCap.Blend);

            // 캐릭터 픽셀은 원거리 지형이 덮지 않도록 스텐실에 표시한다.
            Gl.Enable(EnableCap.StencilTest);
            Gl.StencilMask(Terrain.TerrainRenderer3.STENCIL_OCCLUDES_FAR);
            Gl.StencilFunc(StencilFunction.Always, (int)Terrain.TerrainRenderer3.STENCIL_OCCLUDES_FAR, 0xFF);
            Gl.StencilOp(StencilOp.Keep, StencilOp.Keep, StencilOp.Replace);

            _crowdRenderer.BeginPass();
            for (int i = 0; i < _characters.VisibleCount; i++)
            {
                Character character = _characters.GetVisible(i);
                if (character.IsPlayer && IsPlayerHidden) continue;     // 카메라가 몸속에 있다 (FormTerrain2.Camera.cs)
                if (character.Model is Human human && _crowdRenderer.Contains(human)) _crowdRenderer.AddParts(human, human.IsFar);
                else character.Model.Render(camera, vp, _animateShader);
            }
            _crowdRenderer.Draw(vp);

            Gl.StencilMask(0xFF);
            Gl.Disable(EnableCap.StencilTest);
            Gl.PolygonMode(MaterialFace.FrontAndBack, _glControl3.PolygonMode);

            camera.NEAR = baseNear;
            camera.FAR = baseFar;
            _ = camera.VPMatrix; // 행렬 캐시를 원래 클립으로 되돌린다
            _glControl3.CameraUBO.UpdateCameraUbo(camera);
        }

        /// <summary>캐릭터 발밑에 좌표축을 그린다 (디버그용). 디퍼드 합성 뒤 화면 프레임버퍼에 그린다.</summary>
        private void RenderActorAxis(Camera camera)
        {
            if (_human == null || !_isActorPlaced || !_isVisibleActorAxis) return;

            // RenderAxes 는 깊이 테스트를 끄고 그린 뒤 다시 켠다 (풀·지형에 가려지지 않음)
            _axisShader.RenderAxes(_human.ModelMatrix, Matrix4x4f.Identity, camera.VPMatrix,
                ACTOR_AXIS_LENGTH, ACTOR_AXIS_WIDTH);
        }

        /// <summary>구가 평면들의 안쪽(x nx + y ny + z nz + w 가 0 이상)에 걸치는가</summary>
        private static bool IsSphereInPlanes(Vertex4f[] planes, Vertex3f center, float radius)
        {
            if (planes == null) return true;
            for (int i = 0; i < planes.Length; i++)
                if (planes[i].x * center.x + planes[i].y * center.y + planes[i].z * center.z + planes[i].w < -radius) return false;
            return true;
        }

        /// <summary>캐릭터를 그림자 캐스터로 등록한다. RegisterShadowCasters에서 부른다.</summary>
        private void RegisterActorShadowCaster()
        {
            _shadow.AddCaster((cam, ubo, lightView, lightProj, planes, cascadeIndex) =>
            {
                if (_characters == null || !_isActorPlaced) return;
                if (cascadeIndex >= ACTOR_SHADOW_CASCADE_COUNT) return;

                // 섀도맵에는 컬러 버퍼가 없어 깊이만 기록된다.
                Matrix4x4f lightVp = lightProj * lightView;
                _crowdRenderer.BeginPass();
                // 그림자는 가까운(Full) 캐릭터만 그린다. 먼 캐릭터의 그림자는 작아서 티가 안 나고 호출 수만 곱절로 든다.
                for (int i = 0; i < _characters.VisibleCount; i++)
                {
                    Character c = _characters.GetVisible(i);
                    if (c.Lod != CharacterLod.Full) continue;

                    // 이 캐스케이드의 밖에 있으면 그리지 않는다
                    Vertex3f foot = c.FootWorld;
                    Vertex3f center = new Vertex3f(foot.x, foot.y, foot.z + c.Kind.Height * 0.5f);
                    float reach = System.Math.Max(c.Kind.Height * 0.5f, c.Motion.Shape.Reach) + ACTOR_SHADOW_MARGIN;
                    if (!IsSphereInPlanes(planes, center, reach)) continue;

                    if (c.Model is Human human && _crowdRenderer.Contains(human)) _crowdRenderer.AddParts(human, human.IsFar || human.IsShadowFar, true);
                    else c.Model.Render(cam, lightVp, _animateShader);
                }
                _crowdRenderer.Draw(lightVp);

                _tetherRenderer?.RenderShadow(lightVp);   // 말뚝과 줄, 말 등의 짐
                Gl.Disable(EnableCap.CullFace); // 캐스터 규약 상태로 복원
                Gl.PolygonMode(MaterialFace.FrontAndBack, PolygonMode.Fill);
            });
        }
    }
}