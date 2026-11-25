using Common;
using Common.Abstractions;
using FastMath;
using Foliage;
using Geometry;
using GlWindow;
using Light;
using Lights;
using Occlusion;
using OpenGL;
using Renderer;
using Shader;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Windows.Forms;
using Terrain;
using Terrain.Grass;
using Terrain.Loader2;
using Terrain.Streamer;
using Ui3d;
using UiText2;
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
        private UiText2.Panel _hudGroup;
        private float _hudCamTimer;                         // camPos HUD 갱신 주기 제한
        private const float HUD_CAM_INTERVAL = 0.1f;

        // 토글
        private bool _isVisibleWorldAxis = false;
        private bool _isVisibleTrees = false;

        // HiZ버퍼
        HierarchyZBuffer _hiZBuffer;                        // 계층적 Z 버퍼
        HiZBufferRenderer _hiZBufferRenderer;               // HiZ 버퍼 렌더러
        private HzmDepthShader _hzmDepthShader;             // HZM 깊이 셰이더
        const int DOWN_LEVEL = 3;                           // 다운샘플링 레벨

        // ── 렌더링 + 세이더 ────────────────────────────────────────────

        // 렌더러
        private WorldAxisRenderer _worldAxisRenderer;
        private DeferredRenderer _deferredRenderer;
        private GBuffer _gbuffer;

        // 셰이더
        private ColorShader _colorShader;
        private DeferredShadingShader _deferredShadingShader;
        private RenderDepthBufferShader _renderDepthShader;
        private SkyLutShader _skyLutShader;

        // ── 렌더링 관련 ────────────────────────────────────────────────

        // 지형
        private TerrainStreamingManager2 _terrainStreamer;
        private TerrainRenderer3 _terrainRenderer;

        // 카메라
        private Polyhedron _viewFrustum;
        private Matrix4x4f _vp = Matrix4x4f.Identity;
        private Matrix4x4f _view = Matrix4x4f.Identity;

        // 광원
        LightingManager _lightingManager;
        SunLight _sunLight;

        // 하늘 LUT: 태양 방향이나 고도가 바뀔 때만 다시 계산한다
        private bool _skyDirty = true;
        private float _skyLutAltitude;
        private const float SKY_LUT_ALT_EPS = 2f;           // m

        // 구름 (현재 렌더 보류: 켜려면 ENABLE_CLOUD 와 _weatherTexture 초기화 필요)
        private static readonly bool ENABLE_CLOUD = false;
        CloudNoiseGenerator _cloudNoise;
        WeatherTexture _weatherTexture;
        VolumetricCloudRenderer _cloudRenderer;

        // ── 숲 (GPU-driven 나무, 스트리밍 슬롯) ──────────────────────
        // 수종 카탈로그와 경로는 Foliage 프로젝트의 ForestCatalog 에 있다.
        private ForestRenderPass _forestPass;   // 숲 불러오기·갱신·렌더·HUD·통계를 맡는 패스 (null = 숲 없음)

        // 카메라 이동 속도 순환 (Space)
        private static readonly float[] MOVE_SPEEDS = { 10f, 50f, 800f };
        private int _moveSpeedIndex = 0;

        // ── 생성자 ───────────────────────────────────────────────────
        public FormTerrain2()
        {
            InitializeComponent();

            this.Text = TITLE;

            // 창 설정 (생성자에서 한 번에)
            this.ClientSize = new Size(1280, 800);
            this.StartPosition = FormStartPosition.Manual;
            this.Location = new Point(600, 100);
            this.MaximizeBox = false;
            this.MinimizeBox = false;

            // GL 컨트롤이 시작되기 전에 파일 해시·로그 경로부터 잡는다
            FileHashManager.ROOT_FILE_PATH = StrRes.PROJECT_PATH;
            LogProfile.Create(StrRes.PROJECT_PATH + "\\log.txt");

            _glControl3 = new GlControl3(TITLE, Application.StartupPath,
                StrRes.FONT_RESOURCES_FILENAME, @"\Res\",
                useUi2dScreen: false, useGBuffer: true, autoBlitToScreen: false);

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
        }

        // ── Init ─────────────────────────────────────────────────────
        public void Init(int width, int height)
        {
            Console.WriteLine("Init가 실행됩니다.");
            Rand.InitSeed(500);
            MathFast.Initialize();

            // 태양은 Init2d / Init3d 가 모두 쓰므로 가장 먼저 만든다
            float azimuth = IniFile.GetPrivateProfileFloat("sunlight", "Azimuth", 0f);
            float elevation = IniFile.GetPrivateProfileFloat("sunlight", "elevation", 30f);
            _sunLight = new SunLight(azimuth, elevation);

            ShaderManager.Instance.AddShader(new ColorShader(StrRes.PROJECT_PATH));
            ShaderManager.Instance.AddShader(new DeferredShadingShader(StrRes.PROJECT_PATH));
            ShaderManager.Instance.AddShader(new TerrainTessellationShader(StrRes.PROJECT_PATH));
            ShaderManager.Instance.AddShader(new TerrainCullComputeShader(StrRes.PROJECT_PATH));
            ShaderManager.Instance.AddShader(new HzmDepthShader(StrRes.PROJECT_PATH));
            ShaderManager.Instance.AddShader(new RenderDepthBufferShader(StrRes.PROJECT_PATH));
            ShaderManager.Instance.AddShader(new SkyLutShader(StrRes.PROJECT_PATH));

            _hzmDepthShader = ShaderManager.Instance.GetShader<HzmDepthShader>();
            _colorShader = ShaderManager.Instance.GetShader<ColorShader>();
            _deferredShadingShader = ShaderManager.Instance.GetShader<DeferredShadingShader>();
            _renderDepthShader = ShaderManager.Instance.GetShader<RenderDepthBufferShader>();
            _skyLutShader = ShaderManager.Instance.GetShader<SkyLutShader>();

            Ui3d.BillboardShader.Initialize();
        }

        // ── Init2d ───────────────────────────────────────────────────
        public void Init2d(int width, int height)
        {
            TextGLConfig.Aspect = (float)width / height;
            TextGLConfig.ProjectPath = StrRes.PROJECT_PATH;
            UiText2.FontFamilySet.AddFromFile(Path.GetDirectoryName(Application.ExecutablePath) + @"\fonts\fontList.txt");
            ShaderManager.Instance.AddShader(new UiText2.FontShader(StrRes.PROJECT_PATH));

            _hudGroup = new UiText2.Panel("root");
            _hudGroup.Bounds = Rect.Full;

            _hudGroup.AddText("fps", x: 0.5f, y: 0.02f);
            _hudGroup.AddText("title", x: 0.01f, y: 0.02f, initialText: "GPU Driven");
            _hudGroup.AddText("culled",
                initialText: $"태양각: 방위각{_sunLight.Azimuth}도, 고도각{_sunLight.Elevation}도",
                x: 0.7f, y: 0.92f, fontSize: 0.8f);
            _hudGroup.AddText("camPos", x: 0.6f, y: 0.95f, fontSize: 0.8f, maxChars: 100);
            _hudGroup.AddText("trees", x: 0.01f, y: 0.90f, fontSize: 0.7f, maxChars: 100);
        }

        // ── Init3d ───────────────────────────────────────────────────
        public void Init3d(int width, int height)
        {
            _glControl3.InitGridShader(StrRes.PROJECT_PATH);

            _worldAxisRenderer = new WorldAxisRenderer(StrRes.PROJECT_PATH);

            // HiZ 버퍼를 지형 렌더러보다 먼저 만든다 (생성자에 null 이 넘어가지 않도록)
            _hiZBuffer = new HierarchyZBuffer(width >> DOWN_LEVEL, height >> DOWN_LEVEL, StrRes.PROJECT_PATH);

            //_terrainStreamer = new TerrainStreamingManager2(StrRes.TERRAIN_ROOT_PATH, "TigerCanyon");
            //_terrainStreamer = new TerrainStreamingManager2(StrRes.TERRAIN_ROOT_PATH, "Reunion");
            _terrainStreamer = new TerrainStreamingManager2(StrRes.TERRAIN_ROOT_PATH, "Wulingyuan");
            _terrainRenderer = new TerrainRenderer3(_terrainStreamer, _hiZBuffer);

            string toledoRoot = Path.Combine(EXE_PATH, @"Res\Terrain\blend\toledo\");
            _terrainRenderer.BindlessTerrainTextures.Load(new TerrainTexturePaths
            {
                Root = Path.Combine(EXE_PATH, @"Res\Terrain\blend\"),
                [TerrainTextureSlot.Detail] = StrRes.TERRAIN_DETAILMAP_FILENAMES,
                [TerrainTextureSlot.Rock] = Path.Combine(toledoRoot, "cv_toledo_fortress_cliff.png"),
                [TerrainTextureSlot.MossRock] = Path.Combine(toledoRoot, "rock.png"),
                [TerrainTextureSlot.Road] = Path.Combine(toledoRoot, "grass_1.png"),
                [TerrainTextureSlot.River] = Path.Combine(toledoRoot, "stone.png"),
                [TerrainTextureSlot.WaterNormal] = Path.Combine(EXE_PATH, @"Res\water339_normal.png"),
            }.WithGrounds(StrRes.TERRAIN_BIOM_TOLEDO_TEXTURES));

            foreach (var missing in _terrainRenderer.BindlessTerrainTextures.GetMissingSlots())
                Console.WriteLine($"[경고] 지형 텍스처 누락: {missing}");

            _hiZBufferRenderer = new HiZBufferRenderer(StrRes.PROJECT_PATH, _terrainStreamer,
                _terrainRenderer.QuadVao, _terrainRenderer.IndexCount);

            _lightingManager = new LightingManager();
            ApplySunToLighting();

            // 구름은 렌더가 보류된 동안 노이즈 굽기·메모리를 쓰지 않도록 건너뛴다
            if (ENABLE_CLOUD)
            {
                string cloudCacheDir = Path.Combine(StrRes.PROJECT_PATH, @"Res\Cloud\NoiseCache\");
                _cloudNoise = new CloudNoiseGenerator();
                _cloudNoise.BakeAndUpload(cloudCacheDir);
                // TODO: _weatherTexture 초기화 (지금은 null)
                _cloudRenderer = new VolumetricCloudRenderer(StrRes.PROJECT_PATH, _cloudNoise, _weatherTexture);
            }

            CharacterTextureAtlas.Initialize();
            TextBillboardShader.Initialize();
            SimpleColorShader.Initialize();

            bool supported = Gl.CurrentExtensions.BindlessTexture_ARB;
            Console.WriteLine($"Bindless Texture 지원: {supported}");

            // 셰이더에 대기 데이터 업로드 (한 번만)
            _deferredShadingShader.Bind();
            _deferredShadingShader.UploadAtmosphere(AtmosphereDataBuilder.CreateDefault());
            _deferredShadingShader.Unbind();

            _isLoaded = true;
        }

        /// <summary>태양 방향·고도각을 라이팅 매니저와 하늘 LUT 에 반영한다.</summary>
        private void ApplySunToLighting()
        {
            _lightingManager.SetSunDirection(_sunLight.Direction);
            _lightingManager.Lighting.UpdateByElevation(_sunLight.Elevation);
            _lightingManager.SetDirty();
            _skyDirty = true;
        }

        // ── Start ────────────────────────────────────────────────────
        public void Start()
        {
            ShaderManager.PrintCompileMessages();
            FileHashManager.Finalize();

            _gbuffer = _glControl3.GBuffer;
            _deferredRenderer = new DeferredRenderer(_gbuffer, _deferredShadingShader);

            // 숲 (불러올 수 없으면 null: 숲 없이 계속 진행)
            _forestPass = ForestRenderPass.CreateDefault(
                StrRes.PROJECT_PATH, Application.StartupPath,
                _terrainStreamer, _glControl3.Width, _glControl3.Height);
            // _forestPass.StatsLog = true;   // 숲 통계 로그(굽기·높이 샘플·LOD)가 필요할 때

            _terrainRenderer.IsRenderFarTerrain
                = IniFile.GetPrivateProfileString("render_zone", "far", "True") == "True";
            _terrainRenderer.IsRenderMidTerrain
                = IniFile.GetPrivateProfileString("render_zone", "mid", "True") == "True";
            _terrainRenderer.IsRenderNearTerrain
                = IniFile.GetPrivateProfileString("render_zone", "near", "True") == "True";

            Constants.CAMERA_MOVE_DELTA = MOVE_SPEEDS[_moveSpeedIndex];
        }

        // ── UpdateFrame ──────────────────────────────────────────────
        public void UpdateFrame(int deltaTime, int width, int height, Camera camera)
        {
            if (!_isLoaded) return;

            if (!_isStarted)
            {
                Start();
                _isStarted = true;
            }

            float duration = deltaTime * 0.001f;
            float worldX = camera.PivotPosition.x;
            float worldY = camera.PivotPosition.y;

            _lightingManager.Update();
            _terrainStreamer.Update(duration, worldX, worldY);

            // 나무 타일 → 슬롯 (높이가 준비된 타일부터 굽기)
            _forestPass?.Update(duration, _isVisibleTrees);

            // 카메라를 지형 위로 보정한다. 프러스텀·HiZ·VP 모두 보정된 위치 기준이어야 하므로 가장 먼저 한다.
            {
                Vertex3f pivot = camera.PivotPosition;
                float? terrainHeight = _terrainStreamer.SampleHeight(worldX, worldY);
                if (terrainHeight != null) pivot.z = terrainHeight.Value + 3.0f;
                camera.PivotPosition = pivot;
            }

            _viewFrustum = ViewFrustum.BuildFrustumPolyhedron(camera);

            using (PerfTimer.Measure("HiZ Update"))
            {
                _hiZBuffer.BindFramebuffer();
                _hiZBuffer.PrepareRenderSurface();
                _hiZBufferRenderer.Update(camera);
                _hiZBufferRenderer.Render(duration);
                _hiZBuffer.UnbindFramebuffer();
                _hiZBuffer.GenerateMipmapsUsingFragment(maxLevel: -1, isTransferToCpu: false, isBufferCaptured: false);
            }

            _vp = camera.VPMatrix;
            _view = camera.ViewMatrix;
            _terrainRenderer.Update(duration, camera, _glControl3.CameraUBO, _vp, _view, _viewFrustum, _hiZBuffer);

            float fps = FramePerSecond.FPS;
            if (Math.Abs(fps - _lastFps) > 0.5f)
            {
                _hudGroup.SetText("fps", $"FPS: {fps}");
                _lastFps = fps;
            }

            // 카메라 HUD 는 문자열 할당·텍스트 재구성이 있으므로 주기를 제한한다
            _hudCamTimer += duration;
            if (_hudCamTimer >= HUD_CAM_INTERVAL)
            {
                _hudCamTimer = 0f;
                _hudGroup.SetText("camPos",
                    $"Tile({_terrainStreamer.CurrentTileX}, {_terrainStreamer.CurrentTileY}) " +
                    $"Zone({_terrainStreamer.CurrentZoneX}, {_terrainStreamer.CurrentZoneY}) " +
                    $"카메라 피봇 위치 " +
                    $"({camera.PivotPosition.x:F1}, {camera.PivotPosition.y:F1}, {camera.PivotPosition.z:F1}), " +
                    $"Dist={camera.Distance}m");
            }

            if (_forestPass != null && _forestPass.TryBuildHudText(out string treeHud))
                _hudGroup.SetText("trees", treeHud);
        }

        // ── RenderFrame ──────────────────────────────────────────────
        public void RenderFrame(double deltaTime, Vertex4f backcolor, Camera camera)
        {
            if (!_isLoaded || !_isStarted) return;

            _gbuffer.Bind();
            Gl.Disable(EnableCap.Blend);
            Gl.Enable(EnableCap.DepthTest);   // BlitToScreen 이 끈 상태를 이어받지 않도록
            Gl.ClearColor(1.0f, 0.0f, 0.0f, 0.0f);
            Gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit | ClearBufferMask.StencilBufferBit);

            // Clear 는 뷰포트와 무관하게 전체를 지우므로 바깥 영역에 찌꺼기가 남지 않는다
            int rw = Math.Max(16, (int)(_glControl3.Width * _renderScale));
            int rh = Math.Max(16, (int)(_glControl3.Height * _renderScale));
            Gl.Viewport(0, 0, rw, rh);
            Gl.Enable(EnableCap.CullFace);
            Gl.PolygonMode(MaterialFace.FrontAndBack, _glControl3.PolygonMode);   // Core 프로파일은 FrontAndBack 만 허용

            GpuTimerManager.Begin("GBuffer_Terrain");
            using (PerfTimer.Measure("_terrainRenderer.Render"))
            {
                _terrainRenderer.Render(camera, _glControl3.CameraUBO, _vp, _glControl3.CameraUBO.UboHandle);
            }
            GpuTimerManager.End("GBuffer_Terrain");

            // 숲 (G버퍼에 이어서 그림)
            if (_isVisibleTrees && _forestPass != null)
            {
                GpuTimerManager.Begin("GBuffer_Trees");
                using (PerfTimer.Measure("_forest.Render"))
                {
                    _forestPass.Render(camera, _sunLight.Direction, _glControl3.Height);
                }
                GpuTimerManager.End("GBuffer_Trees");
            }

            _gbuffer.Unbind();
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

            // 디버그 뷰(HiZ 깊이 / G-버퍼)가 켜져 있으면 그것만 그린다 (FormTerrain2.Debug.cs)
            if (!TryRenderDebugView(camera, w, h))
            {
                GpuTimerManager.Begin("Blit_Deferred");
                using (PerfTimer.Measure("_deferredRenderer.Render"))
                {
                    // 하늘 LUT 는 태양이 바뀌었거나 고도가 눈에 띄게 달라졌을 때만 다시 계산한다
                    float camAlt = camera.PivotPosition.z;
                    if (_skyDirty || Math.Abs(camAlt - _skyLutAltitude) > SKY_LUT_ALT_EPS)
                    {
                        _skyLutShader.Dispatch(_sunLight.Direction, camAlt);
                        _skyLutAltitude = camAlt;
                        _skyDirty = false;
                    }
                    _deferredShadingShader.Bind();
                    _deferredShadingShader.LoadSkyLut(_skyLutShader.LutTexture);
                    _deferredShadingShader.Unbind();
                    _deferredRenderer.Render(w, h);
                }
                GpuTimerManager.End("Blit_Deferred");

                GpuTimerManager.Begin("Blit_DepthCopy");
                Gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, _gbuffer.FramebufferId);
                Gl.BindFramebuffer(FramebufferTarget.DrawFramebuffer, 0);
                Gl.BlitFramebuffer(0, 0, w, h, 0, 0, w, h, ClearBufferMask.DepthBufferBit, BlitFramebufferFilter.Nearest);
                Gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
                GpuTimerManager.End("Blit_DepthCopy");

                if (ENABLE_CLOUD && _cloudRenderer != null)
                {
                    GpuTimerManager.Begin("Blit_Cloud");
                    using (PerfTimer.Measure("_cloudRenderer.Render"))
                    {
                        // 수정이 필요함 (속도개선 및 _weatherTexture 초기화)
                        _cloudRenderer.Render(deltaTime, camera, sceneDepthTexId: _gbuffer.DepthTextureId, w, h);
                    }
                    GpuTimerManager.End("Blit_Cloud");
                }
            }

            if (_isVisibleWorldAxis)
                _worldAxisRenderer.Render(camera.VPMatrix);

            // ── 2D UI ───────────────────────────────────────────────
            GpuTimerManager.Begin("Blit_UI2D");
            using (PerfTimer.Measure("2D UI 렌더링"))
            {
                Gl.Disable(EnableCap.DepthTest);
                Gl.Enable(EnableCap.Blend);
                Gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
                Gl.Disable(EnableCap.CullFace);
                Gl.Viewport(0, 0, w, h);
                Gl.PolygonMode(MaterialFace.FrontAndBack, PolygonMode.Fill);
                _hudGroup.Render(Rect.Full);
                Gl.Disable(EnableCap.Blend);
                Gl.Disable(EnableCap.DepthTest);
                Renderer3d.RenderPoint(_colorShader, camera.PivotPosition, camera, new Vertex4f(1, 1, 0, 1), 0.2f);
                Gl.Enable(EnableCap.Blend);
            }
            GpuTimerManager.End("Blit_UI2D");

            //_terrainRenderer.zDEBUG_RenderGpuCulledTileGrid(camera.Width, camera.Height);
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
                case Keys.Left: _sunLight.SetDeltaAzimuth(deltaTheta); needUpdate = true; break;
                case Keys.Right: _sunLight.SetDeltaAzimuth(-deltaTheta); needUpdate = true; break;
                case Keys.Up: _sunLight.SetDeltaElevation(deltaTheta * 0.2f); needUpdate = true; break;
                case Keys.Down: _sunLight.SetDeltaElevation(-deltaTheta * 0.2f); needUpdate = true; break;
            }

            if (needUpdate)
            {
                ApplySunToLighting();
                _hudGroup.SetText("culled", $"태양각: 방위각{_sunLight.Azimuth}도, 고도각{_sunLight.Elevation}도");
            }
        }

        public void KeyUpEvent(object sender, KeyEventArgs e)
        {
            // 디버그 키는 FormTerrain2.Debug.cs 에서 먼저 처리한다
            if (HandleDebugKey(e)) return;

            switch (e.KeyCode)
            {
                case Keys.F9:
                    _terrainRenderer.IsRenderNearTerrain = !_terrainRenderer.IsRenderNearTerrain;
                    IniFile.WritePrivateProfileString("render_zone", "near", _terrainRenderer.IsRenderNearTerrain.ToString());
                    break;
                case Keys.F10:
                    _terrainRenderer.IsRenderMidTerrain = !_terrainRenderer.IsRenderMidTerrain;
                    IniFile.WritePrivateProfileString("render_zone", "mid", _terrainRenderer.IsRenderMidTerrain.ToString());
                    break;
                case Keys.F11:
                    _terrainRenderer.IsRenderFarTerrain = !_terrainRenderer.IsRenderFarTerrain;
                    IniFile.WritePrivateProfileString("render_zone", "far", _terrainRenderer.IsRenderFarTerrain.ToString());
                    break;
                case Keys.OemQuestion:
                    _isVisibleWorldAxis = !_isVisibleWorldAxis;
                    _hudGroup.SetText("culled", $"월드축 {(_isVisibleWorldAxis ? "ON" : "OFF")}");
                    break;
                case Keys.G:
                    _glControl3.IsVisibleGrid = !_glControl3.IsVisibleGrid;
                    break;
                case Keys.R:
                    _isVisibleTrees = !_isVisibleTrees;
                    _hudGroup.SetText("culled", $"나무렌더링 {(_isVisibleTrees ? "ON" : "OFF")}");
                    break;
                case Keys.T:
                    _hudGroup.SetText("culled", $"풀 {(_terrainRenderer.Grass.ToggleEnabled() ? "ON" : "OFF")}");
                    break;
                case Keys.Space:
                    _moveSpeedIndex = (_moveSpeedIndex + 1) % MOVE_SPEEDS.Length;
                    Constants.CAMERA_MOVE_DELTA = MOVE_SPEEDS[_moveSpeedIndex];
                    _hudGroup.SetText("culled", $"이동속도={Constants.CAMERA_MOVE_DELTA}m/s");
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
        // 디자이너가 참조할 수 있어 빈 핸들러는 남겨 둔다.
        private void FormTerrain2_Load(object sender, EventArgs e) { }

        // GlControlerable 인터페이스 구현. 창 설정은 생성자에서 하므로 비워 둔다.
        public void Form_Load(object sender, EventArgs e) { }

        private void FormTerrain2_Resize(object sender, EventArgs e)
        {
            if (_glControl3 == null) return;

            int width = _glControl3.Width;
            int height = _glControl3.Height;

            if (width <= 0 || height <= 0) return;

            TextGLConfig.Aspect = (float)width / height;
            _hudGroup?.RebuildAll();

            if (_hiZBuffer == null) return;
            _hiZBuffer.ReBuild(width >> DOWN_LEVEL, height >> DOWN_LEVEL);
        }

        private static void TryDispose(object o)
        {
            try { (o as IDisposable)?.Dispose(); }
            catch (Exception ex) { Console.WriteLine($"[Dispose] {o?.GetType().Name}: {ex.Message}"); }
        }

        private void FormTerrain2_FormClosing(object sender, FormClosingEventArgs e)
        {
            // 렌더 루프가 해제된 객체를 건드리지 않도록 먼저 막는다
            _isLoaded = false;

            if (_sunLight != null)
            {
                IniFile.WritePrivateProfileString("sunlight", "Azimuth", _sunLight.Azimuth);
                IniFile.WritePrivateProfileString("sunlight", "Elevation", _sunLight.Elevation);
            }

            _cloudRenderer?.Dispose();
            _forestPass?.Dispose();
            _forestPass = null;
            TryDispose(_terrainRenderer);
            TryDispose(_hiZBuffer);
            _hudGroup?.Dispose();

            // 임시 쉐이더 파일 정리
            ShaderManager.CleanupTempShaderFiles();
        }
    }
}