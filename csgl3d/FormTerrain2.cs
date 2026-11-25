using Common;
using Common.Abstractions;
using FastMath;
using Foliage;   // 변경: TreeForestRenderer · TreeImpostorBaker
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

        // 토글
        private bool _isVisibleWorldAxis = false;
        private bool _isVisibleTrees = false;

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
        GlControl3.GBufferDebugMode _gBufferDebugMode = GlControl3.GBufferDebugMode.Split4; // G-버퍼 디버그 모드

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
        Vertex3f _cameraPivotPosition;

        // 광원
        LightingManager _lightingManager;
        SunLight _sunLight;

        // 하늘과 구름
        //SkyRenderer _skyRenderer;
        CloudNoiseGenerator _cloudNoise;
        WeatherTexture _weatherTexture;
        VolumetricCloudRenderer _cloudRenderer;

        // ── 숲 (GPU-driven 나무, 스트리밍 슬롯) ──────────────────────
        // 변경: 다수종. 카탈로그의 .ftree 들을 한 렌더러에 올리고, 타일 레코드의 수종 번호로 고른다.
        //   불러오기에 실패한 수종은 건너뛰고, 그 수종을 가리키던 데이터 번호는 첫 수종으로 대체한다.
        private static readonly string FOLIAGE_DIR = Path.Combine(Application.StartupPath, @"Res\Foliage");

        /// <summary>수종 카탈로그. 순서 = 카탈로그 번호.</summary>
        private static readonly ForestSpeciesEntry[] FOREST_SPECIES =
        {
            new ForestSpeciesEntry("KoreanPine_g3_s33740_lod2.ftree", optionsScale:0.05f, scaleMin: 1.8f, scaleMax:3.2f),
            new ForestSpeciesEntry("WeepingWillow_g3_s85346_lod2.ftree", optionsScale:0.05f, scaleMin: 3.6f, scaleMax:4.2f),
        };

        /// <summary>
        /// 타일 레코드 수종 번호(u8) → 카탈로그 번호. [데이터 번호] = 카탈로그 번호.
        /// 표 밖의 번호는 (번호 % 표 길이) 로 접힌다. 지금 굽기 데이터는 0~3.
        /// </summary>
        private static readonly int[] DATA_SPECIES_TO_CATALOG = { 0, 1, 0, 1 };
        // 나무 투영 클립: TerrainRenderer3 의 NEAR_PASS_CLIP_NEAR / FAR 와 반드시 같아야
        // 나무 깊이가 near 패스 지형 깊이와 맞는다.
        // 알려진 한계: camera.Distance >= 1000 이면 mid 패스가 500~100km 클립을 쓰므로
        // mid 지형 위의 나무는 깊이 테스트가 틀릴 수 있다 (2단계에서 처리).
        private const float TREE_CLIP_NEAR = 0.1f;
        private const float TREE_CLIP_FAR = 10_000f;

        // 바람
        private const float WIND_DIR_X = 1f;
        private const float WIND_DIR_Y = 0f;
        private const float WIND_STRENGTH = 0.1f;

        private TreeForestRenderer _forest;
        private ForestTileBinder _forestBinder;
        private TreeImpostorBaker _impostorBaker;
        private float _treeTime;
        private readonly int[] _treeHudLast = { -1, -1, -1, -1, -1, -1, -1, -1, -1 };   // HUD 값이 바뀔 때만 갱신
        private readonly int[] _treeHudNow = new int[9];   // 변경: HUD 값 버퍼 (매 프레임 재사용)
        private int _treeHudSpeciesVersion = -1;            // 변경: 수종별 그루 수 HUD 갱신 판단

        // 숲 통계 로그: true 면 1초마다 [ForestStat] (굽기·높이 샘플·LOD 개수)를 콘솔에 찍는다.
        // 나무 타일 굽기나 LOD 문제를 다시 볼 때 켠다 (ForestTileBinder.LogFailures 와 함께).
        private static readonly bool FOREST_STATS_LOG = false;
        private float _statElapsed;
        private int _statFrames;
        private double _statMsSum, _statMsMax;
        private long _statTryBake, _statFail, _statSamples, _statBaked, _statRebaked;

        // ── 생성자 ───────────────────────────────────────────────────
        public FormTerrain2()
        {
            InitializeComponent();

            this.Text = TITLE;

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
            this.FormClosed += (s, e) => _terrainRenderer = null;

            FileHashManager.ROOT_FILE_PATH = StrRes.PROJECT_PATH;
            LogProfile.Create(StrRes.PROJECT_PATH + "\\log.txt");
        }

        // ── Init ─────────────────────────────────────────────────────
        public void Init(int width, int height)
        {
            Console.WriteLine("Init가 실행됩니다.");
            Rand.InitSeed(500);
            MathFast.Initialize();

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
            _hudGroup.AddText("trees", x: 0.01f, y: 0.90f, fontSize: 0.7f, maxChars: 100);   // 변경: 숲 통계
        }

        // ── Init3d ───────────────────────────────────────────────────
        public void Init3d(int width, int height)
        {
            _glControl3.InitGridShader(StrRes.PROJECT_PATH);

            _worldAxisRenderer = new WorldAxisRenderer(StrRes.PROJECT_PATH);

            //_terrainStreamer = new TerrainStreamingManager2(StrRes.TERRAIN_ROOT_PATH, "TigerCanyon");
            //_terrainStreamer = new TerrainStreamingManager2(StrRes.TERRAIN_ROOT_PATH, "Reunion");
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

            _hiZBuffer = new HierarchyZBuffer(width >> DOWN_LEVEL, height >> DOWN_LEVEL, StrRes.PROJECT_PATH);
            _hiZBufferRenderer = new HiZBufferRenderer(StrRes.PROJECT_PATH, _terrainStreamer,
                _terrainRenderer.QuadVao, _terrainRenderer.IndexCount);

            float azimuth = float.Parse(IniFile.GetPrivateProfileString("sunlight", "Azimuth", "0"));
            float elevation = float.Parse(IniFile.GetPrivateProfileString("sunlight", "elevation", "30"));
            _sunLight = new SunLight(azimuth, elevation);
            //_skyRenderer = new SkyRenderer(StrRes.PROJECT_PATH);

            _lightingManager = new LightingManager();
            _lightingManager.SetSunDirection(_sunLight.Direction);

            string cloudCacheDir = Path.Combine(StrRes.PROJECT_PATH, @"Res\Cloud\NoiseCache\");
            _cloudNoise = new CloudNoiseGenerator();
            _cloudNoise.BakeAndUpload(cloudCacheDir);

            _cloudRenderer = new VolumetricCloudRenderer(StrRes.PROJECT_PATH, _cloudNoise, _weatherTexture);

            CharacterTextureAtlas.Initialize();
            TextBillboardShader.Initialize();
            SimpleColorShader.Initialize();

            bool supported = Gl.CurrentExtensions.BindlessTexture_ARB;
            Console.WriteLine($"Bindless Texture 지원: {supported}");

            // 셰이더에 대기 데이터 업로드 (한 번만)
            _deferredShadingShader.Bind();
            _deferredShadingShader.UploadAtmosphere(BuildAtmosphereData());
            _deferredShadingShader.Unbind();

            // 라이팅 매니저에 태양 방향과 고도각을 반영 (한 번만)
            _lightingManager.SetSunDirection(_sunLight.Direction);
            _lightingManager.Lighting.UpdateByElevation(_sunLight.Elevation);
            _lightingManager.SetDirty();

            _isLoaded = true;
        }

        // ── Start ────────────────────────────────────────────────────
        public void Start()
        {
            ShaderManager.PrintCompileMessages();
            FileHashManager.Finalize();

            _gbuffer = _glControl3.GBuffer;
            _deferredRenderer = new DeferredRenderer(_gbuffer, _deferredShadingShader);

            InitForest();   // 변경: 숲 (실패·경로 없음이면 건너뜀)

            _terrainRenderer.IsRenderFarTerrain
                = IniFile.GetPrivateProfileString("render_zone", "far", "True") == "True" ? true : false;
            _terrainRenderer.IsRenderMidTerrain
                = IniFile.GetPrivateProfileString("render_zone", "mid", "True") == "True" ? true : false;
            _terrainRenderer.IsRenderNearTerrain
                = IniFile.GetPrivateProfileString("render_zone", "near", "True") == "True" ? true : false;

            Constants.CAMERA_MOVE_DELTA = 10.0f;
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

            // 변경: 나무 타일 → 슬롯 (높이가 준비된 타일부터 굽기)
            _treeTime += duration;
            _forestBinder?.Update();
            if (FOREST_STATS_LOG) LogForestStats(duration);

            {
                _viewFrustum = ViewFrustum.BuildFrustumPolyhedron(camera);

                _cameraPivotPosition = camera.PivotPosition;
                float? terrainHeight = _terrainStreamer.SampleHeight(worldX, worldY);
                _cameraPivotPosition.z = terrainHeight != null ? (float)(terrainHeight + 3.0f) : _cameraPivotPosition.z;
                camera.PivotPosition = _cameraPivotPosition;

                using (PerfTimer.Measure("HiZ Update"))
                {
                    _hiZBuffer.BindFramebuffer();
                    _hiZBuffer.PrepareRenderSurface();
                    _hiZBufferRenderer.Update(camera);
                    _hiZBufferRenderer.Render(duration);
                    _hiZBuffer.UnbindFramebuffer();
                    _hiZBuffer.GenerateMipmapsUsingFragment(maxLevel: -1, isTransferToCpu: false, isBufferCaptured: false);
                }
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

            _hudGroup.SetText("camPos",
                $"Tile({_terrainStreamer.CurrentTileX}, {_terrainStreamer.CurrentTileY}) " +
                $"Zone({_terrainStreamer.CurrentZoneX}, {_terrainStreamer.CurrentZoneY}) " +
                $"카메라 피봇 위치 " +
                $"({camera.PivotPosition.x:F1}, {camera.PivotPosition.y:F1}, {camera.PivotPosition.z:F1}), " +
                $"Dist={camera.Distance}m");

            UpdateForestHud();   // 변경
        }

        // ── RenderFrame ──────────────────────────────────────────────
        public void RenderFrame(double deltaTime, Vertex4f backcolor, Camera camera)
        {
            if (!_isLoaded || !_isStarted) return;

            _gbuffer.Bind();
            Gl.Disable(EnableCap.Blend);
            Gl.ClearColor(1.0f, 0.0f, 0.0f, 0.0f);
            Gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit | ClearBufferMask.StencilBufferBit);

            // 변경 — Clear 는 뷰포트와 무관하게 전체를 지우므로 바깥 영역에 찌꺼기가 남지 않는다
            int rw = Math.Max(16, (int)(_glControl3.Width * _renderScale));
            int rh = Math.Max(16, (int)(_glControl3.Height * _renderScale));
            Gl.Viewport(0, 0, rw, rh); 
            //Gl.Viewport(0, 0, _glControl3.Width, _glControl3.Height);
            Gl.Enable(EnableCap.CullFace);
            Gl.PolygonMode(MaterialFace.Front, _glControl3.PolygonMode);

            GpuTimerManager.Begin("GBuffer_Terrain");
            using (PerfTimer.Measure("_terrainRenderer.Render"))
            {
                _terrainRenderer.Render(camera, _glControl3.CameraUBO, _vp, _glControl3.CameraUBO.UboHandle);
            }
            GpuTimerManager.End("GBuffer_Terrain");

            // 숲 (G버퍼에 이어서 그림)
            if (_isVisibleTrees)
            {
                GpuTimerManager.Begin("GBuffer_Trees");
                using (PerfTimer.Measure("_forest.Render"))
                {
                    RenderForest(camera);
                }
                GpuTimerManager.End("GBuffer_Trees");
            }

            _gbuffer.Unbind();
        }

        // ── 숲 (변경) ────────────────────────────────────────────────
        private void InitForest()
        {
            // ── 카탈로그 파일 확인 (하나도 없으면 숲 전체를 건너뜀) ──
            var ftreePaths = new string[FOREST_SPECIES.Length];
            int existing = 0;
            for (int c = 0; c < FOREST_SPECIES.Length; c++)
            {
                ftreePaths[c] = FoliagePath(FOREST_SPECIES[c].FtreeFile);
                if (File.Exists(ftreePaths[c])) existing++;
                else Console.WriteLine($"[Forest] 수종 {c} .ftree 없음: '{ftreePaths[c]}'");
            }
            if (existing == 0)
            {
                Console.WriteLine("[Forest] 불러올 .ftree 가 없어 숲을 건너뜁니다.");
                return;
            }

            // 임포스터 굽기 (실패해도 메시 LOD 숲은 동작)
            try
            {
                _impostorBaker = new TreeImpostorBaker(StrRes.PROJECT_PATH,
                    Path.Combine(Application.StartupPath, @"Res\Impostor"));
            }
            catch (Exception ex)
            {
                _impostorBaker = null;
                Console.WriteLine($"[Forest] 임포스터 초기화 실패: {ex.Message}");
            }

            // ── 수종별 불러오기 → 렌더러 목록 (실패한 수종은 빠짐) ──
            var sources = new List<TreeSpeciesSource>();
            var scaleMin = new List<float>();
            var scaleMax = new List<float>();
            var catalogToRenderer = new int[FOREST_SPECIES.Length];

            for (int c = 0; c < FOREST_SPECIES.Length; c++)
            {
                catalogToRenderer[c] = -1;
                if (!File.Exists(ftreePaths[c])) continue;

                ForestSpeciesEntry e = FOREST_SPECIES[c];
                TreeSpeciesSource src = null;
                try
                {
                    src = FtreeSpeciesLoader.Load(ftreePaths[c], _impostorBaker,
                        optionsScale: e.OptionsScale,
                        defaultBarkPath: FoliagePath(e.BarkFile),
                        defaultLeafPath: FoliagePath(e.LeafFile));
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Forest] 수종 {c} 불러오기 실패 '{e.FtreeFile}': {ex.Message}");
                }
                finally
                {
                    // 굽기가 바꾼 뷰포트 복구
                    Gl.Viewport(0, 0, _glControl3.Width, _glControl3.Height);
                }
                if (src == null) continue;

                catalogToRenderer[c] = sources.Count;
                sources.Add(src);
                scaleMin.Add(e.ScaleMin);
                scaleMax.Add(e.ScaleMax);
            }
            if (sources.Count == 0) return;

            // ── 데이터 수종 번호 → 렌더러 수종 번호 ──────────────────
            var dataToRenderer = new int[DATA_SPECIES_TO_CATALOG.Length];
            for (int id = 0; id < dataToRenderer.Length; id++)
            {
                int c = DATA_SPECIES_TO_CATALOG[id];
                int r = (c >= 0 && c < catalogToRenderer.Length) ? catalogToRenderer[c] : -1;
                if (r < 0)
                {
                    Console.WriteLine($"[Forest] 데이터 수종 {id} → 카탈로그 {c} 를 쓸 수 없어 렌더러 수종 0 으로 대체");
                    r = 0;
                }
                dataToRenderer[id] = r;
            }
            Console.WriteLine($"[Forest] 수종 {sources.Count}/{FOREST_SPECIES.Length}  데이터→렌더러 [{string.Join(", ", dataToRenderer)}]");

            try
            {
                _forest = new TreeForestRenderer(StrRes.PROJECT_PATH);
                _forest.SetSpeciesStreaming(sources, ForestTileBinder.SLOT_COUNT, TreeTile.SLOT_CAPACITY);
                _forestBinder = new ForestTileBinder(_forest, _terrainStreamer,
                    dataToRenderer, scaleMin.ToArray(), scaleMax.ToArray());
            }
            catch (Exception ex)
            {
                _forestBinder = null;
                _forest?.Dispose();
                _forest = null;
                Console.WriteLine($"[Forest] 초기화 실패: {ex.Message}");
            }
        }

        /// <summary>파일 이름이면 Res\Foliage 기준 경로로, 전체 경로면 그대로.</summary>
        /// <summary>숲 통계 (FOREST_STATS_LOG). 매 프레임 누적, 1초마다 한 줄.</summary>
        private void LogForestStats(float duration)
        {
            ForestTileBinder b = _forestBinder;
            if (b == null) return;

            _statFrames++;
            _statMsSum += b.StatUpdateMs;
            if (b.StatUpdateMs > _statMsMax) _statMsMax = b.StatUpdateMs;
            _statTryBake += b.StatTryBake;
            _statFail += b.StatFail;
            _statSamples += b.StatSamples;
            _statBaked += b.StatBaked;
            _statRebaked += b.StatRebaked;

            _statElapsed += duration;
            if (_statElapsed < 1f) return;

            string lod = "";
            if (_forest != null && _isVisibleTrees)
            {
                int[] l = _forest.LodVisibleCounts;
                lod = $" | 보임 {_forest.VisibleCount} [LOD0 {l[0]} / LOD1 {l[1]} / LOD2 {l[2]} / 임포스터 {l[3]}]" +
                      (_forest.ForcedLod >= 0 ? $" 강제 LOD {_forest.ForcedLod}" : "");
            }
            Console.WriteLine(
                $"[ForestStat] {_statFrames}프레임  Binder 평균 {_statMsSum / _statFrames:F2}ms 최대 {_statMsMax:F2}ms | " +
                $"대기 {b.PendingCount} 활성 {b.ActiveSlotCount} 저해상도 {b.LowResSlotCount} | " +
                $"TryBake {_statTryBake} (실패 {_statFail}) 굽기 {_statBaked} 다시굽기 {_statRebaked} | " +
                $"SampleHeight {_statSamples}{lod}");

            _statElapsed = 0f;
            _statFrames = 0;
            _statMsSum = _statMsMax = 0;
            _statTryBake = _statFail = _statSamples = _statBaked = _statRebaked = 0;
        }

        private static string FoliagePath(string file)
        {
            if (string.IsNullOrEmpty(file)) return null;
            return Path.IsPathRooted(file) ? file : Path.Combine(FOLIAGE_DIR, file);
        }

        private void RenderForest(Camera camera)
        {
            if (_forest == null || !_forest.IsReady) return;

            // 나무는 near 패스 지형과 같은 클립으로 그려야 깊이가 맞는다
            float oldNear = camera.NEAR, oldFar = camera.FAR;
            camera.NEAR = TREE_CLIP_NEAR;
            camera.FAR = TREE_CLIP_FAR;
            Matrix4x4f vp = camera.VPMatrix;
            Matrix4x4f view = camera.ViewMatrix;
            camera.NEAR = oldNear;
            camera.FAR = oldFar;
            _ = camera.VPMatrix;   // 캐시된 역 VP 를 원래 클립으로 갱신 (TerrainRenderer3.SetClip 과 같은 패턴)

            int viewportHeight = camera.Height > 0 ? (int)camera.Height : _glControl3.Height;
            _forest.SetViewport(camera.FocalLength, viewportHeight);
            _forest.Render(vp, view, camera.Position, _treeTime, WIND_DIR_X, WIND_DIR_Y, WIND_STRENGTH, _sunLight.Direction);

            Gl.Enable(EnableCap.CullFace);   // 숲은 컬링을 끄고 그린다 → 복구
        }
        private void UpdateForestHud()
        {
            if (_forestBinder == null || _forest == null) return;

            int[] lod = _forest.LodVisibleCounts;
            int[] v = _treeHudNow;   // 매 프레임 할당하지 않도록 재사용
            v[0] = _forestBinder.ActiveSlotCount; v[1] = _forestBinder.PendingCount; v[2] = _forestBinder.LowResSlotCount;
            v[3] = _forestBinder.TotalTrees; v[4] = _forest.VisibleCount;
            v[5] = lod[0]; v[6] = lod[1]; v[7] = lod[2]; v[8] = lod[3];

            bool changed = _treeHudSpeciesVersion != _forestBinder.SpeciesCountsVersion;
            _treeHudSpeciesVersion = _forestBinder.SpeciesCountsVersion;
            for (int i = 0; i < v.Length; i++)
            {
                if (_treeHudLast[i] == v[i]) continue;
                _treeHudLast[i] = v[i];
                changed = true;
            }
            if (!changed) return;

            _hudGroup.SetText("trees",
                $"🌲 [ 나무 현황 ]\n" +
                $"• 슬롯: {v[0]} / {ForestTileBinder.SLOT_COUNT}  (대기: {v[1]}, 저해상도: {v[2]})\n" +
                $"• 전체: {v[3]} 그루  |  화면 보임: {v[4]} 그루\n" +
                $"• LOD 단계: [{v[5]} / {v[6]} / {v[7]} / {v[8]}]\n" +
                $"• 수종별: [{string.Join(" / ", _forestBinder.SpeciesTreeCounts)}]");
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

            if (_isVisibleHiZDepthBuffer)
            {
                Gl.PolygonMode(MaterialFace.FrontAndBack, PolygonMode.Fill);
                _hiZBuffer.RenderDepthBuffer(_hzmDepthShader, camera, level: _hiZLevel);
                Gl.PolygonMode(MaterialFace.FrontAndBack, _glControl3.PolygonMode);
            }
            else if (_isVisibleGbuffer)
            {
                _glControl3.BlitDebugView(w, h, _renderDepthShader, _gBufferDebugMode);
            }
            else
            {
                GpuTimerManager.Begin("Blit_Deferred");
                using (PerfTimer.Measure("_deferredRenderer.Render"))
                {
                    //_deferredShadingShader.RebindAtmosphereUBO();
                    _skyLutShader.Dispatch(_sunLight.Direction, camera.PivotPosition.z);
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

                /*
                GpuTimerManager.Begin("Blit_Cloud");
                using (PerfTimer.Measure("_cloudRenderer.Render"))
                {
                    // 수정이 필요함 (속도개선 및)
                    _cloudRenderer?.Render(deltaTime, camera, sceneDepthTexId: _gbuffer.DepthTextureId, w, h);
                }
                GpuTimerManager.End("Blit_Cloud");
                */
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

        private DeferredShadingShader.AtmosphereData BuildAtmosphereData()
        {
            const float EARTH_RADIUS = 6_356_000f;
            const float ATMO_TOP = EARTH_RADIUS * 0.025f;   // ≈158.9km, O'Neil 다항식 전제 (outer = inner × 1.025)
            const float Kr = 0.0025f;
            const float Km = 0.0010f;
            const float ESun = 15.0f;      // 20 → 15 (포화 완화)
            const float ScaleDepth = 0.25f;
            const float G = -0.990f;
            const float Exposure = 2.0f;       // 3.0 → 2.0 (채널 포화 완화)
            const int Samples = 10;

            var iw = new Vertex3f(
                (float)Math.Pow(1.0 / 0.650, 4),   // 0.680 → 0.650  (O'Neil 원본)
                (float)Math.Pow(1.0 / 0.570, 4),   // 0.550 → 0.570  (O'Neil 원본)
                (float)Math.Pow(1.0 / 0.475, 4));  // 0.440 → 0.475  (O'Neil 원본)

            float innerR = EARTH_RADIUS;
            float outerR = EARTH_RADIUS + ATMO_TOP;
            float scale = 1.0f / (outerR - innerR);

            return new DeferredShadingShader.AtmosphereData
            {
                InvWavelength = new Vertex4f(iw.x, iw.y, iw.z, 0f),
                EarthCenter = new Vertex4f(0f, 0f, -EARTH_RADIUS, 0f),  // ★ 추가
                InnerRadius = innerR,
                OuterRadius = outerR,
                KrESun = Kr * ESun,
                KmESun = Km * ESun,
                Kr4PI = Kr * 4f * MathF.Pi,
                Km4PI = Km * 4f * MathF.Pi,
                Scale = scale,
                ScaleDepth = ScaleDepth,
                ScaleOverScaleDepth = scale / ScaleDepth,
                SamplesF = Samples,
                G = G,
                G2 = G * G,
                Exposure = Exposure,
            };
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
                _lightingManager.SetSunDirection(_sunLight.Direction);
                _lightingManager.Lighting.UpdateByElevation(_sunLight.Elevation);
                _lightingManager.SetDirty();
                _hudGroup.SetText("culled", $"태양각: 방위각{_sunLight.Azimuth}도, 고도각{_sunLight.Elevation}도");
            }
        }

        public void KeyUpEvent(object sender, KeyEventArgs e)
        {
            switch (e.KeyCode)
            {
                case Keys.H:
                    _hudGroup.SetText("culled", $"HiZ 컬링 {_terrainRenderer.ToggleHiZCulling()}");
                    break;
                case Keys.J:
                    _hudGroup.SetText("culled", $"CellCulling 컬링 {_terrainRenderer.ToggleCellCulling()}");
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
                    _gBufferDebugMode = GlControl3.GBufferDebugMode.Split4;
                    _isVisibleGbuffer = !_isVisibleGbuffer;
                    break;
                case Keys.F4:
                    CycleRenderScale();
                    break;
                case Keys.F5:
                    _isVisibleGbuffer = !_isVisibleGbuffer;
                    _gBufferDebugMode = GlControl3.GBufferDebugMode.Albedo;
                    break;
                case Keys.F7:
                    _isVisibleGbuffer = !_isVisibleGbuffer;
                    _gBufferDebugMode = GlControl3.GBufferDebugMode.Normal;
                    break;
                case Keys.F8:
                    _isVisibleGbuffer = !_isVisibleGbuffer;
                    _gBufferDebugMode = GlControl3.GBufferDebugMode.Depth;
                    break;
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
                case Keys.F12:
                    int cx = _terrainStreamer.FeatureSdfStreamer.CurrentTileX;
                    int cy = _terrainStreamer.FeatureSdfStreamer.CurrentTileY;
                    _terrainStreamer.FeatureSdfStreamer.DumpDebugState(cx, cy);
                    break;
                case Keys.D1:
                    _terrainRenderer.SetDebugMode(TerrainRenderShader.DebugMode.Normal);
                    _hudGroup.SetText("culled", "렌더링 Normal");
                    break;
                case Keys.D2:
                    _terrainRenderer.SetDebugMode(TerrainRenderShader.DebugMode.NormalWorld);
                    _hudGroup.SetText("culled", "디코딩된 월드 법선 — 평지가 푸르면 정상");
                    break;
                case Keys.D3:
                    _terrainRenderer.SetDebugMode(TerrainRenderShader.DebugMode.NormalRaw);
                    _hudGroup.SetText("culled", "법선맵 원본 RGB — 마젠타면 핸들 미장착");
                    break;
                case Keys.D4:
                    _terrainRenderer.SetDebugMode(TerrainRenderShader.DebugMode.FeatureMap);
                    _hudGroup.SetText("culled", "피처맵 디코딩 — 강=파랑, 도로=종류별 색");
                    break;
                case Keys.D5:
                    _terrainRenderer.SetDebugMode(TerrainRenderShader.DebugMode.Checker);
                    _hudGroup.SetText("culled", "체커보드 — 테셀레이션 UV 확인");
                    break;
                case Keys.D6:
                    _terrainRenderer.SetDebugMode(TerrainRenderShader.DebugMode.TileIndex);
                    _hudGroup.SetText("culled", "타일 인덱스 해시 색 — 타일 경계 확인");
                    break;
                case Keys.D7:
                    //MidTerrainStreamer..ReadyMidTerrainLoading = !MidTerrainStreamer.ReadyMidTerrainLoading;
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
                case Keys.Y:
                    _hudGroup.SetText("culled", $"풀 프러스텀 컬링 {_terrainRenderer.Grass.ToggleFrustumCull()}");
                    break;
                case Keys.I:
                    _hudGroup.SetText("culled", $"풀 LOD 보기 {_terrainRenderer.Grass.ToggleDebugLod()}");
                    break;
                case Keys.O:
                    _hudGroup.SetText("culled", $"풀밭 지면색 {_terrainRenderer.Grass.ToggleGroundTint()}");
                    break;
                case Keys.K:
                    _hudGroup.SetText("culled", $"풀 뎁스프리 {(_terrainRenderer.Grass.ToggleDepthPrepass() ? "ON" : "OFF")}");
                    break;
                case Keys.L:   // 변경: 나무 LOD 색 보기
                    if (_forest != null)
                    {
                        _forest.DebugLodColor = !_forest.DebugLodColor;
                        _hudGroup.SetText("culled", $"나무 LOD 색 {(_forest.DebugLodColor ? "ON" : "OFF")}");
                    }
                    break;
                case Keys.P:   // 나무 LOD 강제 (자동 → 0 → 1 → 2 → 3 임포스터 → 자동)
                    if (_forest != null)
                    {
                        int next = _forest.ForcedLod + 1;
                        _forest.ForcedLod = next > 3 ? -1 : next;
                        string label = _forest.ForcedLod < 0 ? "자동" : (_forest.ForcedLod == 3 ? "3 (임포스터)" : _forest.ForcedLod.ToString());
                        _hudGroup.SetText("culled", $"나무 LOD {label}");
                    }
                    break;
                case Keys.Space:
                    switch (Constants.CAMERA_MOVE_DELTA)
                    {
                        case 10f: Constants.CAMERA_MOVE_DELTA = 50f; break;
                        case 50f: Constants.CAMERA_MOVE_DELTA = 800f; break;
                        case 800f: Constants.CAMERA_MOVE_DELTA = 10f; break;
                    }
                    _hudGroup.SetText("culled", $"이동속도={Constants.CAMERA_MOVE_DELTA}m/s");
                    break;
            }
        }

        private void _tileWindowUploader_ForceReupload()
        {
            _terrainRenderer.ForceReuploadAabbs();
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

        private void FormTerrain2_Load(object sender, EventArgs e)
        {
        }

        private void FormTerrain2_Resize(object sender, EventArgs e)
        {
            int width = _glControl3.Width;
            int height = _glControl3.Height;

            if (width <= 0 || height <= 0) return;

            TextGLConfig.Aspect = (float)width / height;
            _hudGroup?.RebuildAll();

            if (_hiZBuffer == null) return;
            _hiZBuffer.ReBuild(width >> DOWN_LEVEL, height >> DOWN_LEVEL);
        }

        // ── G-버퍼 렌더 해상도 실험 (F4) ───────────────────────────
        // 창은 그대로 두고 G-버퍼 패스의 뷰포트만 줄인다.
        // 투영은 그대로라 "같은 장면 / 더 적은 픽셀" 이 되고,
        // HiZ·풀 생성·컬링은 전혀 영향받지 않는다.
        // → GBuffer_Terrain 시간이 픽셀 수에 비례해 줄면 프래그먼트/래스터 바운드,
        //   거의 안 줄면 버텍스·프리미티브 셋업·컴퓨트 바운드다.
        // ※ 켜면 화면 그림은 왼쪽 아래로 잘려 보인다 (측정 전용).
        private static readonly float[] RENDER_SCALES = { 1.0f, 0.707f, 0.5f, 0.25f };   // 픽셀 100 / 50 / 25 / 6 %
        private float _renderScale = 1.0f;
        private int _renderScaleIndex = 0;

        /// <summary>F4 : G-버퍼 패스 뷰포트 배율을 순환한다 (창 크기는 그대로).</summary>
        private void CycleRenderScale()
        {
            _renderScaleIndex = (_renderScaleIndex + 1) % RENDER_SCALES.Length;
            _renderScale = RENDER_SCALES[_renderScaleIndex];

            int rw = Math.Max(16, (int)(_glControl3.Width * _renderScale));
            int rh = Math.Max(16, (int)(_glControl3.Height * _renderScale));
            float px = _renderScale * _renderScale;

            _hudGroup.SetText("culled",
                $"G버퍼 뷰포트 {rw}×{rh}  (변 ×{_renderScale:0.###}, 픽셀 {px:P0})" +
                (_renderScale < 1f ? "  ※ 측정 모드 — 화면 잘림 정상" : ""));
            Console.WriteLine($"[Render] 뷰포트 {rw}×{rh}  변 ×{_renderScale:0.###}  픽셀 {px:P0}");
        }

        private void FormTerrain2_FormClosing(object sender, FormClosingEventArgs e)
        {
            IniFile.WritePrivateProfileString("sunlight", "Azimuth", _sunLight.Azimuth);
            IniFile.WritePrivateProfileString("sunlight", "Elevation", _sunLight.Elevation);

            _cloudRenderer?.Dispose();
            _forestBinder = null;
            _forest?.Dispose();
            _forest = null;
            _impostorBaker?.Dispose();
            _impostorBaker = null;
            _hudGroup?.Dispose();

            // 임시 쉐이더 파일 정리
            ShaderManager.CleanupTempShaderFiles();
        }
    }
}