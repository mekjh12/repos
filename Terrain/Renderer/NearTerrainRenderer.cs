using Camera3d;
using Common;
using Common.Abstractions;
using OpenGL;
using Terrain.Loader2;
using Terrain.Streamer;
using static Terrain.TerrainRenderShader;

namespace Terrain
{
    /// <summary>
    /// 고해상도 존(Near) 지형 렌더링을 담당한다.
    /// 3×3 존 윈도우를 루프로 순회하며 테셀레이션 패치를 드로우한다.
    /// </summary>
    public class NearTerrainRenderer
    {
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
        private DebugMode _debugMode = DebugMode.Normal;

        // ── 단층 파라미터 ────────────────────────────────────────────
        private float _faultScale = 0.0001f;
        private float _displacement = 80.0f;
        private float _zoneWidth = 0.05f;
        private float _intensity = 0.7f;

        /// <summary>렌더링 존 윈도우의 반지름. 3×3 존을 렌더링하므로 1이다.</summary>
        const int R = ZoneStreamer.RADIUS_NORMAL;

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

        // ── 공개 메서드 ──────────────────────────────────────────────
        public void SetFrustumPlanes(Plane[] planes) => _frustumPlanes = planes;
        public void SetDebugMode(DebugMode mode) => _debugMode = mode;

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

            _zoneShader.LoadShowGridLines(TerrainStreamingManager2.IsVisibleGridLines);
            _zoneShader.LoadTessParams(
                tessMin: 1.0f,
                tessMax: 16.0f,
                distMin: 20.0f,
                distMax: 250.0f);

            _zoneShader.LoadFaultParams(_faultScale, _displacement, _zoneWidth, _intensity);
            _zoneShader.LoadDebugMode(_debugMode);
            _zoneShader.LoadColorTexcoordScaling(800.0f);
            _zoneShader.LoadSlopeBlendEdges(0.35f, 0.60f);
            _zoneShader.LoadRiverEdgeDist(14);
            _zoneShader.LoadIsDetailMap(true);
            _zoneShader.LoadHeightThresholds(100f, 300f, 500f, 800f, 1200f);

            float zs = Constants.TERRAIN_ZONE_SIZE;

            _zoneShader.LoadWindowBounds(
                (cx - R) * zs, (cy - R) * zs,
                (cx + R + 1) * zs, (cy + R + 1) * zs);
            _zoneShader.LoadPrevWindowBounds(
                (px - R) * zs, (py - R) * zs,
                (px + R + 1) * zs, (py + R + 1) * zs);
            _zoneShader.LoadWindowLerp(t);
            _zoneShader.LoadOuterBlendWidth(160f);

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
            if (!aabb.IsVisibleInFrustum(_frustumPlanes)) return;

            float blendFactor = _streamingManager.GetZoneBlendFactor(zx, zy);
            if (blendFactor <= 0f) return;

            ulong normalHandle = _streamingManager.GetZoneNormalHandle(zx, zy);
            ulong featureHandle = _streamingManager.GetZoneFeatureHandle(zx, zy);
            ulong curvHandle = _streamingManager.NearZoneStreamer.GetCurvatureHandle(zx, zy);

            int tileX = (int)System.Math.Floor((float)zx / 4);
            int tileY = (int)System.Math.Floor((float)zy / 4);
            ulong lowElevHandle = _streamingManager.GetElevHandle(tileX, tileY);
            ulong lowNormalHandle = _streamingManager.GetNormalHandle(tileX, tileY);
            AABB3f lowAabb = _streamingManager.GetTileAABB(tileX, tileY);
            float lowSizeX = lowAabb.Max.x - lowAabb.Min.x;
            float lowSizeY = lowAabb.Max.y - lowAabb.Min.y;

            _zoneShader.LoadWorldBounds(
                aabb.Min.x, aabb.Min.y, aabb.Min.z,
                aabb.Max.x, aabb.Max.y, aabb.Max.z);
            _zoneShader.LoadTileWorldSize(
                aabb.Max.x - aabb.Min.x,
                aabb.Max.y - aabb.Min.y);
            _zoneShader.LoadHeightHandle(elevHandle);
            _zoneShader.LoadNormalHandle(normalHandle);
            _zoneShader.LoadFeatureHandle(featureHandle);
            _zoneShader.LoadCurvHandle(curvHandle);
            _zoneShader.LoadBlendFactor(blendFactor);
            _zoneShader.LoadLowElevHandle(lowElevHandle);
            _zoneShader.LoadLowWorldBounds(
                lowAabb.Min.x, lowAabb.Min.y, lowSizeX, lowSizeY);
            _zoneShader.LoadLowNormalHandle(lowNormalHandle);

            Gl.DrawElements(PrimitiveType.Patches, _indexCount,
                DrawElementsType.UnsignedInt, System.IntPtr.Zero);
        }

        // ── 해제 ─────────────────────────────────────────────────────
        public void Dispose()
        {
            _zoneShader?.Dispose();
        }
    }
}