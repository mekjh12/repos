using Camera3d;
using Common;
using Common.Abstractions;
using OpenGL;
using Terrain.Loader2;
using Terrain.Streamer;

namespace Terrain
{
    /// <summary>
    /// 고해상도 존(Near) 지형 렌더링을 담당한다.
    /// 3×3 존 윈도우를 루프로 순회하며 존마다 uniform 을 올리고 테셀레이션 패치를 드로우한다.
    /// <para>
    /// 공통 파라미터(높이 구간·경사·단층·법선 강도·디버그 모드·격자선)는
    /// <see cref="TerrainParamBlock"/> UBO 가 담당하므로 여기서 올리지 않는다.
    /// 디버그 모드 전환은 <c>TerrainParamBlock.SetDebugMode()</c> 를 사용한다.
    /// </para>
    /// <para>
    /// 피처(도로·수계)는 존 전용 피처맵 대신 존이 속한 mid 타일의 SDF 를 그대로 쓴다.
    /// (mid 타일 1024m / 1024px = 존 256m / 256px → 텍셀 밀도 동일)
    /// </para>
    /// </summary>
    public class NearTerrainRenderer
    {
        // ── 테셀레이션 파라미터 ──────────────────────────────────────
        // 셀 16m × 레벨 16 = 1m 간격 → 존 고도맵(257×257, 1m) 해상도와 일치
        public const float TESS_MIN = 1.0f;
        public const float TESS_MAX = 16.0f;
        public const float TESS_DIST_MIN = 20.0f;
        public const float TESS_DIST_MAX = 250.0f;

        // ── 윈도우 경계 블렌딩 폭 (m) ────────────────────────────────
        private const float OUTER_BLEND_WIDTH = 160.0f;

        // ── 존 ↔ mid 타일 비율 (1024 / 256 = 4) ─────────────────────
        private const int ZONES_PER_TILE = Constants.TERRAIN_TILE_SIZE / Constants.TERRAIN_ZONE_SIZE;

        /// <summary>렌더링 존 윈도우의 반지름. 3×3 존을 렌더링하므로 1이다.</summary>
        private const int R = ZoneStreamer.RADIUS_NORMAL;

        // ── 셰이더 ───────────────────────────────────────────────────
        private readonly TerrainZoneShader _zoneShader;

        // ── 메시 ─────────────────────────────────────────────────────
        private readonly uint _quadVao;
        private readonly int _indexCount;

        // ── 외부 참조 ────────────────────────────────────────────────
        private readonly TerrainStreamingManager2 _streamingManager;
        private readonly BindlessTerrainTextures _bindlessTerrainTextures;

        // ── 프레임 상태 ──────────────────────────────────────────────
        private Plane[] _frustumPlanes;
        private bool _enableCellCulling = true;

        // ── mid 타일 uniform 캐시 (같은 타일 존끼리 재업로드 생략) ──
        private bool _lowTileValid;
        private int _lowTileX, _lowTileY;
        private ulong _lowElev, _lowNormal, _lowSdf;

        // ── 생성자 ───────────────────────────────────────────────────
        public NearTerrainRenderer(
            TerrainStreamingManager2 streamingManager,
            BindlessTerrainTextures bindlessTerrainTextures,
            uint quadVao,
            int indexCount)
        {
            _streamingManager = streamingManager;
            _bindlessTerrainTextures = bindlessTerrainTextures;
            _quadVao = quadVao;
            _indexCount = indexCount;

            _zoneShader = new TerrainZoneShader(StrRes.PROJECT_PATH);
        }

        // ── 공개 메서드 / 속성 ───────────────────────────────────────
        public void SetFrustumPlanes(Plane[] planes) => _frustumPlanes = planes;

        /// <summary>셀 단위 프러스텀 컬링 (TCS). 구멍이 보이면 끈다.</summary>
        public bool EnableCellCulling
        {
            get => _enableCellCulling;
            set => _enableCellCulling = value;
        }

        public bool ToggleCellCulling()
        {
            _enableCellCulling = !_enableCellCulling;
            return _enableCellCulling;
        }

        // ── 렌더 ─────────────────────────────────────────────────────
        public void Render(Camera camera, CameraUBO cameraUBO)
        {
            int cx = _streamingManager.CurrentZoneX;
            int cy = _streamingManager.CurrentZoneY;

            var streamer = _streamingManager.NearZoneStreamer;
            int px = streamer.PrevZoneX;
            int py = streamer.PrevZoneY;
            float rawT = streamer.WindowLerp;
            float t = rawT * rawT * (3f - 2f * rawT);  // smoothstep 이징

            _bindlessTerrainTextures.BindUBO();
            _zoneShader.Bind();

            // ── 프레임 공통 ──────────────────────────────────────────
            _zoneShader.LoadTessParams(TESS_MIN, TESS_MAX, TESS_DIST_MIN, TESS_DIST_MAX);
            _zoneShader.LoadCellCulling(_enableCellCulling);

            float zs = Constants.TERRAIN_ZONE_SIZE;
            _zoneShader.LoadWindowBounds(
                (cx - R) * zs, (cy - R) * zs,
                (cx + R + 1) * zs, (cy + R + 1) * zs);
            _zoneShader.LoadPrevWindowBounds(
                (px - R) * zs, (py - R) * zs,
                (px + R + 1) * zs, (py + R + 1) * zs);
            _zoneShader.LoadWindowLerp(t);
            _zoneShader.LoadOuterBlendWidth(OUTER_BLEND_WIDTH);

            _lowTileValid = false;  // 프레임마다 mid 타일 캐시 무효화

            Gl.PatchParameter(PatchParameterName.PatchVertices, 4);
            Gl.BindVertexArray(_quadVao);

            // ── 현재 윈도우 ──────────────────────────────────────────
            for (int dy = -R; dy <= R; dy++)
                for (int dx = -R; dx <= R; dx++)
                    RenderZone(cx + dx, cy + dy);

            // ── 이전 윈도우에만 속한 존 (전환 중에만) ────────────────
            if (rawT < 1f)
            {
                for (int dy = -R; dy <= R; dy++)
                    for (int dx = -R; dx <= R; dx++)
                    {
                        int zx = px + dx;
                        int zy = py + dy;
                        if (System.Math.Max(System.Math.Abs(zx - cx), System.Math.Abs(zy - cy)) <= R) continue;
                        RenderZone(zx, zy);
                    }
            }

            Gl.BindVertexArray(0);
            _zoneShader.Unbind();
            _bindlessTerrainTextures.UnbindUBO();
        }

        // ── 내부 ─────────────────────────────────────────────────────
        private void RenderZone(int zx, int zy)
        {
            ulong elevHandle = _streamingManager.GetZoneElevHandle(zx, zy);
            if (elevHandle == 0) return;

            AABB3f aabb = _streamingManager.GetZoneAABB(zx, zy);
            aabb.Min.z = 0;
            aabb.Max.z = 8000;
            //if (_frustumPlanes != null && !aabb.IsVisibleInFrustum(_frustumPlanes)) return;

            float blendFactor = _streamingManager.GetZoneBlendFactor(zx, zy);
            if (blendFactor <= 0f) return;

            // ── 존 ───────────────────────────────────────────────────
            _zoneShader.LoadWorldBounds(
                aabb.Min.x, aabb.Min.y, aabb.Min.z,
                aabb.Max.x, aabb.Max.y, aabb.Max.z);
            _zoneShader.LoadHeightHandle(elevHandle);
            _zoneShader.LoadNormalHandle(_streamingManager.GetZoneNormalHandle(zx, zy));
            _zoneShader.LoadZoneFeatureHandle(_streamingManager.NearZoneStreamer.GetFeatureHandle(zx, zy));
            _zoneShader.LoadCurvHandle(_streamingManager.NearZoneStreamer.GetErrorMapHandle(zx, zy));
            _zoneShader.LoadEdgeHandle(_streamingManager.NearZoneStreamer.GetEdgeLevelHandle(zx, zy));
            _zoneShader.LoadBlendFactor(blendFactor);

            // ── 존이 속한 mid 타일 ───────────────────────────────────
            UploadLowTile(FloorDiv(zx, ZONES_PER_TILE), FloorDiv(zy, ZONES_PER_TILE));

            Gl.DrawElements(PrimitiveType.Patches, _indexCount,
                DrawElementsType.UnsignedInt, System.IntPtr.Zero);
        }

        /// <summary>
        /// mid 타일 고도/법선/SDF/범위를 올린다.
        /// 직전에 올린 타일·핸들과 같으면 생략한다 (3×3 존은 보통 1~4개 타일에 걸친다).
        /// 핸들까지 비교하므로 SDF 가 늦게 도착해도 다음 존부터 반영된다.
        /// </summary>
        private void UploadLowTile(int tileX, int tileY)
        {
            ulong elev = _streamingManager.GetElevHandle(tileX, tileY);
            ulong normal = _streamingManager.GetNormalHandle(tileX, tileY);
            ulong sdf = _streamingManager.GetSdfHandle(tileX, tileY);

            if (_lowTileValid
                && _lowTileX == tileX && _lowTileY == tileY
                && _lowElev == elev && _lowNormal == normal && _lowSdf == sdf)
                return;

            AABB3f lowAabb = _streamingManager.GetTileAABB(tileX, tileY);
            _zoneShader.LoadLowTile(
                elev, normal, sdf,
                lowAabb.Min.x, lowAabb.Min.y,
                lowAabb.Max.x - lowAabb.Min.x,
                lowAabb.Max.y - lowAabb.Min.y);

            _lowTileValid = true;
            _lowTileX = tileX;
            _lowTileY = tileY;
            _lowElev = elev;
            _lowNormal = normal;
            _lowSdf = sdf;
        }

        /// <summary>음수에서도 내림하는 정수 나눗셈 (예: -1 / 4 = -1).</summary>
        private static int FloorDiv(int a, int b)
            => a >= 0 ? a / b : (a - b + 1) / b;

        // ── 해제 ─────────────────────────────────────────────────────
        public void Dispose()
        {
            _zoneShader?.Dispose();
        }
    }
}