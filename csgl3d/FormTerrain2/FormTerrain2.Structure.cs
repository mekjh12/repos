using Common;
using Common.Abstractions;
using OpenGL;
using System;
using System.IO;
using System.Windows.Forms;
using Terrain.Structures;

namespace csgl3d
{
    // 구조물의 폼 쪽 연결. 저장과 놓는 규칙은 Terrain.Structures.StructureStore 에 있고, 여기서는 놓기 요청, HUD, GL 상태만 맡는다.
    // 핫바에서 기와집 부재를 고르면 카메라가 보는 쪽 앞에 놓일 자리가 테두리로 보인다. (FormTerrain2.Ui.cs)
    // 하늘색 = 옆 조각에 붙은 자리(스냅), 초록 = 붙지 않은 자리
    // 왼쪽 마우스 = 놓기, Ctrl + 휠 = 방향 돌리기 (그냥 휠은 줌), Shift 를 누르고 있으면 붙지 않는다
    // Shift 를 누른 채 기단을 기존 기단에 겹치면 그 위에 쌓는다. 조금씩 밀어 쌓으면 계단이 된다 (한 장 0.3 m, 캐릭터는 0.4 m 까지 올라선다)
    // 기단은 아래를 보면 지금 층에, 수평이나 위를 보면 벽 위(위층)에 놓인다
    // 짓는 순서: 기단 -> 기둥 -> 벽, 창호문 -> 마루 -> 지붕. 지붕은 기둥이나 벽 위에만 얹힌다
    // 캐릭터는 윗면을 밟고 높은 옆면에 막힌다. 던진 물체는 아직 통과한다.
    public partial class FormTerrain2
    {
        private const float STRUCTURE_PLACE_DISTANCE = 2.5f;     // 캐릭터에서 놓을 자리 중심까지의 수평 거리 (m)
        private const float ROOF_PLACE_DISTANCE = 3.5f;          // 지붕은 커서 중심을 더 멀리 둔다 (m)
        private const float CHARACTER_STEP_HEIGHT = 0.4f;        // 캐릭터가 걸어서 올라설 수 있는 턱 높이 (m)
        private const string STRUCTURE_TEXTURE_FOLDER = @"Res\Structure";  // 재질 텍스처 폴더 (texbake 로 굽는다)
        private const int STRUCTURE_YAW_STEP = 15;               // 휠 한 칸에 돌리는 각도 (도)
        private const int WHEEL_NOTCH = 120;                     // 휠 한 칸의 Delta
        private const float STRUCTURE_AIM_RAISE = 0.5f;          // 겨눈 높이에 더하는 값 (m). 살짝 내려다볼 때(약 7도)부터 천장이 되게 한다

        private static readonly Vertex3f PREVIEW_COLOR_FREE = new Vertex3f(0.15f, 1.0f, 0.3f);    // 미리보기 색: 붙지 않은 자리
        private static readonly Vertex3f PREVIEW_COLOR_SNAP = new Vertex3f(0.1f, 0.75f, 1.0f);    // 미리보기 색: 옆 조각에 붙은 자리

        private StructureStore _structures;                      // 놓은 구조물 (파일에 저장하지 않아 껐다 켜면 사라진다)
        private StructureSnapper _structureSnapper;              // 옆 조각에 자리와 방향 맞추기
        private StructureRenderer _structureRenderer;            // 구조물 렌더러
        private StructurePiece _structurePreview;                // 놓일 자리 미리보기 (null = 구조물을 고르지 않았거나 놓을 수 없음)
        private bool _isStructureSnapped;                        // 미리보기가 옆 조각에 붙은 자리인가
        private int _structureYawDegree;                         // 놓을 방향 (도, 0 ~ 359, 위에서 볼 때 반시계 방향)
        private int _structureWheelDelta;                        // 아직 한 칸이 되지 않은 휠 Delta
        private bool _structurePlaceRequested;                   // 놓기 요청 (카메라가 필요하므로 Update 에서 처리)

        /// <summary>Init3d 에서 지형 스트리머를 만든 뒤에 부른다 (GL 컨텍스트 필요).</summary>
        private void InitStructures()
        {
            // 존이 없으면 거친 높이로 넘어가는 SampleHeight 대신, 1 m 간격 높이만 주는 SampleZoneHeight 를 쓴다
            _structures = new StructureStore(Constants.TERRAIN_ZONE_SIZE, (x, y) => _terrainStreamer.SampleZoneHeight(x, y));
            _structureSnapper = new StructureSnapper(_structures);
            _structureRenderer = new StructureRenderer(Path.Combine(StrRes.PROJECT_PATH, STRUCTURE_TEXTURE_FOLDER));
            _glControl3.MouseWheelFilter = HandleStructureWheel;
        }

        /// <summary>구조물 놓기를 요청한다. 실제로 놓는 일은 UpdateStructures 가 한다.</summary>
        private void RequestPlaceStructure()
        {
            _structurePlaceRequested = true;
        }

        /// <summary>
        /// 핫바에서 구조물을 골랐고 Ctrl 을 누르고 있으면 휠로 놓을 방향을 돌리고 true (줌을 하지 않는다).
        /// 아니면 false (평소처럼 줌).
        /// </summary>
        private bool HandleStructureWheel(int delta)
        {
            if (_glControl3.IsUi2dMode || GetSelectedStructureKind() == null) return false;
            if ((ModifierKeys & Keys.Control) == 0) return false;

            // 한 칸(120)보다 잘게 오는 휠은 모았다가 한 칸이 되면 돌린다
            _structureWheelDelta += delta;
            int notches = _structureWheelDelta / WHEEL_NOTCH;
            if (notches == 0) return true;

            _structureWheelDelta -= notches * WHEEL_NOTCH;
            _structureYawDegree = ((_structureYawDegree + notches * STRUCTURE_YAW_STEP) % 360 + 360) % 360;
            _hudGroup.SetText("culled", $"놓을 방향 {_structureYawDegree}도");
            return true;
        }

        /// <summary>놓일 자리 미리보기를 갱신하고 놓기 요청을 처리한다. 캐릭터 위치(카메라 피봇)가 정해진 뒤에 매 프레임 부른다.</summary>
        private void UpdateStructures(Camera camera)
        {
            bool isPlaceRequested = _structurePlaceRequested;
            _structurePlaceRequested = false;
            _structurePreview = null;
            _isStructureSnapped = false;

            StructureKind kind = GetSelectedStructureKind();
            if (kind == null) return;

            // 카메라가 보는 쪽의 수평 방향. 똑바로 내려다보면 방향을 정할 수 없으므로 x 축을 쓴다
            Vertex3f forward = camera.Forward;
            float length = (float)Math.Sqrt(forward.x * forward.x + forward.y * forward.y);
            float dirX = length > 1.0e-3f ? forward.x / length : 1.0f;
            float dirY = length > 1.0e-3f ? forward.y / length : 0.0f;

            Vertex3f pivot = camera.PivotPosition;   // 발에서 ACTOR_CAMERA_HEIGHT 위에 있다
            float distance = kind.Shape == StructureShape.Roof ? ROOF_PLACE_DISTANCE : STRUCTURE_PLACE_DISTANCE;
            float x = pivot.x + dirX * distance;
            float y = pivot.y + dirY * distance;
            float yaw = _structureYawDegree * (float)Math.PI / 180.0f;

            // 놓을 자리에서 시선이 지나는 높이 (발 기준). 발보다 아래를 봐도 지금 층으로 본다
            float footZ = pivot.z - ACTOR_CAMERA_HEIGHT;
            float slope = length > 1.0e-3f ? forward.z / length : 0.0f;
            float aimHeight = Math.Max(0.0f, ACTOR_CAMERA_HEIGHT + slope * distance + STRUCTURE_AIM_RAISE);

            bool isFree = (ModifierKeys & Keys.Shift) != 0;   // 붙지 않고 놓기. 바닥은 겹치면 쌓는다
            _isStructureSnapped = !isFree
                && _structureSnapper.TrySnap(kind, x, y, yaw, footZ, aimHeight, out _structurePreview);
            bool canPlace = _isStructureSnapped
                || _structures.TryCreate(kind, x, y, yaw, footZ, aimHeight, isFree, out _structurePreview);
            if (!isPlaceRequested) return;

            if (!canPlace)
            {
                _hudGroup.SetText("culled", kind.Shape == StructureShape.Roof
                    ? $"{kind.Name}: 기둥이나 벽 위를 겨눠야 한다"
                    : $"{kind.Name}: 지형 높이가 없어 놓을 수 없음");
                return;
            }

            _structures.Add(_structurePreview);
            _hudGroup.SetText("culled",
                $"{kind.Name} 놓음 (전체 {_structures.Count}개), 윗면 {_structurePreview.TopZ:F2}m{(_isStructureSnapped ? ", 붙임" : "")}");
        }

        /// <summary>
        /// 캐릭터가 디딜 바닥의 높이: 지형과, 올라설 수 있는 구조물 윗면 중 높은 쪽. 지형 높이가 없으면 null.
        /// - 올라설 수 있는 높이는 발과 그 자리 지형 중 높은 쪽에서 `CHARACTER_STEP_HEIGHT` 까지이다
        /// > 발만 기준으로 하면 오르막을 빨리 달릴 때 발 높이가 지형보다 늦어서 낮은 턱에도 막힌다
        /// </summary>
        private float? SampleCharacterGround(float x, float y, float footZ)
        {
            float? terrain = _terrainStreamer.SampleHeight(x, y);
            if (!terrain.HasValue || _structures == null) return terrain;

            float? support = _structures.GetSupportHeight(x, y, Math.Max(footZ, terrain.Value) + CHARACTER_STEP_HEIGHT);
            return support.HasValue && support.Value > terrain.Value ? support : terrain;
        }

        /// <summary>캐릭터를 올라설 수 없는 구조물 밖으로 민다. 부딪히지 않았으면 false.</summary>
        private bool ResolveCharacterStructures(float x, float y, float footZ, float height, float radius, out float resolvedX, out float resolvedY)
        {
            resolvedX = x;
            resolvedY = y;
            if (_structures == null) return false;

            return _structures.ResolveCircle(x, y, footZ, height, radius, CHARACTER_STEP_HEIGHT, out resolvedX, out resolvedY);
        }

        /// <summary>구조물을 G-버퍼에 그린다. 지형 뒤에, G-버퍼가 바인딩된 상태로 부른다.</summary>
        private void RenderStructures(Camera camera)
        {
            if (_structures == null || (_structures.Count == 0 && _structurePreview == null)) return;

            Gl.Enable(EnableCap.DepthTest);
            Gl.DepthFunc(DepthFunction.Less);
            Gl.DepthMask(true);
            Gl.ColorMask(true, true, true, true);
            Gl.Disable(EnableCap.StencilTest);
            Gl.Disable(EnableCap.Blend);
            Gl.PolygonMode(MaterialFace.FrontAndBack, _glControl3.PolygonMode);

            // 지형 깊이가 근거리 패스 클립으로 기록돼 있으므로 같은 클립으로 투영한다 (RenderPhysics 와 같음)
            float baseNear = camera.NEAR;
            float baseFar = camera.FAR;
            camera.NEAR = ACTOR_CLIP_NEAR;
            camera.FAR = ACTOR_CLIP_FAR;
            Matrix4x4f vp = camera.VPMatrix;
            camera.NEAR = baseNear;
            camera.FAR = baseFar;
            _ = camera.VPMatrix;   // 행렬 캐시를 원래 클립으로 되돌린다

            _structureRenderer.Render(_structures, _structurePreview, _isStructureSnapped ? PREVIEW_COLOR_SNAP : PREVIEW_COLOR_FREE, vp, camera.Position);

            Gl.PolygonMode(MaterialFace.FrontAndBack, PolygonMode.Fill);
        }

        /// <summary>창을 닫을 때 부른다.</summary>
        private void DisposeStructures()
        {
            _structureRenderer?.Dispose();
            _structureRenderer = null;
            _structures = null;
            _structureSnapper = null;
            _structurePreview = null;
        }
    }
}