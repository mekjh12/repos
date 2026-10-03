using Common;
using Common.Abstractions;
using FastMath;
using Geometry;
using GlWindow;
using Light;
using Lights;
using Occlusion;
using OpenGL;
using Renderer;
using Shader;
using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using Terrain;
using Terrain.Loader;
using Ui3d;
using ZetaExt;

namespace csgl3d
{
    public partial class FormTerrainRegion : Form, GlControlerable
    {
        // 성능 측정용 타이머 변수들
        private FrameTimer _updateTimer = new FrameTimer("cpu");    // Update용
        private FrameTimer _renderTimer = new FrameTimer("gpu");    // Render용
        private float _lastFps = 0.0f;                              // 이전 FPS 값

        readonly string EXE_PATH = Application.StartupPath;
        readonly string TITLE = "Terrain Render";

        // GL 컨트롤 변수들
        private GlControl3 _glControl3;                     // OpenGL 컨트롤
        private bool _isLoaded = false;                     // 로드 여부
        private bool _isStarted = false;                    // 시작 여부

        // 렌더러 변수들
        private WorldAxisRenderer _worldAxisRenderer;       // 월드 축 렌더러
        private DeferredRenderer _deferredRenderer;         // 디퍼드 렌더러
        private GBuffer _gbuffer;                           // 렌더타겟 지버퍼

        // 셰이더 변수들
        private ColorShader _colorShader;                   // 컬러 셰이더
        private HzmDepthShader _hzmDepthShader;             // HZM 깊이 셰이더
        private TerrainTessellationShader _terrainShader;   // 지형 테셀레이션 셰이더
        private RenderDepthBufferShader _renderDepthShader; // 렌더 깊이 셰이더
        private DeferredShadingShader _deferredShadingShader;       // 디퍼드 셰이딩 셰이더
        private UnlitShader _unlitShader;                   // 언릿 셰이더


        // UI 2D 관련 변수들
        private Polyhedron _viewFrustum;                    // 뷰 프러스텀
        private Text2d _fpsText;                            // FPS 텍스트
        private Text2d _titleText;                          // 타이틀 텍스트
        private BackgroundText2d _descText;                 // 설명 텍스트
        private Text2d _camPosText;                         // 카메라 위치 텍스트   
        private BackgroundText2d _culledText;               // 컬링된 노드 텍스트   

        // 3D 관련 변수들
        HierarchyZBuffer _hiZBuffer;                        // 계층적 Z 버퍼
        HiZBufferRenderer _hiZBufferRenderer;               // HiZ 버퍼 렌더러
        const int DOWN_LEVEL = 4;                           // 다운샘플링 레벨

        // 지형 관련 변수들
        TerrainStreamingManager _terrainStreamer;           // 지형 스트러머
        //TerrainRenderer _terrainRenderer;                   // 지형 렌더러

        // 라이팅 관련 변수들
        LightingManager _lightingManager;                   // 라이팅 매니저
        SunLight _sunLight;                                 // 태양광

        // 하늘과 구름 관련 변수들
        SkyRenderer _skyRenderer;                           // 하늘 렌더러

        // 구름 노이즈 생성기와 날씨 텍스처
        CloudNoiseGenerator _cloudNoise;                    // 구름 노이즈 생성기
        WeatherTexture _weatherTexture;                     // 날씨 텍스처
        VolumetricCloudRenderer _cloudRenderer;             // 볼류메트릭 구름 렌더러

        // 수면 렌더러
        private WaterRenderer _waterRenderer;

        // HiZ 렌더 패스 디버깅 변수들
        int _level = 0;                                     // 현재 Z 버퍼 레벨
        uint _visibleCount = 0;                             // 가시 객체 수
        uint _visibleCountLod0 = 0;                         // 가시 객체 수 LOD0
        uint _visibleCountLod1 = 0;                         // 가시 객체 수 LOD1
        uint _visibleCountLod2 = 0;                         // 가시 객체 수 LOD2
        uint _visibleCountLod3 = 0;                         // 가시 객체 수 LOD3
        uint _frustumPassCount = 0;                         // 프러스텀 패스 수
        uint _lastVisibleCount = 0;                         // 이전 가시 객체 수
        uint _lastFrustumPassCount = 0;                     // 이전 프러스텀 패스 수
        string _visibleReport = "";                         // 가시 객체 리포트

        // 디버깅 관련 변수들
        bool _isVisibleHiZDepthBuffer = false;              // 깊이 Z버퍼 가시화 여부
        bool _isVisibleRenderDepthBuffer = false;           // 렌더링 깊이 버퍼 가시화 여부
        bool _isDebugTextDirty = true;                      // 디버그 텍스트 갱신 여부
        bool _isVisibleGbuffer = false;                     // G-버퍼 가시화 여부
        bool _isVisibleWorldAxis = false;                   // 월드 축 가시화 여부
        bool _isCaptureHiZBuffer = false;                   // HiZ 버퍼 캡처 여부
        bool _isUseCellHiZCulling = true;                   // 셀 컬링 사용 여부
        Vertex3f _cameraPivotPosition;                      // 디버깅용 카메라 피벗 위치

        // 스트럭처버퍼 디버그 상태
        private StructureDebugShader _structureBufferShader;
        private bool _showStructureDebug = false;
        private int _debugMode = 0;  // 0~5
        private float _depthRange = 500.0f;

        // 뷰와 뷰프로젝션 행렬
        Matrix4x4f _view = Matrix4x4f.Identity;
        Matrix4x4f _vp = Matrix4x4f.Identity;

        // 변수 선언 (FormTerrainRegion 멤버)
        private StencilDebugVisualizer _stencilDebug;
        private bool _showStencilDebug = false;

        // 테스트용 임시
        private float _waveScale = 1.0f; // 수면 파도 스케일
        private float _cloudCoverage = 0.8f;
        private DebugTextureShader _debugTextureShader;

        public FormTerrainRegion()
        {
            InitializeComponent();

            // GL 생성
            this.Text = TITLE;
            _glControl3 = new GlControl3(TITLE, Application.StartupPath, 
                StrRes.FONT_RESOURCES_FILENAME, @"\Res\", useGBuffer: true, autoBlitToScreen: false);
            _glControl3.Init += (w, h) => Init(w, h);
            _glControl3.Init3d += (w, h) => Init3d(w, h);
            _glControl3.Init2d += (w, h) => Init2d(w, h);
            _glControl3.UpdateFrame = (deltaTime, w, h, camera) => UpdateFrame(deltaTime, w, h, camera);
            _glControl3.RenderFrame = (deltaTime, w, h, backcolor, camera) => RenderFrame(deltaTime, backcolor, camera);
            _glControl3.BlitToScreen = (deltaTime, camera) => BlitToScreen(deltaTime, camera);
            _glControl3.MouseDown += (s, e) => MouseDnEvent(s, e);
            _glControl3.MouseUp += (s, e) => MouseUpEvent(s, e);
            _glControl3.KeyDown += (s, e) => KeyDownEvent(s, e);
            _glControl3.KeyUp += (s, e) => KeyUpEvent(s, e);
            _glControl3.Load += (s, e) => Form_Load(s, e);
            _glControl3.PreviewKeyDown += PreviewKeyDownEvent;
            _glControl3.Start();
            Controls.Add(_glControl3);
            this.FormClosed += FormCompleteClosed;

            // 파일 해시 매니저 초기화
            FileHashManager.ROOT_FILE_PATH = StrRes.PROJECT_PATH;

            // 로그 프로파일 초기화
            LogProfile.Create(StrRes.PROJECT_PATH + "\\log.txt");
        }

        private void _glControl3_Resize(object sender, EventArgs e)
        {

        }

        private void FormCompleteClosed(object sender, EventArgs e)
        {
            IniFile.WritePrivateProfileString("sunlight", "Azimuth", _sunLight.Azimuth);
            IniFile.WritePrivateProfileString("sunlight", "Elevation", _sunLight.Elevation);

            // 리소스 해제
            _cloudRenderer?.Dispose();
            _waterRenderer?.Dispose();
        }

        public void Init(int width, int height)
        {
            // 난수 초기화 및 수학 라이브러리 초기화
            Rand.InitSeed(500);
            MathFast.Initialize();

            // 쉐이더 초기화 및 셰이더 매니저에 추가
            ShaderManager.Instance.AddShader(new ColorShader(StrRes.PROJECT_PATH));
            ShaderManager.Instance.AddShader(new HzmDepthShader(StrRes.PROJECT_PATH));
            ShaderManager.Instance.AddShader(new TerrainTessellationShader(StrRes.PROJECT_PATH));
            ShaderManager.Instance.AddShader(new RenderDepthBufferShader(StrRes.PROJECT_PATH));
            ShaderManager.Instance.AddShader(new DeferredShadingShader(StrRes.PROJECT_PATH));
            ShaderManager.Instance.AddShader(new StructureDebugShader(StrRes.PROJECT_PATH));
            ShaderManager.Instance.AddShader(new UnlitShader(StrRes.PROJECT_PATH));
            ShaderManager.Instance.AddShader(new DebugTextureShader(StrRes.PROJECT_PATH));

            // 셰이더 인스턴스 가져오기
            _colorShader = ShaderManager.Instance.GetShader<ColorShader>();
            _hzmDepthShader = ShaderManager.Instance.GetShader<HzmDepthShader>();
            _terrainShader = ShaderManager.Instance.GetShader<TerrainTessellationShader>();
            _renderDepthShader = ShaderManager.Instance.GetShader<RenderDepthBufferShader>();
            _deferredShadingShader = ShaderManager.Instance.GetShader<DeferredShadingShader>();
            _structureBufferShader = new StructureDebugShader(StrRes.PROJECT_PATH);
            _unlitShader = ShaderManager.Instance.GetShader<UnlitShader>();
            _debugTextureShader = ShaderManager.Instance.GetShader<DebugTextureShader>();

            // 앱 시작 시 한 번만 초기화
            Ui3d.BillboardShader.Initialize();
        }

        public void Init2d(int width, int height)
        {
            _fpsText = new Text2d("FPS: 60.0", width / 2, 10, width, height,
                Text2d.TextAlignment.Center, heightInPixels: 30);
            _fpsText.Color = Color.Yellow;

            _titleText = new Text2d(TITLE, 10, 10, width, height,
                Text2d.TextAlignment.Left, heightInPixels: 18);
            _titleText.Color = Color.Yellow;

            _descText = new BackgroundText2d(HELP_TEXT, 10, height, width, height,
                Text2d.TextAlignment.TopLeft, heightInPixels: 15);
            _descText.ShowBackground = true;

            _camPosText = new Text2d("카메라 위치 (0,0,0)", width - 10, height, width, height,
                Text2d.TextAlignment.TopRight, heightInPixels: 15);
            _camPosText.Color = Color.Yellow;

            _culledText = new BackgroundText2d("태양각", 10, (height * 0.1f), width, height,
                Text2d.TextAlignment.Left, heightInPixels: 24);
            _culledText.EnableFrameCounter(120);
        }

        public void Init3d(int width, int height)
        {
            // 맨 위에 추가 - OpenGL 컨텍스트가 확실히 준비된 시점에 정적 초기화 강제 실행
            //_ = Renderer3d.Sphere; // 정적 필드 강제 초기화

            // 그리드셰이더 초기화
            _glControl3.InitGridShader(StrRes.PROJECT_PATH);

            // 렌더러 초기화
            _worldAxisRenderer = new WorldAxisRenderer(StrRes.PROJECT_PATH);

            // 계층적 Z 버퍼 초기화
            _hiZBuffer = new HierarchyZBuffer(width >> DOWN_LEVEL, height >> DOWN_LEVEL, StrRes.PROJECT_PATH);
            //_hiZBufferRenderer = new HiZBufferRenderer(StrRes.PROJECT_PATH);

            // 지형 스트리밍 매니저 초기화
            _terrainStreamer = new TerrainStreamingManager(StrRes.TERRAIN_ROOT_PATH, "yangshuo");
            //_terrainStreamer = new TerrainStreamingManager(StrRes.TERRAIN_ROOT_PATH, "zhangjiajie");
            //_terrainStreamer = new TerrainStreamingManager(StrRes.TERRAIN_ROOT_PATH, "moraine");
            //_terrainStreamer = new TerrainStreamingManager(StrRes.TERRAIN_ROOT_PATH + "soca\\Tiles");
            //_terrainStreamer = new TerrainStreamingManager(StrRes.TERRAIN_ROOT_PATH + "bacson\\Tiles");
            //_terrainStreamer = new TerrainStreamingManager(StrRes.TERRAIN_ROOT_PATH + "qilian\\Tiles");

            // 스텐실 디버그 시각화 초기화
            _stencilDebug = new StencilDebugVisualizer();
            _stencilDebug.Initialize(_glControl3.Width, _glControl3.Height);

            // 지형 렌더러 초기화
            _terrainRenderer = new TerrainRenderer(_terrainStreamer);
            //_terrainRenderer.SetFarTerrainTexture(_terrainStreamer.FarTerrainTextureId, _terrainStreamer.FarTerrainNormalTextureId);
            _terrainRenderer.SetTerrainLevelTextures(EXE_PATH + @"\Res\Terrain\blend\", StrRes.TERRAIN_BIOM_TOLEDO_TEXTURES);
            _terrainRenderer.SetDetailTexture(StrRes.TERRAIN_DETAILMAP_FILENAMES);
            _terrainRenderer.SetRockTexture(StrRes.PROJECT_PATH + @"csgl3d\bin\Debug\Res\Terrain\blend\toledo\cv_toledo_fortress_cliff.png");
            _terrainRenderer.SetMossRockTexture(StrRes.PROJECT_PATH + @"csgl3d\bin\Debug\Res\Terrain\blend\toledo\rock.png");
            _terrainRenderer.SetRoadTexture(StrRes.PROJECT_PATH + @"csgl3d\bin\Debug\Res\Terrain\blend\toledo\grass_1.png");
            _terrainRenderer.SetRiverMapTexture(StrRes.PROJECT_PATH + @"csgl3d\bin\Debug\Res\Terrain\blend\toledo\stone.png");
            _terrainRenderer.SetWaterNormalMapTexture(StrRes.PROJECT_PATH + @"csgl3d\bin\Debug\Res\water339_normal.png");
            _terrainRenderer.InitializeBindlessTextures(); // 모든 로드 완료 후 1회

            LoadTerrainRegionCompleted();

            // 하늘 렌더러 초기화
            float azimuth = float.Parse(IniFile.GetPrivateProfileString("sunlight", "Azimuth", "0"));
            float elevation = float.Parse(IniFile.GetPrivateProfileString("sunlight", "elevation", "30"));
            _sunLight = new SunLight(azimuth, elevation);
            _skyRenderer = new SkyRenderer(StrRes.PROJECT_PATH);

            // 초기 라이팅 설정 (선택사항)
            _lightingManager = new LightingManager();
            _lightingManager.SetSunDirection(_sunLight.Direction);

            // 구름 노이즈 생성기와 날씨 텍스처 초기화 (캐시 있으면 로드, 없으면 베이킹 후 저장)
            string cloudCacheDir = Path.Combine(StrRes.PROJECT_PATH, @"Res\Cloud\NoiseCache\");
            _cloudNoise = new CloudNoiseGenerator();
            _cloudNoise.BakeAndUpload(cloudCacheDir);

            // 날씨텍스처(아직 미구현)
            _weatherTexture = new WeatherTexture();
            _weatherTexture.BakeAndUpload();

            // 볼류메트릭 구름 렌더러 초기화
            _cloudRenderer = new VolumetricCloudRenderer(StrRes.PROJECT_PATH, _cloudNoise, _weatherTexture);

            // 수면 렌더러 초기화
            _waterRenderer = new WaterRenderer(StrRes.PROJECT_PATH, _terrainRenderer, width, height);
                        
            // 지형렌더러 초기화
            _terrainRenderer.InitGpuCuller(_hiZBuffer);
            _terrainRenderer.UseGpuCulling = true;
            _terrainRenderer.IsDebugMode = true;

            // UI 3D 텍스트 네임플레이트 초기화
            CharacterTextureAtlas.Initialize();
            TextBillboardShader.Initialize();
            SimpleColorShader.Initialize();

            bool supported = Gl.CurrentExtensions.BindlessTexture_ARB;
            Console.WriteLine($"Bindless Texture 지원: {supported}");
        }

        public void Start()
        {
            ShaderManager.PrintCompileMessages();

            // 셰리더 해시정보는 파일로 저장
            FileHashManager.Finalize();

            // 디퍼드 렌더러 초기화
            _gbuffer = _glControl3.GBuffer;
            _deferredRenderer = new DeferredRenderer(_gbuffer, _deferredShadingShader);

            Constants.CAMERA_MOVE_DELTA = 10.0f;
        }

        public void UpdateFrame(int deltaTime, int width, int height, Camera camera)
        {
            float duration = deltaTime * 0.001f;
            if (!_isLoaded) return;

            // 1회 시작시 초기화
            if (!_isStarted)
            {
                Start();
                _isStarted = true;
            }

            // 라이팅 매니저 UBO 업데이트
            _lightingManager.Update();

            // 지형 스트리밍 매니저에 카메라 위치 업데이트
            float worldX = camera.PivotPosition.x;
            float worldY = camera.PivotPosition.y;
            float worldZ = camera.PivotPosition.z;

            //_updateTimer.Begin();                
            //UpdateAtmosphere(duration); // 대기 정보를 셰이더에 업데이트

            // 카메라 위치가 변경되었는지 확인
            using (PerfTimer.Measure("camera.IsCameraFrameMoved"))
            {
                //if (camera.IsCameraFrameMoved)
                {
                    _viewFrustum = ViewFrustum.BuildFrustumPolyhedron(camera);

                    _cameraPivotPosition = camera.PivotPosition;
                    float? terrainHeight = 0.0f;
                    
                    //_terrainStreamer.SampleHeightWorld(worldX, worldY,
                    //    verticalScale: Constants.TERRAIN_VERTICAL_SCALE, baseHeight: 0.0f);

                    _cameraPivotPosition.z = terrainHeight != null ? (float)(terrainHeight + 2.0f) : 0.0f;
                    camera.PivotPosition = _cameraPivotPosition;

                    // ↓ HiZ만 따로 측정
                    using (PerfTimer.Measure("HiZ Update"))
                    {
                        _hiZBuffer.BindFramebuffer();
                        _hiZBuffer.PrepareRenderSurface();
                        //_hiZBufferRenderer.RenderTerrainDepth(_terrainRenderer.TerrainDepthRenderData);
                        _hiZBuffer.UnbindFramebuffer();
                        
                        // HiZ Update 안에서
                        _hiZBuffer.GenerateMipmapsUsingFragment(
                            maxLevel: -1,
                            isTransferToCpu: !_terrainRenderer.UseGpuCulling,  // GPU 컬링이면 false
                            isBufferCaptured: _isCaptureHiZBuffer);

                        if (_isCaptureHiZBuffer) _isCaptureHiZBuffer = false;
                    }

                    _culledText.Text = _terrainStreamer.CurrentTileCoords;
                    _camPosText.Text = $"카메라 피봇 위치 " +
                        $"({camera.PivotPosition.x:F1}" +
                        $", {camera.PivotPosition.y:F1}, " +
                        $"{camera.PivotPosition.z:F1}), " +
                        $"Dist={camera.Distance}m";
                }
            }
            _view = camera.ViewMatrix;
            _vp = camera.VPMatrix;

            using (PerfTimer.Measure("_terrainRenderer.Update"))
            {
                _terrainRenderer.Update(duration, camera, _vp, _view, _viewFrustum, _hiZBuffer, _isUseCellHiZCulling);
            }

            using (PerfTimer.Measure("_terrainStreamer.Update"))
            {
                _terrainStreamer.Update(duration, worldX, worldY);
            }

            // 렌더링 루프에서
            // 개선 — FPS 변화가 있을 때만
            float fps = FramePerSecond.FPS;
            if (Math.Abs(fps - _lastFps) > 0.5f)
            {
                _fpsText.Text = $"FPS: {fps:F1}";
                _lastFps = fps;
            }

            // 최적화가 안되고 있음(TODO)
            if (_visibleCount != _lastVisibleCount || _frustumPassCount != _lastFrustumPassCount)
            {

            }

            _lastVisibleCount = _visibleCount;
            _lastFrustumPassCount = _frustumPassCount;
            _isDebugTextDirty = true;
        }

        public void RenderFrame(double deltaTime, Vertex4f backcolor, Camera camera)
        {
            if (!_isLoaded) return;
            if (!_isStarted) return;

            // G-Buffer 바인딩 + 클리어
            GpuTimerManager.Begin("GBuffer_Clear");
            using (PerfTimer.Measure("GBuffer_Bind"))
            {
                _gbuffer.Bind();
                Gl.ClearColor(1.0f, 0.0f, 0.0f, 0.0f);
                Gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit | ClearBufferMask.StencilBufferBit);
                Gl.Viewport(0, 0, _glControl3.Width, _glControl3.Height);
                Gl.Enable(EnableCap.CullFace);
                Gl.PolygonMode(MaterialFace.Front, _glControl3.PolygonMode);
            }
            GpuTimerManager.End("GBuffer_Clear");

            // 지형 렌더링
            GpuTimerManager.Begin("GBuffer_Terrain");
            using (PerfTimer.Measure("_terrainRenderer.Render"))
            {
                _terrainRenderer.Render(camera, _glControl3.CameraUBO, _vp, _view, isRenderFarTerrain: true);
            }
            GpuTimerManager.End("GBuffer_Terrain");

            // 월드 축
            if (_isVisibleWorldAxis)
            {
                using (PerfTimer.Measure("WorldAxis"))
                {
                    _worldAxisRenderer.Render(camera.VPMatrix);
                }
            }

            // G-Buffer 언바인딩
            GpuTimerManager.Begin("GBuffer_Unbind");
            using (PerfTimer.Measure("GBuffer_Unbind"))
            {
                _gbuffer.Unbind();
            }
            GpuTimerManager.End("GBuffer_Unbind");
        }

        private void BlitToScreen(int deltaTime, Camera camera)
        {
            if (!_isLoaded) return;
            if (!_isStarted) return;

            int w = _glControl3.Width;
            int h = _glControl3.Height;

            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
            Gl.Viewport(0, 0, w, h);
            Gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);

            // ── 디버그 뷰 분기 ──────────────────────────────────────────
            if (_isVisibleHiZDepthBuffer)
            {
                Gl.PolygonMode(MaterialFace.FrontAndBack, PolygonMode.Fill);
                _hiZBuffer.RenderDepthBuffer(_hzmDepthShader, camera, level: _level);
                Gl.PolygonMode(MaterialFace.FrontAndBack, _glControl3.PolygonMode);
            }
            else if (_showStructureDebug) { RenderStructureDebugQuad(); }
            else if (_showStencilDebug) { _stencilDebug.Visualize(_gbuffer.FramebufferId); }
            else if (_isVisibleGbuffer) { _glControl3.BlitDebugView(_renderDepthShader); }
            else
            {
                // ── 메인 렌더링 패스 ────────────────────────────────────

                GpuTimerManager.Begin("Blit_Reflection");
                using (PerfTimer.Measure("Reflection+Refraction"))
                {
                    _waterRenderer?.RenderReflection(camera, _glControl3.CameraUBO, _vp, _view);
                    _waterRenderer?.RenderRefraction(camera, _glControl3.CameraUBO, w, h);
                }
                GpuTimerManager.End("Blit_Reflection");

                GpuTimerManager.Begin("Blit_Deferred");
                using (PerfTimer.Measure("_deferredRenderer.Render"))
                {
                    _deferredRenderer.Render(w, h);
                }
                GpuTimerManager.End("Blit_Deferred");

                // G-Buffer 깊이 복사
                GpuTimerManager.Begin("Blit_DepthCopy");
                Gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, _gbuffer.FramebufferId);
                Gl.BindFramebuffer(FramebufferTarget.DrawFramebuffer, 0);
                Gl.BlitFramebuffer(0, 0, w, h, 0, 0, w, h, ClearBufferMask.DepthBufferBit, BlitFramebufferFilter.Nearest);
                Gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
                GpuTimerManager.End("Blit_DepthCopy");

                GpuTimerManager.Begin("Blit_Cloud");
                using (PerfTimer.Measure("_cloudRenderer.Render"))
                {
                    _cloudRenderer?.Render(deltaTime, camera, sceneDepthTexId: _gbuffer.DepthTextureId, w, h);
                }
                GpuTimerManager.End("Blit_Cloud");
            }

            // 지형 GPU 컬링 디버그 그리드 렌더링
            _terrainRenderer.zDEBUG_RenderGpuCulledTileGrid(camera.Width, camera.Height);

            // ── 2D UI (항상 렌더링) ─────────────────────────────────────
            GpuTimerManager.Begin("Blit_UI2D");
            using (PerfTimer.Measure("2D UI 렌더링"))
            {
                Gl.Disable(EnableCap.DepthTest);
                Gl.Enable(EnableCap.Blend);
                Gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
                Gl.Disable(EnableCap.CullFace);
                Gl.Viewport(0, 0, w, h);
                Gl.PolygonMode(MaterialFace.FrontAndBack, PolygonMode.Fill);

                _fpsText.Render();
                _titleText.Render();
                _descText.Render();
                _camPosText.Render();
                _culledText.Render();

                Gl.Disable(EnableCap.Blend);
                Gl.Disable(EnableCap.DepthTest);
                Renderer3d.RenderPoint(_colorShader, camera.PivotPosition, camera, new Vertex4f(1, 1, 0, 1), 0.2f);
                Gl.Enable(EnableCap.Blend);
            }
            GpuTimerManager.End("Blit_UI2D");
        }

        private void RenderDebugTexture(uint texId1, uint texId2, int screenW, int screenH)
        {
            const int PREVIEW_W = 320;
            const int PREVIEW_H = 180;
            const int MARGIN = 10;

            int x = screenW - PREVIEW_W - MARGIN;
            int y = screenH - PREVIEW_H - MARGIN;

            Gl.Viewport(x, y, PREVIEW_W, PREVIEW_H);
            Gl.Disable(EnableCap.DepthTest);
            Gl.Disable(EnableCap.CullFace);
            Gl.PolygonMode(MaterialFace.FrontAndBack, PolygonMode.Fill);

            _debugTextureShader.Bind();
            _debugTextureShader.LoadTexture(texId1);
            _debugTextureShader.LoadAlpha(1.0f);
            Gl.DrawArrays(PrimitiveType.Triangles, 0, 6);   // VAO 없이 호출
            _debugTextureShader.Unbind();

            if (texId2 == 0) return;
            x = x - PREVIEW_W - MARGIN;
            Gl.Viewport(x, y, PREVIEW_W, PREVIEW_H);
            _debugTextureShader.Bind();
            _debugTextureShader.LoadTexture(texId2);
            _debugTextureShader.LoadAlpha(1.0f);
            Gl.DrawArrays(PrimitiveType.Triangles, 0, 6);   // VAO 없이 호출
            _debugTextureShader.Unbind();

            // 뷰포트 복원
            Gl.Viewport(0, 0, screenW, screenH);
        }

        public void PreviewKeyDownEvent(object sender, PreviewKeyDownEventArgs e)
        {
            switch (e.KeyCode)
            {
                case Keys.Left:
                case Keys.Right:
                case Keys.Up:
                case Keys.Down:
                case Keys.Z:
                case Keys.C:
                    e.IsInputKey = true;
                    break;
            }
        }

        public void KeyDownEvent(object sender, KeyEventArgs e)
        {
            float deltaTheta = 3;
            bool needUpdate = false;

            switch (e.KeyCode)
            {
                case Keys.Left:
                    _sunLight.SetDeltaAzimuth(deltaTheta);
                    needUpdate = true;
                    break;

                case Keys.Right:
                    _sunLight.SetDeltaAzimuth(-deltaTheta);
                    needUpdate = true;
                    break;

                case Keys.Up:
                    _sunLight.SetDeltaElevation(deltaTheta * 0.2f);
                    needUpdate = true;
                    break;

                case Keys.Down:
                    _sunLight.SetDeltaElevation(-deltaTheta * 0.2f);
                    needUpdate = true;
                    break;

                case Keys.C:
                    _level++;
                    _level = Math.Min(_hiZBuffer.Levels - 1, _level);
                    Console.WriteLine($"HiZ Buffer Level = {_level}");
                    needUpdate = true;
                    break;

                case Keys.Z:
                    _level--;
                    _level = Math.Max(_level, 0);
                    Console.WriteLine($"HiZ Buffer Level = {_level}");
                    needUpdate = true;
                    break;
            }

            if (needUpdate)
            {
                Vertex3f sunDirection = _sunLight.Direction;
                _lightingManager.SetSunDirection(sunDirection);
                //_skyDomeTexture2DShader.GenerateSkyTexture(_glControl3.Camera.Position, sunDirection);
                _culledText.Text = $"태양각: 방위각{_sunLight.Azimuth}도, 고도각{_sunLight.Elevation}도";
            }
        }

        public void MouseDnEvent(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right)
            {
                _glControl3.MouseMode = GlControl3.MOUSE_GAME_MODE.CAMERA_ROUND_ROT;
            }
        }

        public void MouseUpEvent(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right)
            {
                _glControl3.MouseMode = GlControl3.MOUSE_GAME_MODE.NONE;
            }
        }

        private void Form_Resize(object sender, EventArgs e)
        {
            int width = _glControl3.Width;
            int height = _glControl3.Height;

            // ← 추가: 유효하지 않은 크기는 무시
            if (width <= 0 || height <= 0) return;
            // ← 추가: 초기화 전이면 무시
            if (_hiZBuffer == null) return;

            // 1. 이전 버퍼 해제
            _hiZBuffer.Dispose();

            // 2. 새 버퍼 생성
            _hiZBuffer = new HierarchyZBuffer(
                width >> DOWN_LEVEL, height >> DOWN_LEVEL, StrRes.PROJECT_PATH);

            _stencilDebug.Initialize(width, height);

            // 3. ✅ TerrainRenderer(및 내부 gpuCuller)에 새 버퍼 전달
            _terrainRenderer.UpdateHiZBuffer(_hiZBuffer);
        }

        public void Form_Load(object sender, EventArgs e)
        {
            this.ClientSize = new Size(1280, 800);
            this.Location = new Point(600, 100);
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.StartPosition = FormStartPosition.Manual;
            this.Resize += new EventHandler(this.Form_Resize);
            MemoryProfiler.StartFrameMonitoring();
        }

        private void LoadTerrainRegionCompleted()
        {
            // 지형 로드 완료 후 처리할 작업들

            // 로드 완료 플래그 설정
            _isLoaded = true;
        }

        // ----------------------------------------------------------------------------------------
        // 도움말 텍스트
        // ----------------------------------------------------------------------------------------
        readonly string HELP_TEXT =
            "[디버그 뷰]" +
            "  D1: HiZ버퍼    D2: 스트럭처버퍼    D3: G버퍼    D4: 렌더깊이버퍼    D5: 스텐실버퍼 \n" +
            "[카메라/이동]  D0: 랜덤위치    O: 원점    Space: 이동속도 전환 " +
            "[HiZ 레벨]  Z: 레벨↓    C: 레벨↑" +
            "[태양광] ←→: 방위각    ↑↓: 고도각";

        public void KeyUpEvent(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.R)
            {
                _terrainRenderer.IsDebugMode = !_terrainRenderer.IsDebugMode;
            }
            else if (e.KeyCode == Keys.D1)
            {
                _isVisibleHiZDepthBuffer = !_isVisibleHiZDepthBuffer;
                _culledText.Text = $"HiZBuffer {_isVisibleHiZDepthBuffer}";
            }
            else if (e.KeyCode == Keys.D2)
                _terrainRenderer.NextDebugMode(1);
            else if (e.KeyCode == Keys.D3)
                _terrainRenderer.NextDebugMode(2);
            else if (e.KeyCode == Keys.D4)
                _terrainRenderer.NextDebugMode(3);
            else if (e.KeyCode == Keys.D5)
                _terrainRenderer.NextDebugMode(4);
            else if (e.KeyCode == Keys.D6)
                _terrainRenderer.NextDebugMode(5);
            else if (e.KeyCode == Keys.D7)
                _terrainRenderer.NextDebugMode(6);
            else if (e.KeyCode == Keys.D8)
                _terrainRenderer.NextDebugMode(0);

            else if (e.KeyCode == Keys.F2)
            {
                _isVisibleHiZDepthBuffer = !_isVisibleHiZDepthBuffer;
                _culledText.Text = $"HiZBuffer {_isVisibleHiZDepthBuffer}";
            }
            else if (e.KeyCode == Keys.F3)
            {
                _showStructureDebug = !_showStructureDebug;
                _culledText.Text = $"Structure Buffer {_showStructureDebug}";
            }
            else if (e.KeyCode == Keys.F4)
            {
                _isVisibleGbuffer = !_isVisibleGbuffer;
                _culledText.Text = $"G-Buffer {_isVisibleGbuffer}";
            }
            else if (e.KeyCode == Keys.F5)
            {
                _isVisibleRenderDepthBuffer = !_isVisibleRenderDepthBuffer;
                _culledText.Text = $"RenderDepthBuffer {_isVisibleRenderDepthBuffer}";
            }
            // KeyUpEvent에서 D5 수정
            else if (e.KeyCode == Keys.F6)
            {
                _showStencilDebug = !_showStencilDebug;
                _culledText.Text = $"Stencil Debug {_showStencilDebug}";
            }

            else if (e.KeyCode == Keys.N)
            {
                _cloudRenderer.IsGaussianBlurEnabled = !_cloudRenderer.IsGaussianBlurEnabled;
                Console.WriteLine("구름 가우시안 블러처리=" + _cloudRenderer.IsGaussianBlurEnabled);
            }

            else if (e.KeyCode == Keys.X)
            {
                _isUseCellHiZCulling = !_isUseCellHiZCulling;
                Console.WriteLine($"셀단위 HiZ컬링{_isUseCellHiZCulling}");
            }
            else if (e.KeyCode == Keys.D9)
            {
            }
            else if (e.KeyCode == Keys.D0)
            {
            }
            else if (e.KeyCode == Keys.OemMinus)
            {
                _level = Math.Min(_level + 1, _hiZBuffer.Levels - 1);
                _isDebugTextDirty = true;
                _culledText.Text = $"HiZBuffer 레벨 {_level}";
            }
            else if (e.KeyCode == Keys.Oemplus)
            {
                _level = Math.Max(_level - 1, 0);
                _isDebugTextDirty = true;
                _culledText.Text = $"HiZBuffer 레벨 {_level}";
            }
            else if (e.KeyCode == Keys.OemQuestion)
            {
                _isVisibleWorldAxis = !_isVisibleWorldAxis;
            }
            else if (e.KeyCode == Keys.Space)
            {
                Constants.CAMERA_MOVE_DELTA = Constants.CAMERA_MOVE_DELTA == 2.0f ? 0.1f : 2.0f;
            }
            else if (e.KeyCode == Keys.PageDown)
            {

            }
            else if (e.KeyCode == Keys.PageUp)
            {

            }
        }

        private void RenderStructureDebugQuad()
        {
            int screenWidth = _glControl3.Width;
            int screenHeight = _glControl3.Height;

            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
            Gl.Disable(EnableCap.DepthTest);

            _structureBufferShader.Bind();
            _structureBufferShader.LoadStructureBuffer(_gbuffer.StructureTextureId);
            _structureBufferShader.LoadDepthRange(_depthRange);

            int halfW = screenWidth / 2;
            int halfH = screenHeight / 2;

            // 좌상: Depth
            Gl.Viewport(0, halfH, halfW, halfH);
            _structureBufferShader.LoadDebugMode(GENG.STRUCTUREBUFFER_DEBUG_MODE.DEPTH);
            Gl.DrawArrays(PrimitiveType.Triangles, 0, 6);

            // 우상: dz/dx
            Gl.Viewport(halfW, halfH, halfW, halfH);
            _structureBufferShader.LoadDebugMode(GENG.STRUCTUREBUFFER_DEBUG_MODE.DZDX);
            Gl.DrawArrays(PrimitiveType.Triangles, 0, 6);

            // 좌하: dz/dy
            Gl.Viewport(0, 0, halfW, halfH);
            _structureBufferShader.LoadDebugMode(GENG.STRUCTUREBUFFER_DEBUG_MODE.DZDY);
            Gl.DrawArrays(PrimitiveType.Triangles, 0, 6);

            // 우하: Gradient
            Gl.Viewport(halfW, 0, halfW, halfH);
            _structureBufferShader.LoadDebugMode(GENG.STRUCTUREBUFFER_DEBUG_MODE.GRADIENT);
            Gl.DrawArrays(PrimitiveType.Triangles, 0, 6);

            _structureBufferShader.Unbind();

            Gl.Viewport(0, 0, screenWidth, screenHeight);
            Gl.Enable(EnableCap.DepthTest);
        }


        private void FormTerrainRegion_Load(object sender, EventArgs e)
        {

        }
    }
}
