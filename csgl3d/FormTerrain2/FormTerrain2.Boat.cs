using Common;
using Common.Abstractions;
using KoreaVillage;
using OpenGL;
using System;
using System.IO;
using System.Windows.Forms;
using ZetaExt;

namespace csgl3d
{
    // 나룻배 놓기와 그리기의 폼 쪽 연결. 뜨기, 저장, 모양과 그리기는 KoreaVillage/Boat 가 한다. 타고 모는 것은 FormTerrain2.BoatRide.cs 에 있다
    // 핫바의 "바닥과 다리" 에서 나룻배를 고른다
    //   물을 겨누고 클릭 = 놓기. 이물은 보는 쪽을 향한다. 강가를 보고 놓으면 이물이 뭍에 닿는다
    //   Ctrl + 휠 = 방향 돌리기 (15도)
    //   Shift + 클릭 = 겨눈 배 지우기
    //   하늘색 줄 = 놓일 배 (짧은 V 가 이물). 빨강 = 놓을 수 없음, 노랑 = 지울 것
    public partial class FormTerrain2
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const string BOAT_SAVE_FOLDER = "boats";        // 배를 저장하는 폴더 (Saves/지형 이름 아래)
        private const string BOAT_SAVE_FILE = "boats.txt";      // 그 폴더의 파일
        private const float BOAT_REACH = 60.0f;                 // 물이나 배를 겨눌 수 있는 거리 (m)
        private const float BOAT_BLOCK_HEIGHT = 2.5f;           // 수면에서 이 높이 아래의 구조물에 걸린다 (m)
        private const int BOAT_SHADOW_CASCADE_COUNT = 2;        // 배의 그림자를 그리는 가까운 단계 수
        private const int BOAT_YAW_STEP = 15;                   // 휠 한 칸에 돌리는 각 (도)

        // ── 멤버변수 ─────────────────────────────────────────────────
        private BoatField _boats;                   // 놓인 배
        private BoatRenderer _boatRenderer;         // 배 그리기
        private int _boatYawDegree;                 // 보는 방향에서 이물을 돌린 각 (도)

        // ── 비공개함수 ───────────────────────────────────────────────

        /// <summary>배를 읽고 도구를 준비한다. 강을 만든 뒤에 부른다.</summary>
        private void InitBoats()
        {
            _boats = new BoatField(new BoatStore(Path.Combine(GetSaveFolder(BOAT_SAVE_FOLDER), BOAT_SAVE_FILE)),
                (x, y) => _river?.GetLevel(x, y), (x, y) => _terrainStreamer.SampleZoneHeight(x, y), IsBoatBlocked, GetRiverFlow);
            _boats.Deck = (x, y, maxTopZ) => _structureCollision?.GetSupportHeight(x, y, maxTopZ);
            _bridgePlanner.Boats = _boats;
            _boatRenderer = new BoatRenderer(StrRes.PROJECT_PATH);
        }

        private bool IsBoatSelected()
        {
            return GetSelectedItem() == ITEM_BOAT;
        }

        /// <summary>그 자리의 수면에 다리나 바위가 있는가</summary>
        private bool IsBoatBlocked(float x, float y, float level)
        {
            float? top = _structureCollision?.GetSupportHeight(x, y, level + BOAT_BLOCK_HEIGHT);
            if (top.HasValue && top.Value > level - 0.2f) return true;
            return _cliffs != null && _cliffs.IsInside(x, y, level, 0.1f);
        }

        /// <summary>그 자리의 물의 흐름 (m/s). 강이 아니면 0</summary>
        private Vertex2f GetRiverFlow(float x, float y)
        {
            return _river?.Map != null && _river.Map.TrySample(x, y, Constants.TERRAIN_ZONE_SIZE, out _, out Vertex2f flow, out _) ? flow : new Vertex2f();
        }

        /// <summary>놓을 배의 방향을 돌린다.</summary>
        private void TurnBoat(int notches)
        {
            _boatYawDegree = ((_boatYawDegree + notches * BOAT_YAW_STEP) % 360 + 360) % 360;
            _hudGroup.SetText("culled", $"나룻배 방향: 보는 쪽에서 {_boatYawDegree}도");
        }

        /// <summary>놓일 배를 보여 주고 놓기 요청을 처리한다.</summary>
        private void UpdateBoatPlacing(Camera camera, bool isRequested)
        {
            if (!PickWater(GetAimOrigin(camera), camera.Forward, out Vertex3f aim))
            {
                _hudGroup.SetText("culled", "나룻배: 강물을 겨눈다");
                return;
            }

            float yaw = (float)(Math.Atan2(camera.Forward.y, camera.Forward.x) + _boatYawDegree * Math.PI / 180.0);
            Boat boat = _boats.Plan(BoatKind.Ferry, aim.x, aim.y, yaw, out string problem);
            AddBoatLines(boat, problem == null ? PREVIEW_COLOR_SNAP : ERASE_COLOR);
            if (!isRequested)
            {
                _hudGroup.SetText("culled", problem == null ? "나룻배: 클릭 = 놓기, Ctrl + 휠 = 방향, Shift + 클릭 = 지우기" : $"나룻배: 놓을 수 없음. {problem}");
                return;
            }
            if (problem != null)
            {
                _hudGroup.SetText("culled", $"나룻배: 놓을 수 없음. {problem}");
                return;
            }

            _boats.Store.Add(boat);
            string failure = _boats.Store.Save();
            _hudGroup.SetText("culled", failure == null ? "나룻배를 띄움" : $"나룻배를 띄움. 저장하지 못함: {failure}");
        }

        /// <summary>Shift 를 누르고 있을 때: 지울 배를 보여 주고 지우기 요청을 처리한다.</summary>
        private void UpdateBoatRemoving(Camera camera, bool isRequested)
        {
            Boat boat = _boats.Pick(GetAimOrigin(camera), camera.Forward, BOAT_REACH);
            if (boat != null) AddBoatLines(boat, PAD_COLOR_RESTORE);
            if (!isRequested || boat == null)
            {
                _hudGroup.SetText("culled", boat != null ? "나룻배: 클릭 = 지우기" : "나룻배: 지울 배를 겨눈다");
                return;
            }

            if (_animals?.FindAboard(boat) != null)
            {
                _hudGroup.SetText("culled", "나룻배: 말이 타고 있어 지울 수 없음");
                return;
            }

            _boats.Store.Remove(boat);
            string failure = _boats.Store.Save();
            _hudGroup.SetText("culled", failure == null ? "나룻배를 지움" : $"나룻배를 지움. 저장하지 못함: {failure}");
        }

        /// <summary>시선이 처음 닿는 수면이나 물가. 없으면 false</summary>
        private bool PickWater(Vertex3f from, Vertex3f forward, out Vertex3f hit)
        {
            const float STEP = 0.4f;        // 시선을 따라 살피는 간격 (m)
            hit = from;
            for (float t = STEP; t < BOAT_REACH; t += STEP)
            {
                float x = from.x + forward.x * t, y = from.y + forward.y * t, z = from.z + forward.z * t;
                float? ground = _terrainStreamer.SampleZoneHeight(x, y);
                if (!ground.HasValue) return false;
                float? level = _river?.GetLevel(x, y);
                float surface = level.HasValue ? Math.Max(level.Value, ground.Value) : ground.Value;
                if (z > surface) continue;
                if (!level.HasValue) return false;

                hit = new Vertex3f(x, y, surface);
                return true;
            }
            return false;
        }

        /// <summary>배의 둘레를 줄로 보인다. 이물 쪽에 V 를 그린다</summary>
        private void AddBoatLines(Boat boat, Vertex3f color)
        {
            const float HEIGHT = 0.65f;     // 줄의 높이. 수면에서 잰다 (m)
            float front = boat.Kind.Length * 0.5f, side = boat.Kind.Width * 0.5f;
            Vertex3f At(float forward, float left)
            {
                boat.GetPlace(forward, left, out double x, out double y);
                return new Vertex3f((float)x, (float)y, boat.Z + HEIGHT);
            }
            void Line(Vertex3f a, Vertex3f b) => _padLines.Add(new Structures.MarkerLine { From = a, To = b, Color = color });

            Line(At(-front, -side * 0.7f), At(-front, side * 0.7f));
            Line(At(-front, side * 0.7f), At(0.0f, side));
            Line(At(0.0f, side), At(front, side * 0.8f));
            Line(At(front, side * 0.8f), At(front, -side * 0.8f));
            Line(At(front, -side * 0.8f), At(0.0f, -side));
            Line(At(0.0f, -side), At(-front, -side * 0.7f));
            Line(At(front - 1.0f, side * 0.6f), At(front - 0.1f, 0.0f));
            Line(At(front - 1.0f, -side * 0.6f), At(front - 0.1f, 0.0f));
        }

        /// <summary>배를 G-버퍼에 그린다. `RenderStructures` 가 구조물과 같은 클립을 넘긴다.</summary>
        private void RenderBoats(Matrix4x4f viewProj, Vertex3f eye)
        {
            _boatRenderer?.Render(viewProj, eye, _boats.Boats, _structureRenderer);
        }

        /// <summary>배를 그림자 캐스터로 등록한다. RegisterShadowCasters 에서 부른다.</summary>
        private void RegisterBoatShadowCaster()
        {
            _shadow.AddCaster((cam, ubo, lightView, lightProj, planes, cascadeIndex) =>
            {
                if (_boatRenderer == null || cascadeIndex >= BOAT_SHADOW_CASCADE_COUNT || _boats.Boats.Count == 0) return;

                _boatRenderer.RenderShadow(lightProj * lightView, cam.Position, _boats.Boats);
                Gl.Disable(EnableCap.CullFace); // 캐스터 규약 상태로 복원
                Gl.PolygonMode(MaterialFace.FrontAndBack, PolygonMode.Fill);
            });
        }

        private void DisposeBoats()
        {
            if (_rowedBoat != null) _boats.Store.Save();      // 몰고 가던 자리
            _rowedBoat = _oarHandBoat = null;
            _boatRenderer?.Dispose();
            _boatRenderer = null;
        }
    }
}
