using Common;
using Common.Abstractions;
using Common.Theme;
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
using Structures;
using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using Terrain;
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

        private GlControl3 _glControl3;
        private bool _isLoaded = false;
        private bool _isStarted = false;
        private int _lastFpsInt = -1;

        // ── 시스템 관련 ────────────────────────────────────────────────

        // UI 2D
        private UiText2.Panel _hudGroup;

        private float _hudCamTimer;                         // camPos HUD 갱신 주기 제한
        private const float HUD_CAM_INTERVAL = 0.1f;

        // 구간별 CPU/GPU 시간 HUD: 텍스트 + 그래프를 PerfHud 가 함께 관리한다 (메뉴의 성능 표시)
        private PerfHud _perfHud;
        private static bool _isProbeEnabled = true;          // 구간 측정(Probe) 여부 (개발자 키 Shift + F8). false 면 GPU 쿼리·CPU 타이머를 만들지 않는다

        // 프레임 전체 측정 (F7). 이름에 Update_/Render_/Blit_ 접두사를 쓰지 않아 그룹 합계에 섞이지 않는다.
        private const string FRAME_ALL = "Frame_All";       // 이번 UpdateFrame 시작 ~ 다음 UpdateFrame 시작 (GlControl3·SwapBuffers·대기 포함)
        private const string FRAME_CODE = "Frame_Code";     // UpdateFrame 시작 ~ BlitToScreen 끝 (FormTerrain2 가 부르는 구간)
        private bool _frameAllOpen;                          // Frame_All 이 열려 있는가 (다음 프레임 시작에서 닫는다)
        private bool _frameCodeOpen;                         // Frame_Code 가 열려 있는가 (BlitToScreen 끝에서 닫는다)
        private PerfTimer.Scope _frameAllCpu;                // Frame_All CPU 측정 (프레임을 넘어가므로 필드에 보관)
        private PerfTimer.Scope _frameCodeCpu;               // Frame_Code CPU 측정

        // 토글
        private bool _isVisibleWorldAxis = false;
        private bool _isVisibleTrees = true;

        // HiZ
        private HiZPass _hiZ;

        // ── 렌더링 + 세이더 ────────────────────────────────────────────

        // 렌더러
        private WorldAxisRenderer _worldAxisRenderer;
        private DeferredRenderer _deferredRenderer;
        private AntiAliasing _antiAliasing;                 // 계단 줄이기 (FXAA). 디퍼드와 연기를 그린 화면에 쓴다
        private GBuffer _gbuffer;

        // 셰이더
        private ColorShader _colorShader;
        private DeferredShadingShader _deferredShadingShader;
        private RenderDepthBufferShader _renderDepthShader;
        private SkyLutShader _skyLutShader;
        private ShadowMapDebugShader _shadowMapDebugShader;
        private ShadowManager _shadow;                     // 캐스케이드 섀도맵 (ShadowManager.cs)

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
        private const float SKY_LUT_ALT_EPS = 2f;// m

        // 구름. 끄면 노이즈 텍스처와 버퍼도 만들지 않는다 (실행 중에 켜고 끄는 것은 메뉴의 "구름")
        private static readonly bool ENABLE_CLOUD = true;
        CloudNoiseGenerator _cloudNoise;            // 3D 노이즈 텍스처
        CloudMapRenderer _cloudRenderer;            // 구름 지도 렌더러 (null = 구름 없음)

        // ── 숲 (GPU-driven 나무, 스트리밍 슬롯) ──────────────────────
        // 수종은 테마가 정한다 (Res\Themes)
        private readonly Wind _wind = new Wind();   // 풀과 나무가 함께 읽는 바람
        private readonly WorldClock _clock = new WorldClock();   // 절기와 시각. 저절로 흐르고 (FormTerrain2.Day.cs), 메뉴에서 바꾸면 해가 그때의 자리로 간다 (FormTerrain2.Ui.cs)
        private ForestRenderPass _forestPass;   // 숲 불러오기·갱신·렌더·HUD·통계를 맡는 패스 (null = 숲 없음)

        // 카메라 이동 속도 순환 (= 키, 숫자 0 의 오른쪽 두 번째. Space 는 점프)
        private static readonly float[] MOVE_SPEEDS = { 3f, 10f, 50f, 800f };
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

            _glControl3 = new GlControl3(TITLE, Application.StartupPath, ProjectFolder.Ui,
                useGBuffer: true, autoBlitToScreen: false);

            LoadWorld();   // 지형과 테마 (FormTerrain2.World.cs). 위에서 설정 파일의 이름이 정해진 뒤, 카메라의 자리를 읽기 전에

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
            _sunLight = new SunLight(azimuth, elevation);   // 방향키로도 옮기므로 저장한 자리를 쓴다. 시간이 흐르면 InitDay 가 시계의 자리로 옮긴다
            _clock.Term = (int)IniFile.GetPrivateProfileFloat("time", "Term", WorldClock.DEFAULT_TERM);
            _clock.Hour = IniFile.GetPrivateProfileFloat("time", "Hour", WorldClock.DEFAULT_HOUR);
            InitDay();   // 하루의 흐름 (FormTerrain2.Day.cs)

            ShaderManager.Instance.AddShader(new ColorShader(StrRes.PROJECT_PATH));
            ShaderManager.Instance.AddShader(new DeferredShadingShader(StrRes.PROJECT_PATH));
            ShaderManager.Instance.AddShader(new TerrainTessellationShader(StrRes.PROJECT_PATH));
            ShaderManager.Instance.AddShader(new TerrainCullComputeShader(StrRes.PROJECT_PATH));
            ShaderManager.Instance.AddShader(new HzmDepthShader(StrRes.PROJECT_PATH));
            ShaderManager.Instance.AddShader(new RenderDepthBufferShader(StrRes.PROJECT_PATH));
            ShaderManager.Instance.AddShader(new SkyLutShader(StrRes.PROJECT_PATH));
            ShaderManager.Instance.AddShader(new ShadowMapDebugShader(StrRes.PROJECT_PATH));

            _hiZ = new HiZPass(StrRes.PROJECT_PATH);
            _hiZ.BindShader();
            _colorShader = ShaderManager.Instance.GetShader<ColorShader>();
            _deferredShadingShader = ShaderManager.Instance.GetShader<DeferredShadingShader>();
            _renderDepthShader = ShaderManager.Instance.GetShader<RenderDepthBufferShader>();
            _skyLutShader = ShaderManager.Instance.GetShader<SkyLutShader>();
            _shadowMapDebugShader = ShaderManager.Instance.GetShader<ShadowMapDebugShader>();

            Ui3d.BillboardShader.Initialize();
        }

        // ── Init2d ───────────────────────────────────────────────────
        public void Init2d(int width, int height)
        {
            TextGLConfig.Aspect = (float)width / height;
            TextGLConfig.ProjectPath = StrRes.PROJECT_PATH;
            UiText2.FontFamilySet.AddFromFile(Path.Combine(ProjectFolder.Fonts, "fontList.txt"));
            ShaderManager.Instance.AddShader(new UiText2.FontShader(StrRes.PROJECT_PATH));
            UiRenderState.IsStateKnown = true;   // 3D 의 상태는 RenderFrame 이 다시 정한다. UI 를 그릴 때마다 GL 에 묻지 않는다

            _hudGroup = new UiText2.Panel("root");
            _hudGroup.Bounds = Rect.Full;

            _hudGroup.AddText("fps", x: 0.92f, y: 0.02f);
            InitDayHud();   // 위 가운데의 방위와 시각 (FormTerrain2.Day.cs)
            _hudGroup.AddText("title", x: 0.01f, y: 0.02f, initialText: "GPU Driven");
            _hudGroup.AddText("culled",
                initialText: $"태양각: 방위각{_sunLight.Azimuth}도, 고도각{_sunLight.Elevation}도",
                x: 0.01f, y: 0.87f, fontSize: 0.8f);   // 결과 문구. 핫바의 위, 왼쪽 끝에서 시작해 긴 문구도 잘리지 않는다
            _hudGroup.AddText("village", x: 0.01f, y: 0.05f, fontSize: 0.8f, maxChars: 100, initialText: " ");   // 월드 마을의 진행 (FormTerrain2.Blueprint.cs)
            _hudGroup.AddText("missingTrees", x: 0.01f, y: 0.08f, fontSize: 0.8f, maxChars: 200, initialText: " ");   // 불러오지 못한 나무 파일 (FormTerrain2.Tree.cs)
            _hudGroup.AddText("interactHint", x: 0.45f, y: 0.80f, fontSize: 0.9f, maxChars: 60, initialText: " ");   // 앞에 있는 문과 말의 안내 (FormTerrain2.Interact.cs)
            _hudGroup.AddText("camPos", x: 0.01f, y: 0.84f, fontSize: 0.8f, maxChars: 100);
            _hudGroup.AddText("trees", x: 0.01f, y: 0.81f, fontSize: 0.7f, maxChars: 100, color: new Vertex4f(1, 0, 1, 1),
                initialText: " ");   // 나무 통계. 개발자 키 T 로 켠다

            // 구간별 CPU/GPU 시간 HUD (텍스트 6줄 + CPU/GPU 그래프 + 범례). 배치·목표 FPS 는 PerfHud.Settings 에서 바꾼다.
            // GL 컨텍스트가 있는 이 시점에 만든다. UiText2 에는 델리게이트로만 접근한다.
            _perfHud = new PerfHud(
                addText: (id, x, y, fontSize, maxChars, initialText) =>
                {
                    if (initialText != null)
                        _hudGroup.AddText(id, x: x, y: y, fontSize: fontSize, maxChars: maxChars, initialText: initialText);
                    else
                        _hudGroup.AddText(id, x: x, y: y, fontSize: fontSize, maxChars: maxChars);
                },
                setText: (id, text) => _hudGroup.SetText(id, text),
                settings: new PerfHud.Settings { DetailTimers = new[] { "Plant_Silver", "Plant_Crop", "Plant_Meadow", "Plant_Weed", "NearTerrain" }, DetailLabels = new[] { "큰 풀", "작물", "들꽃", "낮은 잡초", "가까운 땅" } });

            _perfHud.Hide();

            InitShortcuts();   // 단축키 표 (FormTerrain2.Keys.cs). 도움말 창이 읽으므로 InitUi 보다 먼저
            InitUi();   // 새 UI 테스트 메뉴 (FormTerrain2.Ui.cs). _glControl3.Ui 는 이 시점에 준비되어 있다
        }

        // ── Init3d ───────────────────────────────────────────────────
        public void Init3d(int width, int height)
        {
            _glControl3.InitGridShader(StrRes.PROJECT_PATH);

            _worldAxisRenderer = new WorldAxisRenderer(StrRes.PROJECT_PATH);

            // HiZ 버퍼를 지형 렌더러보다 먼저 만든다 (생성자에 null 이 넘어가지 않도록)
            var hiZBuffer = _hiZ.CreateBuffer(width, height);

            _terrainStreamer = new TerrainStreamingManager2(ProjectFolder.Terrain, _world.Name, GetSaveFolder("edits"));
            _terrainRenderer = new TerrainRenderer3(_terrainStreamer, hiZBuffer);

            GroundTextures ground = _theme.Ground;
            _terrainRenderer.BindlessTerrainTextures.Load(new TerrainTexturePaths
            {
                [TerrainTextureSlot.Detail] = _theme.FindGround(ground.Detail),
                [TerrainTextureSlot.Rock] = _theme.FindGround(ground.Rock),
                [TerrainTextureSlot.MossRock] = _theme.FindGround(ground.MossRock),
                [TerrainTextureSlot.Road] = _theme.FindGround(ground.Road),
                [TerrainTextureSlot.River] = _theme.FindGround(ground.River),
                [TerrainTextureSlot.WaterNormal] = _theme.FindGround(ground.WaterNormal),
            }.WithGrounds(Array.ConvertAll(ground.Levels, _theme.FindGround)));

            _terrainRenderer.TerrainParams.SetStrataStrength(ground.Strata);

            GlErrorLog.Check("지형 텍스처");

            foreach (var missing in _terrainRenderer.BindlessTerrainTextures.GetMissingSlots())
                Console.WriteLine($"[경고] 지형 텍스처 누락: {missing}");

            _hiZ.AttachRenderer(new HiZBufferRenderer(_terrainRenderer));

            _lightingManager = new LightingManager();
            _lightingManager.Lighting.ShadeBrightness = IniFile.GetPrivateProfileFloat("sunlight", "Shade", SceneLighting.DEFAULT_SHADE_BRIGHTNESS);
            _lightingManager.Lighting.AirDensity = IniFile.GetPrivateProfileFloat("sunlight", "Air", 1f) * SceneLighting.DEFAULT_AIR_DENSITY;   // 저장하는 값은 기본값의 몇 배인가이다
            _lightingManager.Lighting.IsGammaCorrected = IniFile.GetPrivateProfileString("sunlight", "Gamma", "True") == "True";
            if (_world.HazeBase.HasValue) _lightingManager.Lighting.HazeBase = _world.HazeBase.Value;
            ApplySunToLighting();

            if (ENABLE_CLOUD)
            {
                _cloudNoise = new CloudNoiseGenerator();
                _cloudNoise.BakeAndUpload(ProjectFolder.CloudCache);
                _cloudRenderer = new CloudMapRenderer(StrRes.PROJECT_PATH, _cloudNoise);
                GlErrorLog.Check("구름");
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

            _shadow = new ShadowManager();   // 캐스터는 Start() 에서 등록한다
            _antiAliasing = new AntiAliasing(StrRes.PROJECT_PATH);
            InitAmbientShade();   // 구석의 그늘 (FormTerrain2.AmbientShade.cs)
            InitLocalLights();    // 점광원과 스폿광 (FormTerrain2.Light.cs)

            GlErrorLog.Check("셰이더와 섀도맵");

            InitCamera();  // 마우스 감도와 카메라 (FormTerrain2.Camera.cs)
            InitActor();   // 캐릭터 (FormTerrain2.Actor.cs)
            InitPhysics(); // 물리 (FormTerrain2.Physics.cs)
            GlErrorLog.Check("캐릭터와 물리");
            InitStructures(); // 구조물 (FormTerrain2.Structure.cs)
            GlErrorLog.Check("구조물");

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
                StrRes.PROJECT_PATH, _theme,
                _terrainStreamer, _glControl3.Width, _glControl3.Height);
            GlErrorLog.Check("숲");
            if (_forestPass != null) _forestPass.Wind = _wind;
            _terrainRenderer.Plants.Wind = _wind;
            _terrainRenderer.Clock = _clock;
            _terrainRenderer.Plants.Density = IniFile.GetPrivateProfileFloat("plant", "Density", 1f);
            if (_forestPass != null) _forestPass.GroundCover = _structureGroundCover;   // 집이 선 자리의 나무를 뺀다 (FormTerrain2.Structure.cs)
            if (_forestPass != null) _forestPass.ReservedLand = _reservedLands;   // 논밭과 길의 나무를 뺀다 (FormTerrain2.Road.cs)
            ShowMissingTreeFiles();
            // _forestPass.StatsLog = true;   // 숲 통계 로그(굽기·높이 샘플·LOD)가 필요할 때

            RegisterShadowCasters();
            PrintMemory();   // FormTerrain2.Debug.cs

            _terrainRenderer.IsRenderFarTerrain
                = IniFile.GetPrivateProfileString("render_zone", "far", "True") == "True";
            _terrainRenderer.IsRenderMidTerrain
                = IniFile.GetPrivateProfileString("render_zone", "mid", "True") == "True";
            _terrainRenderer.IsRenderNearTerrain
                = IniFile.GetPrivateProfileString("render_zone", "near", "True") == "True";

            Constants.CAMERA_MOVE_DELTA = MOVE_SPEEDS[_moveSpeedIndex];

            // 성능 HUD 는 꺼진 상태로 시작한다 (Init2d 에서 Hide). 켜려면 메뉴의 "성능 표시".
        }


        // ── UpdateFrame ──────────────────────────────────────────────
        public void UpdateFrame(int deltaTime, int width, int height, Camera camera)
        {
            if (!_isLoaded) return;

            BeginFrameProbes();   // 프레임 전체 측정: 지난 프레임을 닫고 이번 프레임을 연다

            if (!_isStarted)
            {
                Start();
                _isStarted = true;
            }

            float duration = FramePerSecond.DeltaSeconds;   // 정수 ms(올림)가 아니라 실제 프레임 시간. 캐릭터·카메라·물리가 같은 값을 쓴다
            float worldX = camera.PivotPosition.x;
            float worldY = camera.PivotPosition.y;

            _wind.Update(duration);
            UpdateDay(duration);   // 시간과 해 (FormTerrain2.Day.cs). 조명을 올리기 전에 한다
            _lightingManager.Update();
            using (new Probe("Update_Streamer"))
            {
                _terrainStreamer.Update(duration, worldX, worldY);
            }
            StreamStructures(worldX, worldY);   // 구조물 읽기와 저장 (FormTerrain2.Structure.cs)

            // 나무 타일 → 슬롯 (높이가 준비된 타일부터 굽기)
            using (new Probe("Update_Forest"))
            {
                _forestPass?.Update(duration, _isVisibleTrees);
            }

            // 카메라를 지형 위로 보정한다. 프러스텀·HiZ·VP 모두 보정된 위치 기준이어야 하므로 가장 먼저 한다.
            Vertex3f pivot = camera.PivotPosition;
            float? terrainHeight = _terrainStreamer.SampleHeight(worldX, worldY);
            if (terrainHeight != null) pivot.z = terrainHeight.Value + ACTOR_CAMERA_HEIGHT;
            camera.PivotPosition = pivot;

            using (new Probe("Update_Actor"))
            {
                UpdateActors(duration, camera);
            }

            using (new Probe("Update_Physics"))
            {
                UpdatePhysics(duration, camera);
            }
            _boats?.Update(duration, camera.PivotPosition);   // 나룻배를 수면에 띄운다 (FormTerrain2.Boat.cs)
            UpdateStructures(camera);   // 구조물 놓기 요청 처리 (FormTerrain2.Structure.cs)
            UpdateInteract(duration, camera);   // 앞에 있는 문과 말: 안내, 여닫기, 고삐 잡기 (FormTerrain2.Interact.cs)

            using (new Probe("Update_Camera"))
            {
                UpdateCameraView(duration, camera);   // 피봇을 따라가는 눈의 자리 (FormTerrain2.Camera.cs)
            }
            UpdateFog(duration, camera);   // 안개의 양 (FormTerrain2.Fog.cs)
            camera.UpdateCloseNear(GetCameraClearance(camera));   // 가까운 패스들이 함께 쓰는 NEAR. 카메라 자리가 정해진 뒤에 한다

            _viewFrustum = ViewFrustum.BuildFrustumPolyhedron(camera, scaled: 0.6f);

            // 카메라가 지형 위로 보정된 뒤, 태양 방향이 확정된 상태에서 캐스케이드를 계산한다
            _shadow.Update(camera, _sunLight.Direction);

            using (new Probe("Update_HiZ"))
            {
                // 지형의 HiZ 는 카메라 UBO 의 행렬로 그린다. UBO 에는 피봇을 보정하기 전의 카메라가 올라가 있으므로 다시 올린다
                _glControl3.CameraUBO.UpdateCameraUbo(camera);
                PrepareStructureView();
                _hiZ.Update(camera, duration);
            }
            FrameTimeline.Mark("HiZ");

            _vp = camera.VPMatrix;
            _view = camera.ViewMatrix;
            using (new Probe("Update_CharAnim"))
            {
                PrepareCharacters(duration, camera);   // 카메라 행렬이 정해진 뒤에 그릴 캐릭터를 추리고 애니메이터를 돌린다
            }
            UpdateIkTest(duration);   // 팔 IK 시험 (FormTerrain2.IkTest.cs). 포즈가 새로 만들어진 직후에 적용한다
            UpdateFootIkTest(duration);   // 발 IK 시험 측정, HUD (FormTerrain2.FootIkTest.cs). 발 IK 자체는 Human.UpdateSeconds 안에서 돈다
            using (new Probe("Update_Terrain"))
            {
                _terrainRenderer.Update(duration, camera, _glControl3.CameraUBO, _vp, _view, _viewFrustum, _hiZ.Buffer);
            }

            int fpsInt = (int)(FramePerSecond.FPS + 0.5f);
            if (fpsInt != _lastFpsInt)
            {
                _lastFpsInt = fpsInt;
                _hudGroup.SetText("fps", "FPS: " + fpsInt.ToString());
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

            // 통계를 끄면 나무 수가 0 이라 HUD 를 갱신하지 않는다 ("나무 통계 OFF" 문장을 유지)
            if (_forestPass != null && _forestPass.StatsEnabled && _forestPass.TryBuildHudText(out string treeHud))
                _hudGroup.SetText("trees", treeHud);

            // 구간별 성능 HUD (텍스트 + 그래프): 문자열 할당이 있으므로 내부에서 0.5초 주기로만 갱신한다
            _perfHud?.Update(duration);

            UpdateLantern(camera);   // 캐릭터가 든 초롱 (FormTerrain2.Light.cs)
            UpdateDayHud(camera);   // 방위와 시각 (FormTerrain2.Day.cs)
            UpdateUi();   // 새 UI 테스트 메뉴 표시 여부 (FormTerrain2.Ui.cs)
        }

        /// <summary>카메라에서 둘레의 가장 높은 땅까지의 높이 (m). 비탈 옆에 떠 있을 때를 위해 옆의 땅도 본다</summary>
        private float GetCameraClearance(Camera camera)
        {
            const float REACH = 24.0f;      // 살피는 거리 (m)
            Vertex3f eye = camera.Position;
            float highest = float.MinValue;
            for (int y = -1; y <= 1; y++)
            {
                for (int x = -1; x <= 1; x++)
                {
                    float? ground = _terrainStreamer.SampleHeight(eye.x + x * REACH, eye.y + y * REACH);
                    if (ground.HasValue) highest = Math.Max(highest, ground.Value);
                }
            }
            return highest > float.MinValue ? eye.z - highest : 0.0f;
        }

        /// <summary>
        /// 프레임 전체 측정. UpdateFrame 맨 앞에서 부른다.
        /// 지난 프레임의 Frame_All(과 BlitToScreen 까지 못 간 Frame_Code)을 닫고, 이번 프레임 것을 연다.
        /// Frame_All − Frame_Code = GlControl3 가 BlitToScreen 뒤에 하는 일 + SwapBuffers + GPU 대기.
        /// Frame_Code − (Probe 합) = FormTerrain2 안에서 Probe 로 감싸지 않은 구간.
        /// </summary>
        private void BeginFrameProbes()
        {
            if (_frameAllOpen)
            {
                _frameAllCpu.Dispose();
                GpuTimerManager.End(FRAME_ALL);
                _frameAllOpen = false;
            }
            EndFrameCodeProbe();   // BlitToScreen 이 불리지 않은 프레임 대비

            if (!_isProbeEnabled) return;

            GpuTimerManager.Begin(FRAME_ALL);
            _frameAllCpu = PerfTimer.Measure(FRAME_ALL);
            _frameAllOpen = true;

            GpuTimerManager.Begin(FRAME_CODE);
            _frameCodeCpu = PerfTimer.Measure(FRAME_CODE);
            _frameCodeOpen = true;
        }

        /// <summary>Frame_Code 를 닫는다 (BlitToScreen 끝). 열려 있지 않으면 아무것도 하지 않는다.</summary>
        private void EndFrameCodeProbe()
        {
            if (!_frameCodeOpen) return;
            _frameCodeCpu.Dispose();
            GpuTimerManager.End(FRAME_CODE);
            _frameCodeOpen = false;
        }

        /// <summary>
        /// 같은 이름으로 CPU(PerfTimer)와 GPU(GpuTimerManager)를 함께 측정한다.
        /// GpuTimer 는 타임스탬프 쿼리라 중첩해도 오류는 없지만, 겹치면 접두사 합계에 이중으로 더해지므로 겹치지 않게 쓴다.
        /// _isProbeEnabled 가 false 면 아무것도 측정하지 않는다 (_name == null 로 표시).
        /// </summary>
        private readonly struct Probe : IDisposable
        {
            private readonly string _name;           // null = 측정 안 함
            private readonly PerfTimer.Scope _cpu;   // struct 그대로 담아 박싱(힙 할당)을 피한다

            public Probe(string name)
            {
                if (!_isProbeEnabled)
                {
                    _name = null;
                    _cpu = default(PerfTimer.Scope);
                    return;
                }

                _name = name;
                GpuTimerManager.Begin(name);
                _cpu = PerfTimer.Measure(name);
            }

            public void Dispose()
            {
                if (_name == null) return;   // 측정을 끈 상태에서 만들어진 Probe (Begin 을 부르지 않았다)

                _cpu.Dispose();
                GpuTimerManager.End(_name);
            }
        }

        // ── RenderFrame ──────────────────────────────────────────────
        public void RenderFrame(double deltaTime, Vertex4f backcolor, Camera camera)
        {
            if (!_isLoaded || !_isStarted) return;

            // 섀도맵은 G-버퍼보다 먼저 그린다 (자체 FBO·뷰포트를 쓴다)
            using (new Probe("Render_Shadow"))
            {
                _shadow.RenderDepth(camera, _glControl3.CameraUBO);
            }
            FrameTimeline.Mark("그림자");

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

            using (new Probe("Render_Terrain"))
            {
                _terrainRenderer.Render(camera, _glControl3.CameraUBO, _vp, _glControl3.CameraUBO.UboHandle);
            }

            // 숲 (G버퍼에 이어서 그림)
            if (_isVisibleTrees && _forestPass != null)
            {
                using (new Probe("Render_Trees"))
                {
                    // 나무 픽셀에 스텐실 비트를 써 둔다 → 이어지는 원거리 지형이 나무 뒤를 셰이딩하지 않는다
                    // (잎은 discard 된 곳에 스텐실이 안 써지므로 실루엣 그대로 남는다)
                    Gl.Enable(EnableCap.StencilTest);
                    Gl.StencilMask(TerrainRenderer3.STENCIL_OCCLUDES_FAR);
                    Gl.StencilFunc(StencilFunction.Always, (int)TerrainRenderer3.STENCIL_OCCLUDES_FAR, 0xFF);
                    Gl.StencilOp(StencilOp.Keep, StencilOp.Keep, StencilOp.Replace);

                    _forestPass.SetHiZ(_hiZ.Buffer.MipChain, _hiZ.Buffer.Levels);   // 이번 프레임에 만든 것 (UpdateFrame)
                    _forestPass.Render(camera, _sunLight.Direction, _glControl3.Height);
                    ShowTreeCount();   // 요청이 있을 때만 (FormTerrain2.Debug.cs)

                    Gl.StencilMask(0xFF);
                    Gl.Disable(EnableCap.StencilTest);
                }
            }

            // 캐릭터 (FormTerrain2.Actor.cs): 원거리 지형보다 먼저 G-버퍼에 그린다
            using (new Probe("Render_Actor"))
            {
                RenderActor(camera);
            }

            // 물리 물체 (FormTerrain2.Physics.cs): 캐릭터와 같이 G-버퍼에 그려서 조명·그림자를 받게 한다
            using (new Probe("Render_Physics"))
            {
                RenderPhysics(camera);
            }

            // 구조물 (FormTerrain2.Structure.cs): 지형에 가려지도록 G-버퍼에 그린다
            using (new Probe("Render_Structure"))
            {
                RenderStructures(camera);
            }

            _gbuffer.Unbind();
            FrameTimeline.Mark("G-버퍼");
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
                // 구름 지도 굽기. 디퍼드가 읽으므로 먼저 한다
                if (_cloudRenderer != null)
                {
                    using (new Probe("Blit_Cloud"))
                    {
                        UpdateClouds(deltaTime, camera);
                    }
                }

                // 산과 구름의 그림자 (FormTerrain2.SunShade.cs). 해가 움직일 때만 다시 만든다. 구름 지도를 구운 뒤에 한다
                using (new Probe("Blit_SunShade"))
                {
                    UpdateSunShade(camera);
                }

                // 구석의 그늘 (FormTerrain2.AmbientShade.cs): 디퍼드가 읽는다
                using (new Probe("Blit_Shade"))
                {
                    RenderAmbientShade(w, h);
                }

                // 점광원과 스폿광 (FormTerrain2.Light.cs): 디퍼드가 읽는다
                RenderLocalLights(camera, w, h);

                _antiAliasing.Begin(w, h);   // 켜져 있으면 여기부터 End 까지 텍스처에 그린다

                // 여기부터는 모두 화면을 덮는 그림이다. 깊이 검사와 면 제거를 끄고 시작하며, 켜는 패스가 없다
                Gl.Disable(EnableCap.DepthTest);
                Gl.Disable(EnableCap.CullFace);
                Gl.Disable(EnableCap.Blend);

                using (new Probe("Blit_Deferred"))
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
                    _deferredShadingShader.LoadSkyLut(_skyLutShader.LutTexture, _skyLutShader.AirTexture);
                    _cloudRenderer?.Bind(_deferredShadingShader);
                    _shadow.Bind(_deferredShadingShader, _shadowDebugMode);
                    _deferredShadingShader.LoadFoliageShadowCascades(TREE_SHADOW_MESH_CASCADE_COUNT);
                    _deferredShadingShader.Unbind();

                    _deferredRenderer.Render(w, h);
                }
                FrameTimeline.Mark("디퍼드");

                // 강에 비친 풍경 (FormTerrain2.Structure.cs): 절반 해상도로 미리 구해 둔다. 메뉴의 "풍경 비침" 으로 끈다
                using (new Probe("Blit_Reflect"))
                {
                    RenderRiverReflection(camera, w, h);
                }

                // 강의 수면 (FormTerrain2.Structure.cs): 지금까지 그린 화면을 물 밑의 바닥으로 읽는다. 연기는 그 위에 덮는다
                using (new Probe("Blit_Water"))
                {
                    RenderRiver(deltaTime * 0.001f, camera, w, h);
                }

                // 안개 (FormTerrain2.Fog.cs): 강까지 그린 화면 위에 덮는다. 연기는 스스로 안개에 잠긴다
                using (new Probe("Blit_Fog"))
                {
                    RenderFog(w, h);
                }

                // 굴뚝 연기 (FormTerrain2.Structure.cs): 반투명이라 G-버퍼에 넣지 않고 디퍼드 위에 덮는다
                using (new Probe("Blit_Smoke"))
                {
                    RenderSmoke(deltaTime * 0.001f, camera, w, h);
                }

                // 계단을 줄이며 화면(프레임버퍼 0)으로 옮긴다. 글자와 메뉴는 이 뒤에 그리므로 흐려지지 않는다
                using (new Probe("Blit_Antialias"))
                {
                    _antiAliasing.End();
                }

                using (new Probe("Blit_DepthCopy"))
                {
                    Gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, _gbuffer.FramebufferId);
                    Gl.BindFramebuffer(FramebufferTarget.DrawFramebuffer, 0);
                    // G-버퍼에는 RenderFrame 이 축소 크기(rw×rh)로 그렸다 → 그 범위를 화면 전체로 늘려 복사 (깊이는 Nearest 만 허용)
                    int rw = Math.Max(16, (int)(w * _renderScale));
                    int rh = Math.Max(16, (int)(h * _renderScale));
                    Gl.BlitFramebuffer(0, 0, rw, rh, 0, 0, w, h, ClearBufferMask.DepthBufferBit, BlitFramebufferFilter.Nearest);
                    Gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
                }
            }

            CheckScreen(w, h);   // 요청이 있을 때만 (FormTerrain2.Debug.cs)

            // 복사해 온 깊이와 견주는 것들은 그 깊이를 그린 클립으로 투영한다
            float baseNear = camera.NEAR, baseFar = camera.FAR;
            camera.NEAR = camera.CloseNear;
            camera.FAR = Camera.CLOSE_FAR;
            if (_isVisibleWorldAxis)
                _worldAxisRenderer.Render(camera.VPMatrix);

            //RenderActorAxis(camera);   // 캐릭터 발밑 좌표축 (FormTerrain2.Actor.cs, 숫자패드 2)
            RenderIkTestMarkers(camera);   // 팔 IK 시험 마커 (FormTerrain2.IkTest.cs)
            RenderFootIkTestMarkers(camera);   // 발 IK 시험 마커 (FormTerrain2.FootIkTest.cs)
            camera.NEAR = baseNear;
            camera.FAR = baseFar;
            _ = camera.VPMatrix;   // 행렬 캐시를 원래 클립으로 되돌린다

            // ── 2D UI ───────────────────────────────────────────────
            using (new Probe("Blit_UI2D"))
            {
                Gl.Disable(EnableCap.DepthTest);
                Gl.Enable(EnableCap.Blend);
                Gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
                Gl.Disable(EnableCap.CullFace);
                Gl.Viewport(0, 0, w, h);
                Gl.PolygonMode(MaterialFace.FrontAndBack, PolygonMode.Fill);
                _hudGroup.Render(Rect.Full);
                _perfHud?.Render();
                _terrainRenderer.RenderDebugOverlay(camera);
                Gl.Disable(EnableCap.Blend);
                Gl.Disable(EnableCap.DepthTest);
                Gl.Enable(EnableCap.Blend);
            }

            //_terrainRenderer.zDEBUG_RenderGpuCulledTileGrid(camera.Width, camera.Height);

            FrameTimeline.Mark("화면");
            EndFrameCodeProbe();   // Frame_Code 닫기 (여기 이후 GlControl3 의 작업은 Frame_All 에만 들어간다)
        }

        /// <summary>이번 프레임 몫의 구름 지도를 굽는다. 햇빛과 하늘빛은 그늘 밝기와 감마 변환을 넣지 않은 값이다. 구름은 하늘과 같이 감마 변환을 하지 않는다.</summary>
        private void UpdateClouds(int deltaTime, Camera camera)
        {
            SceneLighting lighting = _lightingManager.Lighting;
            _cloudRenderer.Update(deltaTime, camera, lighting.SunDirection, lighting.SkySunlight, lighting.SkyAmbient);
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
            if (_glControl3.IsUi2dMode) return;   // UI 모드에서는 게임 키 무시 (Tab 은 GlControl3 가 처리)

            if (IsSubBarKey(e)) return;   // 펼친 세부 칸을 고르는 키. 고르는 것은 뗄 때 한다 (HandleHotbarKey)
            if (HandleStructureKeyDown(e)) return;   // Delete: 지울 구조물 보기 (FormTerrain2.Structure.cs)
            if (HandleInteractKeyDown(e)) return;   // Enter: 문 여닫기, 고삐 잡기 (FormTerrain2.Interact.cs)
            if (HandleActorKeyDown(e)) return;   // Space: 점프 (FormTerrain2.Actor.cs)
            HandleShortcutKeyDown(e);   // 나머지 단축키 (FormTerrain2.Keys.cs 의 표)
        }

        public void KeyUpEvent(object sender, KeyEventArgs e)
        {
            HandleShortcutKeyUp(e);   // UI 모드로 바뀐 뒤에 떼도 알 수 있게 가장 먼저 본다
            if (_glControl3.IsUi2dMode) return;   // UI 모드에서는 게임 키 무시 (Tab 은 GlControl3 가 처리)

            if (HandleInteractKeyUp(e)) return;   // Enter 떼기 (FormTerrain2.Interact.cs)
            if (HandleActorKeyUp(e)) return;   // Space: 점프 키 떼기 (FormTerrain2.Actor.cs)
            if (_isDevKeysOn && HandleFootIkTestKey(e)) return;   // Ctrl+Shift+숫자열: 발 IK 시험 (FormTerrain2.FootIkTest.cs)
            if (_isDevKeysOn && HandleIkTestKey(e)) return;   // Ctrl+숫자열: 팔 IK 시험 (FormTerrain2.IkTest.cs). 핫바보다 먼저 본다

            if (HandleHotbarKey(e)) return;   // 숫자 키 1~9, 0: 핫바 칸 고르기 (사용은 왼쪽 클릭)
            HandleStructureKeyUp(e);   // Delete: 겨눈 구조물 지우기 (FormTerrain2.Structure.cs)
        }

        public void MouseDnEvent(object sender, MouseEventArgs e)
        {
            // UI 모드: 곡괭이질 등 게임 마우스는 막고, 카메라 회전(오른쪽 버튼)만 허용한다.
            // UI 위에서 누른 오른쪽 버튼은 회전을 시작하지 않는다.
            if (_glControl3.IsUi2dMode)
            {
                bool overUi = _glControl3.Ui != null && _glControl3.Ui.WantsMouse;
                if (e.Button == MouseButtons.Right && !overUi)
                    _glControl3.MouseMode = GlControl3.MOUSE_GAME_MODE.CAMERA_ROUND_ROT;
                return;
            }

            if (HandleLeftMouseDown(e)) return;   // 왼쪽 클릭: 문 여닫기, 고삐 잡기, 고른 도구 쓰기 (FormTerrain2.Interact.cs)

            if (e.Button == MouseButtons.Right)
                _glControl3.MouseMode = GlControl3.MOUSE_GAME_MODE.CAMERA_ROUND_ROT;
        }

        public void MouseUpEvent(object sender, MouseEventArgs e)
        {
            if (HandleActorMouseUp(e)) return;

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

            _hiZ?.Resize(width, height);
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
                IniFile.WritePrivateProfileString("time", "Term", _clock.Term);
                IniFile.WritePrivateProfileString("time", "Hour", _clock.Hour);
                SaveDaySettings();
            }
            if (_lightingManager != null)
            {
                IniFile.WritePrivateProfileString("sunlight", "Shade", _lightingManager.Lighting.ShadeBrightness);
                IniFile.WritePrivateProfileString("sunlight", "Air", _lightingManager.Lighting.AirDensity / SceneLighting.DEFAULT_AIR_DENSITY);
                IniFile.WritePrivateProfileString("sunlight", "Gamma", _lightingManager.Lighting.IsGammaCorrected.ToString());
            }
            if (_glControl3 != null) SaveCameraSettings();
            SaveFogSettings();
            if (_river != null) IniFile.WritePrivateProfileString("river", "Reflection", _river.IsReflected.ToString());
            if (_roadLayer != null) IniFile.WritePrivateProfileString("road", "OldStyle", _roadLayer.IsOldStyle.ToString());
            if (_terrainRenderer != null) IniFile.WritePrivateProfileString("plant", "Density", _terrainRenderer.Plants.Density);

            DisposePhysics();
            DisposeStructures();
            DisposeSunShade();
            DisposeAmbientShade();
            DisposeLocalLights();
            _antiAliasing?.Dispose();
            _cloudRenderer?.Dispose();
            _cloudNoise?.Dispose();
            _forestPass?.Dispose();
            _forestPass = null;
            _shadow?.Dispose();
            _shadow = null;
            TryDispose(_terrainRenderer);
            _hiZ?.Dispose();
            _hiZ = null;
            _perfHud?.Dispose();
            _icons?.Dispose();
            _perfHud = null;
            _hudGroup?.Dispose();
            UiRenderState.IsStateKnown = false;

            // 새 UI(UiRoot)는 공용 렌더러(RectRenderer/ImageRenderer)도 함께 해제하므로 다른 UI 해제 뒤에 부른다
            _glControl3.DisposeUiRoot();

            // 임시 쉐이더 파일 정리
            ShaderManager.CleanupTempShaderFiles();
        }

        #region 그림자 캐스터 등록

        // 큰 풀이 그림자를 드리우는 캐스케이드 수. 그림자가 35 m 에서 없어지므로 캐스케이드 0 (40 m 까지) 이면 된다.
        private const int PLANT_SHADOW_CASCADE_COUNT = 1;

        // 캐스케이드(ShadowManager.SPLITS = {40, 120, 350, 1000}m)별 나무 그림자 LOD 가산치. 메시로 그리는 두 캐스케이드에만 쓴다.
        // 그림자는 화면보다 거칠어도 되므로 한 단계 가벼운 메시로 그린다. 마지막 메시 LOD 에서 멈춘다 (TreeForestCull.comp).
        // LOD0 은 실제 잎과 가지(나무 하나에 삼각형 3~10만)라서 가장 가까운 캐스케이드도 LOD1 로 그린다. 잎이 덮는 면적은 두 단계가 같다.
        // 배열 길이가 캐스케이드 수보다 적으면 마지막 값을 그 뒤로도 그대로 쓴다.
        private static readonly int[] TREE_SHADOW_LOD_BIAS = { 1, 1 };

        // 캐스케이드별 나무 그림자 바람 여부. 40m 밖(C1~)은 섀도맵에서 흔들림이 안 보이므로 바람 계산을 건너뛴다.
        private static readonly bool[] TREE_SHADOW_WIND = { true, false };

        // 나무를 메시로 그리는 캐스케이드 수 (0부터). 2 = 카메라 ~120m. 그 안에서도 화면이 임포스터인 먼 나무는 임포스터로 그린다.
        // 그보다 먼 캐스케이드는 모든 나무를 해를 향해 세운 임포스터(나무마다 삼각형 두 개)로 그린다 -> 땅과 집에 나무의 그림자가 진다.
        // 임포스터는 자기 잎끼리의 그늘을 만들지 못하므로 그 거리의 나무는 셰이더가 어림한다 (inc_crown_light.glsl, deferred_shading.frag).
        private const int TREE_SHADOW_MESH_CASCADE_COUNT = 2;

        // 캐스케이드별 구간 측정 이름 (F7). "Render_" 접두사를 피해 Render 그룹 합계에서 이중 계산되지 않게 한다.
        private static readonly string[] SHADOW_CASCADE_PROBE = { "Shadow_C0", "Shadow_C1", "Shadow_C2", "Shadow_C3" };

        /// <summary>
        /// 섀도맵에 그릴 캐스터를 등록한다 (숲이 만들어진 뒤 Start 에서 한 번).
        /// 지형은 캐스터가 아니다. 지형 자기 그림자는 별도 방식으로 처리할 예정이라 섀도맵에서 뺐다.
        /// (TerrainRenderer3.RenderShadowCascade / EndShadowPass 는 남겨 두었지만 지금은 부르지 않는다)
        /// 캐스터를 늘리려면 여기에 AddCaster 를 추가한다.
        /// </summary>
        private void RegisterShadowCasters()
        {
            RegisterActorShadowCaster();   // 캐릭터 (FormTerrain2.Actor.cs)
            RegisterBoatShadowCaster();    // 나룻배 (FormTerrain2.Boat.cs)
            RegisterStructureShadowCaster();   // 구조물 (FormTerrain2.Structure.cs)

            // 큰 풀 (억새, 갈대). 지난 프레임에 화면에 그린 포기를 그대로 쓴다.
            _shadow.AddCaster((cam, ubo, lightView, lightProj, planes, cascadeIndex) =>
            {
                if (cascadeIndex >= PLANT_SHADOW_CASCADE_COUNT || !_terrainRenderer.IsRenderNearTerrain) return;

                using (new Probe("Shadow_P0")) _terrainRenderer.Plants.RenderShadow(lightProj * lightView);
            });

            // 나무 (줄기 + 잎 알파 테스트). 화면에 나무를 그릴 때만 그림자를 만든다. 먼 캐스케이드는 임포스터로 그린다.
            _shadow.AddCaster((cam, ubo, lightView, lightProj, planes, cascadeIndex) =>
            {
                if (!_isVisibleTrees || _forestPass == null) return;

                int bias = TREE_SHADOW_LOD_BIAS[Math.Min(cascadeIndex, TREE_SHADOW_LOD_BIAS.Length - 1)];
                bool wind = TREE_SHADOW_WIND[Math.Min(cascadeIndex, TREE_SHADOW_WIND.Length - 1)];
                string probe = SHADOW_CASCADE_PROBE[Math.Min(cascadeIndex, SHADOW_CASCADE_PROBE.Length - 1)];
                using (new Probe(probe))
                {
                    _forestPass.RenderShadow(lightView, lightProj, cam, _sunLight.Direction, TreeShadowFilter.All, 1, 0, bias, wind,
                        impostorOnly: cascadeIndex >= TREE_SHADOW_MESH_CASCADE_COUNT);
                }
            });
        }

        #endregion
    }
}