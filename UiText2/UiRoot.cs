using OpenGL;
using System;
using System.Collections.Generic;

namespace UiText2
{
    /// <summary>
    /// 새 UI 의 최상위. Root/Overlay 패널, 소프트웨어 커서, 입력 큐를 소유하고
    /// 프레임마다 입력 이벤트를 히트테스트해 컨트롤의 On* 함수로 전달한다.
    /// 툴팁(호버 지연 후 표시)과 모달(배경 판 + 대화상자를 Overlay 에 올려 아래 입력을 막음)도 맡는다.
    /// 한 프레임 = Update(입력·배치) → ... 게임 렌더 ... → Render(맨 마지막).
    /// GL 스레드(UI 스레드)에서만 사용한다.
    /// </summary>
    public class UiRoot : IDisposable
    {
        // ── 상수 ──
        private const string ROOT_NAME = "Root";            // 일반 UI 패널 이름
        private const string OVERLAY_NAME = "Overlay";      // 툴팁·모달·콤보 팝업용 최상위 패널 이름
        private const string TOOLTIP_NAME = "Tooltip";      // Overlay 안 툴팁 이름
        private const string BACKDROP_NAME = "modalBackdrop"; // 모달 배경 판 이름 접두사
        private const float DEFAULT_TOOLTIP_DELAY = 0.5f;   // 툴팁이 뜨기까지 머무는 시간(초)
        private const float BACKDROP_ALPHA = 0.45f;         // 모달 배경 판의 어둡기

        // ── 구조체/내부 클래스 ──

        /// <summary>열려 있는 모달 하나(배경 판 + 대화상자).</summary>
        private sealed class ModalEntry
        {
            public Window Window;       // 대화상자
            public Panel Backdrop;      // 아래 입력을 막는 반투명 판
            public string BackdropKey;  // Overlay 안 배경 판 키
            public bool Closing;        // 닫힘 요청됨 (다음 Update 시작에 제거)
        }

        // ── 멤버변수 ──
        private UiControl _hovered;              // 지금 마우스가 올라가 있는 컨트롤
        private UiControl _captured;             // 버튼을 누른 채 붙잡고 있는 컨트롤(드래그/클릭 판정)
        private UiMouseButton _capturedButton;   // 캡처를 시작한 버튼
        private bool _wasInputEnabled;           // 지난 프레임의 IsInputEnabled (끄는 순간 감지용)
        private float _lastX;                    // 마지막으로 처리한 커서 X (0~1)
        private float _lastY;                    // 마지막으로 처리한 커서 Y (0~1)
        private readonly List<ModalEntry> _modals = new List<ModalEntry>(); // 열린 모달 (먼저 열린 것이 앞)
        private int _modalSerial;                // 배경 판 이름 번호
        private UiControl _tooltipTarget;        // 툴팁 대기/표시 중인 컨트롤
        private float _tooltipTimer;             // _tooltipTarget 위에 머문 시간(초)
        private bool _tooltipSuppressed;         // 이 컨트롤에서는 툴팁을 더 띄우지 않는다 (눌렀을 때)

        // ── 속성 ──

        /// <summary>
        /// 가장 최근 Update 의 FrameIndex. Button.WasClicked 처럼 UiRoot 를 모르는 컨트롤이
        /// "이번 프레임"을 판별하는 데 쓴다. (UiRoot 는 하나만 쓴다는 전제)
        /// </summary>
        public static int CurrentFrame { get; private set; }

        /// <summary>일반 UI 를 담는 패널(화면 전체). 투명 배경 → 비어 있는 곳은 게임이 입력을 받는다.</summary>
        public Panel Root { get; }

        /// <summary>Root 위에 그려지는 패널(툴팁·모달·팝업). 히트테스트도 Root 보다 먼저.</summary>
        public Panel Overlay { get; }

        /// <summary>소프트웨어 커서. UI 모드이고 커서가 창 안일 때만 그려진다.</summary>
        public UiCursor Cursor { get; }

        /// <summary>입력 큐. 호스트의 WndProc 가 Input.ProcessMessage 를 호출한다. 요약은 Input.Input.</summary>
        public UiInputQueue Input { get; }

        /// <summary>툴팁 말풍선(Overlay 안, 모달보다도 위). 직접 쓸 일은 거의 없고 TooltipText 로 쓴다.</summary>
        public Tooltip Tooltip { get; }

        /// <summary>툴팁이 뜨기까지 컨트롤 위에 머물러야 하는 시간(초). 0 이하면 바로 뜬다.</summary>
        public float TooltipDelay { get; set; }

        /// <summary>Update 가 불릴 때마다 1 증가. Button.WasClicked 같은 "이번 프레임" 플래그 비교용.</summary>
        public int FrameIndex { get; private set; }

        /// <summary>UI 입력을 받는가. 호스트가 매 프레임 _isUi2dMode 로 맞춘다. false 면 UI 는 보이기만 한다.</summary>
        public bool IsInputEnabled { get; set; }

        /// <summary>UI 가 마우스를 쓰고 있는가(호버 중이거나 캡처 중). true 면 게임은 카메라 회전·휠 줌을 양보한다.</summary>
        public bool WantsMouse { get; private set; }

        /// <summary>현재 호버 중인 컨트롤(없으면 null).</summary>
        public UiControl Hovered { get { return _hovered; } }

        /// <summary>현재 캡처 중인 컨트롤(없으면 null).</summary>
        public UiControl Captured { get { return _captured; } }

        /// <summary>열려 있는(닫히는 중이 아닌) 모달이 있는가. 있으면 호스트는 UI 모드를 유지해야 한다.</summary>
        public bool HasModal
        {
            get
            {
                for (int i = 0; i < _modals.Count; i++)
                    if (!_modals[i].Closing) return true;
                return false;
            }
        }

        /// <summary>가장 위에 열려 있는(닫히는 중이 아닌) 모달 대화상자. 없으면 null.</summary>
        public Window TopModal
        {
            get
            {
                for (int i = _modals.Count - 1; i >= 0; i--)
                    if (!_modals[i].Closing) return _modals[i].Window;
                return null;
            }
        }

        // ── 생성자 ──
        public UiRoot()
        {
            Root = new Panel(ROOT_NAME);
            Overlay = new Panel(OVERLAY_NAME);
            Cursor = new UiCursor();
            Input = new UiInputQueue();
            Tooltip = new Tooltip(TOOLTIP_NAME);
            TooltipDelay = DEFAULT_TOOLTIP_DELAY;

            Overlay.Add(TOOLTIP_NAME, Tooltip);
        }

        // ── 공개함수 ──

        /// <summary>
        /// 프레임 시작에 호출. 닫힌 모달 정리 → 입력 큐 확정 → Root/Overlay Arrange → 이벤트 순서대로 처리 →
        /// 호버·상태 갱신 → 툴팁 → WantsMouse 계산. IsInputEnabled 가 false 면 호버/캡처를 풀고 끝낸다.
        /// </summary>
        public void Update(float deltaTime, IntPtr hwnd)
        {
            FrameIndex++;
            CurrentFrame = FrameIndex;
            Input.BeginFrame(hwnd, deltaTime);

            FlushClosedModals();
            Root.Arrange(Rect.Full);
            Overlay.Arrange(Rect.Full);

            if (!IsInputEnabled)
            {
                if (_wasInputEnabled)
                    ResetInputState();
                _wasInputEnabled = false;
                WantsMouse = false;
                return;
            }
            _wasInputEnabled = true;

            ValidateTargets();
            ProcessEvents();

            UiInput inp = Input.Input;
            UpdateHover(inp.X, inp.Y, inp.IsInside);
            RefreshStates();
            UpdateTooltip(deltaTime);

            WantsMouse = _hovered != null || _captured != null;
        }

        /// <summary>
        /// 프레임 맨 마지막에 호출(_blitScreen 이후). UiRenderState.Begin → Root → Overlay →
        /// (입력 활성 && 커서가 창 안이면) 커서 → End. 커서는 항상 가장 위.
        /// </summary>
        public void Render()
        {
            UiRenderState.Begin();
            try
            {
                Root.Render();
                Overlay.Render();
                UiDrag.Render();   // 끌고 있는 아이콘은 모든 UI 위, 커서 아래

                if (IsInputEnabled)
                {
                    UiInput inp = Input.Input;
                    if (inp.IsInside)
                        Cursor.Draw(inp.PixelX, inp.PixelY);
                }
            }
            finally
            {
                UiRenderState.End();
            }
        }

        /// <summary>
        /// 대화상자를 모달로 연다: Overlay 에 (화면 전체 반투명 배경 판 → 대화상자) 순으로 올려
        /// 아래 레이어(Root 등)가 입력을 받지 못하게 한다. 툴팁은 항상 그 위로 유지된다.
        /// 대화상자는 Overlay 에 붙지 않은 새 Window 여야 하고, 닫을 때는 CloseModal 을 쓴다.
        /// </summary>
        public void ShowModal(Window dialog)
        {
            if (dialog == null) throw new ArgumentNullException("dialog");

            ModalEntry entry = new ModalEntry();
            entry.Window = dialog;
            entry.BackdropKey = BACKDROP_NAME + (++_modalSerial);
            entry.Backdrop = Overlay.AddPanel(entry.BackdropKey, Rect.Full, new Vertex4f(0f, 0f, 0f, BACKDROP_ALPHA));

            Overlay.Add(dialog.Name, dialog);
            dialog.Show();
            Overlay.BringChildToFront(Tooltip);

            _modals.Add(entry);
        }

        /// <summary>
        /// 모달을 닫는다. 대화상자와 배경 판은 즉시 숨기고, 제거(Dispose)는 다음 Update 시작에 한다
        /// (버튼 클릭 처리 도중에 불려도 안전하다). 모달이 아니거나 이미 닫는 중이면 무시.
        /// </summary>
        public void CloseModal(Window dialog)
        {
            for (int i = 0; i < _modals.Count; i++)
            {
                ModalEntry entry = _modals[i];
                if (entry.Window != dialog || entry.Closing) continue;

                entry.Closing = true;
                entry.Window.IsVisible = false;
                entry.Backdrop.IsVisible = false;
                return;
            }
        }

        /// <summary>
        /// 패널·커서를 해제하고, 공용 렌더러(RectRenderer/ImageRenderer.Shared)도 함께 해제한다.
        /// 앱 종료 시 GL 컨텍스트가 살아 있을 때 한 번만 호출한다.
        /// </summary>
        public void Dispose()
        {
            _modals.Clear();
            Root.Dispose();
            Overlay.Dispose();   // 툴팁·모달도 함께 해제된다
            Cursor.Dispose();
            RectRenderer.DisposeShared();
            ImageRenderer.DisposeShared();
        }

        // ── 비공개함수 ──

        /// <summary>이번 프레임 확정 이벤트를 순서대로 처리한다.</summary>
        private void ProcessEvents()
        {
            int count = Input.EventCount;
            for (int i = 0; i < count; i++)
            {
                UiInputEvent e = Input.GetEvent(i);
                switch (e.Type)
                {
                    case UiInputEventType.Down: HandleDown(e); break;
                    case UiInputEventType.Up: HandleUp(e); break;
                    case UiInputEventType.Wheel: HandleWheel(e); break;
                    case UiInputEventType.Leave: HandleLeave(); break;
                    case UiInputEventType.CancelAll: HandleCancelAll(); break;
                }
            }
        }

        /// <summary>
        /// Down: 히트테스트 → 호버 갱신 → 유효한 대상이면 활성화 알림(대상과 모든 부모) + 캡처 + OnMouseDown.
        /// 이미 캡처 중이면 무시.
        /// </summary>
        private void HandleDown(UiInputEvent e)
        {
            if (_captured != null)
                return;

            float x = e.PixelX * UiScreen.OnePixelX;
            float y = e.PixelY * UiScreen.OnePixelY;
            _lastX = x;
            _lastY = y;

            UiControl target = HitTestAt(x, y);
            SetHovered(target);

            if (!IsValidTarget(target))
                return; // 비활성/숨김 컨트롤은 입력을 막기만 하고 반응하지 않는다

            _captured = target;
            _capturedButton = e.Button;

            // 창 앞으로 가져오기 등: 누른 컨트롤과 부모들에게 알린다 (콜백이 부모의 자식 순서를 바꿔도 부모 사슬은 그대로)
            for (UiControl c = target; c != null; c = c.Parent)
                c.OnActivate();

            target.OnMouseDown(e.Button, x, y);
        }

        /// <summary>Up: 캡처 대상에 OnMouseUp. 같은 위치 히트 결과가 캡처 대상이면 OnClick. 캡처 해제.</summary>
        private void HandleUp(UiInputEvent e)
        {
            if (_captured == null || e.Button != _capturedButton)
                return;

            float x = e.PixelX * UiScreen.OnePixelX;
            float y = e.PixelY * UiScreen.OnePixelY;
            _lastX = x;
            _lastY = y;

            UiControl cap = _captured;
            cap.OnMouseUp(e.Button, x, y);

            UiControl hit = HitTestAt(x, y);
            bool click = hit == cap && IsValidTarget(cap);

            // 콜백 중 컨트롤이 제거돼도 안전하도록 캡처를 먼저 푼다
            _captured = null;
            _capturedButton = UiMouseButton.None;
            SetFlag(cap, UiControlState.Pressed, false);

            SetHovered(hit);

            if (click)
                cap.OnClick(e.Button);
        }

        /// <summary>Wheel: 호버 대상부터 OnMouseWheel 이 true 를 반환할 때까지 부모로 올라간다.</summary>
        private void HandleWheel(UiInputEvent e)
        {
            if (_captured == null)
            {
                float x = e.PixelX * UiScreen.OnePixelX;
                float y = e.PixelY * UiScreen.OnePixelY;
                SetHovered(HitTestAt(x, y));
            }

            for (UiControl c = _hovered; c != null; c = c.Parent)
            {
                if (!c.IsEffectivelyEnabled)
                    continue;
                if (c.OnMouseWheel(e.WheelNotches))
                    break;
            }
        }

        /// <summary>Leave: 호버 해제. 캡처는 유지(창 밖 드래그).</summary>
        private void HandleLeave()
        {
            SetHovered(null);
        }

        /// <summary>CancelAll: 캡처 대상에 OnMouseUp(클릭 아님) 후 해제.</summary>
        private void HandleCancelAll()
        {
            ReleaseCapture(true);
        }

        /// <summary>현재 커서 위치로 호버 대상을 갱신(바뀔 때만 Enter/Leave), 캡처 중이면 OnMouseMove.</summary>
        private void UpdateHover(float x, float y, bool inside)
        {
            UiControl target = inside ? HitTestAt(x, y) : null;

            // 캡처 중에는 캡처 대상만 호버로 취급한다(드래그 중 다른 컨트롤이 반응하지 않도록)
            if (_captured != null && target != _captured)
                target = null;

            SetHovered(target);

            if (_captured != null && (x != _lastX || y != _lastY))
                _captured.OnMouseMove(x, y);

            _lastX = x;
            _lastY = y;
        }

        /// <summary>호버 대상을 바꾸고 Leave/Enter 를 전달한다.</summary>
        private void SetHovered(UiControl target)
        {
            if (target == _hovered)
                return;

            UiControl old = _hovered;
            _hovered = target;

            if (old != null)
            {
                SetFlag(old, UiControlState.Hover, false);
                old.OnMouseLeave();
            }
            if (target != null)
            {
                SetFlag(target, UiControlState.Hover, true);
                target.OnMouseEnter();
            }
        }

        /// <summary>
        /// 툴팁 갱신. 호버 대상이 바뀌면 시간을 다시 재고, TooltipText 가 있는 컨트롤 위에 TooltipDelay 만큼 머물면 띄운다.
        /// 마우스를 누르면(캡처) 그 컨트롤에서는 더 띄우지 않는다. 컨트롤을 벗어나면 숨긴다.
        /// </summary>
        private void UpdateTooltip(float deltaTime)
        {
            UiControl target = _hovered;

            if (target != _tooltipTarget)
            {
                _tooltipTarget = target;
                _tooltipTimer = 0f;
                _tooltipSuppressed = false;
                if (Tooltip.IsShown)
                    Tooltip.Hide();
            }

            if (_captured != null)
            {
                _tooltipSuppressed = true;
                if (Tooltip.IsShown)
                    Tooltip.Hide();
            }

            if (target == null || _tooltipSuppressed || Tooltip.IsShown)
                return;

            string text = target.TooltipText;
            if (string.IsNullOrEmpty(text))
                return;

            _tooltipTimer += deltaTime;
            if (_tooltipTimer < TooltipDelay)
                return;

            UiInput inp = Input.Input;
            Overlay.BringChildToFront(Tooltip);   // 모달·창보다 항상 위
            Tooltip.Show(text, inp.X, inp.Y);
        }

        /// <summary>닫힘 요청된 모달(대화상자 + 배경 판)을 Overlay 에서 제거(Dispose)한다. Update 시작에서만 부른다.</summary>
        private void FlushClosedModals()
        {
            for (int i = _modals.Count - 1; i >= 0; i--)
            {
                ModalEntry entry = _modals[i];
                if (!entry.Closing) continue;

                Overlay.Remove(entry.Window.Name);
                Overlay.Remove(entry.BackdropKey);
                _modals.RemoveAt(i);
            }
        }

        /// <summary>캡처를 풀고 상태 비트를 정리한다. sendUp 이면 OnMouseUp(클릭 아님)을 먼저 보낸다.</summary>
        private void ReleaseCapture(bool sendUp)
        {
            if (_captured == null)
                return;

            UiDrag.Cancel();   // 강제로 캡처를 푸는 경로(입력 취소·비활성화)에서는 드래그를 놓기 없이 끝낸다

            UiControl c = _captured;
            UiMouseButton button = _capturedButton;

            _captured = null;
            _capturedButton = UiMouseButton.None;
            SetFlag(c, UiControlState.Pressed, false);

            if (sendUp)
                c.OnMouseUp(button, _lastX, _lastY);
        }

        /// <summary>입력이 꺼지는 순간: 호버/캡처 해제, 큐 비우기, 툴팁 숨김, WantsMouse=false.</summary>
        private void ResetInputState()
        {
            ValidateTargets();
            ReleaseCapture(true);
            SetHovered(null);
            Input.Clear();
            Tooltip.Hide();
            _tooltipTarget = null;
            _tooltipTimer = 0f;
            _tooltipSuppressed = false;
            WantsMouse = false;
        }

        /// <summary>Hovered/Captured 가 제거·숨김·비활성화됐으면 해제한다(안전 장치).</summary>
        private void ValidateTargets()
        {
            if (_hovered != null)
            {
                if (!IsAttached(_hovered))
                    _hovered = null;                 // 제거된 컨트롤에는 콜백을 보내지 않는다
                else if (!_hovered.IsEffectivelyVisible)
                    SetHovered(null);
            }

            if (_captured != null)
            {
                if (!IsAttached(_captured))
                {
                    _captured = null;
                    _capturedButton = UiMouseButton.None;
                }
                else if (!_captured.IsEffectivelyVisible || !_captured.IsEffectivelyEnabled)
                {
                    ReleaseCapture(true);
                }
            }

            if (_tooltipTarget != null && !IsAttached(_tooltipTarget))
                _tooltipTarget = null;               // 제거된 컨트롤의 툴팁 대상 해제 (다음 UpdateTooltip 이 숨긴다)
        }

        /// <summary>캡처 대상의 Pressed 비트를 갱신한다(캡처 대상 위에 있을 때만 눌림).</summary>
        private void RefreshStates()
        {
            if (_captured != null)
                SetFlag(_captured, UiControlState.Pressed, _hovered == _captured);
        }

        /// <summary>Overlay → Root 순으로 히트테스트해 가장 위의 컨트롤을 찾는다.</summary>
        private UiControl HitTestAt(float x, float y)
        {
            UiControl hit = Overlay.HitTest(x, y);
            if (hit != null)
                return hit;
            return Root.HitTest(x, y);
        }

        /// <summary>대상이 클릭을 받을 수 있는가(보임 && 켜짐).</summary>
        private bool IsValidTarget(UiControl c)
        {
            return c != null && c.IsEffectivelyVisible && c.IsEffectivelyEnabled;
        }

        /// <summary>컨트롤이 Root 또는 Overlay 아래에 붙어 있는가(제거되었으면 false).</summary>
        private bool IsAttached(UiControl c)
        {
            UiControl top = c;
            while (top.Parent != null)
                top = top.Parent;
            return top == Root || top == Overlay;
        }

        // ── 정적함수 ──

        /// <summary>컨트롤 상태 비트 하나를 켜거나 끈다(Disabled 는 State 가 계산하므로 건드리지 않는다).</summary>
        private static void SetFlag(UiControl c, UiControlState flag, bool on)
        {
            UiControlState s = c.State;
            c.State = on ? (s | flag) : (s & ~flag);
        }
    }
}