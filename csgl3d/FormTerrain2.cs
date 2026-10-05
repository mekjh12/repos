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
using Terrain.Loader2;
using Ui3d;
using ZetaExt;

namespace csgl3d
{
    public partial class FormTerrain2 : Form, GlControlerable
    {
        readonly string TITLE = "Terrain Render Test";
        readonly string EXE_PATH = Application.StartupPath;

        private GlControl3 _glControl3;
        private bool _isLoaded = false;
        private bool _isStarted = false;
        private float _lastFps = 0f;

        // ── 시스템 관련 ────────────────────────────────────────────────

        // UI 2D
        private HudTextGroup _hudGroup;

        // 토글
        private bool _isVisibleWorldAxis = true;

        // HiZ버퍼
        HierarchyZBuffer _hiZBuffer;                        // 계층적 Z 버퍼
        HiZBufferRenderer _hiZBufferRenderer;               // HiZ 버퍼 렌더러
        private HzmDepthShader _hzmDepthShader;             // HZM 깊이 셰이더
        const int DOWN_LEVEL = 3;                           // 다운샘플링 레벨
        int _hiZLevel = 0;                                  // 현재 Z 버퍼 레벨

        // 디버깅 관련 변수들
        bool _isVisibleHiZDepthBuffer = false;              // 깊이 Z버퍼 가시화 여부
        bool _isVisibleRenderDepthBuffer = false;           // 렌더링 깊이 버퍼 가시화 여부
        bool _isVisibleGbuffer = false;                     // G-버퍼 가시화 여부

        // ── 렌더링 + 세이더 ────────────────────────────────────────────

        // 렌더러
        private WorldAxisRenderer _worldAxisRenderer;
        private DeferredRenderer _deferredRenderer;
        private GBuffer _gbuffer;

        // 셰이더
        private ColorShader _colorShader;
        private DeferredShadingShader _deferredShadingShader;
        private RenderDepthBufferShader _renderDepthShader; // 렌더 깊이 셰이더


        // ── 렌더링 관련 ────────────────────────────────────────────────

        // 지형
        private TerrainStreamingManager2 _terrainStreamer;
        private TerrainRenderer2 _terrainRenderer;

        // 카메라
        private Polyhedron _viewFrustum;
        private Matrix4x4f _vp = Matrix4x4f.Identity;
        private Matrix4x4f _view = Matrix4x4f.Identity;
        Vertex3f _cameraPivotPosition;                      // 디버깅용 카메라 피벗 위치

        // 광원
        LightingManager _lightingManager;                   // 라이팅 매니저
        SunLight _sunLight;                                 // 태양광

        // 하늘과 구름 관련 변수들
        SkyRenderer _skyRenderer;                           // 하늘 렌더러

        // 구름 노이즈 생성기와 날씨 텍스처
        CloudNoiseGenerator _cloudNoise;                    // 구름 노이즈 생성기
        WeatherTexture _weatherTexture;                     // 날씨 텍스처
        VolumetricCloudRenderer _cloudRenderer;             // 볼류메트릭 구름 렌더러

        // 수면 렌더러
        //private WaterRenderer _waterRenderer;
        
        // ── 생성자 ───────────────────────────────────────────────────
        public FormTerrain2()
        {
            InitializeComponent();

            this.Text = TITLE;

            _glControl3 = new GlControl3(TITLE, Application.StartupPath,
                StrRes.FONT_RESOURCES_FILENAME, @"\Res\",
                useGBuffer: true, autoBlitToScreen: false);

            _glControl3.Init += (w, h) => Init(w, h);
            _glControl3.Init3d += (w, h) => Init3d(w, h);
            _glControl3.Init2d += (w, h) => Init2d(w, h);
            _glControl3.UpdateFrame = (dt, w, h, cam) => UpdateFrame(dt, w, h, cam);
            _glControl3.RenderFrame = (dt, w, h, bg, cam) => RenderFrame(dt, bg, cam);
            _glControl3.BlitToScreen = (dt, cam) => BlitToScreen(dt, cam);
            _glControl3.MouseDown += (s, e) => MouseDnEvent(s, e);
            _glControl3.MouseUp += (s, e) => MouseUpEvent(s, e);
            _glControl3.KeyDown += (s, e) => KeyDownEvent(s, e);
            _glControl3.KeyUp += (s, e) => KeyUpEvent(s, e);
            _glControl3.Load += (s, e) => Form_Load(s, e);
            _glControl3.PreviewKeyDown += PreviewKeyDownEvent;
            _glControl3.Start();

            Controls.Add(_glControl3);
            this.FormClosed += (s, e) => _terrainRenderer = null;

            // 파일 해시 매니저 초기화
            FileHashManager.ROOT_FILE_PATH = StrRes.PROJECT_PATH;

            // 로그 프로파일 초기화
            LogProfile.Create(StrRes.PROJECT_PATH + "\\log.txt");
        }

        // ── Init ─────────────────────────────────────────────────────
        public void Init(int width, int height)
        {
            // 난수 초기화 및 수학 라이브러리 초기화
            Rand.InitSeed(500);
            MathFast.Initialize();

            // 쉐이더 초기화 및 셰이더 매니저에 추가
            ShaderManager.Instance.AddShader(new ColorShader(StrRes.PROJECT_PATH));
            ShaderManager.Instance.AddShader(new DeferredShadingShader(StrRes.PROJECT_PATH));
            ShaderManager.Instance.AddShader(new TerrainTessellationShader(StrRes.PROJECT_PATH));
            ShaderManager.Instance.AddShader(new TerrainCullComputeShader(StrRes.PROJECT_PATH));
            ShaderManager.Instance.AddShader(new TerrainRenderShader(StrRes.PROJECT_PATH));
            ShaderManager.Instance.AddShader(new HzmDepthShader(StrRes.PROJECT_PATH));
            ShaderManager.Instance.AddShader(new RenderDepthBufferShader(StrRes.PROJECT_PATH));

            // 셰이더 인스턴스 가져오기
            _hzmDepthShader = ShaderManager.Instance.GetShader<HzmDepthShader>();
            _colorShader = ShaderManager.Instance.GetShader<ColorShader>();
            _deferredShadingShader = ShaderManager.Instance.GetShader<DeferredShadingShader>();
            _renderDepthShader = ShaderManager.Instance.GetShader<RenderDepthBufferShader>();

            // 앱 시작 시 한 번만 초기화
            Ui3d.BillboardShader.Initialize();
        }

        // ── Init2d ───────────────────────────────────────────────────
        public void Init2d(int width, int height)
        {
            int w = width;
            int h = height;
            _hudGroup = new HudTextGroup();
            _hudGroup.AddBackgroundText("fps", "FPS: 0", w / 2 - 10, 50, w, h, Color.Magenta, heightInPixels: 35);
            _hudGroup.AddBackgroundText("camPos", "Cam: 0", width - 700, height, w, h, Color.Yellow, heightInPixels: 20);
            _hudGroup.AddText("title", "Title", 10, 50, w, h, Color.Yellow);
            _hudGroup.AddBackgroundText("culled", "Culled", 10, height, w, h, Color.Yellow);
            _hudGroup.AddBackgroundText("info", "Info", 10, 140, w, h, Color.Yellow);
        }

        // ── Init3d ───────────────────────────────────────────────────
        public void Init3d(int width, int height)
        {
            // 순서가 중요함!

            // 그리드셰이더 초기화
            _glControl3.InitGridShader(StrRes.PROJECT_PATH);

            // 렌더러 초기화
            _worldAxisRenderer = new WorldAxisRenderer(StrRes.PROJECT_PATH);

            // 지형 스트리밍 매니저 초기화
            _terrainStreamer = new TerrainStreamingManager2(StrRes.TERRAIN_ROOT_PATH, "yangshuo");

            // 지형 렌더러 초기화
            _terrainRenderer = new TerrainRenderer2(_terrainStreamer, _hiZBuffer);
            _terrainRenderer.SetFarTerrainTexture(
                _terrainStreamer.FarTerrainTextureId,
                _terrainStreamer.FarTerrainNormalTextureId);

            string toledoRoot = Path.Combine(EXE_PATH, @"Res\Terrain\blend\toledo\");
            _terrainRenderer.Textures.Load(new TerrainTexturePaths
            {
                Root = Path.Combine(EXE_PATH, @"Res\Terrain\blend\"),
                GroundLevels = StrRes.TERRAIN_BIOM_TOLEDO_TEXTURES,
                Detail = StrRes.TERRAIN_DETAILMAP_FILENAMES,   // 절대경로면 그대로 사용됨
                Rock = Path.Combine(toledoRoot, "cv_toledo_fortress_cliff.png"),
                MossRock = Path.Combine(toledoRoot, "rock.png"),
                Road = Path.Combine(toledoRoot, "grass_1.png"),
                River = Path.Combine(toledoRoot, "stone.png"),
                WaterNormal = Path.Combine(EXE_PATH, @"Res\water339_normal.png"),
            });

            // 진단 (누락 텍스처 있으면 콘솔 출력)
            foreach (var missing in _terrainRenderer.Textures.GetMissingSlots())
                Console.WriteLine($"[경고] 지형 텍스처 누락: {missing}");

            // 계층적 Z 버퍼 초기화
            _hiZBuffer = new HierarchyZBuffer(width >> DOWN_LEVEL, height >> DOWN_LEVEL, StrRes.PROJECT_PATH);
            _hiZBufferRenderer = new HiZBufferRenderer(StrRes.PROJECT_PATH, _terrainStreamer,
                _terrainRenderer.QuadVao, _terrainRenderer.IndexCount);

            // 하늘 렌더러 초기화
            float azimuth = float.Parse(IniFile.GetPrivateProfileString("sunlight", "Azimuth", "0"));
            float elevation = float.Parse(IniFile.GetPrivateProfileString("sunlight", "elevation", "30"));
            _sunLight = new SunLight(azimuth, elevation);
            _skyRenderer = new SkyRenderer(StrRes.PROJECT_PATH);

            // 초기 광원 설정
            _lightingManager = new LightingManager();
            _lightingManager.SetSunDirection(_sunLight.Direction);

            // 구름 노이즈 생성기와 날씨 텍스처 초기화 (캐시 있으면 로드, 없으면 베이킹 후 저장)
            string cloudCacheDir = Path.Combine(StrRes.PROJECT_PATH, @"Res\Cloud\NoiseCache\");
            _cloudNoise = new CloudNoiseGenerator();
            _cloudNoise.BakeAndUpload(cloudCacheDir);

            // 볼류메트릭 구름 렌더러 초기화
            _cloudRenderer = new VolumetricCloudRenderer(StrRes.PROJECT_PATH, _cloudNoise, _weatherTexture);

            // UI 3D 텍스트 네임플레이트 초기화
            CharacterTextureAtlas.Initialize();
            TextBillboardShader.Initialize();
            SimpleColorShader.Initialize();

            bool supported = Gl.CurrentExtensions.BindlessTexture_ARB;
            Console.WriteLine($"Bindless Texture 지원: {supported}");

            _isLoaded = true;
        }

        // ── Start ────────────────────────────────────────────────────
        public void Start()
        {
            // 세이더 컴파일 정보 출력
            ShaderManager.PrintCompileMessages();

            // 셰리더 해시정보는 파일로 저장
            FileHashManager.Finalize();

            // 디퍼드 렌더러 초기화
            _gbuffer = _glControl3.GBuffer;
            _deferredRenderer = new DeferredRenderer(_gbuffer, _deferredShadingShader);

            Constants.CAMERA_MOVE_DELTA = 10.0f;
        }

        // ── UpdateFrame ──────────────────────────────────────────────
        public void UpdateFrame(int deltaTime, int width, int height, Camera camera)
        {
            if (!_isLoaded) return;

            // 1회 시작시 초기화
            if (!_isStarted)
            {
                Start();
                _isStarted = true;
            }

            float duration = deltaTime * 0.001f;
            float worldX = camera.PivotPosition.x;
            float worldY = camera.PivotPosition.y;
            
            // 라이팅 매니저 UBO 업데이트
            _lightingManager.Update();

            // 지형 스트리머 업데이트
            _terrainStreamer.Update(duration, worldX, worldY);

            // 카메라 위치가 변경되었는지 확인
            //if (camera.IsCameraFrameMoved)
            {
                _viewFrustum = ViewFrustum.BuildFrustumPolyhedron(camera);

                _cameraPivotPosition = camera.PivotPosition;
                float? terrainHeight = _terrainStreamer.SampleHeight(worldX, worldY);
                _cameraPivotPosition.z = terrainHeight != null ? (float)(terrainHeight + 2.0f) : _cameraPivotPosition.z;
                camera.PivotPosition = _cameraPivotPosition;

                using (PerfTimer.Measure("HiZ Update"))
                {
                    _hiZBuffer.BindFramebuffer();
                    _hiZBuffer.PrepareRenderSurface();
                    _hiZBufferRenderer.Update(camera);
                    _hiZBufferRenderer.Render(duration);
                    _hiZBuffer.UnbindFramebuffer();

                    _hiZBuffer.GenerateMipmapsUsingFragment(
                        maxLevel: -1,
                        isTransferToCpu: false,  // GPU 컬링이면 false
                        isBufferCaptured: false);
                }
            }

            _vp = camera.VPMatrix;
            _view = camera.ViewMatrix;
            _terrainRenderer.Update(duration, camera, _glControl3.CameraUBO, _vp, _view, _viewFrustum, _hiZBuffer);

            float fps = FramePerSecond.FPS;
            if (Math.Abs(fps - _lastFps) > 0.5f)
            {
                _hudGroup.UpdateText("fps", $"FPS: {fps}");
                _lastFps = fps;
            }

            _hudGroup.UpdateText("camPos",
                $"Tile({_terrainStreamer.CurrentTileX}, {_terrainStreamer.CurrentTileY}) " +
                $"Zone({_terrainStreamer.CurrentZoneX}, {_terrainStreamer.CurrentZoneY}) " +
                $"카메라 피봇 위치 " +
                $"({camera.PivotPosition.x:F1}, " +
                $"{camera.PivotPosition.y:F1}, " +
                $"{camera.PivotPosition.z:F1}), " +
                $"Dist={camera.Distance}m");

            _hudGroup.UpdateText("info",
                $"Ready={_terrainStreamer.IsLowReady}  " +
                $"[W: 월드축  G: 그리드]");
        }

        // ── RenderFrame ──────────────────────────────────────────────
        public void RenderFrame(double deltaTime, Vertex4f backcolor, Camera camera)
        {
            if (!_isLoaded || !_isStarted) return;

            _gbuffer.Bind();
            Gl.ClearColor(1.0f, 0.0f, 0.0f, 0.0f);
            Gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit | ClearBufferMask.StencilBufferBit);
            Gl.Viewport(0, 0, _glControl3.Width, _glControl3.Height);
            Gl.Enable(EnableCap.CullFace);
            Gl.PolygonMode(MaterialFace.Front, _glControl3.PolygonMode);

            // 지형 렌더링
            GpuTimerManager.Begin("GBuffer_Terrain");
            using (PerfTimer.Measure("_terrainRenderer.Render"))
            {
                _terrainRenderer.Render(camera, _glControl3.CameraUBO, _vp, _glControl3.CameraUBO.UboHandle);
                //_terrainRenderer.RenderNear(camera, _glControl3.CameraUBO, _vp, _glControl3.CameraUBO.UboHandle);
            }
            GpuTimerManager.End("GBuffer_Terrain");

            // G-Buffer 언바인딩
            GpuTimerManager.Begin("GBuffer_Unbind");
            using (PerfTimer.Measure("GBuffer_Unbind"))
            {
                _gbuffer.Unbind();
            }
            GpuTimerManager.End("GBuffer_Unbind");
        }

        // ── BlitToScreen ─────────────────────────────────────────────
        private void BlitToScreen(int deltaTime, Camera camera)
        {
            if (!_isLoaded || !_isStarted) return;

            int w = _glControl3.Width;
            int h = _glControl3.Height;

            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
            Gl.Viewport(0, 0, w, h);
            Gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);

            // ── 디버그 뷰 분기 ──────────────────────────────────────────
            if (_isVisibleHiZDepthBuffer)
            {
                Gl.PolygonMode(MaterialFace.FrontAndBack, PolygonMode.Fill);
                _hiZBuffer.RenderDepthBuffer(_hzmDepthShader, camera, level: _hiZLevel);
                Gl.PolygonMode(MaterialFace.FrontAndBack, _glControl3.PolygonMode);
            }
            else if (_isVisibleGbuffer) { _glControl3.BlitDebugView(_renderDepthShader); }
            else
            {
                // ── 메인 렌더링 패스 ────────────────────────────────────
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
                    //_cloudRenderer?.Render(deltaTime, camera, sceneDepthTexId: _gbuffer.DepthTextureId, w, h);
                }
                GpuTimerManager.End("Blit_Cloud");
            }

            if (_isVisibleWorldAxis)
                _worldAxisRenderer.Render(camera.VPMatrix);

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
                _hudGroup.Render();
                Gl.Disable(EnableCap.Blend);
                Gl.Disable(EnableCap.DepthTest);
                Renderer3d.RenderPoint(_colorShader, camera.PivotPosition, camera, new Vertex4f(1, 1, 0, 1), 0.2f);
                Gl.Enable(EnableCap.Blend);
            }
            GpuTimerManager.End("Blit_UI2D");

            // 지형 GPU 컬링 디버그 그리드 렌더링
            _terrainRenderer.zDEBUG_RenderGpuCulledTileGrid(camera.Width, camera.Height);
        }

        // ── 입력 ─────────────────────────────────────────────────────
        public void PreviewKeyDownEvent(object sender, PreviewKeyDownEventArgs e)
        {
            switch (e.KeyCode)
            {
                case Keys.Left:
                case Keys.Right:
                case Keys.Up:
                case Keys.Down:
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
            }

            if (needUpdate)
            {
                Vertex3f sunDirection = _sunLight.Direction;
                _lightingManager.SetSunDirection(sunDirection);
                _hudGroup.UpdateText("culled", $"태양각: 방위각{_sunLight.Azimuth}도, 고도각{_sunLight.Elevation}도");
            }
        }

        public void KeyUpEvent(object sender, KeyEventArgs e)
        {
            switch (e.KeyCode)
            {
                case Keys.H:
                    bool res = _terrainRenderer.ToggleHiZCulling();
                    _hudGroup.UpdateText("culled", $"HiZ 컬링 {res}");
                    break;
                case Keys.J:
                    bool res2 = _terrainRenderer.ToggleCellCulling();
                    _hudGroup.UpdateText("culled", $"CellCulling 컬링 {res2}");
                    break;
                case Keys.K:
                    bool res3 = _terrainRenderer.ToggleHiZCellCulling();
                    _hudGroup.UpdateText("culled", $"HiZCellCulling 컬링 {res3}");
                    break;
                case Keys.L:
                    _terrainRenderer.VisibleCellAabbs = !_terrainRenderer.VisibleCellAabbs;
                    _hudGroup.UpdateText("culled", $"VisibleCellAabbs {_terrainRenderer.VisibleCellAabbs}");
                    break;
                case Keys.X:
                    _hiZLevel = Math.Min(_hiZLevel--, 0);
                    Console.WriteLine("HiZ Level=" + _hiZLevel);
                    break;
                case Keys.C:
                    _hiZLevel = Math.Max(_hiZLevel++, 0);
                    Console.WriteLine("HiZ Level=" + _hiZLevel);
                    break;
                case Keys.F2:
                    _isVisibleHiZDepthBuffer = !_isVisibleHiZDepthBuffer;
                    break;
                case Keys.F3:
                    _isVisibleGbuffer = !_isVisibleGbuffer;
                    break;
                case Keys.D1:
                    _terrainRenderer.SetDebugMode( TerrainRenderShader.DebugMode.Normal);
                    _hudGroup.UpdateText("culled", "렌더링 Normal");
                    break;
                case Keys.D2:
                    _terrainRenderer.SetDebugMode(TerrainRenderShader.DebugMode.NormalWorld);
                    _hudGroup.UpdateText("culled", "디코딩된 월드 법선 — 평지가 푸르면 정상");
                    break;
                case Keys.D3:
                    _terrainRenderer.SetDebugMode(TerrainRenderShader.DebugMode.NormalRaw);
                    _hudGroup.UpdateText("culled", "법선맵 원본 RGB — 마젠타면 핸들 미장착");
                    break;
                case Keys.D4:
                    _terrainRenderer.SetDebugMode(TerrainRenderShader.DebugMode.FeatureMap);
                    _hudGroup.UpdateText("culled", "피처맵 디코딩 — 강=파랑, 도로=종류별 색");
                    break;
                case Keys.D5:
                    _terrainRenderer.SetDebugMode(TerrainRenderShader.DebugMode.Checker);
                    _hudGroup.UpdateText("culled", "체커보드 — 테셀레이션 UV 확인");
                    break;
                case Keys.D6:
                    _terrainRenderer.SetDebugMode(TerrainRenderShader.DebugMode.TileIndex);
                    _hudGroup.UpdateText("culled", "타일 인덱스 해시 색 — 타일 경계 확인");
                    break;
                case Keys.OemQuestion:
                    _isVisibleWorldAxis = !_isVisibleWorldAxis;
                    _hudGroup.UpdateText("culled", $"월드축 {(_isVisibleWorldAxis ? "ON" : "OFF")}");
                    break;
                case Keys.M:
                    _terrainRenderer.ComputeShader.LoadHizCullMode(0);
                    _hudGroup.UpdateText("culled", $"HizCullMode 0");
                    break;
                case Keys.N:
                    _terrainRenderer.ComputeShader.LoadHizCullMode(1);
                    _hudGroup.UpdateText("culled", $"HizCullMode 1");
                    break;
                case Keys.G:
                    _glControl3.IsVisibleGrid = !_glControl3.IsVisibleGrid;
                    break;
                case Keys.Space:
                    switch (Constants.CAMERA_MOVE_DELTA)
                    {
                        case 10f: Constants.CAMERA_MOVE_DELTA = 50f; break;
                        case 50f: Constants.CAMERA_MOVE_DELTA = 300f; break;
                        case 300f: Constants.CAMERA_MOVE_DELTA = 10f; break;
                    }
                    _hudGroup.UpdateText("culled", $"이동속도={Constants.CAMERA_MOVE_DELTA}m/s");
                    break;
            }
        }

        public void MouseDnEvent(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right)
                _glControl3.MouseMode = GlControl3.MOUSE_GAME_MODE.CAMERA_ROUND_ROT;
        }

        public void MouseUpEvent(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right)
                _glControl3.MouseMode = GlControl3.MOUSE_GAME_MODE.NONE;
        }

        // ── 창 관련 ─────────────────────────────────────────────────────
        public void Form_Load(object sender, EventArgs e)
        {
            this.ClientSize = new Size(1280, 800);
            this.Location = new Point(600, 100);
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.StartPosition = FormStartPosition.Manual;
        }

        private void FormTerrain2_Load(object sender, EventArgs e) { }

        private void FormTerrain2_Resize(object sender, EventArgs e)
        {
            int width = _glControl3.Width;
            int height = _glControl3.Height;

            if (width <= 0 || height <= 0) return;

            _hudGroup?.OnScreenResize(width, height);

            if (_hiZBuffer == null) return;
            _hiZBuffer.ReBuild(width >> DOWN_LEVEL, height >> DOWN_LEVEL);

            _hudGroup.Position("fps", (int)(width / 2) - 10, 50);
            _hudGroup.Position("camPos", (int)(width) - 650, height);
            _hudGroup.Position("culled", 10, height);
            _hudGroup.Position("title", 10, 50);
            _hudGroup.Position("info", 10, 50);
        }

        private void FormTerrain2_FormClosing(object sender, FormClosingEventArgs e)
        {
            IniFile.WritePrivateProfileString("sunlight", "Azimuth", _sunLight.Azimuth);
            IniFile.WritePrivateProfileString("sunlight", "Elevation", _sunLight.Elevation);

            // 리소스 해제
            _cloudRenderer?.Dispose();
            //_waterRenderer?.Dispose();
            _hudGroup?.Dispose();
        }
    }
}