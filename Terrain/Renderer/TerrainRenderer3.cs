using Camera3d;
using Common;
using Common.Abstractions;
using Geometry;
using Noise;
using Occlusion;
using OpenGL;
using System;
using Terrain.Grass;
using Terrain.Loader2;
using Terrain.Plant;
using Terrain.Streamer;
using ZetaExt;   // GpuTimerManager / PerfTimer — 풀과 근거리 지형의 시간

namespace Terrain
{
    /// <summary>
    /// 근거리·중거리·원거리 지형 렌더링을 조율한다.
    /// 실제 렌더 로직은 <see cref="NearTerrainRenderer"/>,
    /// <see cref="MidTerrainRenderer"/>, <see cref="FarTerrainRenderer"/>에 위임한다.
    /// <para>
    /// ※ 그리는 순서: 원거리 → (깊이 지우기) → 근거리 → 중거리
    ///   원거리는 클립 범위(500m~)가 달라 깊이를 근거리와 비교할 수 없으므로, 먼저 그리고 깊이만 지운다.
    ///   그 뒤 하드웨어 깊이 버퍼에는 근·중거리 클립 값만 남아, 이어서 그리는 나무·캐릭터·물리 물체가
    ///   원거리를 가리기 위해 스텐실을 써 둘 필요가 없다.
    ///   대가: 불러온 타일 사각형(근거리 컬 영역) 밖의 원거리 중 가까운 산·나무에 가려질 픽셀도 셰이딩한다.
    /// </para>
    /// <para>
    /// ※ 카메라 클립 범위(NEAR/FAR)
    ///   패스마다 클립 범위가 다르므로 각 패스는 잠깐 바꿨다가 반드시 원래 값으로 되돌린다.
    ///   (이전에는 중거리 패스의 값(예: NEAR=500)이 프레임을 넘어 남아,
    ///    다음 프레임의 프러스텀이 카메라 앞 500m 를 잘라내는 문제가 있었다)
    ///   프러스텀 평면도 해당 패스의 클립 범위로 만든다.
    /// </para>
    /// </summary>
    public partial class TerrainRenderer3 : IDisposable
    {
        // =================================================================
        //  상수
        // =================================================================

        private const float TERRAIN_REGION_WIDTH = Constants.TERRAIN_REGION_SIZE;  // 원거리 리전 한 변 [m]
        private const int TERRAIN_REGION_COORD_OFFSET = 4;                         // 리전 좌표 오프셋 (음수 방지)
        private const int TILE_LOW_SIZE = Constants.TERRAIN_TILE_SIZE_LOW;         // 저해상도 타일 한 변 [m]
        private const float NEAR_CULL_INSET = 50f;                                 // 원거리 근거리 컬 사각형을 안쪽으로 들이는 여분 [m]

        // ── 패스별 클립 범위 ─────────────────────────────────────────
        private const float MID_PASS_SWITCH_DISTANCE = 1000f;      // 카메라 거리 이 미만이면 중거리도 근접 클립
        private const float MID_PASS_FAR_NEAR = 500f;              // 중거리 패스 NEAR (카메라 원거리)
        private const float MID_PASS_FAR_FAR = 100_000f;           // 중거리 패스 FAR (카메라 원거리)

        // ── 스텐실 비트 ──────────────────────────────────────────────
        private const uint STENCIL_HIGH = 0x01;                    // 근거리가 그린 픽셀 (중거리는 건너뛴다)
        private const uint STENCIL_LOW = 0x02;                     // 중거리가 그린 픽셀

        /// <summary>
        /// (더 이상 필요 없음) 원거리를 마지막에 그리던 때, 원거리를 가리는 것(나무·캐릭터)이 써 두던 스텐실 비트.
        /// 지금은 원거리를 맨 먼저 그리므로 쓸 필요가 없다. 나무·캐릭터의 스텐실 쓰기를 지운 뒤 함께 삭제한다.
        /// </summary>
        public const uint STENCIL_OCCLUDES_FAR = STENCIL_LOW;

        // =================================================================
        //  멤버변수
        // =================================================================

        // ── 공유 리소스 ──────────────────────────────────────────────
        private readonly TerrainParamBlock _terrainParams = new TerrainParamBlock();   // 지형 공통 파라미터 UBO
        private readonly TerrainStreamingManager2 _streamingManager;                   // 타일·존 스트리밍
        private readonly HierarchyZBuffer _hizBuffer;                                  // HiZ 컬링 버퍼
        private readonly BindlessTerrainTextures _bindlessTerrainTextures;             // 지형 텍스처 (바인드리스)
        private readonly TerrainTileWindowUploader _tileWindowUploader;                // 7×7 타일 윈도우 업로드
        private readonly TerrainGPUCuller _gpuCuller;                                  // 중거리 GPU 컬링

        // ── 렌더러 ───────────────────────────────────────────────────
        private readonly NearTerrainRenderer _nearRenderer;    // 근거리 존
        private readonly MidTerrainRenderer _midRenderer;      // 중거리 (GPU 컬링 → 간접 드로우)
        private readonly LandUseMap _landUse = new LandUseMap();       // 먼 논밭과 마을의 흙바닥
        private readonly FarTerrainRenderer _farRenderer;      // 원거리 리전
        private readonly GrassGround _grassGround;             // 풀밭의 밀도와 색 (지형과 풀이 함께 읽는 UBO)
        private readonly PlantRenderer _plantRenderer;         // 포기로 심는 풀 (근거리 패스에서 그림)

        // ── 메시 ─────────────────────────────────────────────────────
        private readonly uint _quadVao;                        // 패치 사각형 VAO
        private readonly uint _quadEbo;                        // 패치 사각형 EBO
        private readonly int _indexCount;                      // 패치 인덱스 수

        // ── 프레임 상태 ──────────────────────────────────────────────
        private Matrix4x4f _vp;                                // 중거리 패스 클립 기준 VP (GPU 컬링용)
        private Matrix4x4f _view;                              // 뷰 행렬 (GPU 컬링용)
        private Plane[] _frustumPlanes;                        // 중거리 패스 클립 기준 프러스텀 (GPU 컬링용)
        private bool _aabbUploaded = false;                    // 현재 윈도우의 AABB·핸들을 올렸는가
        private int _currentRegionX;                           // 카메라가 있는 원거리 리전 X
        private int _currentRegionY;                           // 카메라가 있는 원거리 리전 Y
        private bool _lastShowGridLines;                       // 지난 프레임 그리드 선 표시 여부 (변경 감지)

        // =================================================================
        //  속성
        // =================================================================

        /// <summary>근거리 지형을 그리는가</summary>
        public bool IsRenderNearTerrain { get; set; } = false;

        /// <summary>중거리 지형을 그리는가</summary>
        public bool IsRenderMidTerrain { get; set; } = true;

        /// <summary>원거리 지형을 그리는가</summary>
        public bool IsRenderFarTerrain { get; set; } = false;

        /// <summary>
        /// 중거리 고해상도(Mid) 높이맵 사용 여부.
        /// MidTerrainStreamer 가 보류 상태라 현재는 참조되지 않는다.
        /// </summary>
        public bool UseMidElev { get; set; } = true;

        /// <summary>이번 프레임에 중심 타일이 바뀌었는가</summary>
        public bool IsChangedTile { get; private set; }

        /// <summary>타일 윈도우 중심 타일 X</summary>
        public int CurrentTileX => _tileWindowUploader.CurrentTileX;

        /// <summary>타일 윈도우 중심 타일 Y</summary>
        public int CurrentTileY => _tileWindowUploader.CurrentTileY;

        /// <summary>패치 사각형 VAO (HiZ 렌더러와 공유)</summary>
        public uint QuadVao => _quadVao;

        /// <summary>패치 인덱스 수</summary>
        public int IndexCount => _indexCount;

        /// <summary>중거리 보이는 셀 AABB 표시 (디버그)</summary>
        public bool VisibleCellAabbs
        {
            get => _midRenderer.VisibleCellAabbs;
            set => _midRenderer.VisibleCellAabbs = value;
        }

        /// <summary>지형 텍스처 (바인드리스)</summary>
        public BindlessTerrainTextures BindlessTerrainTextures => _bindlessTerrainTextures;

        /// <summary>중거리 GPU 컬링기</summary>
        public TerrainGPUCuller TerrainGPUCuller => _gpuCuller;

        /// <summary>중거리 컬링 컴퓨트 셰이더</summary>
        public TerrainCullComputeShader ComputeShader => _midRenderer.ComputeShader;

        /// <summary>풀밭의 밀도와 색</summary>
        public GrassGround GrassGround => _grassGround;

        /// <summary>포기로 심는 풀 (억새, 갈대, 들꽃, 잡초)</summary>
        public PlantRenderer Plants => _plantRenderer;

        /// <summary>때 (절기). 논의 땅색과 작물이 함께 읽는다</summary>
        public WorldClock Clock
        {
            get => _plantRenderer.Clock;
            set => _plantRenderer.Clock = _nearRenderer.Clock = _midRenderer.Clock = value;
        }

        /// <summary>먼 땅의 쓰임새. 논밭과 마을의 흙바닥을 알려 주는 것을 여기에 넣는다</summary>
        public LandUseMap LandUse => _landUse;

        /// <summary>
        /// 논밭의 흙 무늬의 바인드리스 핸들. 만들고 지우는 것은 넣는 쪽이 한다
        /// ! 논밭이 있는 땅을 그리기 전에 넣어야 한다. 논밭이 없으면 셰이더가 읽지 않으므로 0 이어도 된다
        /// </summary>
        public ulong FarmSoilHandle
        {
            get => _nearRenderer.FarmSoilHandle;
            set => _nearRenderer.FarmSoilHandle = _midRenderer.FarmSoilHandle = value;
        }

        /// <summary>중거리와 먼 땅에 그리는 길의 폭의 절반 (m): 고속도로, 큰길, 작은 길</summary>
        /// <param name="mid">중거리 땅</param>
        /// <param name="far">먼 땅</param>
        /// <param name="farInkMin">먼 길이 한 픽셀보다 좁을 때 남기는 가장 옅은 정도 (1 = 늘 짙게)</param>
        public void SetRoadWidths(Vertex3f mid, Vertex3f far, float farInkMin)
        {
            _midRenderer.RoadHalfWidths = mid;
            _farRenderer.RoadHalfWidths = far;
            _farRenderer.RoadInkMin = farInkMin;
        }

        /// <summary>지형 공통 파라미터 UBO. 디버그 모드·높이 구간 등은 여기서 바꾼다.</summary>
        public TerrainParamBlock TerrainParams => _terrainParams;

        // =================================================================
        //  생성자
        // =================================================================

        public TerrainRenderer3(TerrainStreamingManager2 streamingManager, HierarchyZBuffer hiZBuffer)
        {
            _streamingManager = streamingManager;
            _hizBuffer = hiZBuffer;

            // 메시 생성
            TerrainPatchMeshFactory.QuadPatchMesh(out _quadVao, out _quadEbo, out _indexCount);

            // 공유 리소스
            _bindlessTerrainTextures = new BindlessTerrainTextures();
            _bindlessTerrainTextures[TerrainTextureSlot.Fault] = FaultTextureMapGenerator.Generate(512, 512, 45);
            _bindlessTerrainTextures[TerrainTextureSlot.Gravel] = GravelTexture.Create();

            BindlessTerrainTextures.GenerateGlslHeader(StrRes.PROJECT_PATH + "\\Terrain\\GpuShader");

            _terrainParams.Upload();

            _gpuCuller = new TerrainGPUCuller(_hizBuffer, (uint)_indexCount);
            _tileWindowUploader = new TerrainTileWindowUploader(_streamingManager, _gpuCuller);

            // 렌더러 생성
            _farRenderer = new FarTerrainRenderer(_bindlessTerrainTextures);
            _nearRenderer = new NearTerrainRenderer(_streamingManager, _bindlessTerrainTextures, _quadVao, _indexCount);
            _midRenderer = new MidTerrainRenderer(
                _streamingManager, _bindlessTerrainTextures, _gpuCuller,
                _tileWindowUploader, _hizBuffer, _farRenderer, _quadVao)
            { LandUse = _landUse };
            _nearRenderer.LandUse = _landUse;
            _grassGround = new GrassGround();
            _plantRenderer = new PlantRenderer(_streamingManager, _hizBuffer);
        }

        // =================================================================
        //  공개함수
        // =================================================================

        public bool ToggleCellCulling() => _midRenderer.ToggleCellCulling();
        public bool ToggleHiZCellCulling() => _midRenderer.ToggleHiZCellCulling();
        public bool ToggleHiZCulling() => _midRenderer.ToggleHiZCulling();
        public bool ToggleNearCellCulling() => _nearRenderer.ToggleCellCulling();

        /// <summary>가까운 땅의 풀 무늬를 켜고 끈다. 켜졌으면 true.</summary>
        public bool ToggleTurf() => _nearRenderer.IsTurfShown = !_nearRenderer.IsTurfShown;

        /// <summary>윈도우 이동과 무관하게 현재 49개 타일을 다시 업로드한다.</summary>
        public void ForceReuploadAabbs()
            => _tileWindowUploader.UploadAabbs(isWindowChange: false);

        /// <summary>
        /// 매 프레임 호출. 타일 윈도우 갱신 → 핸들 업로드 → GPU 컬링 디스패치 → 원거리 갱신 순으로 진행한다.
        /// <para>
        /// GPU 컬링용 VP·프러스텀은 인자로 받은 값(카메라 기본 클립) 대신
        /// 중거리 패스 클립으로 다시 만든다 — 실제로 그릴 때와 같은 범위로 컬링해야 하기 때문이다.
        /// </para>
        /// </summary>
        public void Update(float duration, Camera camera, CameraUBO cameraUBO,
                   Matrix4x4f vp, Matrix4x4f view,
                   Polyhedron viewFrustum, HierarchyZBuffer hiZBuffer)
        {
            _midRenderer.Tick(duration);
            _tileWindowUploader.Tick(duration);   // 페이드 타이머 누적
            _landUse.Update(_streamingManager.CurrentTileX, _streamingManager.CurrentTileY);

            // ── 중거리 패스 클립 기준 VP / 프러스텀 ───────────────────
            float baseNear = camera.NEAR;
            float baseFar = camera.FAR;
            ApplyMidPassClip(camera);
            _vp = camera.VPMatrix;
            _view = camera.ViewMatrix;
            _frustumPlanes = ViewFrustum.BuildFrustumPolyhedron(camera).Planes;
            SetClip(camera, baseNear, baseFar);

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

        /// <summary>
        /// 지형을 G-버퍼에 그린다: 원거리 → (깊이 지우기) → 근거리(+풀) → 중거리.
        /// 끝나면 카메라 클립과 카메라 UBO 를 기본 클립으로 되돌린다.
        /// </summary>
        public void Render(Camera camera, CameraUBO cameraUBO, Matrix4x4f vp, uint cameraUbo)
        {
            // 카메라 기본 클립 — 모든 패스가 끝나면 이 값으로 되돌린다
            float baseNear = camera.NEAR;
            float baseFar = camera.FAR;

            // 지형 공통 파라미터 UBO (변경분만 업로드) + 바인딩
            SyncTerrainParams();
            _terrainParams.Rebind();
            _grassGround.Bind();             // 풀밭의 색. 풀을 꺼 두어도 근거리와 중거리 지형이 읽는다

            // ── 패스 0: 원거리 → 깊이만 지운다 ───────────────────────
            //   원거리 클립(500m~)의 깊이가 근거리 클립(CloseNear~10km) 깊이와 섞이지 않도록, 그린 뒤 깊이를 지운다.
            //   색(알베도·법선·선형 깊이)은 남기고, 근·중거리가 그리는 곳만 덮어쓴다.
            if (IsRenderFarTerrain)
            {
                RenderFarPass(camera, cameraUBO, baseNear, baseFar);
                Gl.DepthMask(true);
                Gl.Clear(ClearBufferMask.DepthBufferBit);
                SetClip(camera, baseNear, baseFar);
                cameraUBO.UpdateCameraUbo(camera);
            }

            Gl.Enable(EnableCap.StencilTest);

            // ── 패스 1: 근거리 존 → HIGH 비트 쓰기 ─────────────────
            Gl.StencilMask(STENCIL_HIGH);
            Gl.StencilFunc(StencilFunction.Always, (int)STENCIL_HIGH, 0xFF);
            Gl.StencilOp(StencilOp.Keep, StencilOp.Keep, StencilOp.Replace);

            if (IsRenderNearTerrain)
            {
                SetClip(camera, camera.CloseNear, Camera.CLOSE_FAR);
                cameraUBO.UpdateCameraUbo(camera);

                // 포기를 지형보다 먼저 그린다. 뒤에 가려질 지형 픽셀을 아낀다
                // 이름에 "Render_" 를 쓰지 않는다. 감싸는 "Render_Terrain" 과 겹쳐 Render 그룹의 합계에 두 번 들어간다
                GpuTimerManager.Begin("Plant");
                using (PerfTimer.Measure("Plant")) _plantRenderer.Render(camera);
                GpuTimerManager.End("Plant");

                GpuTimerManager.Begin("NearTerrain");
                using (PerfTimer.Measure("NearTerrain")) _nearRenderer.Render(camera, cameraUBO);
                GpuTimerManager.End("NearTerrain");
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

                ApplyMidPassClip(camera);
                cameraUBO.UpdateCameraUbo(camera);
                if (_midReportCallback != null) RenderMidWithReport(cameraUBO);
                else _midRenderer.Render(cameraUBO);

                _streamingManager.UnbindCurvatureSSBO(8);
            }
            if (_midReportCallback != null) FinishMidReport();   // 진단 (TerrainRenderer3.Debug.cs)

            // ── 정리 ─────────────────────────────────────────────────
            Gl.StencilMask(0xFF);
            Gl.Disable(EnableCap.StencilTest);

            // 카메라 클립 복원 → 이후 나무·캐릭터·디퍼드·월드축·다음 프레임 프러스텀이 기본 클립을 쓴다
            SetClip(camera, baseNear, baseFar);
            cameraUBO.UpdateCameraUbo(camera);
        }

        /// <summary>묶여 있는 HiZ 의 깊이 버퍼에 근거리 지형을 화면과 같은 메시로 그린다. (HiZBufferRenderer)</summary>
        public void RenderHiZ(Camera camera) => _nearRenderer.RenderHiZ(camera);

        public void RenderDebugOverlay(Camera camera)
        {
            if (!_debugOverlayEnabled) return;   // 기본 꺼짐: 아래 상태 패널(존·타일·피처·물 그리드 + 진행바)은 평소 플레이에 필요 없다 (B 로 켜기)

            if (!(IsRenderMidTerrain || IsRenderFarTerrain || IsRenderNearTerrain)) return;

            Gl.Disable(EnableCap.DepthTest);
            Gl.DepthMask(false);
            Gl.Disable(EnableCap.StencilTest);
            Gl.Disable(EnableCap.CullFace);
            Gl.Enable(EnableCap.Blend);
            // RGB만 알파 블렌딩, 목적지 알파는 그대로 보존
            Gl.BlendFuncSeparate(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha,
                                 BlendingFactor.Zero, BlendingFactor.One);

            zDEBUG_DrawAll(camera.Width / 2, camera.Width, camera.Height,
                           camera.PivotPosition.x, camera.PivotPosition.y);

            Gl.DepthMask(true);
            Gl.Enable(EnableCap.DepthTest);   // 프레임 규약에 맞게 복원
        }

        // ── 섀도맵 ───────────────────────────────────────────────────

        /// <summary>
        /// 섀도맵 캐스케이드 한 장에 지형 깊이를 그린다. 호출 전에 대상 FBO·뷰포트·깊이 클리어가 끝나 있어야 한다.
        /// 캐스케이드마다 호출한 뒤 반드시 <see cref="EndShadowPass"/> 를 부른다.
        /// <para>
        /// 광원 view/proj 는 카메라 UBO 에 올려 기존 지형 셰이더를 그대로 쓴다.
        /// 카메라 위치는 바꾸지 않는다 (테셀레이션 거리가 화면과 같아야 한다).
        /// 컬링은 광원 상자 평면으로 다시 하고 HiZ 는 쓰지 않는다.
        /// </para>
        /// </summary>
        /// <param name="cullPlanes">광원 상자 평면 6개 (xyz = 안쪽 법선, w = 오프셋, 월드 좌표)</param>
        public void RenderShadowCascade(Camera camera, CameraUBO cameraUBO,
            in Matrix4x4f lightView, in Matrix4x4f lightProj, Vertex4f[] cullPlanes)
        {
            bool doMid = IsRenderMidTerrain && _aabbUploaded;
            bool doNear = IsRenderNearTerrain;
            if (!doMid && !doNear) return;

            cameraUBO.UpdateViewProjMatrices(lightView, lightProj, camera.Position, camera.Time);

            _terrainParams.Rebind();
            _gpuCuller.BindCameraUbo(cameraUBO.UboHandle);

            // ── 근거리 존 (CPU 루프, 컬링은 광원 상자 평면으로) ──
            if (doNear)
                _nearRenderer.RenderShadow(cullPlanes);

            // ── 중거리 (GPU 컬링 → 간접 드로우) ──
            if (doMid)
            {
                _gpuCuller.DispatchShadow(_midRenderer.ComputeShader, cullPlanes);
                _streamingManager.BindCurvatureSSBO(8);
                _midRenderer.RenderShadow(cameraUBO);
                _streamingManager.UnbindCurvatureSSBO(8);
            }
        }

        /// <summary>
        /// 섀도맵 패스를 마무리한다: 카메라 UBO 를 되돌리고, 그림자 컬링이 덮어쓴 카메라 기준 컬링 결과를 다시 만든다.
        /// </summary>
        public void EndShadowPass(Camera camera, CameraUBO cameraUBO)
        {
            cameraUBO.UpdateCameraUbo(camera);

            if (!_aabbUploaded || _frustumPlanes == null) return;

            _gpuCuller.SetDispatchPlanes(_frustumPlanes);
            _gpuCuller.SetViewProjMatrix(_vp);
            _gpuCuller.SetViewMatrix(_view);
            _gpuCuller.Dispatch(_midRenderer.ComputeShader);
        }

        public void Dispose()
        {
            if (_quadVao != 0) Gl.DeleteVertexArrays(_quadVao);
            if (_quadEbo != 0) Gl.DeleteBuffers(_quadEbo);

            _terrainParams?.Dispose();
            _landUse.Dispose();
            _nearRenderer?.Dispose();
            _midRenderer?.Dispose();
            _grassGround?.Dispose();
            _plantRenderer?.Dispose();
            _gpuCuller?.Dispose();
            _bindlessTerrainTextures?.Dispose();
        }

        // =================================================================
        //  비공개함수
        // =================================================================

        /// <summary>
        /// 프레임마다 바뀔 수 있는 공통 파라미터를 UBO 에 반영한다.
        /// Upload() 는 dirty 일 때만 실제로 업로드한다.
        /// </summary>
        private void SyncTerrainParams()
        {
            bool showGrid = TerrainStreamingManager2.IsVisibleGridLines;
            if (showGrid != _lastShowGridLines)
            {
                _terrainParams.SetShowGridLines(showGrid);
                _lastShowGridLines = showGrid;
            }
            _terrainParams.Upload();
        }

        /// <summary>
        /// 원거리 패스. 프레임 맨 처음(스텐실이 모두 0)에 부르므로 화면 전체가 대상이고, 스텐실은 쓰지 않는다.
        /// 로드가 끝난 타일로 이루어진 최대 사각형을 근거리 컬 영역으로 지정해
        /// 근·중거리가 덮을 영역의 원거리는 처음부터 그리지 않는다.
        /// </summary>
        /// <param name="baseNear">원거리 렌더 후 복원할 카메라 기본 NEAR</param>
        /// <param name="baseFar">원거리 렌더 후 복원할 카메라 기본 FAR</param>
        private void RenderFarPass(Camera camera, CameraUBO cameraUBO, float baseNear, float baseFar)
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
            _farRenderer.Render(camera, cameraUBO, _streamingManager, baseNear, baseFar);
            _bindlessTerrainTextures.UnbindUBO();

            Gl.StencilMask(0xFF);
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

        // =================================================================
        //  정적함수
        // =================================================================

        /// <summary>
        /// 카메라 클립 범위를 바꾼다.
        /// ProjectiveMatrix / VPMatrix 는 NEAR·FAR 로 즉석 계산되는 속성이라 별도 갱신이 필요 없다.
        /// 단, InverseViewProjectionMatrix 는 마지막 VPMatrix 호출 결과(_vpMatrix 캐시)를 쓰므로
        /// 여기서 한 번 읽어 캐시를 현재 클립으로 맞춘다.
        /// (UpdateCameraVectors 는 기저 벡터 재계산이라 클립 변경과 무관 — 호출하지 않는다)
        /// </summary>
        private static void SetClip(Camera camera, float near, float far)
        {
            camera.NEAR = near;
            camera.FAR = far;
            _ = camera.VPMatrix;
        }

        /// <summary>
        /// 중거리 패스 클립. 카메라가 가까우면 근접 클립(CloseNear~10km),
        /// 멀면 원거리 클립(500m~100km)으로 깊이 정밀도를 확보한다.
        /// 중거리 지형 위의 구조물도 이 클립으로 그려야 깊이를 비교할 수 있다. 부른 쪽이 클립을 되돌려야 한다
        /// </summary>
        public static void ApplyMidPassClip(Camera camera)
        {
            if (camera.ViewDistance < MID_PASS_SWITCH_DISTANCE)
                SetClip(camera, camera.CloseNear, Camera.CLOSE_FAR);
            else
                SetClip(camera, MID_PASS_FAR_NEAR, MID_PASS_FAR_FAR);
        }
    }
}