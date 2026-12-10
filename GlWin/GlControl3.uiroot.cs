using OpenGL;
using System;
using System.IO;
using System.Windows.Forms;
using UiText2;

namespace GlWindow
{
    /// <summary>
    /// GlControl3 의 새 UI(UiText2) 연결부.
    /// 입력은 WndProc 에서 직접 읽고, 갱신/그리기는 GlControl3_Render 루프에서 호출한다.
    /// </summary>
    public partial class GlControl3
    {
        // ── 상수 ──
        private const string UI_CURSOR_FILE = "cursor.png"; // 커서 PNG 파일명 (_Ui2dResourcePath 폴더 안, 없으면 기본 커서)
        private const int UI_CURSOR_HOTSPOT_X = 0;          // 커서 핫스팟 X (PNG 원본 픽셀)
        private const int UI_CURSOR_HOTSPOT_Y = 0;          // 커서 핫스팟 Y (PNG 원본 픽셀)

        // ── 멤버변수 ──
        private UiRoot _uiRoot; // 새 UI 최상위 (InitUiRoot 이전에는 null)

        // ── 속성 ──

        /// <summary>새 UI 최상위. 첫 렌더 프레임의 초기화 이후(Init2d 부터)에 사용 가능(그 전에는 null).</summary>
        public UiRoot Ui { get { return _uiRoot; } }

        // ── 공개/보호 함수 ──

        /// <summary>마우스 메시지를 UI 입력 큐에 기록한 뒤 기존 처리를 이어간다.</summary>
        protected override void WndProc(ref Message m)
        {
            UiRoot ui = _uiRoot;
            if (ui != null)
                ui.Input.ProcessMessage(m.Msg, m.WParam, m.LParam);

            base.WndProc(ref m);
        }

        /// <summary>
        /// 앱 종료 직전(GL 컨텍스트가 살아 있을 때) 호출: UiRoot 와 공용 렌더러를 해제한다.
        /// 폼의 FormClosing 맨 마지막(다른 UI 해제 뒤)과 Esc 종료 경로에서 부른다. 두 번 불러도 안전하다.
        /// </summary>
        public void DisposeUiRoot()
        {
            UiRoot ui = _uiRoot;
            _uiRoot = null;
            if (ui != null)
                ui.Dispose();
        }

        // ── 비공개함수 ──

        /// <summary>GL 준비 후, 사용자 _init2d 보다 먼저 호출. UiScreen 크기, UiRoot 생성, 커서 PNG 로드.</summary>
        private void InitUiRoot()
        {
            UiScreen.Resize(Width, Height);
            _uiRoot = new UiRoot();

            string cursorPath = Path.Combine(_Ui2dResourcePath ?? string.Empty, UI_CURSOR_FILE);
            if (!_uiRoot.Cursor.Load(cursorPath, UI_CURSOR_HOTSPOT_X, UI_CURSOR_HOTSPOT_Y))
                Console.WriteLine("[UiText2] 커서 PNG 없음 → 기본 커서 사용: " + cursorPath);
        }

        /// <summary>Resize 때 호출: UiScreen 크기를 컨트롤 크기에 맞춘다(UI 는 화면에 비례).</summary>
        private void ResizeUiRoot()
        {
            UiScreen.Resize(Width, Height);
        }

        /// <summary>
        /// 렌더 루프 앞쪽에서 호출: UI 모드와 입력을 동기화하고 UiRoot 를 갱신한다. deltaTime 은 ms.
        /// 모달이 열려 있으면 UI 모드를 강제로 켠다(대화상자가 입력을 못 받는 상태 방지).
        /// </summary>
        private void UpdateUiRoot(int deltaTime)
        {
            if (_uiRoot == null) return;

            if (_uiRoot.HasModal && !_isUi2dMode)
                ShowUi2dDialog(true);

            _uiRoot.IsInputEnabled = _isUi2dMode;
            _uiRoot.Update(deltaTime * 0.001f, Handle);
        }

        /// <summary>렌더 루프 맨 끝(_blitScreen 이후)에서 호출. 기본 프레임버퍼·채움 모드로 맞춘 뒤 UI 를 그린다.</summary>
        private void RenderUiRoot()
        {
            if (_uiRoot == null) return;

            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
            Gl.Viewport(0, 0, Width, Height);
            Gl.PolygonMode(MaterialFace.FrontAndBack, PolygonMode.Fill); // F 키 와이어프레임 모드에서도 UI 는 채워서

            _uiRoot.Render();

            Gl.PolygonMode(MaterialFace.FrontAndBack, _polygonMode);     // 3D 쪽 설정 복원
        }

        /// <summary>UI 가 마우스를 쓰고 있으면 true.</summary>
        private bool UiWantsMouse()
        {
            return _uiRoot != null && _uiRoot.WantsMouse;
        }

        /// <summary>모달 대화상자가 열려 있으면 true (이때는 Tab 으로 UI 모드를 끌 수 없다).</summary>
        private bool UiHasModal()
        {
            return _uiRoot != null && _uiRoot.HasModal;
        }
    }
}