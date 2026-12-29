using GlWindow;
using OpenGL;
using System;
using System.Windows.Forms;
using UiText2;
using ZetaExt;

namespace csgl3d
{
    // 단축키의 표와 도움말. 표 하나가 누르는 키와 도움말을 함께 맡는다. 단축키를 더하거나 바꿀 때는 InitShortcuts 의 표만 고친다
    // - 기본 단축키(_playShortcuts) : 언제나 된다. 움직이기, 짓기, 창
    // - 개발자 키(_devShortcuts)    : 확인과 측정에 쓴다. F12 나 메뉴의 "개발자 키"를 켤 때만 된다. 켠 것은 다음에도 남는다
    // 마을, 그림자, 풀처럼 가끔 쓰는 것은 단축키를 두지 않고 메뉴(Tab)에 둔다 (FormTerrain2.Ui.cs). 태양은 메뉴와 방향키로 모두 바꾼다
    // 도움말: Alt + Enter 를 누를 때마다 기본 단축키 -> 개발자 키(켰을 때만) -> 닫기
    // Run 이 null 인 줄은 설명만 있다. 누르고 있는 키(Space, Delete, Enter)와 숫자, 마우스는 저마다의 파일에서 처리한다
    public partial class FormTerrain2
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const float HELP_X = 0.36f;          // 도움말 창 왼쪽 위치 (화면 비율)
        private const float HELP_DEV_X = 0.33f;      // 개발자 키 창 왼쪽 위치 (화면 비율)
        private const float HELP_Y = 0.05f;          // 두 창의 위쪽 위치 (화면 비율)
        private const float HELP_NAME_W = 0.13f;     // 키 이름이 차지하는 폭 (화면 비율)
        private const float HELP_TEXT_W = 0.30f;     // 도움말 설명의 폭 (화면 비율)
        private const float HELP_DEV_TEXT_W = 0.17f; // 개발자 키 설명의 폭 (화면 비율)
        private const float HELP_ROW_H = 0.0238f;    // 한 줄의 높이 (화면 비율)
        private const float HELP_PAD = 0.012f;       // 본문의 여백 (화면 비율)
        private const int HELP_CHARS = 64;           // 한 줄의 최대 글자 수
        private const float SUN_KEY_AZIMUTH = 3f;    // 방향키를 한 번 누를 때 도는 태양의 방향 (도)
        private const float SUN_KEY_ELEVATION = 0.6f;    // 방향키를 한 번 누를 때 바뀌는 태양의 고도 (도)
        private static readonly Vertex4f HELP_TITLE_COLOR = new Vertex4f(1.0f, 0.82f, 0.45f, 1f);   // 묶음 제목의 색
        private static readonly Vertex4f HELP_NAME_COLOR = new Vertex4f(0.62f, 0.82f, 1.0f, 1f);    // 키 이름의 색

        // ── 구조체 ───────────────────────────────────────────────────

        /// <summary>단축키 하나. 도움말의 한 줄이기도 하다.</summary>
        private struct Shortcut
        {
            public Keys Key;        // 누르는 키 (Ctrl, Shift, Alt 포함). None = 설명만 있는 줄
            public string Name;     // 도움말에 쓰는 키의 이름. null = 묶음의 제목
            public string Text;     // 하는 일. null = 도움말에 넣지 않는다 (여러 키를 Note 한 줄로 설명할 때)
            public Action Run;      // 누르면 부르는 것. null = 다른 곳에서 처리한다
            public bool IsRepeated; // 누르고 있는 동안 이어서 부르는가

            public Shortcut(Keys key, string name, string text, Action run, bool isRepeated = false)
            {
                Key = key;
                Name = name;
                Text = text;
                Run = run;
                IsRepeated = isRepeated;
            }
        }

        // ── 멤버변수 ─────────────────────────────────────────────────
        private Shortcut[] _playShortcuts;                      // 기본 단축키 (도움말의 순서)
        private Shortcut[] _devShortcuts;                       // 개발자 키 (도움말의 순서)
        private bool _isDevKeysOn;                              // 개발자 키를 켰는가
        private Keys _heldShortcut = Keys.None;                 // 누르고 있는 단축키. 누르고 있는 동안의 반복 입력을 거른다
        private Window _uiHelpWindow;                           // 기본 단축키 창
        private Window _uiDevHelpWindow;                        // 개발자 키 창
        private int _helpPage;                                  // 보고 있는 도움말 (0 = 닫힘, 1 = 기본 단축키, 2 = 개발자 키)

        // ── 비공개함수 ───────────────────────────────────────────────

        /// <summary>단축키의 표를 만들고 GlControl3 의 기본 단축키를 끈다. Init2d 에서 InitUi 보다 먼저 부른다.</summary>
        private void InitShortcuts()
        {
            _glControl3.UseBuiltInKeys = false;
            _glControl3.EscapeFilter = HandleEscape;
            _isDevKeysOn = IniFile.GetPrivateProfileString("sysInfo", "devKeys", "False") == "True";

            _playShortcuts = new[]
            {
                Title("움직이기"),
                Note("W A S D", "걷기"),
                Note("Space", "점프"),
                Key(Keys.Oemplus, "=", "이동 속도 바꾸기", () => SetMoveSpeed((_moveSpeedIndex + 1) % MOVE_SPEEDS.Length)),
                Note("오른쪽 버튼 끌기", "둘러보기"),
                Note("휠", "멀리, 가까이"),

                Title("쓰기"),
                Note("왼쪽 클릭", "문 여닫기, 고삐 잡기, 아니면 고른 것 쓰기"),
                Note("Enter", "문 여닫기, 고삐 잡기와 놓기, 짐 싣기"),
                Note("1 ~ 9, 0", "핫바 고르기. 펼쳐지면 숫자로 한 번 더"),
                Note("-", "펼친 칸의 다음 쪽"),
                Note("Esc", "고른 것 놓기. 고른 것이 없으면 끝내기"),

                Title("짓기"),
                Note("Ctrl + 휠", "방향. 나무, 터, 논밭, 바위, 절벽은 크기"),
                Note("Ctrl + Shift + 휠", "터와 논밭, 바위, 절벽의 방향 돌리기"),
                Note("Shift + 클릭", "붙이지 않고 놓기, 기단 쌓기"),
                Note("Shift + 클릭 (도면)", "터를 닦고 놓기"),
                Note("Shift + 클릭 (땅)", "터 되돌리기, 겨눈 논밭과 절벽 지우기"),
                Note("Delete", "겨눈 것 지우기 (떼면 지움)"),
                Note("Shift + Delete", "겨눈 건물을 낱개로 풀기"),
                Key(BLUEPRINT_SAVE_KEY, BLUEPRINT_SAVE_KEY_NAME, "겨눈 집을 도면으로 저장", RequestBlueprintSave),

                Title("태양"),
                Note("방향키 위, 아래", "태양의 고도 (0도보다 낮으면 밤)"),
                Note("방향키 왼쪽, 오른쪽", "태양의 방향"),
                HeldKey(Keys.Up, () => MoveSun(0f, SUN_KEY_ELEVATION)),
                HeldKey(Keys.Down, () => MoveSun(0f, -SUN_KEY_ELEVATION)),
                HeldKey(Keys.Left, () => MoveSun(SUN_KEY_AZIMUTH, 0f)),
                HeldKey(Keys.Right, () => MoveSun(-SUN_KEY_AZIMUTH, 0f)),

                Title("창"),
                Note("Tab", "메뉴 (마을, 절기와 시각, 그림자, 풀)"),
                Key(Keys.F1, "F1", "전체 화면", _glControl3.ToggleFullScreen),
                Key(Keys.Alt | Keys.Enter, "Alt + Enter", "도움말", ShowNextHelp),
                Key(Keys.F12, "F12", "개발자 키 켜기, 끄기", ToggleDevKeys),
            };

            _devShortcuts = new[]
            {
                Title("켜고 끄기"),
                Key(Keys.Q, "Q", "성능 표시", TogglePerfHud),
                Key(Keys.M, "M", "그림자", ToggleShadow),
                Key(Keys.Control | Keys.M, "Ctrl + M", "구조물의 그림자", ToggleStructureShadow),
                Key(Keys.R, "R", "나무", ToggleTrees),
                Key(Keys.E, "E", "들풀", TogglePlants),
                Key(Keys.Control | Keys.E, "Ctrl + E", "큰 풀의 그림자", TogglePlantShadow),
                Key(Keys.Shift | Keys.E, "Shift + E", "땅의 풀 무늬", ToggleTurf),
                Key(Keys.F, "F", "선으로 그리기", ToggleWireframe),
                Key(Keys.G, "G", "그리드", ToggleGrid),
                Key(Keys.OemQuestion, "/", "월드축", ToggleWorldAxis),
                Key(Keys.F9, "F9", "근거리 지형", () => ToggleTerrainRange(0)),
                Key(Keys.F10, "F10", "중거리 지형", () => ToggleTerrainRange(1)),
                Key(Keys.F11, "F11", "원거리 지형", () => ToggleTerrainRange(2)),
                Key(Keys.Pause, "Pause", "화면 멈추기", () => _glControl3.IsRunning = !_glControl3.IsRunning),

                Title("LOD"),
                Key(Keys.L, "L", "나무 LOD 색", () => _hudGroup.SetText("culled", _forestPass?.ToggleLodColor() ?? "나무가 없음")),
                Key(Keys.Shift | Keys.L, "Shift + L", "구조물 LOD 색", () => _hudGroup.SetText("culled", ToggleStructureLodColor())),
                Key(Keys.P, "P", "나무 LOD 고정", () => _hudGroup.SetText("culled", _forestPass?.CycleForcedLod() ?? "나무가 없음")),
                Key(Keys.Shift | Keys.P, "Shift + P", "구조물 LOD 고정", () => _hudGroup.SetText("culled", CycleStructureForcedLod())),
                Key(Keys.Shift | Keys.J, "Shift + J", "구조물의 시차", () => _hudGroup.SetText("culled", CycleStructureParallax())),
                Key(Keys.T, "T", "나무 통계", ToggleTreeStats),

                Title("가려진 것 거르기"),
                Key(Keys.H, "H", "중거리 지형", () => _hudGroup.SetText("culled", $"HiZ 컬링 {_terrainRenderer.ToggleHiZCulling()}")),
                Key(Keys.Control | Keys.H, "Ctrl + H", "구조물", ToggleStructureHiZ),
                Key(Keys.Control | Keys.Shift | Keys.H, "Ctrl + Shift + H", "나무", ToggleTreeHiZ),
                Key(Keys.Shift | Keys.H, "Shift + H", "HiZ 에 구조물 넣기", () => _hudGroup.SetText("culled", ToggleStructureOccluders())),
                Key(Keys.J, "J", "지형의 셀", () => _hudGroup.SetText("culled", $"셀 컬링 {_terrainRenderer.ToggleCellCulling()}")),

                Title("버퍼 보기"),
                Key(Keys.F2, "F2", "HiZ 깊이", () => _isVisibleHiZDepthBuffer = !_isVisibleHiZDepthBuffer),
                Key(Keys.X, "X", "HiZ 의 거친 레벨", () => ChangeHiZLevel(1)),
                Key(Keys.Shift | Keys.X, "Shift + X", "HiZ 의 고운 레벨", () => ChangeHiZLevel(-1)),
                Key(Keys.F3, "F3", "G-버퍼 네 장", () => ToggleGBufferView(GlControl3.GBufferDebugMode.Split4)),
                Key(Keys.F5, "F5", "G-버퍼 색", () => ToggleGBufferView(GlControl3.GBufferDebugMode.Albedo)),
                Key(Keys.F8, "F8", "G-버퍼 깊이", () => ToggleGBufferView(GlControl3.GBufferDebugMode.Depth)),
                Key(Keys.N, "N", "섀도맵", CycleShadowMapView),
                Key(Keys.B, "B", "그림자 디버그 색", CycleShadowDebug),

                Title("재기와 진단"),
                Key(Keys.F4, "F4", "그리는 픽셀 줄이기", CycleRenderScale),
                Key(Keys.Shift | Keys.F4, "Shift + F4", "명령을 나누어 먼저 보내기", ToggleEarlySend),
                Key(Keys.F6, "F6", "캐스케이드의 정보", () => _hudGroup.SetText("culled", _shadow.DumpCascades(_sunLight.Elevation))),
                Key(Keys.F7, "F7", "GPU 시간, 프레임의 흐름, 메모리 (콘솔)", PrintMeasurements),
                Key(Keys.Shift | Keys.F8, "Shift + F8", "구간 측정", ToggleProbe),
                Key(Keys.PageUp, "Page Up", "중거리 지형 진단", ReportMidTerrain),
                Key(Keys.Shift | Keys.B, "Shift + B", "지형 스트리밍 표시", () => _hudGroup.SetText("culled", _terrainRenderer.ToggleDebugOverlay())),
                Key(Keys.V, "V", "중거리 인덱스 읽기", () => _hudGroup.SetText("culled", _terrainRenderer.ToggleDebugReadback())),
                Key(Keys.Shift | Keys.F12, "Shift + F12", "길과 물의 SDF", DumpFeatureSdf),

                Title("물리와 캐릭터"),
                Key(Keys.C, "C", "캐릭터 몸체 보기", () => _physicsRequest = Keys.C),
                Key(Keys.K, "K", "물리 그림의 깊이 검사", TogglePhysicsDepthTest),
                Key(Keys.Control | Keys.B, "Ctrl + B", "해소기 재기 (멈춤)", RunResolverBenchmark),
                Note("Ctrl + 0", "팔 IK 시험"),
                Note("Ctrl + Shift + 0", "발 IK 시험"),
            };
        }

        /// <summary>표에 있는 단축키를 눌렀으면 부르고 true. 폼의 KeyDown 에서 부른다.</summary>
        private bool HandleShortcutKeyDown(KeyEventArgs e)
        {
            bool isFound = TryFindShortcut(_playShortcuts, e.KeyData, out Shortcut shortcut)
                || (_isDevKeysOn && _isLoaded && TryFindShortcut(_devShortcuts, e.KeyData, out shortcut));
            if (e.KeyCode == _heldShortcut && !(isFound && shortcut.IsRepeated)) return true;     // 누르고 있는 동안의 반복 입력
            if (!isFound) return false;

            _heldShortcut = e.KeyCode;
            e.SuppressKeyPress = true;     // Alt + Enter 의 경고음과 F10 의 창 메뉴를 막는다
            shortcut.Run();
            return true;
        }

        /// <summary>단축키를 뗀 것을 기억한다. 폼의 KeyUp 에서 가장 먼저 부른다.</summary>
        private void HandleShortcutKeyUp(KeyEventArgs e)
        {
            if (e.KeyCode == _heldShortcut) _heldShortcut = Keys.None;
        }

        /// <summary>개발자 키를 켜고 끈다. 다음에 켤 때도 남는다.</summary>
        private void ToggleDevKeys()
        {
            _isDevKeysOn = !_isDevKeysOn;
            IniFile.WritePrivateProfileString("sysInfo", "devKeys", _isDevKeysOn.ToString());
            if (!_isDevKeysOn && _helpPage == 2) _helpPage = 0;
            _hudGroup.SetText("culled", _isDevKeysOn ? "개발자 키 켬 (Alt + Enter 를 두 번 누르면 목록)" : "개발자 키 끔");
        }

        /// <summary>도움말을 다음 쪽으로 넘긴다 (닫힘 -> 기본 단축키 -> 개발자 키 (켰을 때만) -> 닫힘).</summary>
        private void ShowNextHelp()
        {
            if (_uiHelpWindow == null) return;

            _helpPage = (_helpPage + 1) % (_isDevKeysOn ? 3 : 2);
            if (_helpPage == 1) _uiHelpWindow.Show();
            else if (_helpPage == 2) _uiDevHelpWindow.Show();
        }

        /// <summary>도움말 창 둘을 만든다. 처음에는 숨긴다.</summary>
        private void InitHelpWindows(UiRoot ui)
        {
            _uiHelpWindow = CreateHelpWindow(ui, "uiHelp", "도움말", _playShortcuts, 1, HELP_X, HELP_TEXT_W);
            _uiHelpWindow.Closed += w => _helpPage = 0;       // 창의 X 로 닫아도 상태를 맞춘다
            _uiDevHelpWindow = CreateHelpWindow(ui, "uiDevHelp", "개발자 키", _devShortcuts, 2, HELP_DEV_X, HELP_DEV_TEXT_W);
            _uiDevHelpWindow.Closed += w => _helpPage = 0;
        }

        /// <summary>보고 있는 쪽의 창만 보이게 한다. 매 프레임 UpdateUi 에서 부른다. UI 모드가 아니어도 보인다.</summary>
        private void UpdateHelpWindows()
        {
            _uiHelpWindow.IsVisible = _helpPage == 1;
            _uiDevHelpWindow.IsVisible = _helpPage == 2;
        }

        /// <summary>설명만 있는 줄</summary>
        private static Shortcut Note(string name, string text)
        {
            return new Shortcut(Keys.None, name, text, null);
        }

        /// <summary>묶음의 제목</summary>
        private static Shortcut Title(string text)
        {
            return new Shortcut(Keys.None, null, text, null);
        }

        /// <summary>누르면 run 을 부르는 단축키</summary>
        private static Shortcut Key(Keys key, string name, string text, Action run)
        {
            return new Shortcut(key, name, text, run);
        }

        /// <summary>누르고 있는 동안 run 을 이어서 부르는 단축키. 도움말에는 나오지 않으므로 Note 로 설명한다</summary>
        private static Shortcut HeldKey(Keys key, Action run)
        {
            return new Shortcut(key, null, null, run, true);
        }

        /// <summary>누른 키(Ctrl, Shift, Alt 포함)와 꼭 맞는 단축키를 찾는다. 없으면 false.</summary>
        private static bool TryFindShortcut(Shortcut[] shortcuts, Keys keyData, out Shortcut found)
        {
            for (int i = 0; i < shortcuts.Length; i++)
            {
                if (shortcuts[i].Run == null || shortcuts[i].Key != keyData) continue;

                found = shortcuts[i];
                return true;
            }
            found = default(Shortcut);
            return false;
        }

        /// <summary>표를 읽어 도움말 창을 만든다. 높이는 줄 수로 정한다. 여러 열이면 묶음의 제목에서 열을 바꾼다.</summary>
        private static Window CreateHelpWindow(UiRoot ui, string name, string title, Shortcut[] rows, int columns, float x, float textWidth)
        {
            rows = Array.FindAll(rows, r => r.Text != null);

            // 열마다의 첫 줄. 줄 수가 고르게 되는 제목에서 나눈다
            int split = rows.Length;
            if (columns == 2)
            {
                for (int i = 1; i < rows.Length; i++)
                    if (rows[i].Name == null && Math.Abs(i * 2 - rows.Length) < Math.Abs(split * 2 - rows.Length)) split = i;
            }
            int rowCount = Math.Max(split, rows.Length - split);

            float columnWidth = HELP_NAME_W + textWidth;
            float width = columns * columnWidth + HELP_PAD * 2.0f;
            float height = rowCount * HELP_ROW_H + HELP_PAD * 2.0f;
            Window window = ui.Root.AddWindow(name, new Rect(x, HELP_Y, width, height + Window.TITLE_HEIGHT), title);
            window.IsVisible = false;

            for (int i = 0; i < rows.Length; i++)
            {
                bool isSecond = i >= split;
                float left = HELP_PAD + (isSecond ? columnWidth : 0.0f);
                float top = (HELP_PAD + (isSecond ? i - split : i) * HELP_ROW_H) / height;
                if (rows[i].Name == null)
                {
                    AddHelpText(window, "title" + i, rows[i].Text, left / width, top, columnWidth / width, HELP_ROW_H / height, HELP_TITLE_COLOR);
                    continue;
                }
                AddHelpText(window, "name" + i, rows[i].Name, (left + HELP_PAD) / width, top, HELP_NAME_W / width, HELP_ROW_H / height, HELP_NAME_COLOR);
                AddHelpText(window, "text" + i, rows[i].Text, (left + HELP_NAME_W) / width, top, textWidth / width, HELP_ROW_H / height, new Vertex4f(1f, 1f, 1f, 1f));
            }
            return window;
        }

        /// <summary>도움말 창의 본문에 글자 한 토막을 더한다. 자리는 본문 기준 0 ~ 1 이다.</summary>
        private static void AddHelpText(Window window, string name, string text, float x, float y, float w, float h, Vertex4f color)
        {
            TextControl line = window.Content.AddText(name, text, x, y, w, h, HELP_CHARS, UI_CAPTION_FONT);
            line.VAlign = UiVAlign.Middle;
            line.Color = color;
        }
    }
}