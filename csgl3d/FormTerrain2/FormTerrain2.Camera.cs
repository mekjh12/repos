using Camera3d;
using Common.Abstractions;
using OpenGL;
using System;
using Terrain.Streamer;
using ZetaExt;

namespace csgl3d
{
    // ── 카메라 ───────────────────────────────────────────────────
    // 피봇(캐릭터의 자리)은 UpdateActors 가 정한다. 여기서는 피봇을 따라가는 눈의 자리만 정한다 (CameraFollow).
    // 놓기, 지우기, 문, 고삐는 피봇과 카메라의 방향으로 겨누므로 눈을 옮겨도 달라지지 않는다.
    //
    // 가까이에서 볼 때(CAMERA_STRICT_DISTANCE 안): 캐릭터를 가리는 벽, 지붕, 땅, 바위 앞으로 다가온다.
    // 멀리서 볼 때: 가리는 것은 두고, 카메라가 그 속에 파묻힐 때만 빠져나온다.
    // 나무 줄기와 기둥은 어느 때나 뒤의 방법으로 본다. 풀, 잎, 가지에는 막히지 않는다.
    public partial class FormTerrain2
    {
        private const float MOUSE_DEGREE = 0.15f;               // 감도 100% 에서 마우스 한 픽셀에 도는 각도 (도)
        private const float MOUSE_SENSITIVITY_MIN = 20f;        // 마우스 감도 슬라이더의 최소값 (%)
        private const float MOUSE_SENSITIVITY_MAX = 300f;       // 마우스 감도 슬라이더의 최대값 (%)
        private const float MOUSE_SENSITIVITY_STEP = 10f;       // 마우스 감도 슬라이더 한 칸 (%)
        private const float CAMERA_MIN_DISTANCE = 0.5f;         // 휠로 다가가는 가장 가까운 거리 (m)
        private const float CAMERA_BODY_DISTANCE = 0.75f;       // 이보다 가까우면 플레이어의 몸을 그리지 않는다 (m)
        private const float CAMERA_MARGIN = 0.2f;               // 벽과 땅에서 카메라가 떨어져 있는 거리 (m)
        private const float CAMERA_STRICT_DISTANCE = 20f;       // 이 거리까지는 캐릭터를 가리는 것 앞으로 다가온다 (m)
        private const float CAMERA_OBJECT_DISTANCE = 100f;      // 이보다 멀리서 보면 구조물과 나무는 살피지 않는다 (m)
        private const float CAMERA_TRUNK_GAP = 0.5f;            // 나무 줄기가 카메라 앞에서 이만큼 안에 있으면 막힌 것으로 본다 (m)

        private readonly CameraFollow _cameraFollow = new CameraFollow();           // 피봇을 부드럽게 따라가는 눈
        private readonly float[] _cameraTrees = new float[TreeStreamer.CYLINDER_STRIDE * 16];   // 카메라 둘레의 나무 줄기 (재사용)
        private Structures.StructureSight _structureSight;      // 카메라가 구조물에 막히는 거리
        private CameraClearQuery _cameraClearQuery;             // `GetCameraClearDistance` (프레임마다 새로 만들지 않는다)
        private bool _isCameraBlocked = true;                   // 벽과 땅에 카메라가 막히는가 (메뉴)
        private bool _isCameraTurning;                          // 걸을 때 카메라가 뒤로 도는가 (메뉴)

        /// <summary>플레이어의 몸을 그리지 않을 만큼 카메라가 가까운가. 그림자는 그대로 그린다</summary>
        private bool IsPlayerHidden => _glControl3.Camera.ViewDistance < CAMERA_BODY_DISTANCE;

        /// <summary>저장한 카메라 설정을 읽는다. Init3d 에서 부른다.</summary>
        private void InitCamera()
        {
            _cameraClearQuery = GetCameraClearDistance;
            _glControl3.IsCursorHeld = true;
            _glControl3.MouseSensitivity = MOUSE_DEGREE * IniFile.GetPrivateProfileFloat("control", "Mouse", 1f);
            _isCameraBlocked = IniFile.GetPrivateProfileString("control", "CameraBlock", "True") == "True";
            _isCameraTurning = IniFile.GetPrivateProfileString("control", "CameraTurn", "False") == "True";
            if (_glControl3.Camera is OrbitCamera orbit) orbit.MinDistance = CAMERA_MIN_DISTANCE;
        }

        /// <summary>카메라 설정을 저장한다. 창을 닫을 때 부른다.</summary>
        private void SaveCameraSettings()
        {
            IniFile.WritePrivateProfileString("control", "Mouse", _glControl3.MouseSensitivity / MOUSE_DEGREE);
            IniFile.WritePrivateProfileString("control", "CameraBlock", _isCameraBlocked.ToString());
            IniFile.WritePrivateProfileString("control", "CameraTurn", _isCameraTurning.ToString());
        }

        /// <summary>눈의 자리를 정한다. 피봇이 정해진 뒤, 카메라 행렬을 쓰기 전에 매 프레임 부른다.</summary>
        private void UpdateCameraView(float duration, Camera camera)
        {
            if (!(camera is OrbitCamera orbit)) return;

            if (_isCameraTurning)
            {
                Characters.Character player = _characters?.Player;
                bool isBusy = _glControl3.IsUi2dMode || _isActorDigging || player == null;
                Vertex3f velocity = isBusy ? Vertex3f.Zero : _rowedBoat != null ? new Vertex3f(_rowedBoat.WaterVelocity.x, _rowedBoat.WaterVelocity.y, 0.0f) : player.Motion.Velocity;
                _cameraFollow.TurnBehind(orbit, duration, velocity);
            }
            UpdateBoatCamera();     // 말을 끌거나 배를 몰면 물러난다 (FormTerrain2.BoatRide.cs)
            KeepCameraAboveWater(orbit);
            _cameraFollow.Update(orbit, duration, _isCameraBlocked ? _cameraClearQuery : null);
        }

        /// <summary>
        /// 화면 가운데로 겨눌 때 쏘기 시작하는 곳. 피봇을 어깨 너머 카메라가 옮긴 만큼 옮긴 자리이다
        /// </summary>
        private Vertex3f GetAimOrigin(Camera camera) => camera.PivotPosition + _cameraFollow.ShoulderShift;

        /// <summary>바라보는 점에서 카메라 쪽으로 막히지 않고 갈 수 있는 거리 (m)</summary>
        private float GetCameraClearDistance(Vertex3f from, Vertex3f direction, float distance)
        {
            bool isFar = distance > CAMERA_STRICT_DISTANCE;
            float clear = GetGroundClearDistance(from, direction, distance, isFar);
            if (clear > CAMERA_OBJECT_DISTANCE) return clear;

            if (_structureSight != null) clear = _structureSight.GetClearDistance(from, direction, clear, CAMERA_MARGIN, isFar);
            return GetTrunkClearDistance(from, direction, clear);
        }

        /// <summary>땅과 절벽에 막히지 않고 갈 수 있는 거리 (m)</summary>
        /// <param name="isEndOnly">true 이면 끝점이 땅속일 때만, 끝에서 앞으로 나오며 땅 위로 나오는 자리를 찾는다</param>
        private float GetGroundClearDistance(Vertex3f from, Vertex3f direction, float distance, bool isEndOnly)
        {
            const float STEP = 0.25f;           // 나아가는 거리 (m)
            const float FAR_STEP = 0.02f;       // 멀리서 볼 때 나아가는 거리 (거리에 대한 비율)
            const int REFINE_COUNT = 5;         // 막힌 자리를 좁히는 횟수

            float free, blocked;
            if (isEndOnly)
            {
                if (!IsCameraInGround(from, direction, distance)) return distance;
                float step = Math.Max(STEP, distance * FAR_STEP);
                blocked = distance;
                for (free = distance - step; free > 0f && IsCameraInGround(from, direction, free); free -= step) blocked = free;
                free = Math.Max(free, 0f);
            }
            else
            {
                // 튀어나온 바위 밑에 서 있으면 시작점이 이미 속에 있을 수 있다. 빠져나온 뒤부터 본다
                blocked = 0f;
                while (blocked < distance && IsCameraInGround(from, direction, blocked)) blocked += STEP;
                for (free = blocked; blocked < distance && !IsCameraInGround(from, direction, blocked); blocked += STEP) free = blocked;
                if (blocked >= distance)
                {
                    if (!IsCameraInGround(from, direction, distance)) return distance;
                    blocked = distance;
                }
            }

            for (int i = 0; i < REFINE_COUNT; i++)
            {
                float middle = (free + blocked) * 0.5f;
                if (IsCameraInGround(from, direction, middle)) blocked = middle;
                else free = middle;
            }
            return Math.Min(free, distance);
        }

        /// <summary>distance 만큼 간 자리가 땅이나 절벽에 파묻히는가. 높이를 모르는 곳은 비어 있는 것으로 본다</summary>
        private bool IsCameraInGround(Vertex3f from, Vertex3f direction, float distance)
        {
            float x = from.x + direction.x * distance, y = from.y + direction.y * distance, z = from.z + direction.z * distance;
            float? ground = _terrainStreamer.SampleHeight(x, y);
            if (ground.HasValue && z < ground.Value + CAMERA_MARGIN) return true;
            if (_ramparts != null && _ramparts.IsInside(x, y, z, CAMERA_MARGIN)) return true;
            return _cliffs != null && _cliffs.IsInside(x, y, z, CAMERA_MARGIN);
        }

        /// <summary>
        /// 카메라가 나무 줄기 속이나 바로 뒤에 있으면 그 앞까지의 거리, 아니면 distance.
        /// - 줄기가 카메라와 캐릭터 사이를 지날 때마다 다가오면 숲에서 어지럽다
        /// </summary>
        private float GetTrunkClearDistance(Vertex3f from, Vertex3f direction, float distance)
        {
            TreeStreamer trees = _terrainStreamer.NearTreeStreamer;
            float flat = direction.x * direction.x + direction.y * direction.y;
            if (trees == null || flat < 1e-6f) return distance;

            const int STRIDE = TreeStreamer.CYLINDER_STRIDE;
            const float REACH = CAMERA_TRUNK_GAP + CAMERA_MARGIN;
            float eyeX = from.x + direction.x * distance, eyeY = from.y + direction.y * distance;
            int count = trees.QueryCylinders(eyeX - REACH, eyeY - REACH, eyeX + REACH, eyeY + REACH, _cameraTrees);
            float clear = distance;
            for (int i = 0; i < count; i++)
            {
                float radius = _cameraTrees[i * STRIDE + 4] + CAMERA_MARGIN;
                float dx = from.x - _cameraTrees[i * STRIDE], dy = from.y - _cameraTrees[i * STRIDE + 1];
                float b = dx * direction.x + dy * direction.y;
                float d = b * b - flat * (dx * dx + dy * dy - radius * radius);
                if (d <= 0f) continue;

                float root = (float)Math.Sqrt(d);
                float enter = (-b - root) / flat, exit = (-b + root) / flat;
                if (enter <= 0f || enter >= clear || exit + CAMERA_TRUNK_GAP < distance) continue;

                float z = from.z + direction.z * enter;
                if (z >= _cameraTrees[i * STRIDE + 2] && z <= _cameraTrees[i * STRIDE + 3]) clear = enter;
            }
            return clear;
        }

        /// <summary>카메라가 물속으로 내려가지 않게 한다. 물속에서는 수면이 보이지 않는다.</summary>
        private void KeepCameraAboveWater(OrbitCamera camera)
        {
            const float CLEARANCE = 0.12f;      // 수면과 카메라 사이의 거리 (m)
            Vertex3f eye = camera.Position;
            float distance = camera.ViewDistance;
            float? level = _river?.GetLevel(eye.x, eye.y);
            if (!level.HasValue || eye.z >= level.Value + CLEARANCE || distance <= CLEARANCE) return;

            // 카메라는 바라보는 점에서 각도만큼 위에 있다. 수면 위로 나오는 각도까지만 내려가게 한다
            float rise = (level.Value + CLEARANCE - camera.LookPosition.z) / distance;
            camera.CameraPitch = (float)(Math.Asin(Math.Max(-1.0, Math.Min(1.0, rise))) * 180.0 / Math.PI);
            camera.UpdateCameraVectors();
        }

        /// <summary>마우스 감도를 percent(%)로 맞춘다. 창을 닫을 때 저장하고 다음에 켤 때 다시 쓴다.</summary>
        private void SetMouseSensitivity(float percent)
        {
            _glControl3.MouseSensitivity = MOUSE_DEGREE * percent / 100f;
            _hudGroup.SetText("culled", $"마우스 감도 {percent:F0}%");
        }

        /// <summary>걸을 때 카메라가 뒤로 도는 것을 켜고 끈다.</summary>
        private void ToggleCameraTurn()
        {
            _isCameraTurning = !_isCameraTurning;
            _hudGroup.SetText("culled", $"뒤따라 도는 카메라 {(_isCameraTurning ? "ON" : "OFF")}");
        }

        /// <summary>벽과 땅에 카메라가 막히는 것을 켜고 끈다.</summary>
        private void ToggleCameraBlock()
        {
            _isCameraBlocked = !_isCameraBlocked;
            _hudGroup.SetText("culled", $"벽에 막히는 카메라 {(_isCameraBlocked ? "ON" : "OFF")}");
        }
    }
}
