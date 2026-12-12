using Animate;
using AutoGenEnums;
using Common;
using Common.Abstractions;
using OpenGL;
using System.IO;
using Terrain.Streamer;

namespace csgl3d
{
    // 캐릭터 애니메이션 부분. 캐릭터는 카메라 피봇을 따라 움직인다. 키(숫자패드): 1=BindPose 확인 켜기/끄기, 2=발밑 좌표축 켜기/끄기
    public partial class FormTerrain2
    {
        private const string ACTOR_FILE = @"Res\Actor\abe\abe.dae"; // 캐릭터 모델
        private const string ACTOR_MOTION_FOLDER = @"Res\Action\Human\"; // 믹사모 모션 폴더
        private const string ACTOR_DONKEY_FILE = @"Res\Actor\Donkey\donkey.dae"; // 캐릭터 모델
        private const string ACTOR_DONKEY_MOTION_FOLDER = @"Res\Action\Donkey\"; // 믹사모 모션 폴더

        private const string ACTOR_HIP_BONE = "mixamorig_Hips"; // 엉덩이 본 이름
        private const string ACTOR_DONKEY_HIP_BONE = "Armature"; // 오른손 본 이름
        private const float ACTOR_CAMERA_HEIGHT = 1.2f; // 발에서 카메라 피봇까지의 높이 (m)
        private const float ACTOR_MOVE_THRESHOLD = 0.1f; // 이 속도(m/s)보다 빠르면 이동 중
        private const float ACTOR_STOP_DELAY = 0.15f; // 멈춘 뒤 대기 동작으로 바꾸기까지의 시간 (초)
        private const float ACTOR_TURN_RATE = 12f; // 이동 방향으로 도는 빠르기
        private const float ACTOR_GRASS_RADIUS = 0.7f; // 캐릭터 주변에서 풀을 비우는 반경 (m)
        private const float ACTOR_CLIP_NEAR = 0.1f; // 지형·풀 근거리 패스와 같은 NEAR
        private const float ACTOR_CLIP_FAR = 10000f; // 지형·풀 근거리 패스와 같은 FAR
        private const int ACTOR_SHADOW_CASCADE_COUNT = 2; // 캐릭터 그림자를 그리는 캐스케이드 수
        private const float ACTOR_AXIS_LENGTH = 2.0f; // 발밑 좌표축 길이 (m)
        private const float ACTOR_AXIS_WIDTH = 3.0f; // 발밑 좌표축 선 두께 (픽셀)
        private const float ACTOR_COLLISION_RADIUS = 0.3f; // 나무와 부딪히는 캐릭터 반지름 (m)
        private const float ACTOR_HEIGHT = 1.8f; // 나무 충돌에 쓰는 캐릭터 키 (m)

        private AnimateShader _animateShader; // 스키닝 셰이더
        private AxisShader _axisShader; // 디버그 좌표축 셰이더
        private Human _human; // 캐릭터 (null = 불러오지 못함)
        private Donkey _donkey;// 당나귀 (null = 불러오지 못함)
        private bool _isActorPlaced = false; // 지형 위에 배치했는가
        private bool _isActorRunning = false; // 달리기 동작 중인가
        private bool _isActorBindPose = false; // BindPose 확인 중인가
        private bool _isVisibleActorAxis = true; // 발밑 좌표축 표시 여부 (숫자패드 2)
        private float _actorStopTime = 0f; // 멈춰 있은 시간 (초)
        private Vertex3f _actorForward = new Vertex3f(0, -1, 0); // 캐릭터가 보는 방향

        /// <summary>셰이더, 모델, 모션을 불러온다. Init3d에서 한 번 부른다.</summary>
        private void InitActor()
        {
            // 셰이더를 먼저 불러야 모델이 스키닝 셰이더를 쓸 수 있다
            ShaderManager.Instance.AddShader(new AnimateShader(StrRes.PROJECT_PATH));
            _animateShader = ShaderManager.Instance.GetShader<AnimateShader>();
            ShaderManager.Instance.AddShader(new AxisShader(StrRes.PROJECT_PATH));
            _axisShader = ShaderManager.Instance.GetShader<AxisShader>();

            // 캐릭터의 모델과 모션을 불러온다.
            string actorFile = Path.Combine(StrRes.PROJECT_PATH, ACTOR_FILE);
            string motionFolder = Path.Combine(StrRes.PROJECT_PATH, ACTOR_MOTION_FOLDER);

            if (!File.Exists(actorFile) || !Directory.Exists(motionFolder))
            {
                System.Console.WriteLine($"[경고] 캐릭터 리소스 누락: {actorFile} 또는 {motionFolder}");
                return;
            }

            PrimateRig rig = new PrimateRig(actorFile, ACTOR_HIP_BONE, isLoadAnimation: false);

            MixamoRotMotionStorage storage = new MixamoRotMotionStorage();
            foreach (string fileName in Directory.GetFiles(motionFolder, "*.dae"))
            {
                storage.AddMotion(MotionLoader.LoadMixamoMotion(rig, fileName));
            }
            storage.TransferRetargetMotions(targetAniRig: rig, sourceAniRig: rig);

            _human = new Human("abe", rig);
            _human.Collider = new ActorCollider(ACTOR_COLLISION_RADIUS, ACTOR_HEIGHT);
            _human.SetMotion(HUMAN_ACTION.BREATHING_IDLE);

            // 당나귀 모델과 모션도 불러온다. (캐릭터와 같은 방식)
            string actorDonkeyFile = Path.Combine(StrRes.PROJECT_PATH, ACTOR_DONKEY_FILE);
            string motionDonkeyFolder = Path.Combine(StrRes.PROJECT_PATH, ACTOR_DONKEY_MOTION_FOLDER);

            if (!File.Exists(actorDonkeyFile) || !Directory.Exists(motionDonkeyFolder))
            {
                System.Console.WriteLine($"[경고] 당나귀 리소스 누락: {actorDonkeyFile} 또는 {motionDonkeyFolder}");
                return;
            }

            DonkeyRig donkeyRig = new DonkeyRig(actorDonkeyFile, ACTOR_DONKEY_HIP_BONE, isLoadAnimation: false);

            MixamoRotMotionStorage donkeyStorage = new MixamoRotMotionStorage();
            foreach (string fileName in Directory.GetFiles(motionDonkeyFolder, "*.dae"))
            {
                donkeyStorage.AddMotion(MotionLoader.LoadMixamoMotion(donkeyRig, fileName));
            }
            donkeyStorage.TransferRetargetMotions(targetAniRig: donkeyRig, sourceAniRig: donkeyRig);

            _donkey = new Donkey("donkey", donkeyRig);
            _donkey.Collider = new ActorCollider(ACTOR_COLLISION_RADIUS, ACTOR_HEIGHT);
            _donkey.SetMotion(DONKEY_ACTION.H_AMBLE);

            System.Console.WriteLine($"[Actor] 로드 완료: 메시 {rig.TexturedModels.Count}개, 본 {_human.BoneCount}개");
        }

        /// <summary>캐릭터를 카메라 피봇 위치로 옮기고, 이동 상태에 맞는 동작으로 갱신한다.</summary>
        private void UpdateActor(int deltaTime, Camera camera)
        {
            if (_human == null) return;

            Vertex3f pivot = camera.PivotPosition;
            float? height = _terrainStreamer.SampleHeight(pivot.x, pivot.y);

            // 나무 충돌: 피봇을 나무 밖으로 민다 (캐릭터와 카메라가 같이 움직인다)
            TreeStreamer trees = _terrainStreamer.NearTreeStreamer;
            TreeCollisionHit hit = default(TreeCollisionHit);
            if (height != null && trees != null &&
                trees.ResolveCircle(pivot.x, pivot.y, height.Value, _human.Collider.Height, _human.Collider.Radius, out hit))
            {
                pivot = new Vertex3f(hit.X, hit.Y, pivot.z);
                camera.PivotPosition = pivot;
                height = _terrainStreamer.SampleHeight(pivot.x, pivot.y);
            }

            // 캐릭터를 지형 위에 배치하고, 풀을 비운다. FollowMovement는 캐릭터가 이미 배치된 뒤에만 부른다.
            if (height != null)
            {
                float duration = deltaTime * 0.001f;
                if (_isActorPlaced && duration > 0f) FollowMovement(pivot, duration);

                _human.Transform.SetPosition(pivot.x, pivot.y, height.Value);
                _isActorPlaced = true;

                _terrainRenderer.Grass.ActorPosition = new Vertex3f(pivot.x, pivot.y, height.Value);
                _terrainRenderer.Grass.ActorRadius = ACTOR_GRASS_RADIUS;
            }

            // 곡괭이질 중이면 지형 브러시를 적용한다. UpdateActorDig는 캐릭터가 배치되지 않아도 부른다.
            UpdateActorDig(deltaTime * 0.001f);

            _human.Update(deltaTime);
        }

        /// <summary>G-버퍼에 그린다. 지형·풀·나무 뒤, 원거리 지형 앞에서 G-버퍼가 바인딩된 상태로 부른다.</summary>
        private void RenderActor(Camera camera)
        {
            if (_human == null || !_isActorPlaced) return;

            // 지형·풀의 하드웨어 깊이와 비교할 수 있도록 같은 클립 범위를 쓴다.
            float baseNear = camera.NEAR;
            float baseFar = camera.FAR;
            camera.NEAR = ACTOR_CLIP_NEAR;
            camera.FAR = ACTOR_CLIP_FAR;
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

            _human.Render(camera, vp, _animateShader);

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

        /// <summary>캐릭터를 그림자 캐스터로 등록한다. RegisterShadowCasters에서 부른다.</summary>
        private void RegisterActorShadowCaster()
        {
            _shadow.AddCaster((cam, ubo, lightView, lightProj, planes, cascadeIndex) =>
            {
                if (_human == null || !_isActorPlaced) return;
                if (cascadeIndex >= ACTOR_SHADOW_CASCADE_COUNT) return;

                // 섀도맵에는 컬러 버퍼가 없어 깊이만 기록된다.
                _human.Render(cam, lightProj * lightView, _animateShader);

                Gl.Disable(EnableCap.CullFace); // 캐스터 규약 상태로 복원
                Gl.PolygonMode(MaterialFace.FrontAndBack, PolygonMode.Fill);
            });
        }

        // 직전 위치와 비교해 보는 방향과 동작(대기/달리기)을 정한다.
        private void FollowMovement(Vertex3f target, float duration)
        {
            Vertex3f move = target - _human.Transform.Position;
            move.z = 0f;

            float distance = (float)System.Math.Sqrt(move.x * move.x + move.y * move.y);
            bool isMoving = distance / duration > ACTOR_MOVE_THRESHOLD;

            if (isMoving)
            {
                _actorStopTime = 0f;

                float t = System.Math.Min(1f, ACTOR_TURN_RATE * duration);
                Vertex3f direction = move * (1f / distance);
                Vertex3f blended = _actorForward * (1f - t) + direction * t;
                float length = (float)System.Math.Sqrt(blended.x * blended.x + blended.y * blended.y);

                _actorForward = length > 0.001f ? blended * (1f / length) : direction;
                _human.Transform.SetForward(_actorForward);
            }
            else
            {
                _actorStopTime += duration;
            }

            if (_isActorBindPose || _isActorDigging) return;   // 곡괭이질 중에는 동작을 바꾸지 않는다

            // 동작은 상태가 바뀔 때만 지정한다.
            if (isMoving && !_isActorRunning)
            {
                _isActorRunning = true;
                _human.SetMotion(HUMAN_ACTION.SLOW_RUN);
            }
            else if (!isMoving && _isActorRunning && _actorStopTime > ACTOR_STOP_DELAY)
            {
                _isActorRunning = false;
                _human.SetMotion(HUMAN_ACTION.BREATHING_IDLE);
            }
        }
    }
}