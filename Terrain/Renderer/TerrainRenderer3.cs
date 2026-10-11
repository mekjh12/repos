using Camera3d;
using Common;
using Common.Abstractions;
using Geometry;
using Noise;
using Occlusion;
using OpenGL;
using System;
using Terrain.Loader2;
using UiText2;
using static Terrain.TerrainRenderShader;

namespace Terrain
{
    /// <summary>
    /// 근거리·중거리·원거리 지형 렌더링을 조율한다.
    /// 실제 렌더 로직은 <see cref="NearTerrainRenderer"/>,
    /// <see cref="MidTerrainRenderer"/>, <see cref="FarTerrainRenderer"/>에 위임한다.
    /// </summary>
    public partial class TerrainRenderer3 : IDisposable
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const float TERRAIN_REGION_WIDTH = Constants.TERRAIN_REGION_SIZE;
        private const int TERRAIN_REGION_COORD_OFFSET = 4;
        private const int TILE_LOW_SIZE = Constants.TERRAIN_TILE_SIZE_LOW;
        private const float NEAR_CULL_INSET = 50f;

        // 스텐실 비트
        private const uint STENCIL_HIGH = 0x01;
        private const uint STENCIL_LOW = 0x02;

        // ── 공유 리소스 ──────────────────────────────────────────────
        private readonly TerrainStreamingManager2 _streamingManager;
        private readonly HierarchyZBuffer _hizBuffer;
        private readonly TerrainTextureSet _textureSet;
        private readonly TerrainTileWindowUploader _tileWindowUploader;
        private readonly TerrainGPUCuller _gpuCuller;

        // ── 렌더러 ───────────────────────────────────────────────────
        private readonly NearTerrainRenderer _nearRenderer;
        private readonly MidTerrainRenderer _midRenderer;
        private readonly FarTerrainRenderer _farRenderer;

        // ── 메시 ─────────────────────────────────────────────────────
        private readonly uint _quadVao;
        private readonly uint _quadEbo;
        private readonly int _indexCount;

        // ── 프레임 상태 ──────────────────────────────────────────────
        private Matrix4x4f _vp;
        private Matrix4x4f _view;
        private Plane[] _frustumPlanes;
        private bool _aabbUploaded = false;
        private int _currentRegionX;
        private int _currentRegionY;

        // ── 속성 ─────────────────────────────────────────────────────
        public bool IsChangedTile { get; private set; }
        public int CurrentTileX => _tileWindowUploader.CurrentTileX;
        public int CurrentTileY => _tileWindowUploader.CurrentTileY;
        public uint QuadVao => _quadVao;
        public int IndexCount => _indexCount;

        public bool VisibleCellAabbs
        {
            get => _midRenderer.VisibleCellAabbs;
            set => _midRenderer.VisibleCellAabbs = value;
        }

        public TerrainTextureSet Textures => _textureSet;
        public TerrainGPUCuller TerrainGPUCuller => _gpuCuller;
        public TerrainCullComputeShader ComputeShader => _midRenderer.ComputeShader;

        // ── 생성자 ───────────────────────────────────────────────────
        public TerrainRenderer3(TerrainStreamingManager2 streamingManager, HierarchyZBuffer hiZBuffer)
        {
            _streamingManager = streamingManager;
            _hizBuffer = hiZBuffer;

            // 메시 생성
            TerrainPatchMeshFactory.QuadPatchMesh(out _quadVao, out _quadEbo, out _indexCount);

            // 공유 리소스
            _textureSet = new TerrainTextureSet();
            _textureSet.Fault = FaultTextureMapGenerator.Generate(512, 512, 45);

            _gpuCuller = new TerrainGPUCuller(_hizBuffer, (uint)_indexCount);
            _tileWindowUploader = new TerrainTileWindowUploader(_streamingManager, _gpuCuller);

            //InitializeDebug();

            // 렌더러 생성
            _farRenderer = new FarTerrainRenderer(_textureSet);
            _nearRenderer = new NearTerrainRenderer(_streamingManager, _textureSet, _quadVao, _indexCount);
            _midRenderer = new MidTerrainRenderer(
                _streamingManager, _textureSet, _gpuCuller,
                _tileWindowUploader, _hizBuffer, _farRenderer, _quadVao);
        }

        // ── 공개 메서드 ──────────────────────────────────────────────
        public bool ToggleCellCulling() => _midRenderer.ToggleCellCulling();
        public bool ToggleHiZCellCulling() => _midRenderer.ToggleHiZCellCulling();
        public bool ToggleHiZCulling() => _midRenderer.ToggleHiZCulling();

        public void SetFarTerrainTexture(uint farTexId, uint farNormalTexId)
        {
            _farRenderer.SetFarTerrainTexture(farTexId, farNormalTexId);
            _farRenderer.SetFeatureTexture(_farRenderer.FarTerrainFeatureTexId);
        }

        // ── Update ───────────────────────────────────────────────────
        public void Update(float duration, Camera camera, CameraUBO cameraUBO,
                           Matrix4x4f vp, Matrix4x4f view,
                           Polyhedron viewFrustum, HierarchyZBuffer hiZBuffer)
        {
            _midRenderer.Tick(duration);
            _tileWindowUploader.Tick(duration);

            _vp = vp;
            _view = view;
            _frustumPlanes = viewFrustum.Planes;

            _nearRenderer.SetFrustumPlanes(_frustumPlanes);

            // ── 타일 윈도우 갱신 ─────────────────────────────────────
            IsChangedTile = _tileWindowUploader.UpdateTileCoords();
            if (IsChangedTile) _aabbUploaded = false;

            _gpuCuller.SetMinTile(_tileWindowUploader.MinTileX, _tileWindowUploader.MinTileY);

            if (_streamingManager.IsLowReady && !_aabbUploaded)
            {
                StitchWindowEdges();
                _tileWindowUploader.UploadAabbs();
                _aabbUploaded = true;

                // ── 임시 디버그 ──
                int featureCount = _streamingManager.FeatureStreamer.CacheCount;
                Console.WriteLine($"[DBG] UploadAabbs 시점 feature cache={featureCount}");
                // ─────────────────
            }

            if (_aabbUploaded && _tileWindowUploader.IsFadeOutFinished())
            {
                _tileWindowUploader.UploadAabbs(isWindowChange: false);
                _streamingManager.ReleaseRetiredTiles();
            }

            // ── GPU 컴퓨트 컬링 디스패치 ─────────────────────────────
            if (_aabbUploaded)
            {
                _gpuCuller.SetUseCellHiZCulling(_midRenderer.EnableCellHiZCulling);
                _gpuCuller.SetDispatchPlanes(_frustumPlanes);
                _gpuCuller.SetViewProjMatrix(_vp);
                _gpuCuller.SetViewMatrix(_view);
                _gpuCuller.SetPyramidSsboId(_streamingManager.PyramidSsboId);
                _gpuCuller.SetCurvatureSsboId(_streamingManager.CurvatureSsboId);
                _gpuCuller.SetUseCellCulling(_streamingManager.IsPyramidSsboReady && _midRenderer.EnableCellCulling);
                _gpuCuller.Dispatch(_midRenderer.ComputeShader);
            }

            _gpuCuller.PrecomputeSharedEdgeTess(cameraUBO.UboHandle);

            // ── 원거리 지형 갱신 ─────────────────────────────────────
            _currentRegionX = (int)(camera.Position.x / TERRAIN_REGION_WIDTH) + TERRAIN_REGION_COORD_OFFSET;
            _currentRegionY = (int)(camera.Position.y / TERRAIN_REGION_WIDTH) + TERRAIN_REGION_COORD_OFFSET;
            _farRenderer.Update(camera, viewFrustum, _currentRegionX, _currentRegionY);
        }

        // ── Render ───────────────────────────────────────────────────
        public void Render(Camera camera, CameraUBO cameraUBO, Matrix4x4f vp, uint cameraUbo,
                           bool isRenderFarTerrain = true)
        {
            int width = camera.Width;
            int height = camera.Height;

            Gl.Enable(EnableCap.StencilTest);

            // ── 패스 1: 근거리 존 → HIGH 비트 쓰기 ─────────────────
            Gl.StencilMask(STENCIL_HIGH);
            Gl.StencilFunc(StencilFunction.Always, (int)STENCIL_HIGH, 0xFF);
            Gl.StencilOp(StencilOp.Keep, StencilOp.Keep, StencilOp.Replace);
            _nearRenderer.Render(camera, cameraUBO);

            // ── 패스 2: 중거리 → HIGH 비트 없는 곳만, LOW 비트 쓰기 ─
            _gpuCuller.SetCamera(camera);
            _gpuCuller.BindCameraUbo(cameraUBO.UboHandle);

            Gl.StencilMask(STENCIL_LOW);
            Gl.StencilFunc(StencilFunction.Equal, (int)STENCIL_LOW, STENCIL_HIGH);
            Gl.StencilOp(StencilOp.Keep, StencilOp.Keep, StencilOp.Replace);
            if (_aabbUploaded) _midRenderer.Render(cameraUBO);

            // ── 패스 3: HIGH·LOW 둘 다 0인 곳만 원거리 ─────────────
            if (isRenderFarTerrain)
            {
                Gl.StencilMask(0x00);
                Gl.StencilFunc(StencilFunction.Equal, 0, STENCIL_HIGH | STENCIL_LOW);
                Gl.StencilOp(StencilOp.Keep, StencilOp.Keep, StencilOp.Keep);

                if (_aabbUploaded &&
                    _tileWindowUploader.TryGetLargestLoadedRect(
                        out int rMinX, out int rMinY, out int rMaxX, out int rMaxY))
                {
                    _farRenderer.SetNearCullRect(
                        rMinX * TILE_LOW_SIZE + NEAR_CULL_INSET,
                        rMinY * TILE_LOW_SIZE + NEAR_CULL_INSET,
                        rMaxX * TILE_LOW_SIZE - NEAR_CULL_INSET,
                        rMaxY * TILE_LOW_SIZE - NEAR_CULL_INSET);
                }
                else
                {
                    _farRenderer.DisableNearCull();
                }

                _textureSet.BindUBO();
                _farRenderer.Render(camera, cameraUBO, camera.NEAR, camera.FAR);
                _textureSet.UnbindUBO();
            }

            // ── 정리 ─────────────────────────────────────────────────
            Gl.StencilMask(0xFF);
            Gl.Disable(EnableCap.StencilTest);

            // 디버그
            int halfWidth = camera.Width / 2;
            zDEBUG_DrawAll(halfWidth, camera.Width, camera.Height,
                           camera.PivotPosition.x, camera.PivotPosition.y);
        }

        // ── 내부 ─────────────────────────────────────────────────────
        private void StitchWindowEdges()
        {
            BufferTarget TEX2D = (BufferTarget)Gl.TEXTURE_2D;
            const int R = 3;
            const int N = 33;
            int bx = _streamingManager.CurrentTileX;
            int by = _streamingManager.CurrentTileY;

            for (int y = by - R; y <= by + R; y++)
                for (int x = bx - R + 1; x <= bx + R; x++)
                {
                    uint src = _streamingManager.GetElevTexture(x - 1, y);
                    uint dst = _streamingManager.GetElevTexture(x, y);
                    if (src == 0 || dst == 0) continue;
                    Gl.CopyImageSubData(src, TEX2D, 0, N - 1, 0, 0, dst, TEX2D, 0, 0, 0, 0, 1, N, 1);
                }

            for (int y = by - R + 1; y <= by + R; y++)
                for (int x = bx - R; x <= bx + R; x++)
                {
                    uint src = _streamingManager.GetElevTexture(x, y - 1);
                    uint dst = _streamingManager.GetElevTexture(x, y);
                    if (src == 0 || dst == 0) continue;
                    Gl.CopyImageSubData(src, TEX2D, 0, 0, N - 1, 0, dst, TEX2D, 0, 0, 0, 0, N, 1, 1);
                }
        }

        // ── 해제 ─────────────────────────────────────────────────────
        public void Dispose()
        {
            if (_quadVao != 0) Gl.DeleteVertexArrays(_quadVao);
            if (_quadEbo != 0) Gl.DeleteBuffers(_quadEbo);
            _nearRenderer?.Dispose();
            _midRenderer?.Dispose();
        }
    }
}