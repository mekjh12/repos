using Common;
using GlWindow;
using KoreaVillage;
using Landscape;
using Light;
using Lights;
using OpenGL;
using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Structures;
using UiText2;
using ZetaExt;
using UiButton = UiText2.Button;           // System.Windows.Forms.Button 과 구분
using UiPanel = UiText2.Panel;             // System.Windows.Forms.Panel 과 구분
using UiCheckBox = UiText2.CheckBox;       // System.Windows.Forms.CheckBox 와 구분
using UiRadioButton = UiText2.RadioButton; // System.Windows.Forms.RadioButton 과 구분

namespace csgl3d
{
    /// <summary>
    /// FormTerrain2 의 새 UI(UiText2) 테스트 메뉴. Tab(UI 모드)에서만 보인다.
    /// 첫째 열: 도움말, 마을·논밭·다리 만들기와 지우기, 던진 물체 지우기, 마을 가축, 말과 여인 버튼, 옷 체크박스, 끝내기 버튼(Esc 와 같은 종료 확인 창).
    /// 둘째 열: 그림자, 그리드, 나무, 들풀, 구름, 강, 성능, 개발자 키, 시간 흐름, 광원, 카메라 같은 체크박스.
    /// 셋째 열: 이동 속도 라디오 4개(한 줄에 둘) + 절기, 시각, 태양 고도, 태양 방향, 그늘 밝기, 공기의 흐림, 풀 밀도 슬라이더.
    /// 단축키(FormTerrain2.Keys.cs)와 UI 가 같은 동작 함수를 부르고, 매 프레임 게임 상태를 읽어 체크/선택/슬라이더를 맞춘다
    /// (코드에서 값을 대입하면 UI 이벤트가 발생하지 않으므로 키로 바꿔도 UI 가 따라온다).
    /// 버튼·체크박스에는 툴팁이 있고, 지우는 버튼은 확인 대화상자(모달)를 거친다.
    /// 화면 하단 핫바(SlotBar): 1 도구, 2 바닥과 다리, 3 기둥, 벽, 문, 4 궁궐, 5 지붕, 6 바위, 7 담장과 대문, 8 마당과 마을, 9 나무, 0 도면 (HOTBAR_GROUPS).
    /// 처음에는 고른 칸이 없다. 고른 뒤 Esc 를 누르면 다시 고른 것이 없게 된다 (HandleEscape). 왼쪽 클릭이 하는 일은 FormTerrain2.Interact.cs 에 있다.
    /// 숫자 키로 칸을 고르면 그 위에 묶음의 아이템이 그림과 이름으로 모두 펼쳐진다. 칸에 적힌 숫자나 영문자를 누르면 그 아이템이 핫바의 칸에 들어간다 (SUB_KEYS).
    /// W A S D 는 걷기에 쓰므로 세부 칸에 쓰지 않는다. 세부 칸 수보다 큰 숫자는 다른 핫바 칸을 고른다.
    /// 그림은 Res/UI/Icons 의 PNG 이다 (GetIconName). 그림이 없는 아이템은 색과 짧은 글자로 나온다.
    /// 세부 칸은 고르거나, 왼쪽 클릭으로 사용하거나, 잠시(SUBBAR_CLOSE_MS) 지나면 닫힌다. 닫혀도 칸에 든 아이템은 그대로 쓸 수 있다.
    /// UI 모드(Tab)에서 칸을 끌어 다른 칸에 놓으면 아이템이 이동(빈 칸)하거나 맞바뀐다(차 있는 칸).
    /// 결과 문구는 기존처럼 HUD 의 "culled" 줄에 표시한다.
    /// </summary>
    public partial class FormTerrain2
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const float UI_MENU_X = 0.05f;       // 메뉴 패널 왼쪽 위치 (화면 비율)
        private const float UI_MENU_Y = 0.015f;      // 메뉴 패널 위쪽 위치 (화면 비율)
        private const float UI_MENU_W = 0.90f;       // 메뉴 패널 너비 (화면 비율)
        private const float UI_MENU_H = 0.885f;      // 메뉴 패널 높이 (화면 비율). 아래의 핫바는 가리지 않는다
        private const float UI_MENU_PAD = 0.02f;     // 패널 안쪽 여백 (패널 대비 비율)
        private const float UI_MENU_GAP = 0.008f;    // 줄 사이 간격 (패널 대비 비율)
        private const float UI_MENU_COL_GAP = 0.03f; // 열 사이 간격 (패널 대비 비율)
        private const int UI_MENU_COLUMNS = 3;       // 열의 수 (버튼과 옷, 체크박스, 조절)
        private const int UI_MENU_ROWS = 21;         // 한 열의 줄 수. 줄이 적을수록 줄이 높아지고 글씨가 커진다
        private const float UI_CAPTION_FONT = 20f;   // 설명 글자 FontSize (= 0.6 / LINE_HEIGHT(0.03), 줄 높이의 60%)
        private const float SUN_ELEVATION_MIN = -20f;    // 태양 고도 슬라이더 최소(도). 0 보다 낮으면 밤
        private const float SUN_ELEVATION_NIGHT = -29f;  // 시계로 옮길 때 가장 낮은 태양 고도(도). 방향키의 한계와 같다. 더 낮아도 똑같은 밤이다
        private const float HOUR_STEP = 0.25f;       // 시각 슬라이더 한 칸 (시간)
        private const float SUN_ELEVATION_MAX = 90f; // 태양 고도 슬라이더 최대(도)
        private const float SUN_AZIMUTH_MAX = 360f;  // 태양 방향 슬라이더 최대(도)
        private const float SHADE_MIN = 50f;         // 그늘 밝기 슬라이더 최소(%)
        private const float SHADE_MAX = 300f;        // 그늘 밝기 슬라이더 최대(%)
        private const float SHADE_STEP = 10f;        // 그늘 밝기 슬라이더 한 칸(%)
        private const float AIR_MAX = 400f;          // 공기의 흐림 슬라이더 최대(%). 최소는 0 (공기 원근 끔)
        private const float AIR_STEP = 10f;          // 공기의 흐림 슬라이더 한 칸(%)
        private const int MOVE_RADIO_COLUMNS = 2;    // 이동 속도 라디오를 한 줄에 놓는 수
        private const float PLANT_DENSITY_MIN = 10f; // 풀 밀도 슬라이더 최소(%). 아예 끄는 것은 들풀 체크박스이다
        private const float PLANT_DENSITY_STEP = 5f; // 풀 밀도 슬라이더 한 칸(%)
        private const int HOTBAR_SLOT_COUNT = 10;    // 핫바 슬롯 개수 (숫자 키 1~9, 0)
        private const Keys SUBBAR_PAGE_KEY = Keys.OemMinus;   // 세부 칸의 다음 쪽을 보는 키 (숫자 0 의 오른쪽). 아이템이 SUB_KEYS 보다 많을 때만 쪽이 나뉜다
        private const int SUBBAR_CLOSE_MS = 12000;   // 세부 칸을 펼친 뒤 저절로 닫히기까지의 시간 (ms). UI 모드에서는 닫히지 않는다
        private const float SUBBAR_GAP = 0.012f;     // 핫바와 세부 칸 사이의 간격 (화면 높이 대비)
        private const int BLUEPRINT_LABEL_CHARS = 3;     // 도면의 세부 칸에 쓰는 최대 글자 수
        private const int ITEM_PICKAXE = 1;         // 아이템 번호: 곡괭이 (칸을 옮겨도 따라간다)
        private const int ITEM_STRUCTURE = 2;       // 아이템 번호: 첫 구조물. 그 뒤로 PieceKind.All 의 순서대로 이어진다
        // 부재가 늘어도 겹치지 않게 200 부터 쓴다
        private const int ITEM_BLUEPRINT = 200;     // 아이템 번호: 도면 (고른 도면은 FormTerrain2.Blueprint.cs 가 기억한다)
        private const int ITEM_PAD = 201;           // 아이템 번호: 터 닦기 (FormTerrain2.Pad.cs)
        private const int ITEM_PADDY = 202;         // 아이템 번호: 논 놓기 (FormTerrain2.Farm.cs)
        private const int ITEM_FIELD = 203;         // 아이템 번호: 밭 놓기
        private const int ITEM_CRAG = 204;          // 아이템 번호: 첫 절벽. CragKind 의 순서대로 이어진다 (FormTerrain2.Cliff.cs)
        private const int ITEM_BRIDGE = 207;        // 아이템 번호: 첫 다리. BridgeKind 의 순서대로 이어진다 (FormTerrain2.Bridge.cs)
        private const int ITEM_PALACE_ROOF = 209;   // 아이템 번호: 궁 지붕 얹기 (FormTerrain2.PalaceRoof.cs)
        private const int ITEM_THROW = 210;         // 아이템 번호: 첫 던지는 물체. THROW_KEYS 의 순서대로 이어진다
        private const int ITEM_PALACE_YARD = 214;   // 아이템 번호: 첫 두르기. PalaceYardForm 의 순서대로 이어진다 (FormTerrain2.PalaceYard.cs)
        private const int ITEM_PALACE = 218;        // 아이템 번호: 궁 한 번에 짓기 (FormTerrain2.Palace.cs)
        private const int ITEM_RAMPART = 219;       // 아이템 번호: 성벽 쌓기 (FormTerrain2.Rampart.cs)
        private const int ITEM_PALACE_INTERIOR = 220;    // 아이템 번호: 전각 안 꾸미기 (FormTerrain2.PalaceInterior.cs)
        private const int ITEM_BOAT = 221;          // 아이템 번호: 나룻배 놓기 (FormTerrain2.Boat.cs)
        private const int ITEM_LANDING = 222;       // 아이템 번호: 나루터 놓기 (FormTerrain2.Bridge.cs)
        private const int ITEM_ROAD_MORE = 196;     // 아이템 번호: 대로, 고샅, 둑길 (RoadKind.Great 부터)
        private const int ITEM_ROAD = 223;          // 아이템 번호: 첫 길. RoadKind 의 순서대로 이어진다 (FormTerrain2.Road.cs)
        private const int ITEM_ROAD_ERASE = 227;    // 아이템 번호: 길 지우기 (FormTerrain2.Road.cs)
        private const int ITEM_ROAD_CHANGE = 228;   // 아이템 번호: 길 바꾸기 (FormTerrain2.Road.cs)
        private const int ITEM_ROAD_LINK = 229;     // 아이템 번호: 길 잇기 (FormTerrain2.RoadLink.cs)
        private const int ITEM_TREE = 230;          // 아이템 번호: 첫 나무. ITEM_TREE + 데이터 수종 번호
        private static readonly Keys[] SUB_KEYS =   // 세부 칸마다 누르는 키. 걷는 키(W A S D)는 뺀다
        {
            Keys.D1, Keys.D2, Keys.D3, Keys.D4, Keys.D5, Keys.D6, Keys.D7, Keys.D8, Keys.D9, Keys.D0,
            Keys.Q, Keys.E, Keys.R, Keys.T, Keys.Y, Keys.U, Keys.I, Keys.O, Keys.P, Keys.F,
            Keys.G, Keys.H, Keys.J, Keys.K, Keys.L, Keys.Z, Keys.X, Keys.C, Keys.V, Keys.B,
            Keys.N, Keys.M
        };
        private const string TREE_GROUP = "나무";   // 나무를 묶은 핫바 칸의 이름
        private static readonly Vertex4f TREE_COLOR = new Vertex4f(0.24f, 0.42f, 0.20f, 1f);            // 나무의 아이콘 색
        private static readonly Keys[] THROW_KEYS = { Keys.U, Keys.I, Keys.Y, Keys.T };                 // 던지는 물체 → 요청 번호 (_physicsRequest)
        private static readonly string[] THROW_NAMES = { "공 던지기", "상자 던지기", "원기둥 던지기", "원뿔 던지기" };   // THROW_KEYS 의 순서 → 이름
        private static readonly string[] THROW_LABELS = { "공", "상", "원", "뿔" };                      // THROW_KEYS 의 순서 → 아이콘 대용 글자
        private static readonly Vertex4f PICKAXE_COLOR = new Vertex4f(0.55f, 0.38f, 0.20f, 1f);         // 곡괭이의 아이콘 색
        private static readonly Vertex4f PAD_COLOR = new Vertex4f(0.66f, 0.50f, 0.30f, 1f);             // 터 닦기의 아이콘 색
        private static readonly Vertex4f PADDY_COLOR = new Vertex4f(0.72f, 0.60f, 0.22f, 1f);           // 논의 아이콘 색
        private static readonly Vertex4f FIELD_COLOR = new Vertex4f(0.42f, 0.29f, 0.18f, 1f);           // 밭의 아이콘 색
        private static readonly string[] CRAG_LABELS = { "절", "봉", "주" };                            // CragKind 의 순서 → 아이콘 대용 글자
        private static readonly Vertex4f CRAG_COLOR = new Vertex4f(0.40f, 0.42f, 0.44f, 1f);            // 절벽의 아이콘 색
        private static readonly string[] BRIDGE_LABELS = { "징", "섶" };                                // BridgeKind 의 순서 → 아이콘 대용 글자
        private static readonly Vertex4f BRIDGE_COLOR = new Vertex4f(0.40f, 0.50f, 0.56f, 1f);          // 다리의 아이콘 색
        private static readonly string[] YARD_LABELS = { "랑", "둘", "궐", "궁" };      // PalaceYardForm 의 순서 → 아이콘 대용 글자
        private static readonly Vertex4f PALACE_ROOF_COLOR = new Vertex4f(0.16f, 0.24f, 0.34f, 1f);     // 궁 지붕의 아이콘 색
        private static readonly Vertex4f THRONE_COLOR = new Vertex4f(0.64f, 0.42f, 0.14f, 1f);          // 전각 안 꾸미기의 아이콘 색
        private static readonly Vertex4f RAMPART_COLOR = new Vertex4f(0.50f, 0.47f, 0.43f, 1f);         // 성벽의 아이콘 색
        private static readonly Vertex4f THROW_COLOR = new Vertex4f(0.36f, 0.42f, 0.30f, 1f);           // 던지는 물체의 아이콘 색
        private static readonly Vertex4f BLUEPRINT_COLOR = new Vertex4f(0.25f, 0.45f, 0.62f, 1f);       // 도면의 아이콘 색
        private static readonly string[] STRUCTURE_LABELS = { "단", "둥", "벽", "창", "마", "와", "담", "문", "팔", "모", "사", "난", "홍", "초", "끝", "꺾", "흙", "봉", "방", "널", "토", "싸", "립",
            "독", "우", "평", "장", "짚", "굴", "승", "솟", "탑", "계",
            "둥", "각", "넓", "선", "큰", "럭", "돌",
            "딤", "상", "각",
            "궁", "위", "포", "귀", "익", "전", "살", "합", "교", "판",
            "처", "처", "처", "귀", "속", "속", "속", "귀", "귀", "귀", "용", "취", "절", "합", "합", "합", "합", "합", "합", "박", "박", "박", "박", "안",
            "월", "석", "석", "어", "품",
            "담", "귀", "회", "회", "회",
            "육", "홍", "큰", "여", "등", "땅",
            "반", "보", "단", "계", "좌", "닫",
            "루", "말", "계", "이", "서", "대", "등", "돌" };   // PieceKind.All 의 순서 → 아이콘 대용 글자
        private static readonly Vertex4f[] STRUCTURE_COLORS = new[]   // PieceKind.All 의 순서 → 아이콘 색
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
            new Vertex4f(0.52f, 0.52f, 0.49f, 1f),   // 둥근 바위
            new Vertex4f(0.56f, 0.55f, 0.52f, 1f),   // 모난 바위
            new Vertex4f(0.48f, 0.49f, 0.45f, 1f),   // 넓적 바위
            new Vertex4f(0.60f, 0.58f, 0.54f, 1f),   // 선바위
            new Vertex4f(0.45f, 0.45f, 0.43f, 1f),   // 큰 바위
            new Vertex4f(0.54f, 0.53f, 0.48f, 1f),   // 너럭바위
            new Vertex4f(0.50f, 0.47f, 0.42f, 1f),   // 돌무더기
            new Vertex4f(0.56f, 0.56f, 0.54f, 1f),   // 디딤돌 (낱개로 놓지 않는다. 다리는 ITEM_BRIDGE)
            new Vertex4f(0.52f, 0.46f, 0.34f, 1f),   // 섶다리 상판
            new Vertex4f(0.50f, 0.40f, 0.28f, 1f),   // 섶다리 다리
            new Vertex4f(0.62f, 0.18f, 0.12f, 1f),   // 궁기둥
            new Vertex4f(0.70f, 0.24f, 0.16f, 1f),   // 궁기둥 위토막
            new Vertex4f(0.14f, 0.46f, 0.40f, 1f),   // 다포 띠
            new Vertex4f(0.12f, 0.36f, 0.52f, 1f),   // 다포 귀
            new Vertex4f(0.24f, 0.52f, 0.36f, 1f),   // 익공 띠
            new Vertex4f(0.74f, 0.66f, 0.56f, 1f),   // 궁벽
            new Vertex4f(0.66f, 0.46f, 0.30f, 1f),   // 궁창호
            new Vertex4f(0.56f, 0.22f, 0.14f, 1f),   // 사분합문
            new Vertex4f(0.70f, 0.52f, 0.34f, 1f),   // 교창
            new Vertex4f(0.50f, 0.12f, 0.10f, 1f),   // 궁판문
        }.Concat(Enumerable.Repeat(PALACE_ROOF_COLOR, 24)).Concat(new[]
        {
            new Vertex4f(0.66f, 0.65f, 0.61f, 1f),   // 월대
            new Vertex4f(0.54f, 0.52f, 0.46f, 1f),   // 박석 마당
            new Vertex4f(0.72f, 0.71f, 0.66f, 1f),   // 돌난간
            new Vertex4f(0.60f, 0.56f, 0.50f, 1f),   // 어계
            new Vertex4f(0.50f, 0.52f, 0.50f, 1f),   // 품계석
            new Vertex4f(0.64f, 0.54f, 0.44f, 1f),   // 궁담
            new Vertex4f(0.56f, 0.48f, 0.42f, 1f),   // 궁담 기둥
            PALACE_ROOF_COLOR, PALACE_ROOF_COLOR, PALACE_ROOF_COLOR,   // 회첨 (낱개로 놓지 않는다. 회랑은 ITEM_PALACE_YARD)
            new Vertex4f(0.52f, 0.50f, 0.46f, 1f),   // 육축
            new Vertex4f(0.58f, 0.54f, 0.48f, 1f),   // 홍예
            new Vertex4f(0.64f, 0.58f, 0.50f, 1f),   // 큰 홍예
            new Vertex4f(0.48f, 0.48f, 0.47f, 1f),   // 여장
            new Vertex4f(0.56f, 0.56f, 0.54f, 1f),   // 등성계단
            new Vertex4f(0.55f, 0.48f, 0.36f, 1f),   // 다진 마당 (낱개로 놓지 않는다)
            THRONE_COLOR, THRONE_COLOR, THRONE_COLOR, THRONE_COLOR, THRONE_COLOR, THRONE_COLOR,     // 전각의 속 (낱개로 놓지 않는다. ITEM_PALACE_INTERIOR)
            new Vertex4f(0.52f, 0.42f, 0.28f, 1f),   // 나루터 판 (낱개로 놓지 않는다. 나루터는 ITEM_LANDING)
            new Vertex4f(0.46f, 0.36f, 0.24f, 1f),   // 나루터 말뚝
            new Vertex4f(0.54f, 0.53f, 0.50f, 1f),   // 산길 돌계단 (낱개로 놓지 않는다. 산길이 가파르면 저절로 놓인다)
            new Vertex4f(0.66f, 0.24f, 0.16f, 1f),   // 이정표 장승
            new Vertex4f(0.58f, 0.42f, 0.28f, 1f),   // 서낭당
            new Vertex4f(0.30f, 0.44f, 0.66f, 1f),   // 서낭대
            new Vertex4f(0.80f, 0.62f, 0.30f, 1f),   // 주등
            new Vertex4f(0.48f, 0.47f, 0.43f, 1f),   // 돌담
        }).ToArray();   // 궁 지붕의 조각과 안기둥 (낱개로 놓지 않는다. 지붕은 ITEM_PALACE_ROOF)
        private static readonly Vertex4f BOAT_COLOR = new Vertex4f(0.55f, 0.38f, 0.22f, 1f);            // 나룻배의 아이콘 색
        private static readonly HotbarGroup[] HOTBAR_GROUPS =   // 핫바의 칸마다 펼쳐지는 세부 칸. 처음에는 이 순서대로 1 ~ 9, 0 에 놓인다. 쓸 때는 _hotbarGroups 를 읽는다
        {
            new HotbarGroup("도구", ITEM_PICKAXE, ITEM_PAD, ITEM_THROW, ITEM_THROW + 1, ITEM_THROW + 2, ITEM_THROW + 3, ITEM_PADDY, ITEM_FIELD),
            new HotbarGroup("바닥과 다리", GetPieceItem(KoreaPieces.Platform), GetPieceItem(KoreaPieces.EarthPlatform), GetPieceItem(KoreaPieces.WoodDeck), GetPieceItem(KoreaPieces.Railing),
                GetPieceItem(KoreaPieces.StoneStairs), ITEM_BRIDGE, ITEM_BRIDGE + 1, ITEM_LANDING, ITEM_BOAT,
                GetRoadItem(RoadKind.Great), GetRoadItem(RoadKind.Highway), GetRoadItem(RoadKind.Village), GetRoadItem(RoadKind.Alley), GetRoadItem(RoadKind.Ridge),
                GetRoadItem(RoadKind.Trail), GetRoadItem(RoadKind.Stone), ITEM_ROAD_LINK, ITEM_ROAD_CHANGE, ITEM_ROAD_ERASE),
            new HotbarGroup("기둥, 벽, 문", KoreaPieces.Column, KoreaPieces.PlasterWall, KoreaPieces.MudWall, KoreaPieces.MudWindow,
                KoreaPieces.PaperDoor, KoreaPieces.MudDoor, KoreaPieces.PlankDoor),
            new HotbarGroup("궁궐", GetPieceItem(KoreaPieces.PalaceColumn), GetPieceItem(KoreaPieces.PalaceColumnTop), GetPieceItem(KoreaPieces.BracketStrip), GetPieceItem(KoreaPieces.BracketHead),
                GetPieceItem(KoreaPieces.IkgongStrip), GetPieceItem(KoreaPieces.PalaceWall), GetPieceItem(KoreaPieces.PalaceLattice), GetPieceItem(KoreaPieces.PalaceDoor),
                GetPieceItem(KoreaPieces.PalaceTransom), GetPieceItem(KoreaPieces.PalaceGate), GetPieceItem(PalaceTerracePieces.Terrace), GetPieceItem(PalaceTerracePieces.RoyalStairs),
                GetPieceItem(PalaceTerracePieces.StoneRail), GetPieceItem(PalaceTerracePieces.RoughPaving), GetPieceItem(PalaceTerracePieces.RankStone),
                ITEM_PALACE_YARD, ITEM_PALACE_YARD + 1, ITEM_PALACE_YARD + 2, ITEM_PALACE_YARD + 3, ITEM_PALACE, ITEM_PALACE_INTERIOR, ITEM_RAMPART,
                GetPieceItem(PalaceYardPieces.Fence), GetPieceItem(PalaceYardPieces.FencePost),
                GetPieceItem(PalaceFortPieces.Base), GetPieceItem(PalaceFortPieces.Arch), GetPieceItem(PalaceFortPieces.GreatArch), GetPieceItem(PalaceFortPieces.Parapet), GetPieceItem(PalaceFortPieces.Stairs)),
            new HotbarGroup("지붕", GetPieceItem(KoreaPieces.TileRoof), GetPieceItem(KoreaPieces.HipRoof), GetPieceItem(KoreaPieces.CornerRoof), GetPieceItem(KoreaPieces.PavilionRoof),
                GetPieceItem(KoreaPieces.ThatchRoof), GetPieceItem(KoreaPieces.ThatchEnd), GetPieceItem(KoreaPieces.ThatchCorner), ITEM_PALACE_ROOF),
            new HotbarGroup("바위와 절벽", GetPieceItem(RockKinds.RoundRock), GetPieceItem(RockKinds.EdgedRock), GetPieceItem(RockKinds.FlatRock), GetPieceItem(RockKinds.WideRock),
                GetPieceItem(RockKinds.StandingRock), GetPieceItem(RockKinds.GreatRock), GetPieceItem(RockKinds.Rubble), ITEM_CRAG, ITEM_CRAG + 1, ITEM_CRAG + 2),
            new HotbarGroup("담장과 대문", KoreaPieces.YardWall, KoreaPieces.Gate, KoreaPieces.BrushFence, KoreaPieces.BrushGate, KoreaPieces.FieldWall, KoreaPieces.RedGate),
            new HotbarGroup("마당과 마을", KoreaPieces.JarStand, KoreaPieces.Well, KoreaPieces.LowTable, KoreaPieces.Firewood, KoreaPieces.Haystack, KoreaPieces.Chimney,
                KoreaPieces.Guardians, KoreaPieces.SpiritPole, KoreaPieces.StoneTower, KoreaPieces.MilePost, KoreaPieces.SpiritShrine, KoreaPieces.SpiritFlag, KoreaPieces.InnLantern),
            new HotbarGroup(TREE_GROUP, new int[0]),    // 테마의 나무로 채운다 (CreateHotbarGroups)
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
        private readonly int[] _uiRows = new int[UI_MENU_COLUMNS]; // 열마다 다음 줄 번호 (InitUi 중에만 사용)
        private UiCheckBox _uiChkShadow;             // 그림자 체크박스
        private UiCheckBox _uiChkAntiAlias;          // 계단 줄이기 체크박스
        private UiCheckBox _uiChkGamma;              // 감마 변환 체크박스
        private UiCheckBox _uiChkTrees;              // 나무 체크박스
        private UiCheckBox _uiChkPlants;             // 들풀 체크박스
        private UiCheckBox _uiChkPerf;               // 성능 표시 체크박스
        private UiCheckBox _uiChkDevKeys;            // 개발자 키 체크박스
        private UiCheckBox _uiChkGrid;               // 그리드 체크박스
        private UiCheckBox _uiChkSunShade;           // 산과 구름 그림자 체크박스
        private UiCheckBox _uiChkAmbientShade;       // 구석의 그늘 체크박스
        private UiCheckBox _uiChkCloud;              // 구름 체크박스
        private UiCheckBox _uiChkSmoke;              // 연기 체크박스
        private UiCheckBox _uiChkLivestock;          // 마을 가축 체크박스
        private UiCheckBox _uiChkRiver;              // 강 체크박스
        private UiCheckBox _uiChkReflection;         // 풍경 비침 체크박스
        private UiCheckBox _uiChkOldRoads;           // 원래 길을 옛길로 체크박스
        private UiCheckBox _uiChkRoadside;           // 길가 꾸미기 체크박스
        private UiCheckBox _uiChkCameraBlock;        // 벽에 막히는 카메라 체크박스
        private UiCheckBox _uiChkCameraTurn;         // 뒤따라 도는 카메라 체크박스
        private UiCheckBox _uiChkThickFog;           // 온통 안개 체크박스
        private UiCheckBox _uiChkTimeFlow;           // 시간 흐름 체크박스
        private UiCheckBox _uiChkLantern;            // 초롱 들기 체크박스
        private UiCheckBox _uiChkTestLights;         // 시험 광원 체크박스
        private UiCheckBox _uiChkLightShadow;        // 광원 그림자 체크박스
        private UiButton _uiBtnDayLength;            // 하루의 길이를 바꾸는 단추
        private RadioGroup _uiMoveGroup;             // 이동 속도 라디오 그룹 (번호 = MOVE_SPEEDS 번호)
        private TextControl _uiTermCaption;          // 절기의 이름을 적는 줄
        private Slider _uiTermSlider;                // 절기 슬라이더
        private TextControl _uiHourCaption;          // 시각을 적는 줄
        private Slider _uiHourSlider;                // 시각 슬라이더
        private int _shownTerm = -1;                 // 설명 글자에 적은 절기 (-1 = 아직 적지 않음)
        private int _shownCaptionMinute = -1;        // 설명 글자에 적은 분 (-1 = 아직 적지 않음)
        private Slider _uiSunSlider;                 // 태양 고도 슬라이더
        private Slider _uiSunAzimuthSlider;          // 태양 방향 슬라이더
        private Slider _uiShadeSlider;               // 그늘 밝기 슬라이더
        private Slider _uiAirSlider;                 // 공기의 흐림 슬라이더
        private Slider _uiPlantSlider;               // 풀 밀도 슬라이더
        private Slider _uiMouseSlider;               // 마우스 감도 슬라이더
        private Slider _uiFogSlider;                 // 안개 슬라이더
        private HotbarGroup[] _hotbarGroups;         // 핫바의 묶음. HOTBAR_GROUPS 의 나무 칸을 테마의 나무로 채운 것
        private SlotBar _uiHotbar;                   // 화면 하단 핫바 (UI 모드와 상관없이 항상 보인다. null = 아직 만들지 않음)
        private SlotGrid _uiSubBar;                  // 핫바 위에 펼쳐지는 세부 칸
        private IconSet _icons;                      // 아이템의 그림 (Res/UI/Icons)
        private int _subSlot = -1;                   // 세부 칸을 펼친 핫바 칸 (-1 = 닫힘)
        private int _subGroup;                       // 펼친 묶음 (_hotbarGroups 의 번호)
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

            // 배경 알파 > 0 이라 패널 위의 클릭은 게임으로 새지 않는다
            _uiMenu = ui.Root.AddPanel("uiMenu",
                new Rect(UI_MENU_X, UI_MENU_Y, UI_MENU_W, UI_MENU_H),
                new Vertex4f(0f, 0f, 0f, 0.35f));
            _uiMenu.IsVisible = false;   // UI 모드에서만 보인다 (UpdateUi)
            Array.Clear(_uiRows, 0, _uiRows.Length);

            // ── 첫째 열: 버튼 ──
            AddMenuButton("btnHelp", "도움말", ShowNextHelp, "조작 방법을 보여 줍니다 (Alt + Enter)");
            Rect worldRow = NextRowRect(0);
            AddMenuButton("btnTerrain", "지형 바꾸기", CycleWorld, "누를 때마다 다음 지형을 고릅니다. 프로그램을 다시 켜면 바뀝니다", SplitRow(worldRow, 0, 2));
            AddMenuButton("btnTheme", "테마 검사", CheckThemes, "모든 월드와 테마의 파일과 번호를 살핍니다. 자세한 것은 콘솔에 나옵니다", SplitRow(worldRow, 1, 2));
            Rect villageRow = NextRowRect(0);
            AddMenuButton("btnVillage", "마을 만들기", RequestVillage, "둘레에 마을 하나를 만듭니다. 만드는 중에 누르면 멈춥니다", SplitRow(villageRow, 0, 2));
            AddMenuButton("btnVillageClear", "마을 지우기", () => Confirm("둘레에 자동으로 놓은 마을을 지울까요?", RemoveVillages), "둘레에 자동으로 놓은 집과 나무를 지웁니다. 손으로 지은 것은 남습니다", SplitRow(villageRow, 1, 2));
            Rect villageKindRow = NextRowRect(0);
            AddMenuButton("btnVillageKind", "마을의 성격", CycleVillageCharacter, "만들 마을을 바꿉니다 (땅을 보고 정함, 반촌, 농촌, 주막거리, 산골)", SplitRow(villageKindRow, 0, 2));
            AddMenuButton("btnInn", "주막 놓기", RequestInns, "둘레의 큰길 갈림목과 나루터에 주막을 한 채씩 놓습니다 (한 번에 네 채까지). 마을 안이거나 가까이에 주막이 있으면 건너뜁니다. 지우기는 마을 지우기로 합니다", SplitRow(villageKindRow, 1, 2));
            Rect cityRow = NextRowRect(0);
            AddMenuButton("btnCity", "도성 만들기", RequestCity, "좋은 자리를 찾아 성벽과 성문, 궁, 마을을 한 번에 만듭니다. 둘레에 자리가 없으면 갈 곳을 알려 줍니다. 만드는 중에 누르면 멈춥니다", SplitRow(cityRow, 0, 2));
            AddMenuButton("btnCityClear", "도성 지우기", () => Confirm("캐릭터가 있는 성벽과 그 안의 궁, 마을을 모두 지울까요?", RequestCityRemoval), "캐릭터가 안에 있거나 가까이 있는 성벽과 그 안의 궁, 마을을 지웁니다. 고른 땅은 남습니다", SplitRow(cityRow, 1, 2));
            Rect worldVillageRow = NextRowRect(0);
            AddMenuButton("btnWorld", "월드 마을", RequestWorldVillages, "월드 곳곳에 마을을 놓습니다. 놓는 중에 누르면 멈춥니다", SplitRow(worldVillageRow, 0, 2));
            AddMenuButton("btnWorldClear", "월드 지우기", () => Confirm("월드에 자동으로 놓은 마을을 모두 지울까요?", StartWorldVillageRemoval), "월드에 자동으로 놓은 마을을 모두 지웁니다", SplitRow(worldVillageRow, 1, 2));
            Rect bridgeRow = NextRowRect(0);
            AddMenuButton("btnBridge", "다리 놓기", RequestWorldBridges, "길이 강을 건너는 곳마다 징검다리나 섶다리를 놓습니다. 다리를 놓을 수 없는 곳과 강가 마을에는 나루터와 나룻배를 놓습니다. 이미 있는 곳은 건너뜁니다. 놓는 중에 누르면 멈춥니다", SplitRow(bridgeRow, 0, 2));
            AddMenuButton("btnBridgeClear", "다리 지우기", () => Confirm("저절로 놓은 다리와 나루터, 나룻배를 모두 지울까요?", StartWorldBridgeRemoval), "저절로 놓은 다리와 나루터, 나룻배를 모두 지웁니다. 손으로 놓은 것은 남습니다", SplitRow(bridgeRow, 1, 2));
            Rect roadRow = NextRowRect(0);
            AddMenuButton("btnRoadLink", "길 이어 주기", RequestRoadLinks, "둘레의 성문과 마을을 가장 가까운 길에 잇습니다. 비탈과 물, 집, 논밭을 돌아갑니다. 이미 길가에 있는 곳은 건너뜁니다. 하는 중에 누르면 멈춥니다", SplitRow(roadRow, 0, 2));
            AddMenuButton("btnRoadLinkClear", "이은 길 지우기", () => Confirm("저절로 이은 길을 모두 지울까요?", RemoveRoadLinks), "길 이어 주기로 놓은 길을 모두 지웁니다. 손으로 놓은 길은 남습니다", SplitRow(roadRow, 1, 2));
            Rect farmRow = NextRowRect(0);
            AddMenuButton("btnFarm", "논밭 만들기", RequestFarms, "월드의 마을 둘레에 논과 밭을 만듭니다. 이미 있는 마을은 건너뜁니다. 만드는 중에 누르면 멈춥니다", SplitRow(farmRow, 0, 2));
            AddMenuButton("btnFarmClear", "논밭 지우기", () => Confirm("마을의 논밭을 모두 지울까요?", RemoveFarms), "마을에 자동으로 만든 논밭을 모두 지웁니다. 땅은 원래대로 돌아갑니다. 손으로 놓은 것은 남습니다", SplitRow(farmRow, 1, 2));
            Rect clearRow = NextRowRect(0);
            AddMenuButton("btnClear", "물체 지우기", () => Confirm("던진 물체를 모두 지울까요?", ClearThrown), "던진 물체를 모두 지웁니다", SplitRow(clearRow, 0, 2));
            _uiChkLivestock = AddMenuCheck("chkLivestock", "마을 가축", ToggleLivestock, "마을의 집 곁에 매어 둔 말을 보이거나 숨깁니다", SplitRow(clearRow, 1, 2));
            Rect npcRow = NextRowRect(0);
            AddMenuButton("btnNpc", "말 세우기", () => _physicsRequest = Keys.Z, "캐릭터 둘레에 말 10마리를 세웁니다. 풀을 뜯고 물을 마시며 돌아다닙니다", SplitRow(npcRow, 0, 2));
            AddMenuButton("btnNpcClear", "말 지우기", () => _physicsRequest = Keys.G, "세운 말을 모두 지웁니다", SplitRow(npcRow, 1, 2));

            // ── 둘째 열: 체크박스 ──
            Rect shadowRow = NextRowRect(1);
            _uiChkShadow = AddMenuCheck("chkShadow", "그림자", ToggleShadow, "그림자 켜기/끄기", SplitRow(shadowRow, 0, 2));
            _uiChkGrid = AddMenuCheck("chkGrid", "그리드", ToggleGrid, "바닥 그리드 켜기/끄기", SplitRow(shadowRow, 1, 2));
            Rect shadeRow = NextRowRect(1);
            _uiChkSunShade = AddMenuCheck("chkSunShade", "산과 구름 그림자", ToggleSunShade, "해가 낮으면 산이 골짜기에 그늘을 드리우고, 구름의 그림자가 들판을 흘러갑니다", SplitRow(shadeRow, 0, 2));
            _uiChkAmbientShade = AddMenuCheck("chkAmbientShade", "구석의 그늘", ToggleAmbientShade, "처마 밑과 담 밑처럼 하늘이 가려진 곳을 어둡게 합니다", SplitRow(shadeRow, 1, 2));
            Rect screenRow = NextRowRect(1);
            _uiChkAntiAlias = AddMenuCheck("chkAntiAlias", "계단 줄이기", ToggleAntiAliasing, "지붕과 나뭇가지의 울퉁불퉁한 가장자리를 부드럽게 합니다", SplitRow(screenRow, 0, 2));
            _uiChkGamma = AddMenuCheck("chkGamma", "감마 변환", ToggleGamma, "빛을 화면의 밝기에 맞춰 계산합니다. 저녁과 밤의 땅과 등불이 자연스러워집니다. 하늘은 그대로입니다", SplitRow(screenRow, 1, 2));
            Rect greenRow = NextRowRect(1);
            _uiChkTrees = AddMenuCheck("chkTrees", "나무", ToggleTrees, "나무 켜기/끄기", SplitRow(greenRow, 0, 2));
            _uiChkPlants = AddMenuCheck("chkPlants", "들풀", TogglePlants, "억새, 갈대, 들꽃, 잡초 켜기/끄기", SplitRow(greenRow, 1, 2));
            Rect skyRow = NextRowRect(1);
            _uiChkCloud = AddMenuCheck("chkCloud", "구름", ToggleCloud, "구름 켜기/끄기", SplitRow(skyRow, 0, 2));
            _uiChkSmoke = AddMenuCheck("chkSmoke", "연기", ToggleSmoke, "굴뚝의 연기 켜기/끄기", SplitRow(skyRow, 1, 2));
            Rect riverRow = NextRowRect(1);
            _uiChkRiver = AddMenuCheck("chkRiver", "강", ToggleRiver, "강의 수면 켜기/끄기", SplitRow(riverRow, 0, 2));
            _uiChkReflection = AddMenuCheck("chkReflection", "풍경 비침", ToggleReflection, "산, 나무, 집, 구름을 강에 비춥니다. 끄면 하늘만 비치고 조금 빨라집니다", SplitRow(riverRow, 1, 2));
            Rect devRow = NextRowRect(1);
            _uiChkPerf = AddMenuCheck("chkPerf", "성능 표시", TogglePerfHud, "구간마다 걸린 시간을 보여 줍니다", SplitRow(devRow, 0, 2));
            _uiChkDevKeys = AddMenuCheck("chkDevKeys", "개발자 키", ToggleDevKeys, "확인과 측정에 쓰는 단축키를 켭니다 (F12). 도움말에 목록이 나옵니다", SplitRow(devRow, 1, 2));

            Rect timeRow = NextRowRect(1);
            _uiChkTimeFlow = AddMenuCheck("chkTimeFlow", "시간 흐름", ToggleTimeFlow, "시간이 저절로 흐르고 해가 움직입니다. 방향키나 태양 슬라이더로 해를 직접 옮기면 멈춥니다", SplitRow(timeRow, 0, 2));
            _uiBtnDayLength = AddMenuButton("btnDayLength", DayLengthName, CycleDayLength, "게임의 하루가 실제로 몇 분인지 바꿉니다", SplitRow(timeRow, 1, 2));
            Rect lightRow = NextRowRect(1);
            _uiChkLantern = AddMenuCheck("chkLantern", "초롱 들기", ToggleLantern, "캐릭터가 초롱을 듭니다. 해가 진 뒤에 잘 보입니다", SplitRow(lightRow, 0, 2));
            _uiChkTestLights = AddMenuCheck("chkTestLights", "시험 광원", ToggleTestLights, "둘레에 점광원 60개와 스폿광 4개를 놓습니다. 광원의 모양과 속도를 확인합니다", SplitRow(lightRow, 1, 2));
            _uiChkLightShadow = AddMenuCheck("chkLightShadow", "광원 그림자", ToggleLocalShadow, "가까운 광원 8개에 그림자가 생깁니다. 끄면 빛이 벽 너머에도 닿습니다", column: 1);
            _uiChkThickFog = AddMenuCheck("chkThickFog", "온통 안개", ToggleThickFog, "흐린 날처럼 어디나 안개가 낍니다. 100 ~ 200 m 앞까지만 보입니다. 시각과 상관없습니다", column: 1);
            Rect oldRoadRow = NextRowRect(1);
            _uiChkOldRoads = AddMenuCheck("chkOldRoads", "원래 길을 옛길로", ToggleOldRoads, "지도에서 온 넓은 길을 흙길로 좁혀 그립니다. 큰길과 고속도로는 5 m, 작은 길은 3.4 m 입니다", SplitRow(oldRoadRow, 0, 2));
            _uiChkRoadside = AddMenuCheck("chkRoadside", "길가 꾸미기", ToggleRoadside, "큰길의 갈림목에 이정표 장승, 고갯마루에 서낭당, 고샅의 양옆에 돌담을 세웁니다. 길에서 저절로 나오므로 저장하지 않습니다", SplitRow(oldRoadRow, 1, 2));
            _uiChkCameraBlock = AddMenuCheck("chkCameraBlock", "벽에 막히는 카메라", ToggleCameraBlock, "캐릭터를 가리는 벽과 지붕, 땅 앞으로 카메라가 다가옵니다. 끄면 그대로 뚫고 지나갑니다", column: 1);
            _uiChkCameraTurn = AddMenuCheck("chkCameraTurn", "뒤따라 도는 카메라", ToggleCameraTurn, "걸을 때 카메라가 가는 쪽의 뒤로 천천히 돕니다. 마우스로 돌리면 잠깐 기다립니다", column: 1);

            Rect womanRow = NextRowRect(0);
            AddMenuButton("btnWoman", "여인 세우기", RequestWoman, "한복 입은 여인을 캐릭터 앞에 한 명 세웁니다. 처음 누를 때는 모델을 읽느라 잠깐 멈춥니다", SplitRow(womanRow, 0, 2));
            AddMenuButton("btnWomanClear", "여인 보내기", RequestClearWomen, "세운 여인을 모두 보냅니다", SplitRow(womanRow, 1, 2));

            // ── 첫째 열: 옷 입고 벗기 (FormTerrain2.Clothes.cs) ──
            AddClothMenu();

            // ── 첫째 열: 끝내기 ──
            AddMenuButton("btnExit", "끝내기", () => _glControl3.RequestExit(), "프로그램을 종료합니다 (Esc)");

            // ── 셋째 열: 이동 속도 라디오 ──
            AddMenuCaption("capMove", "이동 속도(m/s)");
            _uiMoveGroup = new RadioGroup();
            Rect moveRow = default(Rect);
            for (int i = 0; i < MOVE_SPEEDS.Length; i++)
            {
                int column = i % MOVE_RADIO_COLUMNS;
                if (column == 0) moveRow = NextRowRect(2);

                UiRadioButton radio = _uiMenu.AddRadioButton("rdoMove" + i, SplitRow(moveRow, column, MOVE_RADIO_COLUMNS),
                    MOVE_SPEEDS[i].ToString("0"), _uiMoveGroup);
                radio.TooltipText = "이동 속도 (= 키로 차례로 바뀝니다)";
            }
            _uiMoveGroup.Changed += (g, index) => SetMoveSpeed(index);

            // ── 셋째 열: 절기와 시각 슬라이더. 설명 글자는 UpdateClockUi 가 채운다 ──
            _uiTermCaption = AddMenuCaption("capTerm", "절기");
            _uiTermSlider = _uiMenu.AddSlider("sldTerm", NextRowRect(2), 0f, WorldClock.TERM_COUNT - 1, _clock.Term, 1f, showValue: false);
            _uiTermSlider.TooltipText = "드래그하거나 휠로 절기를 바꿉니다. 왼쪽 끝이 입춘입니다. 해가 그때의 자리로 갑니다";
            _uiTermSlider.ValueChanged += s => SetTerm((int)Math.Round(s.Value));

            _uiHourCaption = AddMenuCaption("capHour", "시각");
            _uiHourSlider = _uiMenu.AddSlider("sldHour", NextRowRect(2), 0f, 24f, _clock.Hour, HOUR_STEP, showValue: false);
            _uiHourSlider.TooltipText = "드래그하거나 휠로 시각을 바꿉니다. 해가 그때의 자리로 갑니다";
            _uiHourSlider.ValueChanged += s => SetHour(s.Value);

            // ── 셋째 열: 태양 고도 슬라이더 ──
            AddMenuCaption("capSun", "태양 고도(도)");
            _uiSunSlider = _uiMenu.AddSlider("sldSun", NextRowRect(2),
                SUN_ELEVATION_MIN, SUN_ELEVATION_MAX, (float)_sunLight.Elevation, 1f, showValue: true);
            _uiSunSlider.TooltipText = "드래그하거나 휠로 태양의 높이를 바꿉니다. 0 보다 낮으면 밤입니다 (방향키 위, 아래)";
            _uiSunSlider.ValueChanged += s => SetSunElevation(s.Value);

            // ── 셋째 열: 태양 방향 슬라이더 ──
            AddMenuCaption("capAzimuth", "태양 방향(도)");
            _uiSunAzimuthSlider = _uiMenu.AddSlider("sldAzimuth", NextRowRect(2), 0f, SUN_AZIMUTH_MAX, _sunLight.Azimuth, 1f, showValue: true);
            _uiSunAzimuthSlider.TooltipText = "드래그하거나 휠로 태양이 있는 쪽을 바꿉니다 (방향키 왼쪽, 오른쪽)";
            _uiSunAzimuthSlider.ValueChanged += s => SetSunAzimuth(s.Value);

            // ── 셋째 열: 그늘 밝기 슬라이더 ──
            AddMenuCaption("capShade", "그늘 밝기(%)");
            _uiShadeSlider = _uiMenu.AddSlider("sldShade", NextRowRect(2),
                SHADE_MIN, SHADE_MAX, SceneLighting.DEFAULT_SHADE_BRIGHTNESS * 100f, SHADE_STEP, showValue: true);   // 실제 값은 UpdateUi 가 맞춘다. 조명은 아직 만들지 않았을 수 있다
            _uiShadeSlider.TooltipText = "그림자 밑과 해를 등진 면의 밝기를 바꿉니다. 하늘과 밤의 밝기는 그대로입니다";
            _uiShadeSlider.ValueChanged += s => SetShadeBrightness(s.Value);

            // ── 셋째 열: 공기의 흐림 슬라이더 ──
            AddMenuCaption("capAir", "공기의 흐림(%)");
            _uiAirSlider = _uiMenu.AddSlider("sldAir", NextRowRect(2), 0f, AIR_MAX, 100f, AIR_STEP, showValue: true);   // 실제 값은 UpdateUi 가 맞춘다
            _uiAirSlider.TooltipText = "먼 산이 하늘빛에 잠기는 정도를 바꿉니다. 0 이면 끕니다";
            _uiAirSlider.ValueChanged += s => SetAirDensity(s.Value);

            // ── 셋째 열: 풀 밀도 슬라이더 ──
            AddMenuCaption("capPlants", "풀 밀도(%)");
            _uiPlantSlider = _uiMenu.AddSlider("sldPlants", NextRowRect(2), PLANT_DENSITY_MIN, 100f, 100f, PLANT_DENSITY_STEP, showValue: true);   // 실제 값은 UpdateUi 가 맞춘다
            _uiPlantSlider.TooltipText = "억새, 갈대, 들꽃, 잡초를 얼마나 촘촘히 그릴지 바꿉니다. 줄이면 빨라집니다";
            _uiPlantSlider.ValueChanged += s => SetPlantDensity(s.Value);

            // ── 셋째 열: 안개 슬라이더 ──
            AddMenuCaption("capFog", "안개(%)");
            _uiFogSlider = _uiMenu.AddSlider("sldFog", NextRowRect(2), 0f, FOG_AMOUNT_MAX, 100f, FOG_AMOUNT_STEP, showValue: true);   // 실제 값은 UpdateUi 가 맞춘다
            _uiFogSlider.TooltipText = "새벽과 아침에 골짜기와 강에 끼는 안개의 짙기입니다. 0 이면 끼지 않습니다. 시각을 새벽 6시쯤으로 옮기면 바로 볼 수 있습니다";
            _uiFogSlider.ValueChanged += s => SetFogAmount(s.Value);

            // ── 셋째 열: 마우스 감도 슬라이더 ──
            AddMenuCaption("capMouse", "마우스 감도(%)");
            _uiMouseSlider = _uiMenu.AddSlider("sldMouse", NextRowRect(2), MOUSE_SENSITIVITY_MIN, MOUSE_SENSITIVITY_MAX, 100f, MOUSE_SENSITIVITY_STEP, showValue: true);   // 실제 값은 UpdateUi 가 맞춘다
            _uiMouseSlider.TooltipText = "오른쪽 버튼을 누르고 둘러볼 때 화면이 도는 빠르기를 바꿉니다";
            _uiMouseSlider.ValueChanged += s => SetMouseSensitivity(s.Value);

            InitHotbar(ui);   // 메뉴보다 뒤에 만들어야 세부 칸이 메뉴 위에 그려진다
            InitHelpWindows(ui);
        }

        /// <summary>
        /// 매 프레임: 메뉴 패널의 표시 여부를 UI 모드(_glControl3.IsUi2dMode)와 맞추고,
        /// 보이는 동안 체크박스·라디오·슬라이더를 게임 상태에 맞춘다(이벤트 없음).
        /// </summary>
        private void UpdateUi()
        {
            if (_uiMenu == null) return;

            UpdateSubBar();

            bool visible = _glControl3.IsUi2dMode;
            _uiMenu.IsVisible = visible;
            UpdateHelpWindows();
            if (!visible) return;

            _uiChkShadow.IsChecked = _shadow != null && _shadow.Enabled;
            _uiChkSunShade.IsChecked = _sunShade != null && _sunShade.IsEnabled;
            _uiChkAmbientShade.IsChecked = _ambientShade != null && _ambientShade.IsEnabled;
            _uiChkAntiAlias.IsChecked = _antiAliasing != null && _antiAliasing.IsEnabled;
            _uiChkGamma.IsChecked = _lightingManager != null && _lightingManager.Lighting.IsGammaCorrected;
            _uiChkTrees.IsChecked = _isVisibleTrees;
            _uiChkPlants.IsChecked = _terrainRenderer != null && _terrainRenderer.Plants.IsEnabled;
            _uiChkPerf.IsChecked = _perfHud != null && _perfHud.Visible;
            _uiChkDevKeys.IsChecked = _isDevKeysOn;
            _uiChkGrid.IsChecked = _glControl3.IsVisibleGrid;
            _uiChkCloud.IsChecked = _cloudRenderer != null && _cloudRenderer.IsEnabled;
            _uiChkSmoke.IsChecked = _chimneySmoke != null && _chimneySmoke.IsEnabled;
            _uiChkLivestock.IsChecked = _isLivestockVisible;
            _uiChkRiver.IsChecked = _river != null && _river.IsEnabled;
            _uiChkCameraBlock.IsChecked = _isCameraBlocked;
            _uiChkCameraTurn.IsChecked = _isCameraTurning;
            _uiChkTimeFlow.IsChecked = _isTimeFlowing;
            _uiChkLantern.IsChecked = _isLanternOn;
            UpdateClothMenu();
            _uiChkTestLights.IsChecked = _testLights.Count > 0;
            _uiChkLightShadow.IsChecked = _localLights != null && _localLights.IsShadowEnabled;
            _uiChkThickFog.IsChecked = _fog != null && _fog.Weather.IsThick;
            _uiChkOldRoads.IsChecked = _roadLayer != null && _roadLayer.IsOldStyle;
            _uiChkRoadside.IsChecked = _roadside != null && _roadside.IsEnabled;
            _uiChkReflection.IsChecked = _river != null && _river.IsReflected;

            _uiMoveGroup.SelectedIndex = _moveSpeedIndex;

            UpdateClockUi();
            if (!_uiSunSlider.IsDragging)   // 드래그 중에는 사용자 입력을 우선
                _uiSunSlider.Value = (float)_sunLight.Elevation;
            if (!_uiSunAzimuthSlider.IsDragging)
                _uiSunAzimuthSlider.Value = _sunLight.Azimuth;
            if (!_uiShadeSlider.IsDragging && _lightingManager != null)
                _uiShadeSlider.Value = _lightingManager.Lighting.ShadeBrightness * 100f;
            if (!_uiAirSlider.IsDragging && _lightingManager != null)
                _uiAirSlider.Value = _lightingManager.Lighting.AirDensity / SceneLighting.DEFAULT_AIR_DENSITY * 100f;
            if (!_uiPlantSlider.IsDragging && _terrainRenderer != null)
                _uiPlantSlider.Value = _terrainRenderer.Plants.Density * 100f;
            if (!_uiFogSlider.IsDragging && _fog != null)
                _uiFogSlider.Value = _fog.Weather.Amount * 100f;
            if (!_uiMouseSlider.IsDragging)
                _uiMouseSlider.Value = _glControl3.MouseSensitivity / MOUSE_DEGREE * 100f;
        }

        /// <summary>절기와 시각의 슬라이더와 설명 글자를 시계에 맞춘다. 글자는 바뀔 때만 새로 만든다.</summary>
        private void UpdateClockUi()
        {
            if (!_uiTermSlider.IsDragging) _uiTermSlider.Value = _clock.Term;
            if (!_uiHourSlider.IsDragging) _uiHourSlider.Value = _clock.Hour;

            if (_shownTerm != _clock.Term)
            {
                _shownTerm = _clock.Term;
                _uiTermCaption.SetText($"절기: {_clock.TermName} ({_clock.SeasonName})");
            }
            if (_shownCaptionMinute != _clock.Minute)
            {
                _shownCaptionMinute = _clock.Minute;
                _uiHourCaption.SetText($"시각: {_clock.HourName}");
            }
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
            _subPage = Math.Max(0, GetCurrentSubIndex()) / SUB_KEYS.Length;
            ShowSubPage();

            if (slot.ItemId == ITEM_BLUEPRINT) SelectBlueprint(_blueprintIndex);
            else _hudGroup.SetText("culled", $"{_hotbarGroups[group].Name}: {GetItemName(slot.ItemId)} (왼쪽 클릭으로 사용, Esc = 놓기)");
        }

        /// <summary>펼친 세부 칸 하나를 고른다. 그 아이템이 핫바의 칸에 들어가고 세부 칸은 닫힌다.</summary>
        private void PickSubItem(int subIndex)
        {
            if (_subSlot < 0) return;

            int index = _subPage * SUB_KEYS.Length + subIndex;
            if (index >= GetSubCount()) return;

            int itemId = GetSubItem(index);
            _uiHotbar.GetSlot(_subSlot).SetContent(GetSubContent(index));
            CloseSubBar();

            if (itemId == ITEM_BLUEPRINT) SelectBlueprint(index);
            else _hudGroup.SetText("culled", $"{GetItemName(itemId)} (왼쪽 클릭으로 사용, Esc = 놓기)");
        }

        /// <summary>세부 칸의 다음 쪽을 보인다. 마지막 쪽에서는 처음으로 돌아간다. 닫혀 있으면 아무것도 하지 않는다.</summary>
        private void ShowNextSubPage()
        {
            if (_subSlot < 0) return;

            _subPage = (_subPage + 1) % GetSubPageCount();
            ShowSubPage();
        }

        /// <summary>고른 핫바 칸이 있으면 고른 것이 없게 하고 true. 없으면 false 이고, 그때는 종료 확인 창이 뜬다. (Esc, GlControl3.EscapeFilter)</summary>
        private bool HandleEscape()
        {
            if (_uiHotbar == null || (_uiHotbar.SelectedIndex < 0 && _subSlot < 0)) return false;

            StopActorDigRepeat();
            CloseSubBar();
            _uiHotbar.SelectedIndex = -1;
            _hudGroup.SetText("culled", "고른 것을 놓음");
            return true;
        }

        /// <summary>세부 칸을 닫는다.</summary>
        private void CloseSubBar()
        {
            _subSlot = -1;
            if (_uiSubBar == null) return;

            _uiSubBar.IsVisible = false;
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

        /// <summary>아이템이 들어 있는 묶음 (_hotbarGroups 의 번호). 없으면 -1.</summary>
        private int FindHotbarGroup(int itemId)
        {
            return Array.FindIndex(_hotbarGroups, group => Array.IndexOf(group.Items, itemId) >= 0);
        }

        /// <summary>길의 아이템 번호.</summary>
        private static int GetRoadItem(RoadKind kind)
        {
            return kind < RoadKind.Great ? ITEM_ROAD + (int)kind : ITEM_ROAD_MORE + (kind - RoadKind.Great);
        }

        /// <summary>길 아이템의 종류. 길이 아니면 null</summary>
        private static RoadKind? GetRoadKind(int itemId)
        {
            if (itemId >= ITEM_ROAD && itemId < ITEM_ROAD + (int)RoadKind.Great) return (RoadKind)(itemId - ITEM_ROAD);
            if (itemId >= ITEM_ROAD_MORE && itemId <= ITEM_ROAD_MORE + (RoadKind.Ridge - RoadKind.Great)) return RoadKind.Great + (itemId - ITEM_ROAD_MORE);
            return null;
        }

        /// <summary>구조물의 아이템 번호.</summary>
        private static int GetPieceItem(PieceKind kind)
        {
            for (int i = 0; i < PieceKind.All.Count; i++)
                if (PieceKind.All[i] == kind) return ITEM_STRUCTURE + i;
            return 0;
        }

        /// <summary>아이템을 칸에 그릴 내용 (그림, 이름. 그림이 없을 때의 색과 글자).</summary>
        private SlotContent GetItemContent(int itemId)
        {
            SlotContent content = new SlotContent
            {
                ItemId = itemId, Count = 1, Tooltip = GetItemName(itemId), Caption = GetItemCaption(itemId), IconTexture = _icons?.Find(GetIconName(itemId)) ?? 0
            };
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
            else if (itemId == ITEM_PADDY || itemId == ITEM_FIELD)
            {
                content.IconLabel = itemId == ITEM_PADDY ? "논" : "밭";
                content.IconColor = itemId == ITEM_PADDY ? PADDY_COLOR : FIELD_COLOR;
            }
            else if (itemId >= ITEM_CRAG && itemId < ITEM_CRAG + CRAG_LABELS.Length)
            {
                content.IconLabel = CRAG_LABELS[itemId - ITEM_CRAG];
                content.IconColor = CRAG_COLOR;
            }
            else if (itemId >= ITEM_BRIDGE && itemId < ITEM_BRIDGE + BRIDGE_LABELS.Length)
            {
                content.IconLabel = BRIDGE_LABELS[itemId - ITEM_BRIDGE];
                content.IconColor = BRIDGE_COLOR;
            }
            else if (itemId == ITEM_PALACE_ROOF)
            {
                content.IconLabel = "궁";
                content.IconColor = PALACE_ROOF_COLOR;
            }
            else if (itemId == ITEM_PALACE)
            {
                content.IconLabel = "전";
                content.IconColor = PALACE_ROOF_COLOR;
            }
            else if (itemId == ITEM_PALACE_INTERIOR)
            {
                content.IconLabel = "안";
                content.IconColor = THRONE_COLOR;
            }
            else if (GetRoadKind(itemId).HasValue)
            {
                content.IconLabel = ROAD_NAMES[(int)GetRoadKind(itemId).Value].Substring(0, 1);
                content.IconColor = PAD_COLOR;
            }
            else if (itemId == ITEM_ROAD_ERASE || itemId == ITEM_ROAD_CHANGE || itemId == ITEM_ROAD_LINK)
            {
                content.IconLabel = itemId == ITEM_ROAD_ERASE ? "지" : itemId == ITEM_ROAD_CHANGE ? "바" : "잇";
                content.IconColor = PAD_COLOR;
            }
            else if (itemId == ITEM_LANDING)
            {
                content.IconLabel = "루";
                content.IconColor = BRIDGE_COLOR;
            }
            else if (itemId == ITEM_BOAT)
            {
                content.IconLabel = "배";
                content.IconColor = BOAT_COLOR;
            }
            else if (itemId == ITEM_RAMPART)
            {
                content.IconLabel = "성";
                content.IconColor = RAMPART_COLOR;
            }
            else if (itemId >= ITEM_PALACE_YARD && itemId < ITEM_PALACE_YARD + YARD_LABELS.Length)
            {
                content.IconLabel = YARD_LABELS[itemId - ITEM_PALACE_YARD];
                content.IconColor = PALACE_ROOF_COLOR;
            }
            else if (itemId >= ITEM_TREE)
            {
                content.IconLabel = _theme.GetTree(itemId - ITEM_TREE).Label;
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

        /// <summary>칸에 쓰는 이름. 조작을 설명하는 괄호와 뒤의 "놓기", "세우기"를 뺀다.</summary>
        private string GetItemCaption(int itemId)
        {
            string name = GetItemName(itemId);
            int note = name.IndexOf(" (", StringComparison.Ordinal);
            if (note > 0) name = name.Substring(0, note);
            if (itemId == ITEM_PALACE) return "궁 전체";
            return name.EndsWith(" 놓기", StringComparison.Ordinal) || name.EndsWith(" 세우기", StringComparison.Ordinal) ? name.Substring(0, name.LastIndexOf(' ')) : name;
        }

        /// <summary>아이템의 그림 파일 이름 (Res/UI/Icons, 확장자 없이). 구조물은 번호, 나무는 수종 번호로 찾는다.</summary>
        private static string GetIconName(int itemId)
        {
            if (itemId == ITEM_PICKAXE) return "pickaxe";
            if (itemId == ITEM_BLUEPRINT) return "plan";
            if (itemId == ITEM_PAD) return "pad";
            if (itemId == ITEM_PADDY) return "paddy";
            if (itemId == ITEM_FIELD) return "field";
            if (itemId >= ITEM_CRAG && itemId < ITEM_CRAG + CRAG_LABELS.Length) return "crag_" + (itemId - ITEM_CRAG);
            if (itemId >= ITEM_BRIDGE && itemId < ITEM_BRIDGE + BRIDGE_LABELS.Length) return "bridge_" + (itemId - ITEM_BRIDGE);
            if (itemId == ITEM_PALACE_ROOF) return "palace_roof";
            if (itemId == ITEM_PALACE) return "palace";
            if (itemId == ITEM_PALACE_INTERIOR) return "interior";
            if (itemId == ITEM_RAMPART) return "rampart";
            if (itemId == ITEM_BOAT) return "boat";
            if (itemId == ITEM_LANDING) return "landing";
            if (itemId == ITEM_ROAD_ERASE) return "road_erase";
            if (itemId == ITEM_ROAD_CHANGE) return "road_change";
            if (itemId == ITEM_ROAD_LINK) return "road_link";
            if (GetRoadKind(itemId).HasValue) return "road_" + (int)GetRoadKind(itemId).Value;
            if (itemId >= ITEM_PALACE_YARD && itemId < ITEM_PALACE_YARD + YARD_LABELS.Length) return "yard_" + (itemId - ITEM_PALACE_YARD);
            if (itemId >= ITEM_TREE) return "tree_" + (itemId - ITEM_TREE);
            if (itemId >= ITEM_THROW) return "throw_" + (itemId - ITEM_THROW);
            return "piece_" + GetPieceKind(itemId)?.Id;
        }

        /// <summary>아이템 이름 (툴팁, HUD 문구)</summary>
        private string GetItemName(int itemId)
        {
            if (itemId == ITEM_BLUEPRINT) return "도면";
            if (itemId == ITEM_PAD) return "터 닦기";
            if (itemId == ITEM_PADDY || itemId == ITEM_FIELD) return itemId == ITEM_PADDY ? "논 놓기" : "밭 놓기";
            if (itemId >= ITEM_CRAG && itemId < ITEM_CRAG + CRAG_LABELS.Length) return Crag.GetName((CragKind)(itemId - ITEM_CRAG + 1)) + " 세우기";
            if (itemId >= ITEM_BRIDGE && itemId < ITEM_BRIDGE + BRIDGE_LABELS.Length) return BridgePlan.GetName((BridgeKind)(itemId - ITEM_BRIDGE)) + " 놓기";
            if (itemId == ITEM_PALACE_ROOF) return "궁 지붕 (Ctrl + 휠 = 모양)";
            if (itemId == ITEM_PALACE) return "궁 세우기 (궁 전체)";
            if (itemId == ITEM_PALACE_INTERIOR) return "전각 안 꾸미기 (Ctrl + 휠 = 꾸미는 정도)";
            if (itemId == ITEM_BOAT) return "나룻배 놓기 (Ctrl + 휠 = 방향)";
            if (itemId == ITEM_LANDING) return "나루터 놓기 (배를 함께 댄다)";
            if (itemId == ITEM_ROAD_ERASE) return "길 지우기 (Ctrl + Shift + 휠 = 길이, Shift + 클릭 = 되돌리기)";
            if (itemId == ITEM_ROAD_CHANGE) return "길 바꾸기 (Ctrl + 휠 = 종류)";
            if (itemId == ITEM_ROAD_LINK) return "길 잇기 (두 곳을 클릭, Ctrl + 휠 = 종류)";
            if (GetRoadKind(itemId).HasValue) return ROAD_NAMES[(int)GetRoadKind(itemId).Value] + " (Ctrl + 휠 = 폭)";
            if (itemId == ITEM_RAMPART) return "성벽 쌓기 (점을 이어 긋기)";
            if (itemId >= ITEM_PALACE_YARD && itemId < ITEM_PALACE_YARD + YARD_LABELS.Length) return GetYardName((PalaceYardForm)(itemId - ITEM_PALACE_YARD)) + " 세우기";
            if (itemId >= ITEM_TREE) return GetTreeName(itemId - ITEM_TREE);
            if (itemId >= ITEM_THROW && itemId < ITEM_THROW + THROW_NAMES.Length) return THROW_NAMES[itemId - ITEM_THROW];
            return itemId == ITEM_PICKAXE ? "곡괭이" : GetPieceKind(itemId)?.Name ?? "";
        }

        /// <summary>펼쳐진 세부 칸을 고르는 키인가. 누르는 동안 같은 글자의 개발자 키가 함께 불리지 않게 KeyDown 에서 먼저 본다.</summary>
        private bool IsSubBarKey(KeyEventArgs e)
        {
            if (_subSlot < 0 || e.Control || e.Alt || e.Shift) return false;

            int index = Array.IndexOf(SUB_KEYS, e.KeyCode);
            return index >= 0 && index < _uiSubBar.VisibleCount;
        }

        /// <summary>숫자 키 1~9, 0 과 세부 칸의 영문자 키를 넘긴다. 세부 칸이 펼쳐져 있고 그 키의 칸이 있으면 세부 칸, 아니면 핫바의 칸을 고른다. 처리했으면 true (Ctrl/Alt/Shift 와 함께 누른 건 무시).</summary>
        private bool HandleHotbarKey(KeyEventArgs e)
        {
            if (_uiHotbar == null) return false;
            if (e.Control || e.Alt || e.Shift) return false;
            if (e.KeyCode == SUBBAR_PAGE_KEY)
            {
                ShowNextSubPage();
                return true;
            }

            if (IsSubBarKey(e))
            {
                _uiSubBar.SelectByKey(Array.IndexOf(SUB_KEYS, e.KeyCode));
                return true;
            }

            int index = e.KeyCode == Keys.D0 ? 9 : (int)e.KeyCode - (int)Keys.D1;   // D1~D9 는 연속된 값, 0 은 열 번째 칸
            if (index < 0 || index >= HOTBAR_SLOT_COUNT) return false;

            _uiHotbar.SelectByKey(index);
            return true;
        }

        /// <summary>던지기 요청. key 는 THROW_KEYS 의 하나 (U 공, I 상자, Y 원기둥, T 원뿔). 실제 던지기는 UpdatePhysics 가 처리한다.</summary>
        private void RequestThrow(Keys key)
        {
            _physicsRequest = key;
        }

        /// <summary>던진 물체를 모두 지운다.</summary>
        private void ClearThrown()
        {
            _physicsEngine?.Area.Clear();   // 캐릭터 캡슐도 같이 빠지지만 다음 프레임에 다시 올라간다
            _hudGroup.SetText("culled", "던진 물체 삭제");
        }

        /// <summary>확인 대화상자(모달)를 띄우고 "예"일 때만 onYes 를 부른다.</summary>
        private void Confirm(string message, Action onYes)
        {
            UiRoot ui = _glControl3.Ui;
            if (ui == null) return;

            MessageDialog.Show(ui, "확인", message, UiDialogButtons.YesNo, result => { if (result == UiDialogResult.Yes) onYes(); });
        }

        /// <summary>그림자 켜기/끄기. 결과를 HUD 에 표시.</summary>
        private void ToggleShadow()
        {
            if (_shadow == null) return;

            _shadow.Enabled = !_shadow.Enabled;
            _hudGroup.SetText("culled", $"그림자 {(_shadow.Enabled ? "ON" : "OFF")}");
        }

        /// <summary>들풀(억새, 갈대, 들꽃, 잡초) 켜기/끄기. 결과를 HUD 에 표시.</summary>
        private void TogglePlants()
        {
            if (_terrainRenderer == null) return;

            _hudGroup.SetText("culled", $"들풀 {(_terrainRenderer.Plants.ToggleEnabled() ? "ON" : "OFF")}");
        }

        /// <summary>큰 풀의 그림자 켜기/끄기. 결과를 HUD 에 표시. (개발자 키)</summary>
        private void TogglePlantShadow()
        {
            if (_terrainRenderer == null) return;

            _hudGroup.SetText("culled", $"큰 풀의 그림자 {(_terrainRenderer.Plants.ToggleShadowed() ? "ON" : "OFF")}{(_shadow != null && _shadow.Enabled ? "" : " (메뉴에서 모든 그림자가 꺼져 있음)")}");
        }

        /// <summary>가까운 땅의 풀 무늬 켜기/끄기. 결과를 HUD 에 표시.</summary>
        private void ToggleTurf()
        {
            _hudGroup.SetText("culled", $"땅의 풀 무늬 {(_terrainRenderer.ToggleTurf() ? "ON" : "OFF")}");
        }

        /// <summary>나무 렌더링 켜기/끄기. 결과를 HUD 에 표시.</summary>
        private void ToggleTrees()
        {
            _isVisibleTrees = !_isVisibleTrees;
            _hudGroup.SetText("culled", $"나무렌더링 {(_isVisibleTrees ? "ON" : "OFF")}");
        }

        /// <summary>계단 줄이기(FXAA) 켜기/끄기 (메뉴의 체크박스). 결과를 HUD 에 표시.</summary>
        private void ToggleAntiAliasing()
        {
            if (_antiAliasing == null) return;

            _antiAliasing.IsEnabled = !_antiAliasing.IsEnabled;
            _hudGroup.SetText("culled", $"계단 줄이기 {(_antiAliasing.IsEnabled ? "ON" : "OFF")}");
        }

        /// <summary>감마 변환 켜기/끄기 (메뉴의 체크박스). 창을 닫을 때 저장하고 다음에 켤 때 다시 쓴다. 결과를 HUD 에 표시.</summary>
        private void ToggleGamma()
        {
            if (_lightingManager == null) return;

            SceneLighting lighting = _lightingManager.Lighting;
            lighting.IsGammaCorrected = !lighting.IsGammaCorrected;
            _lightingManager.SetDirty();
            _hudGroup.SetText("culled", $"감마 변환 {(lighting.IsGammaCorrected ? "ON" : "OFF")}");
        }

        /// <summary>구름 켜기/끄기 (메뉴의 체크박스). 결과를 HUD 에 표시.</summary>
        private void ToggleCloud()
        {
            if (_cloudRenderer == null) return;

            _cloudRenderer.IsEnabled = !_cloudRenderer.IsEnabled;
            _hudGroup.SetText("culled", $"구름 {(_cloudRenderer.IsEnabled ? "ON" : "OFF")}");
        }

        /// <summary>굴뚝의 연기 켜기/끄기. 켜면 둘레에서 불을 때는 굴뚝의 수를 보여 준다.</summary>
        private void ToggleSmoke()
        {
            if (_chimneySmoke == null) return;

            _chimneySmoke.IsEnabled = !_chimneySmoke.IsEnabled;
            _hudGroup.SetText("culled", _chimneySmoke.IsEnabled ? $"연기 ON (둘레의 굴뚝 {_chimneySmoke.LitCount}개)" : "연기 OFF");
        }

        /// <summary>강의 수면 켜기/끄기. 강의 지도를 아직 만드는 중이면 그렇다고 알린다.</summary>
        private void ToggleRiver()
        {
            if (_river == null) return;

            _river.IsEnabled = !_river.IsEnabled;
            _hudGroup.SetText("culled", _river.IsLoading ? "강의 지도를 만드는 중" : $"강 {(_river.IsEnabled ? "ON" : "OFF")}");
        }

        /// <summary>강에 풍경을 비추기 켜기/끄기. 창을 닫을 때 저장하고 다음에 켤 때 다시 쓴다.</summary>
        private void ToggleReflection()
        {
            if (_river == null) return;

            _river.IsReflected = !_river.IsReflected;
            _hudGroup.SetText("culled", $"풍경 비침 {(_river.IsReflected ? "ON" : "OFF")}");
        }

        /// <summary>성능 HUD 켜기/끄기.</summary>
        private void TogglePerfHud()
        {
            _perfHud?.Toggle();
        }

        /// <summary>월드축 켜기/끄기. 결과를 HUD 에 표시.</summary>
        private void ToggleWorldAxis()
        {
            _isVisibleWorldAxis = !_isVisibleWorldAxis;
            _hudGroup.SetText("culled", $"월드축 {(_isVisibleWorldAxis ? "ON" : "OFF")}");
        }

        /// <summary>그리드 켜기/끄기. 다음에 켤 때도 남는다.</summary>
        private void ToggleGrid()
        {
            _glControl3.IsVisibleGrid = !_glControl3.IsVisibleGrid;
            IniFile.WritePrivateProfileString("sysInfo", "visibleGrid", _glControl3.IsVisibleGrid.ToString());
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

            _isTimeFlowing = false;     // 시간이 흐르면 해가 시계의 자리로 돌아가 버린다
            _sunLight.SetDeltaElevation(delta);
            ApplySunToLighting();
            ShowSunAngles();
        }

        /// <summary>태양 방향을 target(도)로 맞춘다.</summary>
        private void SetSunAzimuth(float target)
        {
            if (Math.Abs(target - _sunLight.Azimuth) < 0.001f) return;

            _isTimeFlowing = false;
            _sunLight.SetAzimuth(Math.Min(target, SUN_AZIMUTH_MAX - 0.01f));   // 360 은 0 으로 돌아가 슬라이더가 반대쪽 끝으로 튄다
            ApplySunToLighting();
            ShowSunAngles();
        }

        /// <summary>절기를 바꾸고 해를 그때의 자리로 옮긴다.</summary>
        private void SetTerm(int term)
        {
            if (term == _clock.Term) return;

            _clock.Term = term;
            MoveSunToClock();
        }

        /// <summary>시각을 바꾸고 해를 그때의 자리로 옮긴다.</summary>
        private void SetHour(float hour)
        {
            if (Math.Abs(hour - _clock.Hour) < 0.001f) return;

            _clock.Hour = Math.Min(hour, 24f - 0.01f);   // 24 는 0 으로 돌아가 슬라이더가 반대쪽 끝으로 튄다
            MoveSunToClock();
        }

        /// <summary>해를 시계가 가리키는 자리로 옮긴다. 방향키와 태양 슬라이더로 옮긴 것은 지워진다.</summary>
        private void MoveSunToClock()
        {
            _sunLight.SetSolarAngles(GetClockSun());
            ApplySunToLighting();
            _hudGroup.SetText("culled", $"{_clock.SeasonName} ({_clock.TermName}) {_clock.HourName}, 고도각 {_sunLight.Elevation:F1}도");
        }

        /// <summary>태양을 옮긴다 (방향키). 시계는 그대로 두고 시간을 멈춘다.</summary>
        /// <param name="azimuth">방향에 더하는 각도 (도). 양수 = 해를 보고 섰을 때 왼쪽</param>
        /// <param name="elevation">고도에 더하는 각도 (도)</param>
        private void MoveSun(float azimuth, float elevation)
        {
            if (_lightingManager == null) return;

            _isTimeFlowing = false;
            _sunLight.SetDeltaAzimuth(azimuth);
            _sunLight.SetDeltaElevation(elevation);
            ApplySunToLighting();
            ShowSunAngles();
        }

        /// <summary>태양의 방향과 고도를 HUD 에 표시.</summary>
        private void ShowSunAngles()
        {
            _hudGroup.SetText("culled", $"태양각: 방위각 {_sunLight.Azimuth:F0}도, 고도각 {_sunLight.Elevation:F1}도 (시간 멈춤)");
        }

        /// <summary>그늘 밝기를 percent(%)로 맞춘다. 창을 닫을 때 저장하고 다음에 켤 때 다시 쓴다.</summary>
        private void SetShadeBrightness(float percent)
        {
            if (_lightingManager == null) return;

            _lightingManager.Lighting.ShadeBrightness = percent / 100f;
            _lightingManager.SetDirty();
            _hudGroup.SetText("culled", $"그늘 밝기 {percent:F0}%");
        }

        /// <summary>공기의 흐림을 percent(%)로 맞춘다. 100 = 기본값, 0 = 공기 원근 끔. 창을 닫을 때 저장하고 다음에 켤 때 다시 쓴다.</summary>
        private void SetAirDensity(float percent)
        {
            if (_lightingManager == null) return;

            _lightingManager.Lighting.AirDensity = percent / 100f * SceneLighting.DEFAULT_AIR_DENSITY;
            _lightingManager.SetDirty();
            _hudGroup.SetText("culled", $"공기의 흐림 {percent:F0}%");
        }

        /// <summary>풀 밀도를 percent(%)로 맞춘다. 창을 닫을 때 저장하고 다음에 켤 때 다시 쓴다.</summary>
        private void SetPlantDensity(float percent)
        {
            if (_terrainRenderer == null) return;

            _terrainRenderer.Plants.Density = percent / 100f;
            _hudGroup.SetText("culled", $"풀 밀도 {percent:F0}%");
        }

        // ── 비공개함수 ───────────────────────────────────────────────

        /// <summary>나무 칸을 테마의 나무로 채운 핫바의 묶음을 만든다.</summary>
        private HotbarGroup[] CreateHotbarGroups()
        {
            HotbarGroup[] groups = (HotbarGroup[])HOTBAR_GROUPS.Clone();
            int index = Array.FindIndex(groups, group => group.Name == TREE_GROUP);
            groups[index] = new HotbarGroup(TREE_GROUP, _theme.PlantNumbers.Select(number => ITEM_TREE + number).ToArray());
            return groups;
        }

        /// <summary>화면 하단 핫바와 그 위의 세부 칸을 만든다. 칸을 고르면(클릭·숫자 키) SelectHotbarSlot, 세부 칸을 고르면 PickSubItem 이 실행된다.</summary>
        private void InitHotbar(UiRoot ui)
        {
            _hotbarGroups = CreateHotbarGroups();
            _icons = new IconSet(Path.Combine(StrRes.PROJECT_PATH, "Res", "UI", "Icons"));      // GL 이 있는 지금 모두 읽어 둔다. 키를 눌렀을 때는 GL 이 없을 수 있다
            _uiHotbar = ui.Root.AddSlotBar("hotbar", HOTBAR_SLOT_COUNT);

            // 처음엔 묶음마다 첫 아이템을 넣는다. 사용자가 칸을 옮기면 ItemId 가 같이 이동한다 (툴팁에 칸 번호를 넣지 않는 이유)
            for (int i = 0; i < _hotbarGroups.Length; i++)
            {
                ItemSlot slot = _uiHotbar.GetSlot(i);
                if (_hotbarGroups[i].Items.Length > 0) slot.SetContent(GetItemContent(_hotbarGroups[i].Items[0]));
                slot.ContentChangedByUser += s => CloseSubBar();   // 칸을 옮기면 펼친 칸과 내용이 어긋난다
            }
            _uiHotbar.SelectedIndex = -1;   // 처음에는 고른 것이 없다. 켜자마자 누른 왼쪽 클릭이 땅을 파지 않는다
            _uiHotbar.SlotActivated += (bar, index) => SelectHotbarSlot(index);

            _uiSubBar = ui.Root.AddSlotGrid("subbar", Array.ConvertAll(SUB_KEYS, key => key >= Keys.D0 && key <= Keys.D9 ? ((int)key - (int)Keys.D0).ToString() : key.ToString()));
            _uiSubBar.Bottom = SlotBar.BOTTOM_MARGIN + SlotBar.SLOT_HEIGHT + SUBBAR_GAP;
            _uiSubBar.SlotActivated += (bar, index) => PickSubItem(index);

            CloseSubBar();
        }

        /// <summary>세부 칸을 펼친 지 오래되면 닫는다. 매 프레임 부른다.</summary>
        private void UpdateSubBar()
        {
            if (_subSlot < 0) return;

            if (_glControl3.IsUi2dMode) _subOpenTick = Environment.TickCount;   // 마우스로 고르는 동안에는 닫지 않는다
            else if (Environment.TickCount - _subOpenTick > SUBBAR_CLOSE_MS) CloseSubBar();
        }

        /// <summary>지금 쪽의 아이템으로 세부 칸을 채워 핫바 칸 위에 보인다.</summary>
        private void ShowSubPage()
        {
            int first = _subPage * SUB_KEYS.Length;
            int count = Math.Min(GetSubCount() - first, SUB_KEYS.Length);
            if (count <= 0)     // 저장한 도면이 없다
            {
                CloseSubBar();
                return;
            }

            int pageCount = GetSubPageCount();
            for (int i = 0; i < count; i++) _uiSubBar.GetSlot(i).SetContent(GetSubContent(first + i));

            int current = GetCurrentSubIndex() - first;
            _uiSubBar.VisibleCount = count;
            _uiSubBar.SelectedIndex = current >= 0 && current < count ? current : -1;
            _uiSubBar.CenterX = _uiHotbar.GetSlotCenterX(_subSlot);
            _uiSubBar.Title = _hotbarGroups[_subGroup].Name + (pageCount > 1 ? $"  ({_subPage + 1}/{pageCount} 쪽, - = 다음 쪽)" : "") + "   적힌 키를 누르면 고름";
            _uiSubBar.IsVisible = true;
            _subOpenTick = Environment.TickCount;
        }

        /// <summary>펼친 묶음의 아이템 수. 도면 묶음이면 저장한 도면의 수.</summary>
        private int GetSubCount()
        {
            int[] items = _hotbarGroups[_subGroup].Items;
            return items[0] == ITEM_BLUEPRINT ? _blueprints?.All.Count ?? 0 : items.Length;
        }

        /// <summary>펼친 묶음의 쪽 수 (1 이상).</summary>
        private int GetSubPageCount()
        {
            return Math.Max(1, (GetSubCount() + SUB_KEYS.Length - 1) / SUB_KEYS.Length);
        }

        /// <summary>펼친 묶음에서 index 번째 아이템의 번호.</summary>
        private int GetSubItem(int index)
        {
            int[] items = _hotbarGroups[_subGroup].Items;
            return items[0] == ITEM_BLUEPRINT ? ITEM_BLUEPRINT : items[index];
        }

        /// <summary>펼친 묶음에서 index 번째 아이템을 세부 칸에 그릴 내용. 도면이면 그 도면의 그림과 이름을 쓴다.</summary>
        private SlotContent GetSubContent(int index)
        {
            SlotContent content = GetItemContent(GetSubItem(index));
            if (content.ItemId == ITEM_BLUEPRINT)
            {
                Blueprint blueprint = _blueprints.All[index];
                content.IconTexture = _icons.Find($"plan_{blueprint.Id}_{blueprint.Pieces.Count}");      // 번호가 같아도 고쳐 저장한 것이면 조각 수가 다르다. 새로 저장한 도면은 그림이 없다
                if (content.IconTexture == 0) content.IconTexture = _icons.Find("plan");
                content.IconLabel = GetBlueprintLabel(blueprint.Name);
                content.Tooltip = content.Caption = blueprint.Name;
            }
            return content;
        }

        /// <summary>핫바의 도면 칸을 지금 고른 도면의 그림과 이름으로 바꾼다. 새로 저장한 도면이 골라졌을 때 부른다.</summary>
        private void RefreshBlueprintSlot()
        {
            for (int i = 0; i < HOTBAR_SLOT_COUNT; i++)
            {
                ItemSlot slot = _uiHotbar.GetSlot(i);
                if (slot.ItemId != ITEM_BLUEPRINT) continue;

                SlotContent content = GetItemContent(ITEM_BLUEPRINT);
                content.Tooltip = content.Caption = _blueprints.All[_blueprintIndex].Name;
                slot.SetContent(content);
            }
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
            return itemId == ITEM_BLUEPRINT ? _blueprintIndex : Array.IndexOf(_hotbarGroups[_subGroup].Items, itemId);
        }

        /// <summary>열(0=왼쪽, 1=오른쪽)의 다음 줄 영역(패널 기준 0~1)을 돌려주고 줄 번호를 올린다.</summary>
        private Rect NextRowRect(int column)
        {
            int row = _uiRows[column]++;
            if (row >= UI_MENU_ROWS)
                Console.WriteLine($"[UI] 메뉴 줄 수({UI_MENU_ROWS})를 넘었습니다: 열 {column}, 줄 {row}");

            float inner = 1f - 2f * UI_MENU_PAD;
            float colW = (inner - (UI_MENU_COLUMNS - 1) * UI_MENU_COL_GAP) / UI_MENU_COLUMNS;
            float h = (inner - (UI_MENU_ROWS - 1) * UI_MENU_GAP) / UI_MENU_ROWS;
            float x = UI_MENU_PAD + column * (colW + UI_MENU_COL_GAP);
            float y = UI_MENU_PAD + row * (h + UI_MENU_GAP);

            return new Rect(x, y, colW, h);
        }

        /// <summary>열(기본 0=왼쪽)의 다음 줄에 버튼 하나를 만들고 Click 에 onClick 을 연결한다. tooltip 이 있으면 툴팁으로 단다.</summary>
        private UiButton AddMenuButton(string key, string text, Action onClick, string tooltip = null, int column = 0)
        {
            return AddMenuButton(key, text, onClick, tooltip, NextRowRect(column));
        }

        /// <summary>정한 자리에 버튼 하나를 만든다. 한 줄에 둘을 놓을 때 쓴다 (SplitRow).</summary>
        private UiButton AddMenuButton(string key, string text, Action onClick, string tooltip, Rect rect)
        {
            if (_uiMenu == null) return null;

            UiButton btn = _uiMenu.AddButton(key, rect, text);
            btn.TooltipText = tooltip;

            if (onClick != null)
                btn.Click += b => onClick();   // 초기화 때 한 번만 만들어지는 델리게이트

            return btn;
        }

        /// <summary>열(기본 0=왼쪽)의 다음 줄에 체크박스 하나를 만들고 Changed 에 onToggle 을 연결한다. 시작 상태는 UpdateUi 가 맞춘다.</summary>
        private UiCheckBox AddMenuCheck(string key, string text, Action onToggle, string tooltip = null, int column = 0)
        {
            return AddMenuCheck(key, text, onToggle, tooltip, NextRowRect(column));
        }

        /// <summary>정한 자리에 체크박스 하나를 만든다. 한 줄에 둘을 놓을 때 쓴다 (SplitRow).</summary>
        private UiCheckBox AddMenuCheck(string key, string text, Action onToggle, string tooltip, Rect rect)
        {
            if (_uiMenu == null) return null;

            UiCheckBox chk = _uiMenu.AddCheckBox(key, rect, text);
            chk.TooltipText = tooltip;

            if (onToggle != null)
                chk.Changed += c => onToggle();   // 사용자 조작일 때만 불린다

            return chk;
        }

        /// <summary>셋째 열 다음 줄에 설명 글자(세로 가운데 정렬)를 만든다.</summary>
        private TextControl AddMenuCaption(string key, string text)
        {
            if (_uiMenu == null) return null;

            Rect r = NextRowRect(2);
            TextControl caption = _uiMenu.AddText(key, text, r.X, r.Y, r.W, r.H, 32, UI_CAPTION_FONT);
            caption.VAlign = UiVAlign.Middle;
            return caption;
        }

        /// <summary>줄 하나를 옆으로 고르게 나눈 것 가운데 index 번째.</summary>
        private static Rect SplitRow(Rect row, int index, int count)
        {
            float width = row.W / count;
            return new Rect(row.X + index * width, row.Y, width, row.H);
        }
    }
}