using Common;
using Common.Abstractions;
using FastMath;
using Foliage.LSystem;
using Model3d;
using GlWindow;
using Light;
using Lights;
using OpenGL;
using Renderer;
using Shader;
using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using UiText2;
using ZetaExt;
using Foliage;
using Ui2d;

namespace csgl3d
{
    public partial class FormLSystemTree : Form, GlControlerable
    {
        readonly string TITLE = "L-System Tree Viewer";
        readonly string EXE_PATH = Application.StartupPath;

        private GlControl3 _glControl3;
        private bool _isLoaded = false;
        private bool _isStarted = false;
        private float _lastFps = 0f;

        // ── UI ───────────────────────────────────────────────────────
        private UiText2.Panel _hudGroup;

        // ── 셰이더 ───────────────────────────────────────────────────
        private ColorShader _colorShader;
        private TreeWindShader2 _treeShader;
        private Vertex4f _pointColor = new Vertex4f(1, 1, 0, 1);

        // ── 카메라 / 광원 ────────────────────────────────────────────
        private Matrix4x4f _vp = Matrix4x4f.Identity;
        private LightingManager _lightingManager;
        private SunLight _sunLight;

        // ── G버퍼 / 디퍼드 (FormTerrain2 와 같은 구성) ───────────────
        //   숲은 G버퍼에 그리고 DeferredRenderer 가 조명. F3=4분할  F5=알베도  F6=위치  F7=법선  F8=깊이
        //   한 그루 모드(블렌딩)는 디퍼드 합성 뒤 화면에 포워드로 그린다 → G버퍼 보기에는 안 나온다.
        private GBuffer _gbuffer;
        private DeferredRenderer _deferredRenderer;
        private DeferredShadingShader _deferredShadingShader;
        private RenderDepthBufferShader _renderDepthShader;
        private SkyLutShader _skyLutShader;
        private bool _isVisibleGbuffer = false;
        private GlControl3.GBufferDebugMode _gBufferDebugMode = GlControl3.GBufferDebugMode.Split4;

        // ── 월드축 ───────────────────────────────────────────────────
        private WorldAxisRenderer _worldAxisRenderer;
        private bool _isVisibleWorldAxis = true;

        // ── L-System 트리 ────────────────────────────────────────────
        private DateTime _startTime = DateTime.Now;

        private RawModel3d _treeModel;
        private float _treeHeight = 8f;
        private TreeLoaderOptions _treeOptions;
        private int _stemIndexCount;

        // ── 현재 나무 L-System 문자열 (저장/불러오기용) ───────────────
        private MString _currentSentence;
        private GlobalParam _currentGlobalParam;

        // ── 현재 나무 메시 / 텍스처 원본 경로 (.ftree 저장용) ─────────
        private TreeMeshData _currentMesh;
        private string _barkTexturePath;
        private string _leafTexturePath;

        private const int LSYSTEM_SEED = 142;
        private static string BarkTextureFile =>
            StrRes.PROJECT_PATH + @"\csgl3d\bin\Debug\Res\Foliage\a.png";
        private static string LeafTextureFile =>
            StrRes.PROJECT_PATH + @"\csgl3d\bin\Debug\Res\Foliage\palm-leaf.png";

        // 프리셋 목록 (인덱스 0 = 미사용, 1~8 = PlantPresets.Kind 순서)
        private static readonly string[] PRESET_LABELS =
        {
            "", "Palm", "Bamboo", "Broadleaf", "Fern", "HorseTail", "Grass", "Sedge", "Shrub",
        };
        private int _presetIndex = 1;
        private int _generation = 4;
        private float _scaled = 0.05f;

        // ── 바람 (한 그루 · 숲 공용) ─────────────────────────────────
        private const float WIND_DIR_X = 1f;
        private const float WIND_DIR_Y = 0f;
        private const float WIND_STRENGTH = 0.1f;

        // ── GPU-driven 숲 (M 키로 한 그루 ↔ 숲 토글) ─────────────────
        private TreeForestRenderer _forest;
        private bool _isForestMode = false;
        private bool _forestDirty = true;       // 나무가 바뀌면 숲을 다시 만든다 (숲 모드에서만, 지연 생성)
        private int _lastForestVisible = -1;

        // ── LOD (T=LOD0  Y=LOD1  U=LOD2  I=LOD3  O=LOD4  P=LOD5) ─────
        //   메시 LOD 0~2는 같은 L-System 문자열을 TreeLoaderOptions.ForLod(n)로 다시 생성한다.
        //   [0]은 _treeModel / _currentMesh / _stemIndexCount 와 같은 객체.
        //   LOD3(I) = 임포스터 (6단계), LOD4(O)·LOD5(P) = 예약.
        private const int MESH_LOD_COUNT = TreeLoaderOptions.MESH_LOD_COUNT;
        private const int IMPOSTOR_LOD = 3;     // I 키 / 숲 LOD3
        private readonly RawModel3d[] _lodModels = new RawModel3d[MESH_LOD_COUNT];
        private readonly TreeMeshData[] _lodMeshes = new TreeMeshData[MESH_LOD_COUNT];
        private readonly int[] _lodStemCounts = new int[MESH_LOD_COUNT];
        private int _selectedLod = 0;           // 한 그루 모드: 보여 줄 LOD / 숲 모드: 고정 LOD (자동이 꺼졌을 때)
        private bool _forestAutoLod = true;     // 숲: true = 화면 크기 기준 자동 (P), false = _selectedLod 고정 (T/Y/U)
        private bool _forestDebugLodColor;      // 숲: LOD별 색 (L)
        private long _lastForestStatsSig = -1;  // 숲 통계가 바뀌었을 때만 HUD 갱신

        // ── 임포스터 (5단계: 굽기·캐시만. 숲에서 그리는 것은 6단계) ──
        //   숲을 다시 만들 때 LOD0 을 굽는다. 캐시: 실행 폴더\Res\Impostor (같은 나무면 다시 굽지 않음)
        private TreeImpostorBaker _impostorBaker;
        private BillBoard.ImpostorData _treeImpostor;

        // ── 혼합 숲 (N 키: 숲 모드에서 현재 나무 한 종 ↔ 여러 수종) ────
        //   수종마다 권장 세대로 L-System → LOD0~2 메시 → LOD3 임포스터. 처음 켤 때 한 번만 만든다.
        //   수종을 늘리려면 MIX_PRESETS 에 프리셋 번호만 추가하면 된다.
        private static readonly int[] MIX_PRESETS = { 1, 2 };   // Palm, Bamboo
        private bool _forestMixed;              // N 키로 고른 상태
        private MixSpecies[] _mixSpecies;       // 만든 수종 (지연 생성, 캐시)
        private MixSpecies[] _forestMixShown;   // 지금 숲에 올라가 있는 수종 (null = 한 종 숲)

        /// <summary>혼합 숲의 수종 하나 (CPU 메시 + 굽기에 쓰는 GL 모델).</summary>
        private sealed class MixSpecies
        {
            public int Preset;
            public string Name;
            public int Generation;
            public TreeLoaderOptions Options;
            public readonly RawModel3d[] Models = new RawModel3d[MESH_LOD_COUNT];
            public readonly TreeMeshData[] Meshes = new TreeMeshData[MESH_LOD_COUNT];
            public readonly int[] StemCounts = new int[MESH_LOD_COUNT];
            public BillBoard.ImpostorData Impostor;
            public bool ImpostorFromCache;
        }

        // ── 생성자 ───────────────────────────────────────────────────
        public FormLSystemTree()
        {
            InitializeComponent();
            this.Text = TITLE;
            AddFtreeMenuItems();

            _glControl3 = new GlControl3(TITLE, Application.StartupPath,
                StrRes.FONT_RESOURCES_FILENAME, @"\Res\",
                useUi2dScreen: false, useGBuffer: true, autoBlitToScreen: false,
                winMouseUsed: true, isEnableMouse: true);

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
            _glControl3.Load += (s, e) => FormLSystemTree_Load(s, e);
            _glControl3.PreviewKeyDown += PreviewKeyDownEvent;
            _glControl3.Start();

            // MenuStrip 높이만큼 아래로 내려서 메뉴가 가려지지 않게
            _glControl3.Top = menuStrip1?.Height ?? 24;

            Controls.Add(_glControl3);

            FileHashManager.ROOT_FILE_PATH = StrRes.PROJECT_PATH;
            LogProfile.Create(StrRes.PROJECT_PATH + "\\log.txt");
        }

        // ── Init ─────────────────────────────────────────────────────
        public void Init(int width, int height)
        {
            MathFast.Initialize();
            Rand.InitSeed(42);

            ShaderManager.Instance.AddShader(new ColorShader(StrRes.PROJECT_PATH));
            ShaderManager.Instance.AddShader(new DeferredShadingShader(StrRes.PROJECT_PATH));
            ShaderManager.Instance.AddShader(new RenderDepthBufferShader(StrRes.PROJECT_PATH));
            ShaderManager.Instance.AddShader(new SkyLutShader(StrRes.PROJECT_PATH));

            _colorShader = ShaderManager.Instance.GetShader<ColorShader>();
            _deferredShadingShader = ShaderManager.Instance.GetShader<DeferredShadingShader>();
            _renderDepthShader = ShaderManager.Instance.GetShader<RenderDepthBufferShader>();
            _skyLutShader = ShaderManager.Instance.GetShader<SkyLutShader>();
            _treeShader = new TreeWindShader2(StrRes.PROJECT_PATH);
        }

        // ── Init2d ───────────────────────────────────────────────────
        public void Init2d(int width, int height)
        {
            TextGLConfig.Aspect = (float)width / height;
            TextGLConfig.ProjectPath = StrRes.PROJECT_PATH;
            UiText2.FontFamilySet.AddFromFile(
                Path.GetDirectoryName(Application.ExecutablePath) + @"\fonts\fontList.txt");
            ShaderManager.Instance.AddShader(new UiText2.FontShader(StrRes.PROJECT_PATH));

            _hudGroup = new UiText2.Panel("root");
            _hudGroup.Bounds = Rect.Full;
            _hudGroup.AddText("fps", x: 0.5f, y: 0.02f);
            _hudGroup.AddText("info", x: 0.01f, y: 0.02f, initialText: TITLE);
            _hudGroup.AddText("preset", x: 0.01f, y: 0.06f, fontSize: 0.9f);
            _hudGroup.AddText("gen", x: 0.01f, y: 0.10f, fontSize: 0.8f);
            _hudGroup.AddText("sun", x: 0.01f, y: 0.14f, fontSize: 0.8f);
            _hudGroup.AddText("camPos", x: 0.01f, y: 0.17f, fontSize: 0.8f, maxChars: 120);
            _hudGroup.AddText("forest", x: 0.01f, y: 0.20f, fontSize: 0.8f, maxChars: 120);
            _hudGroup.AddText("lod", x: 0.01f, y: 0.23f, fontSize: 0.8f, maxChars: 120);
            _hudGroup.AddText("hint", x: 0.01f, y: 0.95f, fontSize: 0.75f, maxChars: 140,
                initialText: "1~8=프리셋  +/-=세대  ←→↑↓=태양  ?=축  G=그리드  Space=이동속도  M=숲  T/Y/U/I=LOD0~3 고정  P=LOD자동  L=LOD색  N=혼합숲  F3/F5~F8=G버퍼");
        }

        // ── Init3d ───────────────────────────────────────────────────
        public void Init3d(int width, int height)
        {
            _glControl3.InitGridShader(StrRes.PROJECT_PATH);
            _glControl3.BackClearColor = new Vertex3f(0.1f, 0.3f, 0.6f); // 단일 나무 모드 배경색 (파란색)
            _worldAxisRenderer = new WorldAxisRenderer(StrRes.PROJECT_PATH);

            float azimuth = float.Parse(IniFile.GetPrivateProfileString("sunlight", "Azimuth", "30"));
            float elevation = float.Parse(IniFile.GetPrivateProfileString("sunlight", "elevation", "45"));
            _sunLight = new SunLight(azimuth, elevation);

            _lightingManager = new LightingManager();
            _lightingManager.SetSunDirection(_sunLight.Direction);

            _deferredShadingShader.Bind();
            _deferredShadingShader.UploadAtmosphere(BuildAtmosphereData());
            _deferredShadingShader.Unbind();

            BuildTree();

            // GPU-driven 숲 (GL 4.3: 컴퓨트 · SSBO · MultiDrawIndirect). 실패해도 한 그루 모드는 동작
            try
            {
                _forest = new TreeForestRenderer(StrRes.PROJECT_PATH);
            }
            catch (Exception ex)
            {
                _forest = null;
                Console.WriteLine($"[Forest] 초기화 실패 (GL 4.3 이상 필요): {ex.Message}");
            }

            // 임포스터 굽기 (실패해도 숲·한 그루 모드는 동작)
            try
            {
                string cacheDir = Path.Combine(Application.StartupPath, @"Res\Impostor");
                _impostorBaker = new TreeImpostorBaker(StrRes.PROJECT_PATH, cacheDir);
            }
            catch (Exception ex)
            {
                _impostorBaker = null;
                Console.WriteLine($"[Impostor] 초기화 실패: {ex.Message}");
            }

            _isLoaded = true;
        }

        // ── L-System 나무 생성 ────────────────────────────────────────
        private void BuildTree()
        {
            LSystemUnif lsys = new LSystemUnif(new Random(LSYSTEM_SEED));

            PlantPresets.Kind kind = GetKind(_presetIndex);

            MString sentence = PlantPresets.Build(lsys, kind, _generation);

            // 저장/불러오기를 위해 보관
            _currentSentence = sentence;
            _currentGlobalParam = lsys.GlobalParameter;

            _treeOptions = PlantPresets.Options(kind, _scaled);
            _treeOptions.BarkURepeat = 1f;
            _treeOptions.BarkVRepeat = 10f;

            _treeModel = TreeLoader.Load(sentence, _treeOptions, lsys.GlobalParameter,
                out _treeHeight, out _stemIndexCount, out _currentMesh);
            BuildLods(sentence, lsys.GlobalParameter);

            EnsureTextures();
            UpdatePresetHud();
            _forestDirty = true;

            Console.WriteLine(sentence.ToString());
        }

        // ── LOD 메시 생성 (BuildTree · LoadTree · LoadFtree 공용) ──────
        //   LOD0은 방금 만든 _treeModel을 그대로 쓰고, LOD1~ 은 같은 문자열을
        //   _treeOptions.ForLod(n)로 다시 생성한다. 문자열이 없으면(.ftree에 L-System 없음) LOD0만.
        private void BuildLods(MString sentence, GlobalParam g)
        {
            _treeImpostor = null;   // 나무가 바뀌었다 → 숲을 다시 만들 때 다시 굽는다 (또는 캐시)

            _lodModels[0] = _treeModel;
            _lodMeshes[0] = _currentMesh;
            _lodStemCounts[0] = _stemIndexCount;

            for (int lod = 1; lod < MESH_LOD_COUNT; lod++)
            {
                _lodModels[lod] = null;
                _lodMeshes[lod] = null;
                _lodStemCounts[lod] = 0;
                if (sentence == null || _treeOptions == null) continue;

                try
                {
                    TreeLoaderOptions opt = _treeOptions.ForLod(lod);
                    _lodModels[lod] = TreeLoader.Load(sentence, opt, g ?? new GlobalParam(),
                        out _, out _lodStemCounts[lod], out _lodMeshes[lod]);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[LOD] LOD{lod} 생성 실패: {ex.Message}");
                }
            }

            // 콘솔: LOD별 삼각형 수
            int baseTris = LodTris(0, out _, out _);
            for (int lod = 0; lod < MESH_LOD_COUNT; lod++)
            {
                if (_lodModels[lod] == null) { Console.WriteLine($"[LOD] LOD{lod} 없음"); continue; }
                int tris = LodTris(lod, out int stem, out int leaf);
                Console.WriteLine($"[LOD] LOD{lod}  삼각형 {tris:N0} (줄기 {stem:N0} / 잎 {leaf:N0})  " +
                                  $"{(baseTris > 0 ? 100f * tris / baseTris : 0f):F0}%");
            }

            UpdateLodHud();
        }

        /// <summary>LOD 메시의 삼각형 수 (전체 반환, 줄기·잎 out). 메시가 없으면 0.</summary>
        private int LodTris(int lod, out int stemTris, out int leafTris)
        {
            RawModel3d m = (lod >= 0 && lod < MESH_LOD_COUNT) ? _lodModels[lod] : null;
            if (m == null) { stemTris = leafTris = 0; return 0; }
            stemTris = _lodStemCounts[lod] / 3;
            leafTris = (m.IndexCount - _lodStemCounts[lod]) / 3;
            return stemTris + leafTris;
        }

        /// <summary>
        /// T/Y/U/I/O 키. 메시 LOD(0~2)만 선택 가능, 3·4는 안내만.
        /// 선택하면 숲의 자동 LOD는 꺼지고 그 LOD로 고정된다 (P로 다시 자동).
        /// </summary>
        private void SetLod(int lod)
        {
            if (lod == IMPOSTOR_LOD)
            {
                // 임포스터는 숲에서만 그린다 (한 그루 모드는 LOD2 를 보여 준다)
                if (_forest == null || !_forest.HasImpostor)
                {
                    _hudGroup?.SetText("info", _treeImpostor == null
                        ? "LOD3 임포스터: 아직 없음 — 숲 모드(M)로 들어가면 굽는다"
                        : "LOD3 임포스터: 숲에 올라가지 않음 (콘솔 확인)");
                    return;
                }
                _selectedLod = IMPOSTOR_LOD;
                _forestAutoLod = false;
                _hudGroup?.SetText("info", _isForestMode
                    ? "숲 전체: LOD3 임포스터 고정 (P = 자동)"
                    : "LOD3 임포스터는 숲 모드(M)에서 보임 — 한 그루 모드는 LOD2");
                UpdateLodHud();
                UpdateForestHud();
                return;
            }
            if (lod >= MESH_LOD_COUNT)
            {
                _hudGroup?.SetText("info", $"LOD{lod}는 예약 (아직 사용하지 않음)");
                return;
            }
            if (_lodModels[lod] == null)
            {
                _hudGroup?.SetText("info", $"LOD{lod} 메시 없음 (L-System 문자열이 없는 .ftree)");
                return;
            }
            _selectedLod = lod;
            _forestAutoLod = false;
            UpdateLodHud();
            UpdateForestHud();
        }

        /// <summary>P 키: 숲 LOD 자동(화면 크기 기준) ↔ 고정.</summary>
        private void ToggleForestAutoLod()
        {
            _forestAutoLod = !_forestAutoLod;
            _hudGroup?.SetText("info", _forestAutoLod
                ? "숲 LOD: 자동 (화면 크기 기준)"
                : $"숲 LOD: LOD{_selectedLod} 고정");
            _lastForestStatsSig = -1;
            UpdateLodHud();
        }

        /// <summary>L 키: 숲 LOD 색 표시 (0 초록, 1 노랑, 2 빨강).</summary>
        private void ToggleForestLodColor()
        {
            _forestDebugLodColor = !_forestDebugLodColor;
            _hudGroup?.SetText("info", _forestDebugLodColor
                ? "숲 LOD 색: 켬 (LOD0 초록 · LOD1 노랑 · LOD2 빨강)"
                : "숲 LOD 색: 끔");
            UpdateLodHud();
        }

        // ── 텍스처 초기화 (BuildTree · LoadTree 공용) ─────────────────
        private void EnsureTextures()
        {
            if (_treeOptions.BarkTexture == 0)
            {
                TextureStorage.NullTextureFileName =
                    StrRes.PROJECT_PATH + @"\csgl3d\bin\Debug\Res\Foliage\tree.png";
                _barkTexturePath = BarkTextureFile;
                _treeOptions.BarkTexture = TextureStorage.Add(_barkTexturePath).TextureID;
                Console.WriteLine($"BarkTexture {_treeOptions.BarkTexture}");
            }
            if (_treeOptions.LeafTexture == 0)
            {
                _leafTexturePath = LeafTextureFile;
                _treeOptions.LeafTexture = TextureStorage.Add(_leafTexturePath).TextureID;
                Console.WriteLine($"LeafTexture {_treeOptions.LeafTexture}");
            }
        }

        // ── 나무 저장 ─────────────────────────────────────────────────
        private void SaveTree()
        {
            if (_currentSentence == null)
            {
                MessageBox.Show("저장할 나무가 없습니다.", TITLE,
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            using (var dlg = new SaveFileDialog
            {
                Title = "나무 L-System 저장",
                Filter = "L-System 파일 (*.lsys)|*.lsys|텍스트 파일 (*.txt)|*.txt|모든 파일 (*.*)|*.*",
                DefaultExt = "lsys",
                FileName = $"tree_p{_presetIndex}_g{_generation}"
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                using (var sw = new StreamWriter(dlg.FileName, false, System.Text.Encoding.UTF8))
                {
                    // 첫 줄: 메타 (프리셋·세대) — 불러올 때 옵션 복원에 사용
                    sw.WriteLine($"# preset={_presetIndex} gen={_generation}");
                    // 둘째 줄: 파라미터가 치환된 최종 L-System 문자열
                    sw.WriteLine(_currentSentence.ToString());
                }

                _hudGroup?.SetText("info", $"저장됨: {Path.GetFileName(dlg.FileName)}");
            }
        }

        // ── 나무 열기 ─────────────────────────────────────────────────
        private void LoadTree()
        {
            using (var dlg = new OpenFileDialog
            {
                Title = "나무 L-System 열기",
                Filter = "L-System 파일 (*.lsys)|*.lsys|텍스트 파일 (*.txt)|*.txt|모든 파일 (*.*)|*.*",
                DefaultExt = "lsys"
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                string[] lines;
                try
                {
                    lines = File.ReadAllLines(dlg.FileName, System.Text.Encoding.UTF8);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"파일 읽기 실패:\n{ex.Message}", TITLE,
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                if (lines.Length == 0) return;

                // ── 메타 파싱 ──────────────────────────────────────────
                int lineIdx = 0;
                if (lines[0].StartsWith("#"))
                {
                    foreach (string token in lines[0].Substring(1).Trim().Split(' '))
                    {
                        string[] kv = token.Split('=');
                        if (kv.Length != 2) continue;
                        if (kv[0] == "preset" && int.TryParse(kv[1], out int p))
                            _presetIndex = Math.Max(1, Math.Min(PRESET_LABELS.Length - 1, p));
                        if (kv[0] == "gen" && int.TryParse(kv[1], out int g))
                            _generation = Math.Max(1, Math.Min(8, g));
                    }
                    lineIdx = 1;
                }

                if (lineIdx >= lines.Length || string.IsNullOrWhiteSpace(lines[lineIdx]))
                {
                    MessageBox.Show("L-System 문자열이 비어 있습니다.", TITLE,
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                // ── L-System 문자열 파싱 ───────────────────────────────
                MString sentence;
                try
                {
                    // 저장 시 파라미터가 이미 치환된 형태이므로 GlobalParam 없이 파싱
                    sentence = MString.Parse(lines[lineIdx], null);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"L-System 파싱 실패:\n{ex.Message}", TITLE,
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                // ── 프리셋 옵션 복원 ───────────────────────────────────
                PlantPresets.Kind kind = GetKind(_presetIndex);

                _treeOptions = PlantPresets.Options(kind, _scaled);
                _treeOptions.BarkURepeat = 1f;
                _treeOptions.BarkVRepeat = 10f;

                // ── 메시 생성 ──────────────────────────────────────────
                _currentSentence = sentence;
                _currentGlobalParam = null;

                _treeModel = TreeLoader.Load(sentence, _treeOptions, new GlobalParam(),
                    out _treeHeight, out _stemIndexCount, out _currentMesh);
                BuildLods(sentence, new GlobalParam());

                EnsureTextures();
                UpdatePresetHud();
                _forestDirty = true;
                _hudGroup?.SetText("info", $"열림: {Path.GetFileName(dlg.FileName)}");
                Console.WriteLine($"[LoadTree] {dlg.FileName}");
            }
        }

        // ── .ftree 메뉴 (디자이너 수정 없이 코드로 추가) ─────────────
        private void AddFtreeMenuItems()
        {
            if (menuStrip1 == null || menuStrip1.Items.Count == 0) return;
            if (!(menuStrip1.Items[0] is ToolStripMenuItem fileMenu)) return;   // 파일(F)

            var saveFtree = new ToolStripMenuItem("나무 메시 저장 (.ftree)...", null, (s, e) => SaveFtree())
            {
                ShortcutKeys = Keys.Control | Keys.Shift | Keys.S,
            };
            var openFtree = new ToolStripMenuItem("나무 메시 열기 (.ftree)...", null, (s, e) => LoadFtree())
            {
                ShortcutKeys = Keys.Control | Keys.Shift | Keys.O,
            };

            // 마지막 항목(종료) 바로 앞에: 구분선 · 저장 · 열기
            int at = Math.Max(0, fileMenu.DropDownItems.Count - 1);
            fileMenu.DropDownItems.Insert(at, openFtree);
            fileMenu.DropDownItems.Insert(at, saveFtree);
            fileMenu.DropDownItems.Insert(at, new ToolStripSeparator());
        }

        // ── 나무 메시 저장 (.ftree) ───────────────────────────────────
        //   정점(바람 애니메이션 데이터 포함)·인덱스·재질·텍스처 원본·L-System·옵션을 한 파일에
        private void SaveFtree()
        {
            if (_currentMesh == null)
            {
                MessageBox.Show("저장할 나무가 없습니다.", TITLE,
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            using (var dlg = new SaveFileDialog
            {
                Title = "나무 메시 저장",
                Filter = "나무 메시 (*.ftree)|*.ftree|모든 파일 (*.*)|*.*",
                DefaultExt = "ftree",
                FileName = $"tree_p{_presetIndex}_g{_generation}"
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                try
                {
                    PlantPresets.Kind kind = GetKind(_presetIndex);
                    TreeFileData data = TreeFile.Create(_currentMesh, _barkTexturePath, _leafTexturePath, _treeOptions);
                    data.PresetKind = (int)kind;
                    data.PresetName = kind.ToString();
                    data.Generations = _generation;
                    data.LSystemSeed = LSYSTEM_SEED;
                    if (_currentSentence != null) data.LSystem = _currentSentence.ToString();

                    TreeFile.Write(dlg.FileName, data);

                    long kb = new FileInfo(dlg.FileName).Length / 1024;
                    _hudGroup?.SetText("info", $"저장됨: {Path.GetFileName(dlg.FileName)} ({kb:N0} KB)");
                    Console.WriteLine($"[SaveFtree] {dlg.FileName}  정점 {_currentMesh.VertexCount}  텍스처 {data.Textures.Count}");
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"저장 실패:\n{ex.Message}", TITLE,
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        // ── 나무 메시 열기 (.ftree) ───────────────────────────────────
        //   L-System을 다시 돌리지 않고 저장된 메시를 그대로 GPU에 올린다
        private void LoadFtree()
        {
            using (var dlg = new OpenFileDialog
            {
                Title = "나무 메시 열기",
                Filter = "나무 메시 (*.ftree)|*.ftree|모든 파일 (*.*)|*.*",
                DefaultExt = "ftree"
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                TreeFileData data;
                try
                {
                    data = TreeFile.Read(dlg.FileName);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"파일 읽기 실패:\n{ex.Message}", TITLE,
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                // ── 프리셋 / 세대 (HUD 표시 · 다시 저장할 때 사용) ─────
                if (data.PresetKind >= 0 && data.PresetKind < PRESET_LABELS.Length - 1)
                    _presetIndex = data.PresetKind + 1;
                if (data.Generations > 0)
                    _generation = data.Generations;

                // ── 옵션: 프리셋 기본값 위에 저장 당시 값 덮어쓰기 ─────
                PlantPresets.Kind kind = GetKind(_presetIndex);
                _treeOptions = PlantPresets.Options(kind, _scaled);
                TreeFile.ApplyOptions(data.Options, _treeOptions);
                _treeOptions.BarkTexture = 0;       // GL 텍스처 ID는 파일에 없음 → 아래에서 새로 만든다
                _treeOptions.LeafTexture = 0;

                // ── 메시: 저장된 정점·인덱스를 그대로 업로드 ──────────
                _currentMesh = data.Mesh;
                _treeModel = TreeLoader.Upload(data.Mesh);
                _stemIndexCount = data.Mesh.StemIndexCount;
                _treeHeight = data.Mesh.TreeHeight;

                // ── L-System 문자열 (있으면 .lsys 저장도 계속 가능) ────
                _currentSentence = null;
                _currentGlobalParam = null;
                if (!string.IsNullOrEmpty(data.LSystem))
                {
                    try { _currentSentence = MString.Parse(data.LSystem, null); }
                    catch (Exception ex) { Console.WriteLine($"[LoadFtree] L-System 파싱 실패: {ex.Message}"); }
                }

                // ── LOD: LOD0은 파일 메시, LOD1·2는 L-System 문자열이 있으면 다시 생성 ──
                //   (해시 난수 도입 전에 저장한 파일은 LOD1·2의 가지 굽힘이 LOD0과 조금 다를 수 있다)
                BuildLods(_currentSentence, new GlobalParam());

                // ── 텍스처: 내장 원본을 임시 폴더로 꺼내 기존 로더로 올림 ──
                string texDir = Path.Combine(Path.GetTempPath(), "ftree_textures",
                    Path.GetFileNameWithoutExtension(dlg.FileName));
                foreach (TreeSubmesh sub in data.Submeshes)
                {
                    if (sub.Material < 0 || sub.Material >= data.Materials.Count) continue;
                    int texIndex = data.Materials[sub.Material].DiffuseTexture;
                    if (texIndex < 0 || texIndex >= data.Textures.Count) continue;

                    try
                    {
                        string texFile = data.Textures[texIndex].ExtractTo(texDir);
                        uint texId = TextureStorage.Add(texFile).TextureID;
                        if (sub.Kind == SubmeshKind.Bark) { _treeOptions.BarkTexture = texId; _barkTexturePath = texFile; }
                        else if (sub.Kind == SubmeshKind.Leaf) { _treeOptions.LeafTexture = texId; _leafTexturePath = texFile; }
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[LoadFtree] 텍스처 실패 ({data.Textures[texIndex].Name}): {ex.Message}");
                    }
                }
                EnsureTextures();   // 파일에 텍스처가 없으면 기본 텍스처

                UpdatePresetHud();
                _forestDirty = true;
                _hudGroup?.SetText("info", $"열림: {Path.GetFileName(dlg.FileName)}");
                Console.WriteLine($"[LoadFtree] {dlg.FileName}  정점 {data.Mesh.VertexCount}  높이 {_treeHeight:F2}");
            }
        }

        // ── 파일 메뉴 이벤트 핸들러 ──────────────────────────────────
        private void saveToolStripMenuItem_Click(object sender, EventArgs e) => SaveTree();
        private void openToolStripMenuItem_Click(object sender, EventArgs e) => LoadTree();
        private void exitToolStripMenuItem_Click(object sender, EventArgs e) => Close();

        // ── Start ────────────────────────────────────────────────────
        public void Start()
        {
            ShaderManager.PrintCompileMessages();
            FileHashManager.Finalize();

            _gbuffer = _glControl3.GBuffer;
            _deferredRenderer = new DeferredRenderer(_gbuffer, _deferredShadingShader);

            Constants.CAMERA_MOVE_DELTA = 10.0f;
            UpdatePresetHud();
            UpdateForestHud();
            UpdateLodHud();
        }

        // ── UpdateFrame ──────────────────────────────────────────────
        public void UpdateFrame(int deltaTime, int width, int height, Camera camera)
        {
            if (!_isLoaded) return;
            if (!_isStarted) { Start(); _isStarted = true; }

            _vp = camera.VPMatrix;
            _lightingManager.Update();

            float fps = FramePerSecond.FPS;
            if (Math.Abs(fps - _lastFps) > 0.5f)
            {
                _hudGroup.SetText("fps", $"FPS: {fps:F1}");
                _lastFps = fps;
            }

            _hudGroup.SetText("sun",
                $"태양 — 방위각 {_sunLight.Azimuth:F1}°  고도각 {_sunLight.Elevation:F1}°");
            _hudGroup.SetText("camPos",
                $"카메라 ({camera.PivotPosition.x:F1}, {camera.PivotPosition.y:F1}, {camera.PivotPosition.z:F1})  Dist={camera.Distance:F1}m");

            // 숲 모드: 보이는 나무 수나 LOD별 개수가 바뀔 때만 HUD 갱신 (값은 2프레임 전 GPU 결과)
            if (_isForestMode && _forest != null)
            {
                long sig = ForestStatsSignature();
                if (sig != _lastForestStatsSig)
                {
                    _lastForestStatsSig = sig;
                    _lastForestVisible = _forest.VisibleCount;
                    UpdateForestHud();
                    UpdateLodHud();
                }
            }
        }

        // ── RenderFrame: G버퍼 패스 ──────────────────────────────────
        public void RenderFrame(double deltaTime, Vertex4f backcolor, Camera camera)
        {
            if (!_isLoaded || !_isStarted) return;

            int w = _glControl3.Width;
            int h = _glControl3.Height;

            _gbuffer.Bind();
            Gl.Disable(EnableCap.Blend);
            Gl.Viewport(0, 0, w, h);
            Gl.ClearColor(1.0f, 0.0f, 0.0f, 0.0f);     // FormTerrain2 와 같은 값 (빈 픽셀 = 하늘)
            Gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit | ClearBufferMask.StencilBufferBit);
            Gl.Enable(EnableCap.DepthTest);
            Gl.DepthMask(true);
            Gl.Enable(EnableCap.CullFace);
            Gl.PolygonMode(MaterialFace.Front, _glControl3.PolygonMode);

            // ── 숲 (M 키). 한 그루 모드는 BlitToScreen 에서 포워드로 ──
            if (_isForestMode && _forest != null)
                RenderForest(camera, ElapsedSeconds);

            _gbuffer.Unbind();
        }

        // ── BlitToScreen: 디퍼드 합성 (또는 G버퍼 보기) → 포워드 요소 → HUD ──
        private void BlitToScreen(int deltaTime, Camera camera)
        {
            if (!_isLoaded || !_isStarted) return;

            int w = _glControl3.Width;
            int h = _glControl3.Height;

            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
            Gl.Viewport(0, 0, w, h);

            bool isSingleTree = !(_isForestMode && _forest != null);

            if (_isVisibleGbuffer)
            {
                Gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
                _glControl3.BlitDebugView(w, h, _renderDepthShader, _gBufferDebugMode);
            }
            else if (!isSingleTree)
            {
                // ── 숲 모드: 디퍼드 조명 (하늘 LUT → 합성) ─────────────
                //   UBO: 0 카메라(GlControl3) · 1 조명(LightingManager) · 2 대기 (다른 렌더러가 덮을 수 있어 매번 다시 연결)
                Gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
                _deferredShadingShader.RebindAtmosphereUBO();
                _skyLutShader.Dispatch(_sunLight.Direction, camera.PivotPosition.z);
                _deferredShadingShader.Bind();
                _deferredShadingShader.LoadSkyLut(_skyLutShader.LutTexture);
                _deferredShadingShader.Unbind();
                _deferredRenderer.Render(w, h);

                // ── G버퍼 깊이 → 화면 (포워드 요소가 숲에 가려지게) ─────
                Gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, _gbuffer.FramebufferId);
                Gl.BindFramebuffer(FramebufferTarget.DrawFramebuffer, 0);
                Gl.BlitFramebuffer(0, 0, w, h, 0, 0, w, h, ClearBufferMask.DepthBufferBit, BlitFramebufferFilter.Nearest);
                Gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
                Gl.Viewport(0, 0, w, h);
            }
            else
            {
                // ── 한 그루 모드: 엔진 배경색으로 클리어 후 나무만 렌더 ──
                Vertex3f bg = _glControl3.BackClearColor;
                Gl.ClearColor(bg.x, bg.y, bg.z, 1.0f);
                Gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
                Gl.Enable(EnableCap.DepthTest);
                Gl.DepthMask(true);
                Gl.Enable(EnableCap.CullFace);
                Gl.PolygonMode(MaterialFace.Front, _glControl3.PolygonMode);
                RenderSingleTree(camera, ElapsedSeconds);
            }

            // ── 월드축 · 피벗 ────────────────────────────────────────
            Gl.Enable(EnableCap.DepthTest);
            if (_isVisibleWorldAxis)
                _worldAxisRenderer.Render(camera.VPMatrix);

            Renderer3d.RenderPoint(_colorShader, camera.PivotPosition, camera, _pointColor, 0.1f);

            // ── 2D HUD ───────────────────────────────────────────────
            Gl.Disable(EnableCap.DepthTest);
            Gl.Enable(EnableCap.Blend);
            Gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
            Gl.Disable(EnableCap.CullFace);
            Gl.PolygonMode(MaterialFace.FrontAndBack, PolygonMode.Fill);
            _hudGroup.Render(Rect.Full);
            Gl.Disable(EnableCap.Blend);
            Gl.Enable(EnableCap.DepthTest);
        }

        /// <summary>바람 애니메이션 시간 (초)</summary>
        private float ElapsedSeconds => (float)(DateTime.Now - _startTime).TotalSeconds;

        /// <summary>디퍼드 대기 산란 상수 (FormTerrain2 와 같은 값)</summary>
        private DeferredShadingShader.AtmosphereData BuildAtmosphereData()
        {
            const float EARTH_RADIUS = 6_356_000f;
            const float ATMO_TOP = EARTH_RADIUS * 0.025f;   // ≈158.9km, O'Neil 다항식 전제 (outer = inner × 1.025)
            const float Kr = 0.0025f;
            const float Km = 0.0010f;
            const float ESun = 15.0f;
            const float ScaleDepth = 0.25f;
            const float G = -0.990f;
            const float Exposure = 2.0f;
            const int Samples = 10;

            var iw = new Vertex3f(
                (float)Math.Pow(1.0 / 0.650, 4),
                (float)Math.Pow(1.0 / 0.570, 4),
                (float)Math.Pow(1.0 / 0.475, 4));

            float innerR = EARTH_RADIUS;
            float outerR = EARTH_RADIUS + ATMO_TOP;
            float scale = 1.0f / (outerR - innerR);

            return new DeferredShadingShader.AtmosphereData
            {
                InvWavelength = new Vertex4f(iw.x, iw.y, iw.z, 0f),
                EarthCenter = new Vertex4f(0f, 0f, -EARTH_RADIUS, 0f),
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

        /// <summary>G버퍼 보기 토글. 같은 모드를 다시 누르면 끈다.</summary>
        private void ToggleGBufferView(GlControl3.GBufferDebugMode mode, string label)
        {
            if (_isVisibleGbuffer && _gBufferDebugMode == mode)
                _isVisibleGbuffer = false;
            else
            {
                _isVisibleGbuffer = true;
                _gBufferDebugMode = mode;
            }
            _hudGroup.SetText("info", _isVisibleGbuffer
                ? $"G버퍼 보기: {label}" + (_isForestMode ? "" : "  (한 그루 모드는 포워드라 안 보임 — M=숲)")
                : "G버퍼 보기 끔 (디퍼드 합성)");
        }

        // ── 숲 (GPU-driven, 4,096그루) ───────────────────────────────
        private void RenderForest(Camera camera, float time)
        {
            if (_forestDirty) RebuildForest();

            // LOD: 자동이면 화면 크기 기준 (전환 거리는 투영이 바뀔 때만 다시 계산), 아니면 고정
            int viewportHeight = camera.Height > 0 ? camera.Height : _glControl3.Height;
            _forest.SetViewport(camera.FocalLength, viewportHeight);
            _forest.ForcedLod = _forestAutoLod ? -1 : _selectedLod;
            _forest.DebugLodColor = _forestDebugLodColor;

            _forest.Render(camera.VPMatrix, camera.ViewMatrix, camera.Position, time,
                WIND_DIR_X, WIND_DIR_Y, WIND_STRENGTH, _sunLight.Direction);

            Gl.Enable(EnableCap.CullFace);      // 숲 렌더러가 끈 상태 복구
        }

        /// <summary>숲을 다시 만든다 (숲 모드에서 처음 그릴 때만). N 키 상태에 따라 한 종 / 혼합.</summary>
        private void RebuildForest()
        {
            _forestDirty = false;
            _forestMixShown = null;

            if (_forestMixed)
            {
                RebuildMixedForest();
            }
            else if (_currentMesh != null)
            {
                // LOD3 임포스터를 먼저 굽는다 (또는 캐시) → 숲에 함께 넘긴다
                BakeTreeImpostor();

                try
                {
                    // LOD0~2 메시 (없는 LOD는 렌더러가 건너뛴다) + LOD3 임포스터 (없으면 null)
                    _forest.SetTree(_lodMeshes, _barkTexturePath, _leafTexturePath,
                        _treeOptions.BarkURepeat, _treeOptions.BarkVRepeat,
                        lodDistances: null, impostor: _treeImpostor);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Forest] 숲 생성 실패: {ex.Message}");
                }
            }

            _lastForestVisible = -1;
            _lastForestStatsSig = -1;
            UpdateForestHud();
            UpdateLodHud();
        }

        /// <summary>MIX_PRESETS 수종들로 숲을 만든다. 수종은 처음 한 번만 생성하고 이후 재사용.</summary>
        private void RebuildMixedForest()
        {
            if (_mixSpecies == null) _mixSpecies = BuildMixSpecies();

            var sources = new TreeSpeciesSource[_mixSpecies.Length];
            var shown = new MixSpecies[_mixSpecies.Length];
            int n = 0;
            foreach (MixSpecies sp in _mixSpecies)
            {
                TreeMeshData[] lods = LeadingLods(sp.Meshes);
                if (lods == null) continue;
                shown[n] = sp;
                sources[n++] = new TreeSpeciesSource
                {
                    Lods = lods,
                    BarkTexturePath = _barkTexturePath,     // 텍스처는 한 그루 모드와 공유
                    LeafTexturePath = _leafTexturePath,
                    BarkTileU = sp.Options.BarkURepeat,
                    BarkTileV = sp.Options.BarkVRepeat,
                    Impostor = sp.Impostor,
                };
            }
            if (n == 0)
            {
                Console.WriteLine("[Mix] 만들어진 수종이 없습니다.");
                _hudGroup?.SetText("info", "혼합 숲: 수종 생성 실패 (콘솔 확인)");
                return;
            }
            Array.Resize(ref sources, n);
            Array.Resize(ref shown, n);

            try
            {
                _forest.SetSpecies(sources);
                _forestMixShown = shown;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Forest] 혼합 숲 생성 실패: {ex.Message}");
                return;
            }

            string info = "혼합 숲:";
            foreach (MixSpecies sp in shown)
                info += $"  {sp.Name}(g{sp.Generation}, 임포스터 {(sp.Impostor == null ? "없음" : sp.ImpostorFromCache ? "캐시" : "구움")})";
            _hudGroup?.SetText("info", info);
        }

        /// <summary>MIX_PRESETS 의 수종을 모두 만든다. 실패한 수종은 빼고 반환.</summary>
        private MixSpecies[] BuildMixSpecies()
        {
            DateTime t0 = DateTime.Now;
            var result = new MixSpecies[MIX_PRESETS.Length];
            int n = 0;
            foreach (int preset in MIX_PRESETS)
            {
                try
                {
                    result[n++] = BuildMixSpecies(preset);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Mix] {PRESET_LABELS[preset]} 생성 실패: {ex.Message}");
                }
            }
            Array.Resize(ref result, n);
            Console.WriteLine($"[Mix] 수종 {n}개 생성 {(DateTime.Now - t0).TotalMilliseconds:F0} ms");
            return result;
        }

        /// <summary>수종 하나: 권장 세대 L-System → LOD0~2 메시 → LOD3 임포스터 (캐시 우선).</summary>
        private MixSpecies BuildMixSpecies(int preset)
        {
            PlantPresets.Kind kind = GetKind(preset);
            int gen = PlantPresets.RecommendedGenerations(kind);

            var lsys = new LSystemUnif(new Random(LSYSTEM_SEED));
            MString sentence = PlantPresets.Build(lsys, kind, gen);
            GlobalParam g = lsys.GlobalParameter;

            TreeLoaderOptions opt = PlantPresets.Options(kind, _scaled);
            opt.BarkURepeat = 1f;
            opt.BarkVRepeat = 10f;
            opt.BarkTexture = _treeOptions.BarkTexture;     // 텍스처 공유 (BuildTree 에서 이미 올림)
            opt.LeafTexture = _treeOptions.LeafTexture;

            var sp = new MixSpecies { Preset = preset, Name = PRESET_LABELS[preset], Generation = gen, Options = opt };

            sp.Models[0] = TreeLoader.Load(sentence, opt, g, out _, out sp.StemCounts[0], out sp.Meshes[0]);
            for (int lod = 1; lod < MESH_LOD_COUNT; lod++)
            {
                try
                {
                    sp.Models[lod] = TreeLoader.Load(sentence, opt.ForLod(lod), g,
                        out _, out sp.StemCounts[lod], out sp.Meshes[lod]);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Mix] {sp.Name} LOD{lod} 생성 실패: {ex.Message}");
                }
            }

            sp.Impostor = BakeImpostor($"{kind}_g{gen}", sp.Meshes[0], sp.Models[0], opt, out sp.ImpostorFromCache);

            Console.WriteLine($"[Mix] {sp.Name} g{gen}  삼각형 LOD0 {MixTris(sp, 0):N0} / LOD1 {MixTris(sp, 1):N0} / LOD2 {MixTris(sp, 2):N0}  " +
                              $"임포스터 {(sp.Impostor == null ? "없음" : sp.ImpostorFromCache ? "캐시" : "구움")}");
            return sp;
        }

        /// <summary>앞에서부터 null 이 아닌 LOD 메시만. 하나도 없으면 null.</summary>
        private static TreeMeshData[] LeadingLods(TreeMeshData[] meshes)
        {
            int count = 0;
            while (count < meshes.Length && meshes[count] != null) count++;
            if (count == 0) return null;
            var lods = new TreeMeshData[count];
            Array.Copy(meshes, lods, count);
            return lods;
        }

        /// <summary>혼합 수종 한 그루의 LOD 삼각형 수. 메시가 없으면 0.</summary>
        private static int MixTris(MixSpecies sp, int lod)
        {
            if (lod < 0 || lod >= MESH_LOD_COUNT || sp.Models[lod] == null) return 0;
            return sp.StemCounts[lod] / 3 + (sp.Models[lod].IndexCount - sp.StemCounts[lod]) / 3;
        }

        /// <summary>N 키: 숲을 현재 나무 한 종 ↔ 혼합 수종으로 바꾼다 (다음 숲 렌더 때 다시 만든다).</summary>
        private void ToggleForestMix()
        {
            _forestMixed = !_forestMixed;
            _forestDirty = true;

            string names = "";
            foreach (int p in MIX_PRESETS) names += (names.Length > 0 ? " + " : "") + PRESET_LABELS[p];
            string where = _isForestMode ? "" : "  (숲 모드 M 에서 보임)";
            _hudGroup?.SetText("info", _forestMixed
                ? $"혼합 숲: {names}{(_mixSpecies == null ? " — 처음이라 생성에 시간이 걸림" : "")}{where}"
                : $"숲: 현재 나무 한 종 ({PRESET_LABELS[_presetIndex]}){where}");
        }

        /// <summary>
        /// LOD0 을 임포스터로 굽는다 (캐시에 같은 나무가 있으면 불러오기만).
        /// </summary>
        private void BakeTreeImpostor()
        {
            _treeImpostor = null;
            if (_impostorBaker == null) return;

            string name = $"{GetKind(_presetIndex).ToString()}_g{_generation}";
            _treeImpostor = BakeImpostor(name, _currentMesh, _treeModel, _treeOptions, out bool fromCache);

            _hudGroup?.SetText("info", _treeImpostor == null
                ? "임포스터 굽기 실패 (콘솔 확인)"
                : fromCache
                    ? "임포스터: 캐시에서 불러옴"
                    : @"임포스터: 구움 → 실행 폴더\Res\Impostor 에 .imp 저장");
        }

        /// <summary>
        /// 임포스터 굽기 또는 캐시 불러오기 (한 그루 · 혼합 공용). 실패하면 null.
        /// 굽기가 FBO·뷰포트·깊이·블렌드·컬링·폴리곤 모드를 바꾸므로 RenderFrame 시작 상태로 되돌린다.
        /// </summary>
        private BillBoard.ImpostorData BakeImpostor(string name, TreeMeshData mesh, RawModel3d model,
            TreeLoaderOptions opt, out bool fromCache)
        {
            fromCache = false;
            if (_impostorBaker == null || mesh == null || model == null || opt == null) return null;

            try
            {
                return _impostorBaker.BakeOrLoad(name, mesh, model.VAO,
                    opt.BarkTexture, opt.LeafTexture, _barkTexturePath, _leafTexturePath,
                    opt.BarkURepeat, opt.BarkVRepeat, out fromCache);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Impostor] '{name}' 굽기 실패: {ex}");
                return null;
            }
            finally
            {
                // 굽기는 RenderFrame(G버퍼 바인딩) 안에서 일어난다 → G버퍼로 되돌린다
                if (_gbuffer != null) _gbuffer.Bind();
                else Gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
                Gl.Viewport(0, 0, _glControl3.Width, _glControl3.Height);
                Gl.Enable(EnableCap.DepthTest);
                Gl.DepthMask(true);
                Gl.PolygonMode(MaterialFace.Front, _glControl3.PolygonMode);
            }
        }

        // ── 한 그루 (기존 방식) ──────────────────────────────────────
        private void RenderSingleTree(Camera camera, float time)
        {
            // 선택한 LOD 메시 (없으면 LOD0)
            int lod = Math.Min(Math.Max(_selectedLod, 0), MESH_LOD_COUNT - 1);
            RawModel3d model = _lodModels[lod] ?? _treeModel;
            int stemCount = _lodModels[lod] != null ? _lodStemCounts[lod] : _stemIndexCount;

            if (model != null)
            {
                Gl.Enable(EnableCap.Blend);
                Gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);

                _treeShader.Bind();
                _treeShader.UploadMVP(camera.VPMatrix);
                _treeShader.UploadModel(Matrix4x4f.Identity);
                _treeShader.UploadTime(time);
                _treeShader.UploadWind(WIND_DIR_X, WIND_DIR_Y, WIND_STRENGTH);
                _treeShader.UploadSunDir(_sunLight.Direction);
                _treeShader.UploadTreeHeight(_treeHeight);
                _treeShader.UploadBarkTile(_treeOptions.BarkURepeat, _treeOptions.BarkVRepeat);

                Gl.BindVertexArray(model.VAO);

                // ── ① 줄기·가지 (BarkTexture) — 단면 컬링 ────────────
                Gl.Enable(EnableCap.CullFace);
                bool hasBark = _treeOptions.BarkTexture != 0;
                if (hasBark)
                {
                    Gl.ActiveTexture(TextureUnit.Texture0);
                    Gl.BindTexture(TextureTarget.Texture2d, _treeOptions.BarkTexture);
                    Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, (int)TextureWrapMode.Repeat);
                    Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, (int)TextureWrapMode.Repeat);
                }
                _treeShader.UploadTex(0, hasBark);
                Gl.DrawElements(PrimitiveType.Triangles,
                    stemCount, DrawElementsType.UnsignedInt, IntPtr.Zero);

                // ── ② 잎 (LeafTexture) — 양면 (알파 클리핑) ──────────
                int leafCount = model.IndexCount - stemCount;
                if (leafCount > 0)
                {
                    Gl.Disable(EnableCap.CullFace);
                    bool hasLeaf = _treeOptions.LeafTexture != 0;
                    if (hasLeaf)
                    {
                        Gl.ActiveTexture(TextureUnit.Texture0);
                        Gl.BindTexture(TextureTarget.Texture2d, _treeOptions.LeafTexture);
                    }
                    _treeShader.UploadTex(0, hasLeaf);
                    Gl.DrawElements(PrimitiveType.Triangles,
                        leafCount, DrawElementsType.UnsignedInt,
                        (IntPtr)(stemCount * sizeof(uint)));
                }

                Gl.BindVertexArray(0);
                Gl.BindTexture(TextureTarget.Texture2d, 0);
                _treeShader.Unbind();

                Gl.Disable(EnableCap.Blend);
                Gl.Enable(EnableCap.CullFace);
            }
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
                    e.IsInputKey = true; break;
            }
        }

        public void KeyDownEvent(object sender, KeyEventArgs e)
        {
            const float dTheta = 3f;
            bool dirty = false;

            switch (e.KeyCode)
            {
                case Keys.Left: _sunLight.SetDeltaAzimuth(dTheta); dirty = true; break;
                case Keys.Right: _sunLight.SetDeltaAzimuth(-dTheta); dirty = true; break;
                case Keys.Up: _sunLight.SetDeltaElevation(dTheta * 0.2f); dirty = true; break;
                case Keys.Down: _sunLight.SetDeltaElevation(-dTheta * 0.2f); dirty = true; break;
            }

            if (dirty)
            {
                _lightingManager.SetSunDirection(_sunLight.Direction);
                _lightingManager.Lighting.UpdateByElevation(_sunLight.Elevation);
                _lightingManager.SetDirty();
            }
        }

        public void KeyUpEvent(object sender, KeyEventArgs e)
        {
            switch (e.KeyCode)
            {
                // ── 프리셋 전환 ──────────────────────────────────────
                case Keys.D1: _presetIndex = 1; BuildTree(); break;
                case Keys.D2: _presetIndex = 2; BuildTree(); break;
                case Keys.D3: _presetIndex = 3; BuildTree(); break;
                case Keys.D4: _presetIndex = 4; BuildTree(); break;
                case Keys.D5: _presetIndex = 5; BuildTree(); break;
                case Keys.D6: _presetIndex = 6; BuildTree(); break;
                case Keys.D7: _presetIndex = 7; BuildTree(); break;
                case Keys.D8: _presetIndex = 8; BuildTree(); break;
                case Keys.D9: _presetIndex = 9; BuildTree(); break;
                case Keys.D0:
                    _glControl3.Camera.PivotPosition = new Vertex3f(0, 0, 0);
                    break;

                // ── 세대 수 조절 ─────────────────────────────────────
                case Keys.Oemplus:
                case Keys.Add:
                    if (_generation < 8) { _generation++; BuildTree(); }
                    break;
                case Keys.OemMinus:
                case Keys.Subtract:
                    if (_generation > 1) { _generation--; BuildTree(); }
                    break;

                // ── 기타 ────────────────────────────────────────────
                case Keys.OemQuestion:
                    _isVisibleWorldAxis = !_isVisibleWorldAxis; break;
                case Keys.G:
                    _glControl3.IsVisibleGrid = !_glControl3.IsVisibleGrid; break;
                case Keys.M:
                    _isForestMode = !_isForestMode;
                    _lastForestVisible = -1;
                    _lastForestStatsSig = -1;
                    UpdateForestHud();
                    UpdateLodHud();
                    break;
                // ── LOD ──────────────────────────────────────────────
                //   T=LOD0  Y=LOD1  U=LOD2  I=LOD3  O=LOD4  (고정)   P=숲 자동 LOD   L=숲 LOD 색
                //   수식키 없이 눌렀을 때만 (Ctrl+Shift+O = .ftree 열기와 겹치지 않게)
                case Keys.T: if (e.Modifiers == Keys.None) SetLod(0); break;
                case Keys.Y: if (e.Modifiers == Keys.None) SetLod(1); break;
                case Keys.U: if (e.Modifiers == Keys.None) SetLod(2); break;
                case Keys.I: if (e.Modifiers == Keys.None) SetLod(3); break;
                case Keys.O: if (e.Modifiers == Keys.None) SetLod(4); break;
                case Keys.P: if (e.Modifiers == Keys.None) ToggleForestAutoLod(); break;
                case Keys.L: if (e.Modifiers == Keys.None) ToggleForestLodColor(); break;
                case Keys.N: if (e.Modifiers == Keys.None) ToggleForestMix(); break;

                // ── G버퍼 보기 (FormTerrain2 와 같은 키) ──────────────
                case Keys.F3: ToggleGBufferView(GlControl3.GBufferDebugMode.Split4, "4분할"); break;
                case Keys.F5: ToggleGBufferView(GlControl3.GBufferDebugMode.Albedo, "알베도"); break;
                case Keys.F6: ToggleGBufferView(GlControl3.GBufferDebugMode.Position, "위치"); break;
                case Keys.F7: ToggleGBufferView(GlControl3.GBufferDebugMode.Normal, "법선"); break;
                case Keys.F8: ToggleGBufferView(GlControl3.GBufferDebugMode.Depth, "깊이"); break;

                case Keys.Space:
                    if (Constants.CAMERA_MOVE_DELTA == 1f) Constants.CAMERA_MOVE_DELTA = 2f;
                    else if (Constants.CAMERA_MOVE_DELTA == 2f) Constants.CAMERA_MOVE_DELTA = 5f;
                    else Constants.CAMERA_MOVE_DELTA = 1f;
                    _hudGroup.SetText("info", $"이동속도 {Constants.CAMERA_MOVE_DELTA} m/s");
                    break;
            }
        }

        // ── 헬퍼 ─────────────────────────────────────────────────────
        private static PlantPresets.Kind GetKind(int presetIndex)
        {
            switch (presetIndex)
            {
                case 1: return PlantPresets.Kind.Palm;
                case 2: return PlantPresets.Kind.Bamboo;
                case 3: return PlantPresets.Kind.Broadleaf;
                case 4: return PlantPresets.Kind.Fern;
                case 5: return PlantPresets.Kind.HorseTail;
                case 6: return PlantPresets.Kind.Grass;
                case 7: return PlantPresets.Kind.Sedge;
                case 8: return PlantPresets.Kind.Shrub;

                case 0:
                default: return PlantPresets.Kind.Palm;
            }
        }

        private void UpdatePresetHud()
        {
            if (_hudGroup == null) return;
            _hudGroup.SetText("preset", $"프리셋: [{_presetIndex}] {PRESET_LABELS[_presetIndex]}");
            _hudGroup.SetText("gen", $"세대: {_generation}  (+ / - 로 조절)");
        }

        private void UpdateLodHud()
        {
            if (_hudGroup == null) return;

            // ── 숲 모드: LOD별 개수 · 그리는 삼각형 · 전환 거리 ────────
            if (_isForestMode && _forest != null && _forest.IsReady)
            {
                int[] counts = _forest.LodVisibleCounts;
                bool imp = _forest.HasImpostor;
                var parts = new string[_forest.LodCount + (imp ? 1 : 0)];
                for (int l = 0; l < _forest.LodCount; l++) parts[l] = $"L{l} {counts[l]:N0}";
                if (imp) parts[parts.Length - 1] = $"L3 {counts[IMPOSTOR_LOD]:N0}";

                string mode;
                if (_forestAutoLod) mode = "LOD 자동";
                else if (imp && _selectedLod == IMPOSTOR_LOD) mode = "LOD3 임포스터 고정";
                else mode = $"LOD{Math.Min(Math.Max(_selectedLod, 0), _forest.LodCount - 1)} 고정";

                float[] d = _forest.LodSwitchDistances;
                string dist = !_forestAutoLod ? ""
                    : imp ? $"  전환 {FormatMeters(d[0])} / {FormatMeters(d[1])} / {FormatMeters(d[2])}"
                          : $"  전환 {FormatMeters(d[0])} / {FormatMeters(d[1])}";
                string color = _forestDebugLodColor ? "  [색]" : "";

                _hudGroup.SetText("lod",
                    $"{mode}  {string.Join(" / ", parts)}  삼각형 {(_forestMixShown != null ? "≈" : "")}{ForestDrawnTris():N0}{dist}{color}");
                return;
            }

            // ── 한 그루 모드: 선택한 LOD 메시 ────────────────────────
            int lod = Math.Min(Math.Max(_selectedLod, 0), MESH_LOD_COUNT - 1);
            int baseTris = LodTris(0, out _, out _);
            int tris = LodTris(lod, out int stem, out int leaf);
            string pct = baseTris > 0 ? $"{100f * tris / baseTris:F0}%" : "-";

            string impNote = _selectedLod == IMPOSTOR_LOD ? "  (LOD3 임포스터는 숲 모드에서만)" : "";

            _hudGroup.SetText("lod",
                $"LOD{lod}  삼각형 {tris:N0} (줄기 {stem:N0} / 잎 {leaf:N0})  LOD0 대비 {pct}{impNote}");
        }

        private void UpdateForestHud()
        {
            if (_hudGroup == null) return;

            if (!_isForestMode)
                _hudGroup.SetText("forest", "모드: 한 그루  (M = 숲)");
            else if (_forest == null)
                _hudGroup.SetText("forest", "모드: 숲 — 사용 불가 (콘솔 로그 확인, GL 4.3 필요)");
            else if (!_forest.IsReady)
                _hudGroup.SetText("forest", "모드: 숲 — 준비 중");
            else
                _hudGroup.SetText("forest",
                    $"모드: 숲 GPU-driven  보임 {_forest.VisibleCount:N0} / {_forest.InstanceCount:N0}그루  " +
                    $"드로우 {_forest.DrawCallsPerFrame}회  A2C {(_forest.AlphaToCoverage ? "켬" : "끔")}  {ForestSpeciesText()}");
        }

        /// <summary>숲 HUD 의 수종 표시: 한 종이면 이름, 혼합이면 수종별 그루 수.</summary>
        private string ForestSpeciesText()
        {
            if (_forestMixShown == null) return $"[N 한 종: {PRESET_LABELS[_presetIndex]}]";
            int[] inst = _forest.SpeciesInstanceCounts;
            string text = "[N 혼합:";
            for (int s = 0; s < _forestMixShown.Length; s++)
                text += $" {_forestMixShown[s].Name} {(s < inst.Length ? inst[s] : 0):N0}";
            return text + "]";
        }

        /// <summary>
        /// 숲에서 그리는 삼각형 수 = Σ (LOD별 보이는 나무 수 × 그 LOD 한 그루 삼각형 수).
        /// 혼합 숲은 LOD별 개수가 수종 구분 없이 합쳐져 있으므로 수종 그루 수 비율로 평균한 근삿값.
        /// </summary>
        private long ForestDrawnTris()
        {
            if (_forest == null || !_forest.IsReady) return 0;
            long sum = 0;
            int[] counts = _forest.LodVisibleCounts;
            for (int l = 0; l < _forest.LodCount && l < MESH_LOD_COUNT; l++)
                sum += (long)(counts[l] * ForestTrisPerTree(l));
            if (_forest.HasImpostor)
                sum += (long)counts[IMPOSTOR_LOD] * 2;     // 임포스터 = 사각형 (삼각형 2개)
            return sum;
        }

        /// <summary>LOD 한 그루 삼각형 수. 혼합 숲이면 수종 그루 수 비율로 가중 평균.</summary>
        private double ForestTrisPerTree(int lod)
        {
            if (_forestMixShown == null) return LodTris(lod, out _, out _);

            int[] inst = _forest.SpeciesInstanceCounts;
            double weighted = 0, total = 0;
            for (int s = 0; s < _forestMixShown.Length && s < inst.Length; s++)
            {
                weighted += (double)inst[s] * MixTris(_forestMixShown[s], lod);
                total += inst[s];
            }
            return total > 0 ? weighted / total : 0;
        }

        /// <summary>숲 통계가 바뀌었는지 보는 값 (보이는 수 + LOD별 개수).</summary>
        private long ForestStatsSignature()
        {
            unchecked
            {
                long sig = _forest.VisibleCount;
                foreach (int c in _forest.LodVisibleCounts) sig = sig * 1000003L + c;
                return sig;
            }
        }

        private static string FormatMeters(float d) => float.IsInfinity(d) ? "∞" : $"{d:F1}m";

        // ── 마우스 ───────────────────────────────────────────────────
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

        // ── 창 관련 ──────────────────────────────────────────────────
        public void FormLSystemTree_Load(object sender, EventArgs e)
        {
            this.ClientSize = new Size(1280, 800);
            this.Location = new Point(600, 100);
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.StartPosition = FormStartPosition.Manual;
        }

        private void FormLSystemTree_Resize(object sender, EventArgs e)
        {
            int w = _glControl3.Width, h = _glControl3.Height;
            if (w <= 0 || h <= 0) return;
            TextGLConfig.Aspect = (float)w / h;
            _hudGroup?.RebuildAll();
        }

        private void FormLSystemTree_FormClosing(object sender, FormClosingEventArgs e)
        {
            IniFile.WritePrivateProfileString("sunlight", "Azimuth", _sunLight.Azimuth);
            IniFile.WritePrivateProfileString("sunlight", "Elevation", _sunLight.Elevation);
            _forest?.Dispose();
            _impostorBaker?.Dispose();
            _impostorBaker = null;
            _forest = null;
            _hudGroup?.Dispose();
        }

        public void Form_Load(object sender, EventArgs e) { }
    }
}