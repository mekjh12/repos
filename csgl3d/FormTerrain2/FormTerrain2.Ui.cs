using Common;
using GlWindow;
using Light;
using OpenGL;
using System;
using System.Windows.Forms;
using Structures;
using UiText2;
using UiButton = UiText2.Button;           // System.Windows.Forms.Button 과 구분
using UiPanel = UiText2.Panel;             // System.Windows.Forms.Panel 과 구분
using UiCheckBox = UiText2.CheckBox;       // System.Windows.Forms.CheckBox 와 구분
using UiRadioButton = UiText2.RadioButton; // System.Windows.Forms.RadioButton 과 구분

namespace csgl3d
{
    /// <summary>
    /// FormTerrain2 의 새 UI(UiText2) 테스트 메뉴. Tab(UI 모드)에서만 보인다.
    /// 왼쪽 열: 던지기·삭제·풀·성능 HUD·도움말 창 버튼 + 그림자·나무·월드축·그리드 체크박스.
    /// 오른쪽 열: 이동 속도 라디오 4개 + 태양 고도, 그늘 밝기 슬라이더 + 끝내기 버튼(Esc 와 같은 종료 확인 창).
    /// 단축키와 UI 가 같은 동작 함수를 부르고, 매 프레임 게임 상태를 읽어 체크/선택/슬라이더를 맞춘다
    /// (코드에서 값을 대입하면 UI 이벤트가 발생하지 않으므로 키로 바꿔도 UI 가 따라온다).
    /// 버튼·체크박스에는 툴팁이 있고, "물체 삭제"는 확인 대화상자(모달)를 거친다.
    /// "도움말 창"은 끌어서 옮길 수 있는 창이다.
    /// 화면 하단 핫바(SlotBar): 1 도구, 2 바닥, 3 기둥과 벽, 4 문, 5 기와지붕, 6 초가지붕, 7 담장과 대문, 8 마당과 마을, 9 나무, 0 도면 (HOTBAR_GROUPS).
    /// 숫자 키로 칸을 고르면 그 위에 세부 칸이 펼쳐지고, 다시 숫자를 누르면 그 아이템이 칸에 들어간다. 세부 칸 수보다 큰 숫자는 다른 칸을 고른다.
    /// 세부 칸은 고르거나, 왼쪽 클릭으로 사용하거나, 잠시(SUBBAR_CLOSE_MS) 지나면 닫힌다. 닫혀도 칸에 든 아이템은 그대로 쓸 수 있다.
    /// UI 모드(Tab)에서 칸을 끌어 다른 칸에 놓으면 아이템이 이동(빈 칸)하거나 맞바뀐다(차 있는 칸).
    /// 결과 문구는 기존처럼 HUD 의 "culled" 줄에 표시한다.
    /// </summary>
    public partial class FormTerrain2
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const float UI_MENU_X = 0.01f;       // 메뉴 패널 왼쪽 위치 (화면 비율)
        private const float UI_MENU_Y = 0.10f;       // 메뉴 패널 위쪽 위치 (화면 비율)
        private const float UI_MENU_W = 0.30f;       // 메뉴 패널 너비 (화면 비율)
        private const float UI_MENU_H = 0.58f;       // 메뉴 패널 높이 (화면 비율)
        private const float UI_MENU_PAD = 0.03f;     // 패널 안쪽 여백 (패널 대비 비율)
        private const float UI_MENU_GAP = 0.015f;    // 줄 사이 간격 (패널 대비 비율)
        private const float UI_MENU_COL_GAP = 0.04f; // 두 열 사이 간격 (패널 대비 비율)
        private const int UI_MENU_ROWS = 12;         // 한 열의 줄 수
        private const float UI_CAPTION_FONT = 20f;   // 설명 글자 FontSize (= 0.6 / LINE_HEIGHT(0.03), 줄 높이의 60%)
        private const float SUN_ELEVATION_MIN = 0f;  // 태양 고도 슬라이더 최소(도)
        private const float SUN_ELEVATION_MAX = 90f; // 태양 고도 슬라이더 최대(도)
        private const float SHADE_MIN = 50f;         // 그늘 밝기 슬라이더 최소(%)
        private const float SHADE_MAX = 300f;        // 그늘 밝기 슬라이더 최대(%)
        private const float SHADE_STEP = 10f;        // 그늘 밝기 슬라이더 한 칸(%)
        private const float UI_HELP_X = 0.40f;       // 도움말 창 왼쪽 위치 (화면 비율)
        private const float UI_HELP_Y = 0.15f;       // 도움말 창 위쪽 위치 (화면 비율)
        private const float UI_HELP_W = 0.30f;       // 도움말 창 너비 (화면 비율)
        private const float UI_HELP_H = 0.46f;       // 도움말 창 높이 (화면 비율, 타이틀바 포함)
        private const float UI_HELP_PAD = 0.05f;     // 도움말 본문 좌우 여백 (본문 대비 비율)
        private const int HOTBAR_SLOT_COUNT = 10;    // 핫바 슬롯 개수 (숫자 키 1~9, 0)
        private const Keys SUBBAR_PAGE_KEY = Keys.OemMinus;   // 세부 칸의 다음 쪽을 보는 키 (숫자 0 의 오른쪽)
        private const int SUBBAR_CLOSE_MS = 5000;    // 세부 칸을 펼친 뒤 저절로 닫히기까지의 시간 (ms). UI 모드에서는 닫히지 않는다
        private const float SUBBAR_GAP = 0.012f;     // 핫바와 세부 칸 사이의 간격 (화면 높이 대비)
        private const float SUBBAR_CAPTION_H = 0.035f;   // 세부 칸 위 설명 한 줄의 높이 (화면 높이 대비)
        private const int SUBBAR_CAPTION_CHARS = 200;    // 세부 칸 설명의 최대 글자 수
        private const float SUBBAR_CAPTION_MAX_W = 0.98f;    // 세부 칸 설명의 최대 폭 (화면 폭 대비). 넘으면 글자를 줄인다
        private const int BLUEPRINT_LABEL_CHARS = 3;     // 도면의 세부 칸에 쓰는 최대 글자 수
        private const int ITEM_PICKAXE = 1;         // 아이템 번호: 곡괭이 (칸을 옮겨도 따라간다)
        private const int ITEM_STRUCTURE = 2;       // 아이템 번호: 첫 구조물. 그 뒤로 PieceKind.All 의 순서대로 이어진다
        private const int ITEM_BLUEPRINT = 100;     // 아이템 번호: 도면 (고른 도면은 FormTerrain2.Blueprint.cs 가 기억한다)
        private const int ITEM_PAD = 101;           // 아이템 번호: 터 닦기 (FormTerrain2.Pad.cs)
        private const int ITEM_THROW = 110;         // 아이템 번호: 첫 던지는 물체. THROW_KEYS 의 순서대로 이어진다
        private const int ITEM_TREE = 120;          // 아이템 번호: 첫 나무. TREE_NAMES 의 순서대로 이어진다
        private static readonly string[] TREE_NAMES = { "은행나무", "수양버들", "은행나무", "수양버들", "소나무", "느티나무", "대나무", "감나무", "매화", "참나무", "단풍나무", "회화나무", "뽕나무", "배롱나무" };       // 나무의 데이터 수종 번호 → 이름 (Foliage 의 ForestCatalog.DataSpeciesToCatalog 와 같은 순서)
        private static readonly string[] TREE_LABELS = { "은행", "버들", "은행", "버들", "솔", "느티", "대", "감", "매화", "참", "단풍", "회화", "뽕", "배롱" };              // TREE_NAMES 의 순서 → 아이콘 대용 글자
        private static readonly Vertex4f TREE_COLOR = new Vertex4f(0.24f, 0.42f, 0.20f, 1f);            // 나무의 아이콘 색
        private static readonly Keys[] THROW_KEYS = { Keys.U, Keys.I, Keys.Y, Keys.T };                 // 던지는 물체 → 같은 동작의 단축키
        private static readonly string[] THROW_NAMES = { "공 던지기", "상자 던지기", "원기둥 던지기", "원뿔 던지기" };   // THROW_KEYS 의 순서 → 이름
        private static readonly string[] THROW_LABELS = { "공", "상", "원", "뿔" };                      // THROW_KEYS 의 순서 → 아이콘 대용 글자
        private static readonly Vertex4f PICKAXE_COLOR = new Vertex4f(0.55f, 0.38f, 0.20f, 1f);         // 곡괭이의 아이콘 색
        private static readonly Vertex4f PAD_COLOR = new Vertex4f(0.66f, 0.50f, 0.30f, 1f);             // 터 닦기의 아이콘 색
        private static readonly Vertex4f THROW_COLOR = new Vertex4f(0.36f, 0.42f, 0.30f, 1f);           // 던지는 물체의 아이콘 색
        private static readonly Vertex4f BLUEPRINT_COLOR = new Vertex4f(0.25f, 0.45f, 0.62f, 1f);       // 도면의 아이콘 색
        private static readonly string[] STRUCTURE_LABELS = { "단", "둥", "벽", "창", "마", "와", "담", "문", "팔", "모", "사", "난", "홍", "초", "끝", "꺾", "흙", "봉", "방", "널", "토", "싸", "립",
            "독", "우", "평", "장", "짚", "굴", "승", "솟", "탑", "계" };   // PieceKind.All 의 순서 → 아이콘 대용 글자
        private static readonly Vertex4f[] STRUCTURE_COLORS =   // PieceKind.All 의 순서 → 아이콘 색
        {
            new Vertex4f(0.62f, 0.61f, 0.58f, 1f),   // 기단
            new Vertex4f(0.45f, 0.27f, 0.17f, 1f),   // 기둥
            new Vertex4f(0.80f, 0.77f, 0.69f, 1f),   // 회벽
            new Vertex4f(0.72f, 0.60f, 0.38f, 1f),   // 창호문
            new Vertex4f(0.60f, 0.38f, 0.20f, 1f),   // 대청마루
            new Vertex4f(0.27f, 0.29f, 0.33f, 1f),   // 기와지붕
            new Vertex4f(0.58f, 0.47f, 0.35f, 1f),   // 담장
            new Vertex4f(0.36f, 0.20f, 0.13f, 1f),   // 대문
            new Vertex4f(0.22f, 0.27f, 0.36f, 1f),   // 팔작지붕
            new Vertex4f(0.24f, 0.32f, 0.32f, 1f),   // 모퉁이지붕
            new Vertex4f(0.30f, 0.27f, 0.38f, 1f),   // 사모지붕
            new Vertex4f(0.66f, 0.36f, 0.24f, 1f),   // 난간
            new Vertex4f(0.72f, 0.16f, 0.12f, 1f),   // 홍살문
            new Vertex4f(0.66f, 0.54f, 0.30f, 1f),   // 초가지붕
            new Vertex4f(0.60f, 0.48f, 0.26f, 1f),   // 초가 끝지붕
            new Vertex4f(0.54f, 0.44f, 0.27f, 1f),   // 초가 모퉁이지붕
            new Vertex4f(0.64f, 0.46f, 0.28f, 1f),   // 흙벽
            new Vertex4f(0.70f, 0.54f, 0.36f, 1f),   // 봉창 흙벽
            new Vertex4f(0.76f, 0.62f, 0.42f, 1f),   // 방문
            new Vertex4f(0.42f, 0.28f, 0.18f, 1f),   // 널문
            new Vertex4f(0.52f, 0.42f, 0.30f, 1f),   // 토방
            new Vertex4f(0.40f, 0.31f, 0.22f, 1f),   // 싸리울
            new Vertex4f(0.46f, 0.36f, 0.25f, 1f),   // 사립문
            new Vertex4f(0.32f, 0.18f, 0.12f, 1f),   // 장독대
            new Vertex4f(0.30f, 0.38f, 0.44f, 1f),   // 우물
            new Vertex4f(0.58f, 0.44f, 0.28f, 1f),   // 평상
            new Vertex4f(0.52f, 0.36f, 0.22f, 1f),   // 장작더미
            new Vertex4f(0.70f, 0.58f, 0.32f, 1f),   // 짚가리
            new Vertex4f(0.56f, 0.38f, 0.26f, 1f),   // 굴뚝
            new Vertex4f(0.64f, 0.28f, 0.18f, 1f),   // 장승
            new Vertex4f(0.44f, 0.36f, 0.30f, 1f),   // 솟대
            new Vertex4f(0.46f, 0.46f, 0.42f, 1f),   // 돌탑
            new Vertex4f(0.60f, 0.60f, 0.58f, 1f),   // 돌계단
        };
        private static readonly HotbarGroup[] HOTBAR_GROUPS =   // 핫바의 칸마다 펼쳐지는 세부 칸. 처음에는 이 순서대로 1 ~ 9, 0 에 놓인다
        {
            new HotbarGroup("도구", ITEM_PICKAXE, ITEM_PAD, ITEM_THROW, ITEM_THROW + 1, ITEM_THROW + 2, ITEM_THROW + 3),
            new HotbarGroup("바닥", PieceKind.Platform, PieceKind.EarthPlatform, PieceKind.WoodDeck, PieceKind.Railing, PieceKind.StoneStairs),
            new HotbarGroup("기둥과 벽", PieceKind.Column, PieceKind.PlasterWall, PieceKind.MudWall, PieceKind.MudWindow),
            new HotbarGroup("문", PieceKind.PaperDoor, PieceKind.MudDoor, PieceKind.PlankDoor),
            new HotbarGroup("기와지붕", PieceKind.TileRoof, PieceKind.HipRoof, PieceKind.CornerRoof, PieceKind.PavilionRoof),
            new HotbarGroup("초가지붕", PieceKind.ThatchRoof, PieceKind.ThatchEnd, PieceKind.ThatchCorner),
            new HotbarGroup("담장과 대문", PieceKind.YardWall, PieceKind.Gate, PieceKind.BrushFence, PieceKind.BrushGate, PieceKind.RedGate),
            new HotbarGroup("마당과 마을", PieceKind.JarStand, PieceKind.Well, PieceKind.LowTable, PieceKind.Firewood, PieceKind.Haystack, PieceKind.Chimney,
                PieceKind.Guardians, PieceKind.SpiritPole, PieceKind.StoneTower),
            new HotbarGroup("나무", ITEM_TREE, ITEM_TREE + 1, ITEM_TREE + 4, ITEM_TREE + 5, ITEM_TREE + 6, ITEM_TREE + 7, ITEM_TREE + 8,
                ITEM_TREE + 9, ITEM_TREE + 10, ITEM_TREE + 11, ITEM_TREE + 12, ITEM_TREE + 13),       // ITEM_TREE + 데이터 수종 번호. TREE_NAMES 에 수종을 더하면 여기에도 더한다
            new HotbarGroup("도면", ITEM_BLUEPRINT),    // 세부 칸은 저장한 도면으로 채운다
        };

        // ── 구조체 ───────────────────────────────────────────────────

        /// <summary>핫바 한 칸에 묶인 아이템들.</summary>
        private struct HotbarGroup
        {
            public string Name;     // 묶음 이름 (세부 칸 위에 표시)
            public int[] Items;     // 아이템 번호 (세부 칸의 순서)

            public HotbarGroup(string name, params int[] items)
            {
                Name = name;
                Items = items;
            }

            public HotbarGroup(string name, params PieceKind[] kinds)
                : this(name, Array.ConvertAll(kinds, GetPieceItem))
            {
            }
        }

        // ── 멤버 ─────────────────────────────────────────────────────
        private UiPanel _uiMenu;                     // 메뉴 패널 (null = 아직 만들지 않음)
        private int _uiRowLeft;                      // 왼쪽 열 다음 줄 번호 (InitUi 중에만 사용)
        private int _uiRowRight;                     // 오른쪽 열 다음 줄 번호 (InitUi 중에만 사용)
        private UiCheckBox _uiChkShadow;             // 그림자 체크박스
        private UiCheckBox _uiChkTrees;              // 나무 체크박스
        private UiCheckBox _uiChkAxis;               // 월드축 체크박스
        private UiCheckBox _uiChkGrid;               // 그리드 체크박스
        private UiCheckBox _uiChkCloud;              // 구름 체크박스
        private RadioGroup _uiMoveGroup;             // 이동 속도 라디오 그룹 (번호 = MOVE_SPEEDS 번호)
        private Slider _uiSunSlider;                 // 태양 고도 슬라이더
        private Slider _uiShadeSlider;               // 그늘 밝기 슬라이더
        private Window _uiHelpWindow;                // 도움말 창
        private bool _uiHelpOpen;                    // 사용자가 도움말 창을 열어 둔 상태인가 (UI 모드가 꺼져도 유지)
        private Action<UiDialogResult> _uiOnClearConfirm;   // "물체 삭제" 확인 결과 처리 (한 번만 만든다)
        private SlotBar _uiHotbar;                   // 화면 하단 핫바 (UI 모드와 상관없이 항상 보인다. null = 아직 만들지 않음)
        private SlotBar _uiSubBar;                   // 핫바 위에 펼쳐지는 세부 칸
        private TextControl _uiSubCaption;           // 세부 칸의 이름을 적는 줄
        private int _subSlot = -1;                   // 세부 칸을 펼친 핫바 칸 (-1 = 닫힘)
        private int _subGroup;                       // 펼친 묶음 (HOTBAR_GROUPS 의 번호)
        private int _subPage;                        // 펼친 묶음의 쪽
        private int _subOpenTick;                    // 세부 칸을 펼친 때 (Environment.TickCount)

        // ── 초기화 / 갱신 ────────────────────────────────────────────

        /// <summary>메뉴 패널과 컨트롤을 만든다. Init2d 끝에서 한 번 부른다(_glControl3.Ui 가 준비된 뒤).</summary>
        private void InitUi()
        {
            UiRoot ui = _glControl3.Ui;
            if (ui == null)
            {
                Console.WriteLine("[UI] UiRoot 가 아직 준비되지 않았습니다. 메뉴를 만들지 않습니다.");
                return;
            }

            _uiOnClearConfirm = r => { if (r == UiDialogResult.Yes) ClearThrown(); };

            InitHotbar(ui);

            // 배경 알파 > 0 이라 패널 위의 클릭은 게임으로 새지 않는다
            _uiMenu = ui.Root.AddPanel("uiMenu",
                new Rect(UI_MENU_X, UI_MENU_Y, UI_MENU_W, UI_MENU_H),
                new Vertex4f(0f, 0f, 0f, 0.35f));
            _uiMenu.IsVisible = false;   // UI 모드에서만 보인다 (UpdateUi)
            _uiRowLeft = 0;
            _uiRowRight = 0;

            // ── 왼쪽 열: 버튼 ──
            AddMenuButton("btnBall", "공 던지기", () => RequestThrow(Keys.U), "공을 던집니다 (U)");
            AddMenuButton("btnBox", "상자 던지기", () => RequestThrow(Keys.I), "상자를 던집니다 (I)");
            AddMenuButton("btnCylinder", "원기둥 던지기", () => RequestThrow(Keys.Y), "원기둥을 던집니다 (Y)");
            AddMenuButton("btnCone", "원뿔 던지기", () => RequestThrow(Keys.T), "원뿔을 던집니다 (T)");
            AddMenuButton("btnClear", "물체 삭제", RequestClearThrown, "던진 물체를 모두 지웁니다 (확인 창)");
            AddMenuButton("btnGrass", "풀", ToggleGrass, "풀 켜기/끄기 (E)");   // 풀/성능 HUD 는 켜짐 상태를 읽을 수 없어 버튼으로 둔다
            AddMenuButton("btnPerf", "성능 HUD", TogglePerfHud, "구간별 CPU/GPU 시간 표시 (Q)");
            AddMenuButton("btnHelp", "도움말 창", ToggleHelpWindow, "조작 방법 창을 열고 닫습니다");

            // ── 왼쪽 열: 체크박스 ──
            _uiChkShadow = AddMenuCheck("chkShadow", "그림자", ToggleShadow, "그림자 켜기/끄기 (M)");
            _uiChkTrees = AddMenuCheck("chkTrees", "나무", ToggleTrees, "나무 렌더링 켜기/끄기 (R)");
            _uiChkAxis = AddMenuCheck("chkAxis", "월드축", ToggleWorldAxis, "월드 좌표축 표시 (?)");
            _uiChkGrid = AddMenuCheck("chkGrid", "그리드", ToggleGrid, "바닥 그리드 표시 (G)");

            // ── 오른쪽 열: 이동 속도 라디오 ──
            AddMenuCaption("capMove", "이동 속도");
            _uiMoveGroup = new RadioGroup();
            for (int i = 0; i < MOVE_SPEEDS.Length; i++)
            {
                UiRadioButton radio = _uiMenu.AddRadioButton("rdoMove" + i, NextRowRect(1),
                    MOVE_SPEEDS[i].ToString("0") + " m/s", _uiMoveGroup);
                radio.TooltipText = "카메라 이동 속도 (= 키로 순환)";
            }
            _uiMoveGroup.Changed += (g, index) => SetMoveSpeed(index);

            // ── 오른쪽 열: 태양 고도 슬라이더 ──
            AddMenuCaption("capSun", "태양 고도(도)");
            _uiSunSlider = _uiMenu.AddSlider("sldSun", NextRowRect(1),
                SUN_ELEVATION_MIN, SUN_ELEVATION_MAX, (float)_sunLight.Elevation, 1f, showValue: true);
            _uiSunSlider.TooltipText = "드래그하거나 휠로 태양 고도를 바꿉니다 (방향키 위/아래)";
            _uiSunSlider.ValueChanged += s => SetSunElevation(s.Value);

            // ── 오른쪽 열: 그늘 밝기 슬라이더 ──
            AddMenuCaption("capShade", "그늘 밝기(%)");
            _uiShadeSlider = _uiMenu.AddSlider("sldShade", NextRowRect(1),
                SHADE_MIN, SHADE_MAX, SceneLighting.DEFAULT_SHADE_BRIGHTNESS * 100f, SHADE_STEP, showValue: true);   // 실제 값은 UpdateUi 가 맞춘다. 조명은 아직 만들지 않았을 수 있다
            _uiShadeSlider.TooltipText = "그림자 밑과 해를 등진 면의 밝기를 바꿉니다. 하늘과 밤의 밝기는 그대로입니다";
            _uiShadeSlider.ValueChanged += s => SetShadeBrightness(s.Value);

            // ── 오른쪽 열: 구름 (왼쪽 열은 줄이 다 찼다) ──
            _uiChkCloud = AddMenuCheck("chkCloud", "구름", ToggleCloud, "구름 켜기/끄기", 1);

            // ── 오른쪽 열: 끝내기 ──
            AddMenuButton("btnExit", "끝내기", () => _glControl3.RequestExit(), "프로그램을 종료합니다 (Esc)", 1);

            InitHelpWindow(ui);
        }

        /// <summary>
        /// 매 프레임: 메뉴 패널·도움말 창의 표시 여부를 UI 모드(_glControl3.IsUi2dMode)와 맞추고,
        /// 보이는 동안 체크박스·라디오·슬라이더를 게임 상태에 맞춘다(이벤트 없음).
        /// </summary>
        private void UpdateUi()
        {
            if (_uiMenu == null) return;

            UpdateSubBar();

            bool visible = _glControl3.IsUi2dMode;
            _uiMenu.IsVisible = visible;
            _uiHelpWindow.IsVisible = visible && _uiHelpOpen;
            if (!visible) return;

            _uiChkShadow.IsChecked = _shadow != null && _shadow.Enabled;
            _uiChkTrees.IsChecked = _isVisibleTrees;
            _uiChkAxis.IsChecked = _isVisibleWorldAxis;
            _uiChkGrid.IsChecked = _glControl3.IsVisibleGrid;
            _uiChkCloud.IsChecked = _cloudRenderer != null && _cloudRenderer.IsEnabled;

            _uiMoveGroup.SelectedIndex = _moveSpeedIndex;

            if (!_uiSunSlider.IsDragging)   // 드래그 중에는 사용자 입력을 우선
                _uiSunSlider.Value = (float)_sunLight.Elevation;
            if (!_uiShadeSlider.IsDragging && _lightingManager != null)
                _uiShadeSlider.Value = _lightingManager.Lighting.ShadeBrightness * 100f;
        }

        // ── 동작 (단축키와 UI 가 같이 쓴다) ──────────────────────────

        /// <summary>
        /// 핫바 칸을 고르고 그 위에 세부 칸을 펼친다 (숫자 키, UI 모드에서 칸 클릭). 이미 펼친 칸이면 닫는다.
        /// 고르기만 하고 사용은 왼쪽 마우스가 한다.
        /// </summary>
        private void SelectHotbarSlot(int index)
        {
            StopActorDigRepeat();   // 왼쪽 버튼을 누른 채 다른 칸을 고르면 곡괭이질 반복을 멈춘다

            ItemSlot slot = _uiHotbar.GetSlot(index);
            if (slot == null) return;

            if (_subSlot == index)
            {
                CloseSubBar();
                return;
            }

            int group = FindHotbarGroup(slot.ItemId);
            if (group < 0)
            {
                CloseSubBar();
                return;
            }

            _subSlot = index;
            _subGroup = group;
            _subPage = Math.Max(0, GetCurrentSubIndex()) / SlotBar.MAX_SLOTS;
            ShowSubPage();

            if (slot.ItemId == ITEM_BLUEPRINT) SelectBlueprint(_blueprintIndex);
            else _hudGroup.SetText("culled", $"{HOTBAR_GROUPS[group].Name}: {GetItemName(slot.ItemId)} (왼쪽 클릭으로 사용)");
        }

        /// <summary>펼친 세부 칸 하나를 고른다. 그 아이템이 핫바의 칸에 들어가고 세부 칸은 닫힌다.</summary>
        private void PickSubItem(int subIndex)
        {
            if (_subSlot < 0) return;

            int index = _subPage * SlotBar.MAX_SLOTS + subIndex;
            if (index >= GetSubCount()) return;

            int itemId = GetSubItem(index);
            _uiHotbar.GetSlot(_subSlot).SetContent(GetItemContent(itemId));
            CloseSubBar();

            if (itemId == ITEM_BLUEPRINT) SelectBlueprint(index);
            else _hudGroup.SetText("culled", $"{GetItemName(itemId)} (왼쪽 클릭으로 사용)");
        }

        /// <summary>세부 칸의 다음 쪽을 보인다. 마지막 쪽에서는 처음으로 돌아간다. 닫혀 있으면 아무것도 하지 않는다.</summary>
        private void ShowNextSubPage()
        {
            if (_subSlot < 0) return;

            _subPage = (_subPage + 1) % GetSubPageCount();
            ShowSubPage();
        }

        /// <summary>세부 칸을 닫는다.</summary>
        private void CloseSubBar()
        {
            _subSlot = -1;
            if (_uiSubBar == null) return;

            _uiSubBar.IsVisible = false;
            _uiSubCaption.IsVisible = false;
        }

        /// <summary>
        /// 왼쪽 마우스를 눌렀으면 고른 칸의 아이템을 사용하고 true. 폼의 MouseDown 에서 부른다.
        /// 칸 번호가 아니라 칸 안의 ItemId 로 동작을 정하므로 드래그로 칸을 옮겨도 아이콘과 동작이 같이 간다.
        /// 곡괭이는 누르고 있으면 반복하고, 나머지는 한 번 누를 때 한 번 사용한다. 빈 칸이면 아무것도 하지 않는다.
        /// </summary>
        private bool HandleItemMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || _uiHotbar == null) return false;

            ItemSlot slot = _uiHotbar.GetSlot(_uiHotbar.SelectedIndex);
            if (slot == null) return false;

            CloseSubBar();   // 고르지 않고 쓰면 칸에 들어 있던 아이템을 쓴다
            if (slot.ItemId == ITEM_PICKAXE) return HandleActorMouseDown(e);

            int throwIndex = slot.ItemId - ITEM_THROW;
            if (throwIndex >= 0 && throwIndex < THROW_KEYS.Length)
            {
                RequestThrow(THROW_KEYS[throwIndex]);
                return true;
            }
            if (GetPieceKind(slot.ItemId) == null && slot.ItemId != ITEM_BLUEPRINT && slot.ItemId != ITEM_PAD && GetSelectedTreeSpecies() < 0) return false;

            RequestPlaceStructure();
            return true;
        }

        /// <summary>핫바에서 고른 칸이 구조물이면 그 종류, 아니면 null.</summary>
        private PieceKind GetSelectedPieceKind()
        {
            ItemSlot slot = _uiHotbar?.GetSlot(_uiHotbar.SelectedIndex);
            return slot == null ? null : GetPieceKind(slot.ItemId);
        }

        /// <summary>핫바에서 도면 칸을 골랐는가</summary>
        private bool IsBlueprintSelected()
        {
            ItemSlot slot = _uiHotbar?.GetSlot(_uiHotbar.SelectedIndex);
            return slot != null && slot.ItemId == ITEM_BLUEPRINT;
        }

        /// <summary>아이템 번호의 구조물 종류. 구조물이 아니면 null.</summary>
        private static PieceKind GetPieceKind(int itemId)
        {
            int index = itemId - ITEM_STRUCTURE;
            return index >= 0 && index < PieceKind.All.Count ? PieceKind.All[index] : null;
        }

        /// <summary>아이템이 들어 있는 묶음 (HOTBAR_GROUPS 의 번호). 없으면 -1.</summary>
        private static int FindHotbarGroup(int itemId)
        {
            return Array.FindIndex(HOTBAR_GROUPS, group => Array.IndexOf(group.Items, itemId) >= 0);
        }

        /// <summary>구조물의 아이템 번호.</summary>
        private static int GetPieceItem(PieceKind kind)
        {
            for (int i = 0; i < PieceKind.All.Count; i++)
                if (PieceKind.All[i] == kind) return ITEM_STRUCTURE + i;
            return 0;
        }

        /// <summary>아이템을 칸에 그릴 내용 (아이콘 대용 글자, 색, 이름).</summary>
        private static SlotContent GetItemContent(int itemId)
        {
            SlotContent content = new SlotContent { ItemId = itemId, Count = 1, Tooltip = GetItemName(itemId) };
            if (itemId == ITEM_PICKAXE)
            {
                content.IconLabel = "곡";
                content.IconColor = PICKAXE_COLOR;
            }
            else if (itemId == ITEM_BLUEPRINT)
            {
                content.IconLabel = "집";
                content.IconColor = BLUEPRINT_COLOR;
            }
            else if (itemId == ITEM_PAD)
            {
                content.IconLabel = "터";
                content.IconColor = PAD_COLOR;
            }
            else if (itemId >= ITEM_TREE)
            {
                content.IconLabel = TREE_LABELS[itemId - ITEM_TREE];
                content.IconColor = TREE_COLOR;
            }
            else if (itemId >= ITEM_THROW)
            {
                content.IconLabel = THROW_LABELS[itemId - ITEM_THROW];
                content.IconColor = THROW_COLOR;
            }
            else
            {
                content.IconLabel = STRUCTURE_LABELS[itemId - ITEM_STRUCTURE];
                content.IconColor = STRUCTURE_COLORS[itemId - ITEM_STRUCTURE];
            }
            return content;
        }

        /// <summary>아이템 이름 (툴팁, HUD 문구)</summary>
        private static string GetItemName(int itemId)
        {
            if (itemId == ITEM_BLUEPRINT) return "도면";
            if (itemId == ITEM_PAD) return "터 닦기";
            if (itemId >= ITEM_TREE && itemId < ITEM_TREE + TREE_NAMES.Length) return TREE_NAMES[itemId - ITEM_TREE];
            if (itemId >= ITEM_THROW && itemId < ITEM_THROW + THROW_NAMES.Length) return THROW_NAMES[itemId - ITEM_THROW];
            return itemId == ITEM_PICKAXE ? "곡괭이" : GetPieceKind(itemId)?.Name ?? "";
        }

        /// <summary>숫자 키 1~9, 0 을 넘긴다. 세부 칸이 펼쳐져 있고 그 번호가 있으면 세부 칸, 아니면 핫바의 칸을 고른다. 처리했으면 true (Ctrl/Alt/Shift 와 함께 누른 건 무시).</summary>
        private bool HandleHotbarKey(KeyEventArgs e)
        {
            if (_uiHotbar == null) return false;
            if (e.Control || e.Alt || e.Shift) return false;
            if (e.KeyCode == SUBBAR_PAGE_KEY)
            {
                ShowNextSubPage();
                return true;
            }

            int index = e.KeyCode == Keys.D0 ? 9 : (int)e.KeyCode - (int)Keys.D1;   // D1~D9 는 연속된 값, 0 은 열 번째 칸
            if (index < 0 || index >= HOTBAR_SLOT_COUNT) return false;

            if (_subSlot >= 0 && index < _uiSubBar.VisibleCount) _uiSubBar.SelectByKey(index);
            else _uiHotbar.SelectByKey(index);
            return true;
        }

        /// <summary>던지기 요청. key 는 U(공) I(상자) Y(원기둥) T(원뿔). 실제 던지기는 UpdatePhysics 가 처리한다.</summary>
        private void RequestThrow(Keys key)
        {
            _physicsRequest = key;
        }

        /// <summary>던진 물체를 모두 지운다 (O 키와 같은 동작).</summary>
        private void ClearThrown()
        {
            _physicsEngine?.Area.Clear();   // 캐릭터 캡슐도 같이 빠지지만 다음 프레임에 다시 올라간다
            _hudGroup.SetText("culled", "던진 물체 삭제");
        }

        /// <summary>"물체 삭제" 버튼: 확인 대화상자(모달)를 띄우고 "예"일 때만 ClearThrown 을 부른다.</summary>
        private void RequestClearThrown()
        {
            UiRoot ui = _glControl3.Ui;
            if (ui == null) return;

            MessageDialog.Show(ui, "확인", "던진 물체를 모두 삭제할까요?", UiDialogButtons.YesNo, _uiOnClearConfirm);
        }

        /// <summary>그림자 켜기/끄기 (M 키와 같은 동작). 결과를 HUD 에 표시.</summary>
        private void ToggleShadow()
        {
            if (_shadow == null) return;

            _shadow.Enabled = !_shadow.Enabled;
            _hudGroup.SetText("culled", $"그림자 {(_shadow.Enabled ? "ON" : "OFF")}");
        }

        /// <summary>풀 켜기/끄기 (E 키와 같은 동작). 결과를 HUD 에 표시.</summary>
        private void ToggleGrass()
        {
            if (_terrainRenderer == null) return;

            _hudGroup.SetText("culled", $"풀 {(_terrainRenderer.Grass.ToggleEnabled() ? "ON" : "OFF")}");
        }

        /// <summary>나무 렌더링 켜기/끄기 (R 키와 같은 동작). 결과를 HUD 에 표시.</summary>
        private void ToggleTrees()
        {
            _isVisibleTrees = !_isVisibleTrees;
            _hudGroup.SetText("culled", $"나무렌더링 {(_isVisibleTrees ? "ON" : "OFF")}");
        }

        /// <summary>구름 켜기/끄기 (메뉴의 체크박스). 결과를 HUD 에 표시.</summary>
        private void ToggleCloud()
        {
            if (_cloudRenderer == null) return;

            _cloudRenderer.IsEnabled = !_cloudRenderer.IsEnabled;
            _hudGroup.SetText("culled", $"구름 {(_cloudRenderer.IsEnabled ? "ON" : "OFF")}");
        }

        /// <summary>성능 HUD 켜기/끄기 (Q 키와 같은 동작).</summary>
        private void TogglePerfHud()
        {
            _perfHud?.Toggle();
        }

        /// <summary>월드축 켜기/끄기 (? 키와 같은 동작). 결과를 HUD 에 표시.</summary>
        private void ToggleWorldAxis()
        {
            _isVisibleWorldAxis = !_isVisibleWorldAxis;
            _hudGroup.SetText("culled", $"월드축 {(_isVisibleWorldAxis ? "ON" : "OFF")}");
        }

        /// <summary>그리드 켜기/끄기 (G 키와 같은 동작이지만 ini 에는 저장하지 않는다).</summary>
        private void ToggleGrid()
        {
            _glControl3.IsVisibleGrid = !_glControl3.IsVisibleGrid;
            _hudGroup.SetText("culled", $"그리드 {(_glControl3.IsVisibleGrid ? "ON" : "OFF")}");
        }

        /// <summary>카메라 이동 속도를 MOVE_SPEEDS[index] 로 바꾼다 (= 키와 같은 결과).</summary>
        private void SetMoveSpeed(int index)
        {
            if (index < 0 || index >= MOVE_SPEEDS.Length) return;

            _moveSpeedIndex = index;
            Constants.CAMERA_MOVE_DELTA = MOVE_SPEEDS[index];
            _hudGroup.SetText("culled", $"이동속도={Constants.CAMERA_MOVE_DELTA}m/s");
        }

        /// <summary>태양 고도를 target(도)로 맞춘다. SunLight 가 델타 방식이라 차이만큼 움직이고, 한계로 잘리면 다음 프레임 동기화가 바로잡는다.</summary>
        private void SetSunElevation(float target)
        {
            float delta = target - (float)_sunLight.Elevation;
            if (Math.Abs(delta) < 0.001f) return;

            _sunLight.SetDeltaElevation(delta);
            ApplySunToLighting();
            _hudGroup.SetText("culled", $"태양각: 방위각{_sunLight.Azimuth}도, 고도각{_sunLight.Elevation}도");
        }

        /// <summary>그늘 밝기를 percent(%)로 맞춘다. 창을 닫을 때 저장하고 다음에 켤 때 다시 쓴다.</summary>
        private void SetShadeBrightness(float percent)
        {
            if (_lightingManager == null) return;

            _lightingManager.Lighting.ShadeBrightness = percent / 100f;
            _lightingManager.SetDirty();
            _hudGroup.SetText("culled", $"그늘 밝기 {percent:F0}%");
        }

        /// <summary>도움말 창 열기/닫기. 열려 있으면 닫고, 닫혀 있으면 열어서 맨 앞으로 가져온다.</summary>
        private void ToggleHelpWindow()
        {
            if (_uiHelpWindow == null) return;

            if (_uiHelpOpen)
            {
                _uiHelpWindow.Close();      // Closed 이벤트가 _uiHelpOpen 을 끈다
            }
            else
            {
                _uiHelpOpen = true;
                _uiHelpWindow.Show();
            }
        }

        // ── 비공개함수 ───────────────────────────────────────────────

        /// <summary>화면 하단 핫바와 그 위의 세부 칸을 만든다. 칸을 고르면(클릭·숫자 키) SelectHotbarSlot, 세부 칸을 고르면 PickSubItem 이 실행된다.</summary>
        private void InitHotbar(UiRoot ui)
        {
            _uiHotbar = ui.Root.AddSlotBar("hotbar", HOTBAR_SLOT_COUNT);

            // 처음엔 묶음마다 첫 아이템을 넣는다. 사용자가 칸을 옮기면 ItemId 가 같이 이동한다 (툴팁에 칸 번호를 넣지 않는 이유)
            for (int i = 0; i < HOTBAR_GROUPS.Length; i++)
            {
                ItemSlot slot = _uiHotbar.GetSlot(i);
                slot.SetContent(GetItemContent(HOTBAR_GROUPS[i].Items[0]));
                slot.ContentChangedByUser += s => CloseSubBar();   // 칸을 옮기면 펼친 칸과 내용이 어긋난다
            }
            _uiHotbar.SlotActivated += (bar, index) => SelectHotbarSlot(index);

            _uiSubBar = ui.Root.AddSlotBar("subbar", SlotBar.MAX_SLOTS);
            _uiSubBar.Bottom = SlotBar.BOTTOM_MARGIN + SlotBar.SLOT_HEIGHT + SUBBAR_GAP;
            for (int i = 0; i < _uiSubBar.SlotCount; i++)
            {
                _uiSubBar.GetSlot(i).CanDrag = false;
                _uiSubBar.GetSlot(i).CanDrop = false;
            }
            _uiSubBar.SlotActivated += (bar, index) => PickSubItem(index);

            float captionY = 1f - _uiSubBar.Bottom - SlotBar.SLOT_HEIGHT - SUBBAR_CAPTION_H;
            _uiSubCaption = ui.Root.AddText("subCaption", "", 0f, captionY, 1f, SUBBAR_CAPTION_H, SUBBAR_CAPTION_CHARS, UI_CAPTION_FONT);
            _uiSubCaption.HAlign = UiHAlign.Center;
            _uiSubCaption.VAlign = UiVAlign.Middle;

            CloseSubBar();
        }

        /// <summary>세부 칸을 펼친 지 오래되면 닫고, 설명이 화면보다 길면 글자를 줄인다. 매 프레임 부른다.</summary>
        private void UpdateSubBar()
        {
            if (_subSlot < 0) return;

            if (_glControl3.IsUi2dMode) _subOpenTick = Environment.TickCount;   // 마우스로 고르는 동안에는 닫지 않는다
            else if (Environment.TickCount - _subOpenTick > SUBBAR_CLOSE_MS) CloseSubBar();

            float width = _uiSubCaption.MeasureWidth(SUBBAR_CAPTION_H);   // GL 이 필요해서 글자를 정할 때가 아니라 여기서 잰다
            if (width > SUBBAR_CAPTION_MAX_W) _uiSubCaption.FontSize *= SUBBAR_CAPTION_MAX_W / width;
        }

        /// <summary>지금 쪽의 아이템으로 세부 칸을 채워 핫바 칸 위에 보인다.</summary>
        private void ShowSubPage()
        {
            int first = _subPage * SlotBar.MAX_SLOTS;
            int count = Math.Min(GetSubCount() - first, SlotBar.MAX_SLOTS);
            if (count <= 0)     // 저장한 도면이 없다
            {
                CloseSubBar();
                return;
            }

            int pageCount = GetSubPageCount();
            string caption = HOTBAR_GROUPS[_subGroup].Name + (pageCount > 1 ? $" ({_subPage + 1}/{pageCount}, - = 다음 쪽)" : "") + " :";
            for (int i = 0; i < count; i++)
            {
                SlotContent content = GetSubContent(first + i);
                _uiSubBar.GetSlot(i).SetContent(content);
                caption += $"  {(i + 1) % SlotBar.MAX_SLOTS} {content.Tooltip}";
            }

            int current = GetCurrentSubIndex() - first;
            _uiSubBar.VisibleCount = count;
            _uiSubBar.SelectedIndex = current >= 0 && current < count ? current : -1;
            _uiSubBar.CenterX = _uiHotbar.GetSlotCenterX(_subSlot);
            _uiSubBar.IsVisible = true;
            _uiSubCaption.FontSize = UI_CAPTION_FONT;
            _uiSubCaption.SetText(caption.Length > SUBBAR_CAPTION_CHARS ? caption.Substring(0, SUBBAR_CAPTION_CHARS) : caption);
            _uiSubCaption.IsVisible = true;
            _subOpenTick = Environment.TickCount;
        }

        /// <summary>펼친 묶음의 아이템 수. 도면 묶음이면 저장한 도면의 수.</summary>
        private int GetSubCount()
        {
            int[] items = HOTBAR_GROUPS[_subGroup].Items;
            return items[0] == ITEM_BLUEPRINT ? _blueprints?.All.Count ?? 0 : items.Length;
        }

        /// <summary>펼친 묶음의 쪽 수 (1 이상).</summary>
        private int GetSubPageCount()
        {
            return Math.Max(1, (GetSubCount() + SlotBar.MAX_SLOTS - 1) / SlotBar.MAX_SLOTS);
        }

        /// <summary>펼친 묶음에서 index 번째 아이템의 번호.</summary>
        private int GetSubItem(int index)
        {
            int[] items = HOTBAR_GROUPS[_subGroup].Items;
            return items[0] == ITEM_BLUEPRINT ? ITEM_BLUEPRINT : items[index];
        }

        /// <summary>펼친 묶음에서 index 번째 아이템을 세부 칸에 그릴 내용. 도면이면 이름을 줄여 쓴다.</summary>
        private SlotContent GetSubContent(int index)
        {
            SlotContent content = GetItemContent(GetSubItem(index));
            if (content.ItemId == ITEM_BLUEPRINT)
            {
                string name = _blueprints.All[index].Name;
                content.IconLabel = GetBlueprintLabel(name);
                content.Tooltip = name;
            }
            return content;
        }

        /// <summary>도면 이름을 칸에 쓸 만큼 줄인다. "사랑채" -> "사랑채", "안채 ㄱ자" -> "안ㄱ자", "안채 ㄱ자 팔작" -> "안ㄱ팔", "도면 32" -> "도32".</summary>
        private static string GetBlueprintLabel(string name)
        {
            string[] words = name.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            string label = words.Length == 0 ? "집"
                : words.Length == 1 ? words[0]
                : words.Length == 2 ? words[0].Substring(0, 1) + words[1]
                : words[0].Substring(0, 1) + words[1].Substring(0, 1) + words[2].Substring(0, 1);
            return label.Length > BLUEPRINT_LABEL_CHARS ? label.Substring(0, BLUEPRINT_LABEL_CHARS) : label;
        }

        /// <summary>펼친 핫바 칸에 들어 있는 아이템이 묶음의 몇 번째인가. 없으면 -1.</summary>
        private int GetCurrentSubIndex()
        {
            int itemId = _uiHotbar.GetSlot(_subSlot).ItemId;
            return itemId == ITEM_BLUEPRINT ? _blueprintIndex : Array.IndexOf(HOTBAR_GROUPS[_subGroup].Items, itemId);
        }

        /// <summary>도움말 창(끌어서 이동, 닫기 버튼)을 만든다. 처음엔 숨김. 본문은 글자 몇 줄.</summary>
        private void InitHelpWindow(UiRoot ui)
        {
            _uiHelpWindow = ui.Root.AddWindow("uiHelp",
                new Rect(UI_HELP_X, UI_HELP_Y, UI_HELP_W, UI_HELP_H), "도움말");
            _uiHelpWindow.IsVisible = false;
            _uiHelpWindow.Closed += w => _uiHelpOpen = false;   // 창의 X 로 닫아도 상태를 맞춘다

            string[] lines =
            {
                "WASD / QE : 카메라 이동",
                "오른쪽 버튼 드래그 : 카메라 회전",
                "마우스 휠 : 줌  Ctrl+휠 : 구조물 회전, 나무와 터의 크기",
                "Shift+클릭 : 붙지 않고 놓기, 기단 쌓기",
                "터 닦기 Shift+클릭 : 땅 되돌리기  Ctrl+Shift+휠 : 터 회전",
                "도면 Shift+클릭 : 터를 닦고 놓기",
                "가운데 단추, Enter : 앞에 있는 문 여닫기",
                "Delete : 겨눈 구조물이나 나무 지우기 (떼면 지움)",
                "1~9, 0 : 핫바 칸 펼치기  왼쪽 클릭 : 사용",
                "펼친 뒤 숫자 : 세부 칸에서 고르기",
                "0 : 도면 펼치기  - : 도면의 다음 쪽",
                BLUEPRINT_SAVE_KEY_NAME + " : 겨눈 집을 도면으로 저장",
                "Shift + Delete : 겨눈 건물을 낱개로 풀기",
                "Shift + V : 마을 만들기  Ctrl + V : 지우기  Ctrl + Shift + V : 마을의 성격",
                "Shift + N : 월드 곳곳에 마을 놓기, 멈추기  Ctrl + N : 모두 지우기",
                "Space : 점프  = : 이동 속도 변경",
                "M 그림자  Ctrl+M 구조물 그림자  R 나무  E 풀  Q 성능",
                "Tab : UI 모드 켜기/끄기",
            };

            float rowH = 1f / (lines.Length + 1);
            for (int i = 0; i < lines.Length; i++)
            {
                TextControl line = _uiHelpWindow.Content.AddText("line" + i, lines[i],
                    UI_HELP_PAD, rowH * (i + 0.5f), 1f - 2f * UI_HELP_PAD, rowH,
                    64, UI_CAPTION_FONT);
                line.VAlign = UiVAlign.Middle;
            }
        }

        /// <summary>열(0=왼쪽, 1=오른쪽)의 다음 줄 영역(패널 기준 0~1)을 돌려주고 줄 번호를 올린다.</summary>
        private Rect NextRowRect(int column)
        {
            int row = column == 0 ? _uiRowLeft++ : _uiRowRight++;
            if (row >= UI_MENU_ROWS)
                Console.WriteLine($"[UI] 메뉴 줄 수({UI_MENU_ROWS})를 넘었습니다: 열 {column}, 줄 {row}");

            float inner = 1f - 2f * UI_MENU_PAD;
            float colW = (inner - UI_MENU_COL_GAP) * 0.5f;
            float h = (inner - (UI_MENU_ROWS - 1) * UI_MENU_GAP) / UI_MENU_ROWS;
            float x = UI_MENU_PAD + column * (colW + UI_MENU_COL_GAP);
            float y = UI_MENU_PAD + row * (h + UI_MENU_GAP);

            return new Rect(x, y, colW, h);
        }

        /// <summary>열(기본 0=왼쪽)의 다음 줄에 버튼 하나를 만들고 Click 에 onClick 을 연결한다. tooltip 이 있으면 툴팁으로 단다.</summary>
        private UiButton AddMenuButton(string key, string text, Action onClick, string tooltip = null, int column = 0)
        {
            if (_uiMenu == null) return null;

            UiButton btn = _uiMenu.AddButton(key, NextRowRect(column), text);
            btn.TooltipText = tooltip;

            if (onClick != null)
                btn.Click += b => onClick();   // 초기화 때 한 번만 만들어지는 델리게이트

            return btn;
        }

        /// <summary>열(기본 0=왼쪽)의 다음 줄에 체크박스 하나를 만들고 Changed 에 onToggle 을 연결한다. 시작 상태는 UpdateUi 가 맞춘다.</summary>
        private UiCheckBox AddMenuCheck(string key, string text, Action onToggle, string tooltip = null, int column = 0)
        {
            if (_uiMenu == null) return null;

            UiCheckBox chk = _uiMenu.AddCheckBox(key, NextRowRect(column), text);
            chk.TooltipText = tooltip;

            if (onToggle != null)
                chk.Changed += c => onToggle();   // 사용자 조작일 때만 불린다

            return chk;
        }

        /// <summary>오른쪽 열 다음 줄에 설명 글자(세로 가운데 정렬)를 만든다.</summary>
        private TextControl AddMenuCaption(string key, string text)
        {
            if (_uiMenu == null) return null;

            Rect r = NextRowRect(1);
            TextControl caption = _uiMenu.AddText(key, text, r.X, r.Y, r.W, r.H, 32, UI_CAPTION_FONT);
            caption.VAlign = UiVAlign.Middle;
            return caption;
        }
    }
}