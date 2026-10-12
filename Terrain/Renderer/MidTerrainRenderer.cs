using Camera3d;
using Common;
using Geometry;
using Occlusion;
using OpenGL;
using Terrain.Loader2;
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

        // ── 외부 참조 ────────────────────────────────────────────────
        private readonly TerrainStreamingManager2 _streamingManager;
        private readonly TerrainTextureSet _textureSet;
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

        public bool VisibleCellAabbs
        {
            get => _visibleCellAabbs;
            set => _visibleCellAabbs = value;
        }

        public bool EnableCellCulling => _enableCellCulling;
        public bool EnableCellHiZCulling => _enableCellHiZCulling;

        // ── 공개 접근자 ──────────────────────────────────────────────
        public TerrainGPUCuller GPUCuller => _gpuCuller;
        public TerrainCullComputeShader ComputeShader => _terrainCullComputeShader;

        // ── 생성자 ───────────────────────────────────────────────────
        public MidTerrainRenderer(
            TerrainStreamingManager2 streamingManager,
            TerrainTextureSet textureSet,
            TerrainGPUCuller gpuCuller,
            TerrainTileWindowUploader tileWindowUploader,
            HierarchyZBuffer hizBuffer,
            FarTerrainRenderer farTerrainRenderer,
            uint quadVao)
        {
            _streamingManager = streamingManager;
            _textureSet = textureSet;
            _gpuCuller = gpuCuller;
            _tileWindowUploader = tileWindowUploader;
            _hizBuffer = hizBuffer;
            _farTerrainRenderer = farTerrainRenderer;
            _quadVao = quadVao;

            _terrainCullComputeShader = new TerrainCullComputeShader(StrRes.PROJECT_PATH);
            _terrainRenderShader = new TerrainRenderShader(StrRes.PROJECT_PATH);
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

            ulong farHandle = _textureSet.GetOrCreateHandle(_farTerrainRenderer.FarTerrainTexId);
            ulong farNormalHandle = _textureSet.GetOrCreateHandle(_farTerrainRenderer.FarTerrainNormalTexId);

            _textureSet.BindUBO();
            _terrainRenderShader.Bind();


            // 페이드 유니폼
            _terrainRenderShader.LoadCurrentTime(_tileWindowUploader.Time);
            _terrainRenderShader.LoadFadeStartTime(_tileWindowUploader.FadeStartTime);
            _terrainRenderShader.LoadFadeDuration(_tileWindowUploader.FadeDuration);
            _terrainRenderShader.LoadFarWorldParam(FAR_WORLD_ORIGIN, FAR_WORLD_ORIGIN, FAR_WORLD_SIZE, FAR_WORLD_SIZE);
            _terrainRenderShader.LoadFarHeightHandle(farHandle);
            _terrainRenderShader.LoadFarNormalHandle(farNormalHandle);
            ulong featureHandle = _streamingManager.FeatureStreamer
                .GetHandle(_streamingManager.CurrentTileX, _streamingManager.CurrentTileY);
            _terrainRenderShader.LoadFeatureHandle(featureHandle);

            // 중거리 Mid 핸들
            if (_streamingManager.IsMidReady)
            {
                int cx = _streamingManager.CurrentTileX;
                int cy = _streamingManager.CurrentTileY;

                _terrainRenderShader.LoadMidElevHandle(
                    _streamingManager.GetMidElevHandle(cx, cy));
                _terrainRenderShader.LoadMidNormalHandle(
                    _streamingManager.GetMidNormalHandle(cx, cy));

                // 타일 월드 원점 (Mid 1장 = 1024m)
                _terrainRenderShader.LoadMidWorldBounds(
                    cx * 1024f, cy * 1024f, 1024f);
            }

            // HiZ 밉 체인
            if (useHiZ)
            {
                Gl.ActiveTexture(TextureUnit.Texture0 + HIZ_TEX_UNIT_BASE + HIZ_TEX_UNIT_CHAIN);
                Gl.BindTexture(TextureTarget.Texture2d, _hizBuffer.MipChain);
                _terrainRenderShader.LoadHiZNew(HIZ_TEX_UNIT_BASE + HIZ_TEX_UNIT_CHAIN);
                int activeMipCount = System.Math.Min(_hizBuffer.Levels, 16);
                _terrainRenderShader.LoadHiZMipCount(activeMipCount);
            }


            // 렌더 파라미터
            _terrainRenderShader.LoadTessParams(
                TerrainGPUCuller.TESS_MIN,
                TerrainGPUCuller.TESS_MAX,
                TerrainGPUCuller.DIST_MIN,
                TerrainGPUCuller.DIST_MAX);

            _terrainRenderShader.LoadCurrentTime(_currentTime);
            _terrainRenderShader.LoadDebugMode(_debugMode);
            _terrainRenderShader.LoadColorTexcoordScaling(800.0f);
            _terrainRenderShader.LoadSlopeBlendEdges(0.35f, 0.60f);
            _terrainRenderShader.LoadFaultParams(0.0001f, 80.0f, 0.05f, 0.7f);
            _terrainRenderShader.LoadRiverEdgeDist(14);
            _terrainRenderShader.LoadIsDetailMap(true);
            _terrainRenderShader.LoadHeightThresholds(100f, 300f, 500f, 800f, 1200f);
            _terrainRenderShader.LoadUseCellCulling(false);
            _terrainRenderShader.LoadUseCellHiZCulling(false);
            _terrainRenderShader.LoadMinTile(_tileWindowUploader.MinTileX, _tileWindowUploader.MinTileY);
            _terrainRenderShader.LoadOuterBlendStart(0.8f);
            _terrainRenderShader.LoadDepthRange(100_000f);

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
            _textureSet.UnbindUBO();

            // 디버그
            if (_visibleCellAabbs)
                _gpuCuller._zDEBUG_Draw_AABB(cameraUBO.UboHandle, _quadVao);
        }

        // ── 해제 ─────────────────────────────────────────────────────
        public void Dispose()
        {
            _terrainRenderShader?.Dispose();
            _terrainCullComputeShader?.Dispose();
        }
    }
}