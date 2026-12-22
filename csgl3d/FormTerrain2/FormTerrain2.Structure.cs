using Common;
using Common.Abstractions;
using OpenGL;
using System;
using Terrain.Structures;

namespace csgl3d
{
    // 구조물의 폼 쪽 연결. 저장과 놓는 규칙은 Terrain.Structures.StructureStore 에 있고, 여기서는 놓기 요청, HUD, GL 상태만 맡는다.
    // 핫바에서 대리석을 고르고 왼쪽 마우스를 누르면 카메라가 보는 쪽 앞에 놓는다 (FormTerrain2.Ui.cs)
    // 캐릭터는 윗면을 밟고 높은 옆면에 막힌다. 던진 물체는 아직 통과한다.
    public partial class FormTerrain2
    {
        private const float STRUCTURE_PLACE_DISTANCE = 2.5f;     // 캐릭터에서 놓을 자리 중심까지의 수평 거리 (m)
        private const float CHARACTER_STEP_HEIGHT = 0.4f;        // 캐릭터가 걸어서 올라설 수 있는 턱 높이 (m)

        private StructureStore _structures;                      // 놓은 구조물 (파일에 저장하지 않아 껐다 켜면 사라진다)
        private StructureRenderer _structureRenderer;            // 구조물 렌더러
        private bool _structurePlaceRequested;                   // 놓기 요청 (카메라가 필요하므로 Update 에서 처리)

        /// <summary>Init3d 에서 지형 스트리머를 만든 뒤에 부른다 (GL 컨텍스트 필요).</summary>
        private void InitStructures()
        {
            // 존이 없으면 거친 높이로 넘어가는 SampleHeight 대신, 1 m 간격 높이만 주는 SampleZoneHeight 를 쓴다
            _structures = new StructureStore(Constants.TERRAIN_ZONE_SIZE, (x, y) => _terrainStreamer.SampleZoneHeight(x, y));
            _structureRenderer = new StructureRenderer();
        }

        /// <summary>대리석 놓기를 요청한다. 실제로 놓는 일은 UpdateStructures 가 한다.</summary>
        private void RequestPlaceStructure()
        {
            _structurePlaceRequested = true;
        }

        /// <summary>놓기 요청을 처리한다. 캐릭터 위치(카메라 피봇)가 정해진 뒤에 부른다.</summary>
        private void UpdateStructures(Camera camera)
        {
            if (!_structurePlaceRequested) return;
            _structurePlaceRequested = false;

            // 카메라가 보는 쪽의 수평 방향. 똑바로 내려다보면 방향을 정할 수 없으므로 x 축을 쓴다
            Vertex3f forward = camera.Forward;
            float length = (float)Math.Sqrt(forward.x * forward.x + forward.y * forward.y);
            float dirX = length > 1.0e-3f ? forward.x / length : 1.0f;
            float dirY = length > 1.0e-3f ? forward.y / length : 0.0f;

            Vertex3f pivot = camera.PivotPosition;
            float x = pivot.x + dirX * STRUCTURE_PLACE_DISTANCE;
            float y = pivot.y + dirY * STRUCTURE_PLACE_DISTANCE;

            StructureKind kind = StructureKind.MarbleFloor;
            if (!_structures.TryPlace(kind, x, y, 0.0f, out StructurePiece piece))
            {
                _hudGroup.SetText("culled", $"{kind.Name}: 지형 높이가 없어 놓을 수 없음");
                return;
            }

            _hudGroup.SetText("culled",
                $"{kind.Name} {_structures.Count}개, 윗면 {piece.TopZ:F2}m, 높이 {piece.TopZ - piece.BottomZ:F2}m");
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
            if (_structures == null || _structures.Count == 0) return;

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

            _structureRenderer.Render(_structures, vp, camera.Position);

            Gl.PolygonMode(MaterialFace.FrontAndBack, PolygonMode.Fill);
        }

        /// <summary>창을 닫을 때 부른다.</summary>
        private void DisposeStructures()
        {
            _structureRenderer?.Dispose();
            _structureRenderer = null;
            _structures = null;
        }
    }
}