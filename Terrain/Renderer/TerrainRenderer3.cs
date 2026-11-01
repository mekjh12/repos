using Camera3d;
using Common;
using Common.Abstractions;
using Geometry;
using Noise;
using Occlusion;
using OpenGL;
using System;
using System.IO;
using Terrain.Loader2;
using Terrain.Streamer;
using UiText2;
using ZetaExt;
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
        private const float NEAR_CULL_INSET = 50f;      // 약간 안쪽으로 여분 설정

        TerrainParamBlock _terrainParams = new TerrainParamBlock();

        // 스텐실 비트
        private const uint STENCIL_HIGH = 0x01;
        private const uint STENCIL_LOW = 0x02;

        // ── 공유 리소스 ──────────────────────────────────────────────
        private readonly TerrainStreamingManager2 _streamingManager;
        private readonly HierarchyZBuffer _hizBuffer;
        private readonly BindlessTerrainTextures _bindlessTerrainTextures;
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

        // ── 렌더링 유무 ──────────────────────────────────────────────
        public bool IsRenderNearTerrain { get; set; } = false;
        public bool IsRenderMidTerrain { get; set; } = true;
        public bool IsRenderFarTerrain { get; set; } = false;

        /// <summary>
        /// 중거리 고해상도(Mid) 높이맵 사용 여부.
        /// MidTerrainStreamer 가 보류 상태라 현재는 참조되지 않는다.
        /// </summary>
        public bool UseMidElev { get; set; } = true;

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

        public BindlessTerrainTextures BindlessTerrainTextures => _bindlessTerrainTextures;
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
            _bindlessTerrainTextures = new BindlessTerrainTextures();
            _bindlessTerrainTextures[TerrainTextureSlot.Fault] = FaultTextureMapGenerator.Generate(512, 512, 45);

            BindlessTerrainTextures.GenerateGlslHeader(StrRes.PROJECT_PATH + "\\Terrain\\GpuShader");

            _terrainParams.Upload();

            _gpuCuller = new TerrainGPUCuller(_hizBuffer, (uint)_indexCount);
            _tileWindowUploader = new TerrainTileWindowUploader(_streamingManager, _gpuCuller);

            // 렌더러 생성
            _farRenderer = new FarTerrainRenderer(_bindlessTerrainTextures);
            _nearRenderer = new NearTerrainRenderer(_streamingManager, _bindlessTerrainTextures, _quadVao, _indexCount);
            _midRenderer = new MidTerrainRenderer(
                _streamingManager, _bindlessTerrainTextures, _gpuCuller,
                _tileWindowUploader, _hizBuffer, _farRenderer, _quadVao);
        }

        // ── 공개 메서드 ──────────────────────────────────────────────
        public bool ToggleCellCulling() => _midRenderer.ToggleCellCulling();
        public bool ToggleHiZCellCulling() => _midRenderer.ToggleHiZCellCulling();
        public bool ToggleHiZCulling() => _midRenderer.ToggleHiZCulling();

        /// <summary>윈도우 이동과 무관하게 현재 49개 타일을 다시 업로드한다.</summary>
        public void ForceReuploadAabbs()
            => _tileWindowUploader.UploadAabbs(isWindowChange: false);

        // ── Update ───────────────────────────────────────────────────
        /// <summary>
        /// 매 프레임 호출. 타일 윈도우 갱신 → 핸들 업로드 → GPU 컬링 디스패치 → 원거리 갱신 순으로 진행한다.
        /// </summary>
        public void Update(float duration, Camera camera, CameraUBO cameraUBO,
                   Matrix4x4f vp, Matrix4x4f view,
                   Polyhedron viewFrustum, HierarchyZBuffer hiZBuffer)
        {
            _midRenderer.Tick(duration);
            _tileWindowUploader.Tick(duration);   // 페이드 타이머 누적

            _vp = vp;
            _view = view;
            _frustumPlanes = viewFrustum.Planes;

            _nearRenderer.SetFrustumPlanes(_frustumPlanes);

            // ── 타일 윈도우 갱신 ─────────────────────────────────────
            // 중심 타일이 바뀌면 다음 블록에서 윈도우 전체를 다시 올리도록 플래그를 내린다.
            IsChangedTile = _tileWindowUploader.UpdateTileCoords();
            if (IsChangedTile) _aabbUploaded = false;

            // SSBO 인덱스 기준점(7×7 윈도우 좌하단). 셰이더의 tileIdx 계산에 쓰인다.
            _gpuCuller.SetMinTile(_tileWindowUploader.MinTileX, _tileWindowUploader.MinTileY);

            // 윈도우 이동 직후 1회: 경계 이음새 보정 + AABB·핸들·타일 상태 전체 업로드.
            // isWindowChange=true 경로라 FadeIn/FadeOut 분류와 페이드 타이머가 여기서 정해진다.
            if (!_aabbUploaded)
            {
                StitchWindowEdges();
                _tileWindowUploader.UploadAabbs();
                _aabbUploaded = true;
            }

            // 페이드아웃이 끝나면 49개만 다시 올리고 이탈 타일을 해제한다.
            // 주의: UploadAabbs(false)는 페이드 상태를 초기화하므로 페이드 도중에는 호출하지 말 것.
            if (_aabbUploaded && _tileWindowUploader.IsFadeOutFinished())
            {
                _tileWindowUploader.UploadAabbs(isWindowChange: false);
                _streamingManager.ReleaseRetiredTiles();
            }

            // Feature SDF는 비동기 스트리머라 윈도우 업로드 시점엔 핸들이 0일 수 있다.
            // (elev/normal은 동기라 업로드 시점에 이미 유효하다)
            // 타일 좌표가 그대로면 위 블록이 다시 돌지 않으므로, 매 프레임 SDF 핸들만 재확인해
            // 바뀐 경우에만 binding=6 버퍼를 갱신한다. 타일 상태·페이드는 건드리지 않는다.
            // 은퇴 타일 해제로 핸들이 0이 되는 경우도 여기서 반영된다.
            if (_aabbUploaded) _tileWindowUploader.RefreshSdfHandles();

            // ── GPU 컴퓨트 컬링 디스패치 ─────────────────────────────
            if (_aabbUploaded)
            {
                _gpuCuller.SetUseCellHiZCulling(_midRenderer.EnableCellHiZCulling);
                _gpuCuller.SetDispatchPlanes(_frustumPlanes);
                _gpuCuller.SetViewProjMatrix(_vp);
                _gpuCuller.SetViewMatrix(_view);
                _gpuCuller.SetPyramidSsboId(_streamingManager.MidPyramidSsboId);
                _gpuCuller.SetCurvatureSsboId(_streamingManager.CurvatureSsboId);

                // 피라미드 SSBO가 준비되기 전에는 셀 단위 컬링을 끈다(타일 단위만 수행).
                _gpuCuller.SetUseCellCulling(
                    _streamingManager.IsPyramidSsboReady && _midRenderer.EnableCellCulling);
                _gpuCuller.Dispatch(_midRenderer.ComputeShader);
            }

            _gpuCuller.PrecomputeSharedEdgeTess(cameraUBO.UboHandle);

            // ── 원거리 지형 갱신 ─────────────────────────────────────
            _currentRegionX = (int)(camera.Position.x / TERRAIN_REGION_WIDTH) + TERRAIN_REGION_COORD_OFFSET;
            _currentRegionY = (int)(camera.Position.y / TERRAIN_REGION_WIDTH) + TERRAIN_REGION_COORD_OFFSET;
            _farRenderer.Update(camera, viewFrustum, _currentRegionX, _currentRegionY);
        }

        // ── Render ───────────────────────────────────────────────────
        public void Render(Camera camera, CameraUBO cameraUBO, Matrix4x4f vp, uint cameraUbo)
        {
            // 지형 관련 UBO 바인딩
            _terrainParams.Rebind();

            Gl.Enable(EnableCap.StencilTest);

            // ── 패스 1: 근거리 존 → HIGH 비트 쓰기 ─────────────────
            Gl.StencilMask(STENCIL_HIGH);
            Gl.StencilFunc(StencilFunction.Always, (int)STENCIL_HIGH, 0xFF);
            Gl.StencilOp(StencilOp.Keep, StencilOp.Keep, StencilOp.Replace);

            if (IsRenderNearTerrain)
            {
                camera.NEAR = 0.1f;
                camera.FAR = 10_000;
                cameraUBO.UpdateCameraUbo(camera);
                _nearRenderer.Render(camera, cameraUBO);
            }

            // ── 패스 2: 중거리 → HIGH 비트 없는 곳만, LOW 비트 쓰기 ─
            Gl.StencilMask(STENCIL_LOW);
            Gl.StencilFunc(StencilFunction.Equal, (int)STENCIL_LOW, STENCIL_HIGH);
            Gl.StencilOp(StencilOp.Keep, StencilOp.Keep, StencilOp.Replace);

            if (IsRenderMidTerrain && _aabbUploaded)
            {
                _gpuCuller.SetCamera(camera);
                _gpuCuller.BindCameraUbo(cameraUBO.UboHandle);

                // curvature 구조가 조금 이상함. 나중에 정리 필요
                _streamingManager.BindCurvatureSSBO(8);

                if (camera.Distance < 1000)
                {
                    camera.NEAR = 0.1f;
                    camera.FAR = 10_000;
                }
                else
                {
                    camera.NEAR = 500;
                    camera.FAR = 100_000;
                }
                cameraUBO.UpdateCameraUbo(camera);
                _midRenderer.Render(cameraUBO);


                _streamingManager.UnbindCurvatureSSBO(8);
            }

            // ── 패스 3: HIGH·LOW 둘 다 0인 곳만 원거리 ─────────────
            if (IsRenderFarTerrain)
                RenderFarPass(camera, cameraUBO);

            // ── 정리 ─────────────────────────────────────────────────
            Gl.StencilMask(0xFF);
            Gl.Disable(EnableCap.StencilTest);

            // 디버그
            zDEBUG_DrawAll(camera.Width / 2, camera.Width, camera.Height,
                           camera.PivotPosition.x, camera.PivotPosition.y);
        }

        // ── 내부 ─────────────────────────────────────────────────────

        /// <summary>
        /// 원거리 패스. 근거리·중거리가 덮지 않은 픽셀만 그린다.
        /// 로드가 끝난 타일로 이루어진 최대 사각형을 근거리 컬 영역으로 지정해
        /// 중복 렌더를 피한다.
        /// </summary>
        private void RenderFarPass(Camera camera, CameraUBO cameraUBO)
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

            _bindlessTerrainTextures.BindUBO();
            _farRenderer.Render(camera, cameraUBO, _streamingManager, camera.NEAR, camera.FAR);
            _bindlessTerrainTextures.UnbindUBO();
        }

        /// <summary>
        /// 인접 타일 높이맵의 경계 한 줄을 복사해 이음새를 없앤다.
        /// 타일마다 독립적으로 로드되므로 경계 텍셀이 어긋나 틈이 보이는 것을 막는다.
        /// </summary>
        private void StitchWindowEdges()
        {
            BufferTarget TEX2D = (BufferTarget)Gl.TEXTURE_2D;
            const int R = 3;    // 윈도우 반경
            const int N = 33;   // 타일 높이맵 한 변의 텍셀 수

            int bx = _streamingManager.CurrentTileX;
            int by = _streamingManager.CurrentTileY;

            // X 방향: 왼쪽 타일의 오른쪽 끝 열 → 현재 타일의 왼쪽 끝 열
            for (int y = by - R; y <= by + R; y++)
                for (int x = bx - R + 1; x <= bx + R; x++)
                {
                    uint src = _streamingManager.GetElevTexture(x - 1, y);
                    uint dst = _streamingManager.GetElevTexture(x, y);
                    if (src == 0 || dst == 0) continue;
                    Gl.CopyImageSubData(src, TEX2D, 0, N - 1, 0, 0,
                                        dst, TEX2D, 0, 0, 0, 0, 1, N, 1);
                }

            // Y 방향: 아래 타일의 위쪽 끝 행 → 현재 타일의 아래쪽 끝 행
            for (int y = by - R + 1; y <= by + R; y++)
                for (int x = bx - R; x <= bx + R; x++)
                {
                    uint src = _streamingManager.GetElevTexture(x, y - 1);
                    uint dst = _streamingManager.GetElevTexture(x, y);
                    if (src == 0 || dst == 0) continue;
                    Gl.CopyImageSubData(src, TEX2D, 0, 0, N - 1, 0,
                                        dst, TEX2D, 0, 0, 0, 0, N, 1, 1);
                }
        }

        // ── 해제 ─────────────────────────────────────────────────────
        public void Dispose()
        {
            if (_quadVao != 0) Gl.DeleteVertexArrays(_quadVao);
            if (_quadEbo != 0) Gl.DeleteBuffers(_quadEbo);

            _terrainParams?.Dispose();
            _nearRenderer?.Dispose();
            _midRenderer?.Dispose();
            _gpuCuller?.Dispose();
            _bindlessTerrainTextures?.Dispose();
        }
    }
}