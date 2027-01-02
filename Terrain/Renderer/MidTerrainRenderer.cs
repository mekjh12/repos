using System;
using Camera3d;
using Common;
using Geometry;
using Occlusion;
using OpenGL;
using Terrain.Loader2;
using Terrain.Streamer;
using static Terrain.TerrainRenderShader;

namespace Terrain
{
    /// <summary>
    /// 중거리(7×7 타일) GPU Driven 지형 렌더링을 담당한다.
    /// 컴퓨트 셰이더로 컬링된 결과를 간접 드로우로 렌더한다.
    /// </summary>
    public class MidTerrainRenderer
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const int HIZ_TEX_UNIT_BASE = 16;
        private const int HIZ_TEX_UNIT_CHAIN = 16;  // BASE + CHAIN = 32

        private const float FAR_WORLD_ORIGIN = -36864f;
        private const float FAR_WORLD_SIZE = 82944f;

        // ── 셰이더 ───────────────────────────────────────────────────
        private readonly TerrainCullComputeShader _terrainCullComputeShader;
        private readonly TerrainRenderShader _terrainRenderShader;
        private readonly TerrainRenderShader _terrainShadowShader;   // 같은 지오메트리, 프래그먼트 없음

        // ── 외부 참조 ────────────────────────────────────────────────
        private readonly TerrainStreamingManager2 _streamingManager;
        private readonly BindlessTerrainTextures _bindlessTerrainTextures;
        private readonly TerrainGPUCuller _gpuCuller;
        private readonly TerrainTileWindowUploader _tileWindowUploader;
        private readonly HierarchyZBuffer _hizBuffer;
        private readonly FarTerrainRenderer _farTerrainRenderer;

        // ── 메시 ─────────────────────────────────────────────────────
        private readonly uint _quadVao;

        // ── 프레임 상태 ──────────────────────────────────────────────
        private float _currentTime = 0f;
        private DebugMode _debugMode = DebugMode.Normal;

        // ── 컬링 옵션 ────────────────────────────────────────────────
        private bool _enableCellCulling = false;
        private bool _enableCellHiZCulling = false;
        private bool _visibleCellAabbs = false;

        // ── 최적화 변수 ──────────────────────────────────────────────
        ulong _farHandle = 0;
        ulong _farNormalHandle = 0;

        public bool VisibleCellAabbs
        {
            get => _visibleCellAabbs;
            set => _visibleCellAabbs = value;
        }

        /// <summary>먼 땅의 쓰임새. null 이면 논밭과 마을의 흙바닥을 칠하지 않는다</summary>
        public LandUseMap LandUse { get; set; }

        /// <summary>길의 폭의 절반 (m): 고속도로, 큰길, 작은 길</summary>
        public Vertex3f RoadHalfWidths { get; set; } = new Vertex3f(14.6f, 14.9f, 4.0f);

        /// <summary>논밭의 흙 무늬의 핸들 (`TerrainRenderer3.FarmSoilHandle`)</summary>
        public ulong FarmSoilHandle { get; set; }

        /// <summary>때. 먼 논밭의 색이 절기를 따른다. null 이면 처음의 절기(`WorldClock.DEFAULT_TERM`)이다</summary>
        public WorldClock Clock { get; set; }

        public bool EnableCellCulling => _enableCellCulling;
        public bool EnableCellHiZCulling => _enableCellHiZCulling;

        // ── 공개 접근자 ──────────────────────────────────────────────
        public TerrainGPUCuller GPUCuller => _gpuCuller;
        public TerrainCullComputeShader ComputeShader => _terrainCullComputeShader;
        public TerrainRenderShader RenderShader => _terrainRenderShader;

        // ── 생성자 ───────────────────────────────────────────────────
        public MidTerrainRenderer(
            TerrainStreamingManager2 streamingManager,
            BindlessTerrainTextures bindlessTerrainTextures,
            TerrainGPUCuller gpuCuller,
            TerrainTileWindowUploader tileWindowUploader,
            HierarchyZBuffer hizBuffer,
            FarTerrainRenderer farTerrainRenderer,
            uint quadVao)
        {
            _streamingManager = streamingManager;
            _bindlessTerrainTextures = bindlessTerrainTextures;
            _gpuCuller = gpuCuller;
            _tileWindowUploader = tileWindowUploader;
            _hizBuffer = hizBuffer;
            _farTerrainRenderer = farTerrainRenderer;
            _quadVao = quadVao;

            _terrainCullComputeShader = new TerrainCullComputeShader(StrRes.PROJECT_PATH);
            _terrainRenderShader = new TerrainRenderShader(StrRes.PROJECT_PATH);
            _terrainShadowShader = new TerrainRenderShader(StrRes.PROJECT_PATH, depthOnly: true);
        }

        // ── 공개 메서드 ──────────────────────────────────────────────
        public void Tick(float duration) => _currentTime += duration;

        public void SetDebugMode(DebugMode mode) => _debugMode = mode;

        public bool ToggleCellCulling()
        {
            _enableCellCulling = !_enableCellCulling;
            return _enableCellCulling;
        }

        public bool ToggleHiZCellCulling()
        {
            _enableCellHiZCulling = !_enableCellHiZCulling;
            return _enableCellHiZCulling;
        }

        public bool ToggleHiZCulling()
        {
            _gpuCuller.EnableHiZCulling = !_gpuCuller.EnableHiZCulling;
            return _gpuCuller.EnableHiZCulling;
        }

        // ── 렌더 ─────────────────────────────────────────────────────
        public void Render(CameraUBO cameraUBO)
        {
            bool useHiZ = _hizBuffer != null && _hizBuffer.MipChain != 0;

            if (_gpuCuller.ActiveCount == 0) return;

            EnsureFarHandles();

            _bindlessTerrainTextures.BindUBO();
            _terrainRenderShader.Bind();

            _terrainRenderShader.LoadShowGridLines(TerrainStreamingManager2.IsVisibleGridLines);
            _terrainRenderShader.LoadLandUse(LandUse?.Handle ?? 0, FarmSoilHandle, Clock?.TermTime ?? WorldClock.DEFAULT_TERM);

            // 지오메트리 유니폼 (테셀레이션·타일 윈도우·페이드·원거리 블렌딩) — 섀도맵 패스와 공유
            LoadGeometryUniforms(_terrainRenderShader);

            // HiZ 밉 체인
            if (useHiZ)
            {
                Gl.ActiveTexture(TextureUnit.Texture0 + HIZ_TEX_UNIT_BASE + HIZ_TEX_UNIT_CHAIN);
                Gl.BindTexture(TextureTarget.Texture2d, _hizBuffer.MipChain);
                _terrainRenderShader.LoadHiZNew(HIZ_TEX_UNIT_BASE + HIZ_TEX_UNIT_CHAIN);
                int activeMipCount = System.Math.Min(_hizBuffer.Levels, 16);
                _terrainRenderShader.LoadHiZMipCount(activeMipCount);
            }

            _terrainRenderShader.LoadSdfParams(
                sdfRange: 160.0f,
                featureEdge: 0.004f,   // 가장 좁은 전이폭. 멀면 픽셀 하나의 폭이 된다 (inc_sdf_near.glsl)
                isoWater: 0.087f,  // 강 반너비 ~20m
                isoMotorway: RoadHalfWidths.x / 160.0f,
                isoRoad: RoadHalfWidths.y / 160.0f,
                isoPath: RoadHalfWidths.z / 160.0f,
                riverBankWidth: 0.05f    // 강변 띠 축소
            );

            _terrainRenderShader.LoadDebugMode(_debugMode);
            _terrainRenderShader.LoadColorTexcoordScaling(800.0f);
            _terrainRenderShader.LoadSlopeBlendEdges(0.35f, 0.60f);
            _terrainRenderShader.LoadFaultParams(0.0001f, 80.0f, 0.05f, 0.7f);
            _terrainRenderShader.LoadIsDetailMap(true);

            _gpuCuller.BindSsboBuffers();
            _gpuCuller.BindCameraUbo(cameraUBO.UboHandle);

            // 간접 드로우
            Gl.PatchParameter(PatchParameterName.PatchVertices, 4);
            Gl.BindVertexArray(_quadVao);
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, _gpuCuller.DrawCmdBuffer);
            Gl.DrawElementsIndirect(PrimitiveType.Patches, DrawElementsType.UnsignedInt, System.IntPtr.Zero);
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, 0);
            Gl.BindVertexArray(0);

            // 정리
            if (useHiZ)
            {
                Gl.ActiveTexture(TextureUnit.Texture0 + HIZ_TEX_UNIT_BASE + HIZ_TEX_UNIT_CHAIN);
                Gl.BindTexture(TextureTarget.Texture2d, 0);
            }
            Gl.ActiveTexture(TextureUnit.Texture0);

            _gpuCuller.UnbindSsboBuffers();
            _terrainRenderShader.Unbind();
            _bindlessTerrainTextures.UnbindUBO();

            // 디버그
            if (_visibleCellAabbs)
                _gpuCuller._zDEBUG_Draw_AABB(cameraUBO.UboHandle, _quadVao);
        }

        // ── 섀도맵 깊이 패스 ─────────────────────────────────────────
        /// <summary>
        /// 이미 컬링된 결과(<see cref="TerrainGPUCuller.DrawCmdBuffer"/>)를 깊이만 그린다.
        /// 호출 전에 카메라 UBO 에 광원 행렬이 올라가 있고, 대상 FBO·뷰포트가 설정되어 있어야 한다.
        /// 테셀레이션 LOD 는 전역 정점 LOD SSBO(카메라 기준)를 그대로 읽으므로 화면 지형과 메시가 같다.
        /// </summary>
        public void RenderShadow(CameraUBO cameraUBO)
        {
            if (_gpuCuller.ActiveCount == 0) return;

            EnsureFarHandles();

            _bindlessTerrainTextures.BindUBO();
            _terrainShadowShader.Bind();
            LoadGeometryUniforms(_terrainShadowShader);

            _gpuCuller.BindSsboBuffers();
            _gpuCuller.BindCameraUbo(cameraUBO.UboHandle);

            Gl.PatchParameter(PatchParameterName.PatchVertices, 4);
            Gl.BindVertexArray(_quadVao);
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, _gpuCuller.DrawCmdBuffer);
            Gl.DrawElementsIndirect(PrimitiveType.Patches, DrawElementsType.UnsignedInt, System.IntPtr.Zero);
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, 0);
            Gl.BindVertexArray(0);

            _gpuCuller.UnbindSsboBuffers();
            _terrainShadowShader.Unbind();
            _bindlessTerrainTextures.UnbindUBO();
        }

        // ── 내부 ─────────────────────────────────────────────────────
        private void EnsureFarHandles()
        {
            if (_farHandle == 0)
                _farHandle = _bindlessTerrainTextures.GetOrCreateHandle(_streamingManager.FarTerrainTextureId);
            if (_farNormalHandle == 0)
                _farNormalHandle = _bindlessTerrainTextures.GetOrCreateHandle(_streamingManager.FarTerrainNormalTextureId);
        }

        /// <summary>
        /// 지오메트리(vert/tcs/tes)가 쓰는 유니폼. 화면 패스와 섀도맵 패스가 반드시 같은 값을 써야
        /// 두 패스의 지형 메시가 일치한다. 셰이더가 Bind() 된 상태에서 호출한다.
        /// </summary>
        private void LoadGeometryUniforms(TerrainRenderShader shader)
        {
            // 페이드
            shader.LoadFadeStartTime(_tileWindowUploader.FadeStartTime);
            shader.LoadFadeDuration(_tileWindowUploader.FadeDuration);
            shader.LoadFarWorldParam(FAR_WORLD_ORIGIN, FAR_WORLD_ORIGIN, FAR_WORLD_SIZE, FAR_WORLD_SIZE);
            shader.LoadFarHeightHandle(_farHandle);
            shader.LoadFarNormalHandle(_farNormalHandle);

            // 테셀레이션
            shader.LoadTessParams(
                TerrainGPUCuller.TESS_MIN,
                TerrainGPUCuller.TESS_MAX,
                TerrainGPUCuller.DIST_MIN,
                TerrainGPUCuller.DIST_MAX);

            // 타일 윈도우 / 컬링 옵션
            shader.LoadUseCellCulling(false);
            shader.LoadUseCellHiZCulling(false);
            shader.LoadMinTile(_tileWindowUploader.MinTileX, _tileWindowUploader.MinTileY);
            shader.LoadOuterBlendStart(0.8f);
            shader.LoadDepthRange(100_000f);
        }

        // ── 해제 ─────────────────────────────────────────────────────
        public void Dispose()
        {
            _terrainShadowShader?.Dispose();
            _terrainRenderShader?.Dispose();
            _terrainCullComputeShader?.Dispose();
        }
    }
}