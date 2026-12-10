using System;

namespace UiText2
{
    /// <summary>
    /// WndProc 에서 받은 마우스 메시지를 고정 링버퍼에 기록하고, 프레임 시작에 확정해 UiRoot 에 넘긴다.
    /// WndProc 와 렌더 루프가 같은 UI 스레드이므로 lock 이 없다. 할당 없음.
    /// </summary>
    public class UiInputQueue
    {
        // ── 상수 ──
        private const int CAPACITY = 64; // 링버퍼 크기 (넘치면 가장 오래된 것부터 버림)

        // ── 멤버변수 ──
        private readonly UiInputEvent[] _ring = new UiInputEvent[CAPACITY];  // 메시지 도착 순으로 기록되는 대기 이벤트
        private int _ringHead;                                               // 가장 오래된 이벤트 위치
        private int _ringCount;                                              // 대기 이벤트 개수
        private readonly UiInputEvent[] _frame = new UiInputEvent[CAPACITY]; // BeginFrame 에서 확정된 이번 프레임 이벤트
        private int _frameCount;                                             // 확정된 이벤트 개수
        private IntPtr _hwnd;                                                // 마지막으로 받은 창 핸들 (캡처 판정/좌표 변환용)
        private int _lastX;                                                  // 마지막 커서 X 픽셀 (클라이언트)
        private int _lastY;                                                  // 마지막 커서 Y 픽셀 (클라이언트)
        private UiMouseButton _buttonsDown;                                  // 누적 버튼 상태
        private UiMouseButton _pressedAccum;                                 // 이번 프레임 Pressed 누적
        private UiMouseButton _releasedAccum;                                // 이번 프레임 Released 누적
        private int _wheelAccum;                                             // 이번 프레임 휠 노치 누적
        private int _wheelRemainder;                                         // 120 미만 고해상도 휠 델타 나머지
        private bool _ctrl;                                                  // 마지막 관찰 Ctrl
        private bool _shift;                                                 // 마지막 관찰 Shift
        private UiInput _input;                                              // 확정된 프레임 요약

        // ── 속성 ──

        /// <summary>이번 프레임에 확정된 이벤트 개수.</summary>
        public int EventCount { get { return _frameCount; } }

        /// <summary>이번 프레임 입력 요약(게임 쪽 폴링용).</summary>
        public UiInput Input { get { return _input; } }

        // ── 생성자 ──
        public UiInputQueue()
        {
        }

        // ── 공개함수 ──

        /// <summary>
        /// GlControl3.WndProc 에서 호출. 버튼 Down/Up(더블클릭은 Down), 휠, MouseLeave,
        /// 캡처 상실(lParam 이 자기 창이 아닐 때), 포커스 상실만 기록하고 나머지는 무시한다.
        /// </summary>
        public void ProcessMessage(int msg, IntPtr wParam, IntPtr lParam)
        {
            switch (msg)
            {
                case UiNative.WM_LBUTTONDOWN:
                case UiNative.WM_LBUTTONDBLCLK:
                case UiNative.WM_RBUTTONDOWN:
                case UiNative.WM_RBUTTONDBLCLK:
                case UiNative.WM_MBUTTONDOWN:
                case UiNative.WM_MBUTTONDBLCLK:
                    {
                        UiMouseButton button = ToButton(msg);
                        _ctrl = UiNative.IsCtrl(wParam);
                        _shift = UiNative.IsShift(wParam);
                        _lastX = UiNative.GetX(lParam);
                        _lastY = UiNative.GetY(lParam);
                        _buttonsDown |= button;
                        _pressedAccum |= button;
                        Push(new UiInputEvent(UiInputEventType.Down, button, _lastX, _lastY, 0, _ctrl, _shift));
                        break;
                    }

                case UiNative.WM_LBUTTONUP:
                case UiNative.WM_RBUTTONUP:
                case UiNative.WM_MBUTTONUP:
                    {
                        UiMouseButton button = ToButton(msg);
                        _ctrl = UiNative.IsCtrl(wParam);
                        _shift = UiNative.IsShift(wParam);
                        _lastX = UiNative.GetX(lParam);
                        _lastY = UiNative.GetY(lParam);
                        _buttonsDown &= ~button;
                        _releasedAccum |= button;
                        Push(new UiInputEvent(UiInputEventType.Up, button, _lastX, _lastY, 0, _ctrl, _shift));
                        break;
                    }

                case UiNative.WM_MOUSEWHEEL:
                    {
                        _ctrl = UiNative.IsCtrl(wParam);
                        _shift = UiNative.IsShift(wParam);

                        // 휠 lParam 은 스크린 좌표 → 현재 커서를 클라이언트로 환산
                        int cx, cy;
                        if (UiNative.GetCursorClient(_hwnd, out cx, out cy))
                        {
                            _lastX = cx;
                            _lastY = cy;
                        }

                        _wheelRemainder += UiNative.GetWheelDelta(wParam);
                        int notches = _wheelRemainder / UiNative.WHEEL_DELTA;
                        if (notches != 0)
                        {
                            _wheelRemainder -= notches * UiNative.WHEEL_DELTA;
                            _wheelAccum += notches;
                            Push(new UiInputEvent(UiInputEventType.Wheel, UiMouseButton.None, _lastX, _lastY, notches, _ctrl, _shift));
                        }
                        break;
                    }

                case UiNative.WM_MOUSELEAVE:
                    Push(new UiInputEvent(UiInputEventType.Leave, UiMouseButton.None, _lastX, _lastY, 0, _ctrl, _shift));
                    break;

                case UiNative.WM_CAPTURECHANGED:
                    // 자기 창이 새 캡처를 얻은 경우는 무시. 눌린 버튼이 없으면(정상적인 Up 뒤의 해제) 무시.
                    if (_hwnd != IntPtr.Zero && lParam != _hwnd && _buttonsDown != UiMouseButton.None)
                    {
                        _buttonsDown = UiMouseButton.None;
                        Push(new UiInputEvent(UiInputEventType.CancelAll, UiMouseButton.None, _lastX, _lastY, 0, _ctrl, _shift));
                    }
                    break;

                case UiNative.WM_KILLFOCUS:
                    if (_buttonsDown != UiMouseButton.None)
                    {
                        _buttonsDown = UiMouseButton.None;
                        Push(new UiInputEvent(UiInputEventType.CancelAll, UiMouseButton.None, _lastX, _lastY, 0, _ctrl, _shift));
                    }
                    break;
            }
        }

        /// <summary>
        /// 프레임 시작에 호출. 커서 위치를 GetCursorPos+ScreenToClient 로 재샘플하고,
        /// 대기 이벤트를 이번 프레임 목록으로 확정한 뒤 UiInput 요약을 만든다.
        /// hwnd 는 핸들 재생성에 대응하기 위해 매 프레임 받는다.
        /// </summary>
        public void BeginFrame(IntPtr hwnd, float deltaTime)
        {
            _hwnd = hwnd;

            int cx, cy;
            if (UiNative.GetCursorClient(hwnd, out cx, out cy))
            {
                _lastX = cx;
                _lastY = cy;
            }

            // 대기 이벤트를 도착 순서대로 이번 프레임 목록으로 복사
            for (int i = 0; i < _ringCount; i++)
                _frame[i] = _ring[(_ringHead + i) % CAPACITY];
            _frameCount = _ringCount;
            _ringHead = 0;
            _ringCount = 0;

            // 요약 확정
            _input.PixelX = _lastX;
            _input.PixelY = _lastY;
            _input.X = UiScreen.Width > 0 ? (float)_lastX / UiScreen.Width : 0f;
            _input.Y = UiScreen.Height > 0 ? (float)_lastY / UiScreen.Height : 0f;
            _input.IsInside = _lastX >= 0 && _lastY >= 0 && _lastX < UiScreen.Width && _lastY < UiScreen.Height;
            _input.ButtonsDown = _buttonsDown;
            _input.Pressed = _pressedAccum;
            _input.Released = _releasedAccum;
            _input.WheelNotches = _wheelAccum;
            _input.Ctrl = _ctrl;
            _input.Shift = _shift;
            _input.DeltaTime = deltaTime;

            _pressedAccum = UiMouseButton.None;
            _releasedAccum = UiMouseButton.None;
            _wheelAccum = 0;
        }

        /// <summary>확정된 이벤트를 순서대로 읽는다. index 는 0 ~ EventCount-1.</summary>
        public UiInputEvent GetEvent(int index)
        {
            if (index < 0 || index >= _frameCount)
                return default(UiInputEvent);
            return _frame[index];
        }

        /// <summary>대기/확정 이벤트와 눌림 상태를 모두 버린다. UI 모드가 꺼질 때 사용.</summary>
        public void Clear()
        {
            _ringHead = 0;
            _ringCount = 0;
            _frameCount = 0;
            _buttonsDown = UiMouseButton.None;
            _pressedAccum = UiMouseButton.None;
            _releasedAccum = UiMouseButton.None;
            _wheelAccum = 0;
            _wheelRemainder = 0;
            _input.ButtonsDown = UiMouseButton.None;
            _input.Pressed = UiMouseButton.None;
            _input.Released = UiMouseButton.None;
            _input.WheelNotches = 0;
        }

        // ── 비공개함수 ──

        /// <summary>링버퍼 끝에 추가. 가득 차 있으면 가장 오래된 것을 버린다.</summary>
        private void Push(UiInputEvent e)
        {
            if (_ringCount == CAPACITY)
            {
                _ringHead = (_ringHead + 1) % CAPACITY;
                _ringCount--;
            }
            _ring[(_ringHead + _ringCount) % CAPACITY] = e;
            _ringCount++;
        }

        // ── 정적함수 ──

        /// <summary>메시지 종류를 버튼 값으로 변환. 해당 없으면 None.</summary>
        private static UiMouseButton ToButton(int msg)
        {
            switch (msg)
            {
                case UiNative.WM_LBUTTONDOWN:
                case UiNative.WM_LBUTTONUP:
                case UiNative.WM_LBUTTONDBLCLK:
                    return UiMouseButton.Left;
                case UiNative.WM_RBUTTONDOWN:
                case UiNative.WM_RBUTTONUP:
                case UiNative.WM_RBUTTONDBLCLK:
                    return UiMouseButton.Right;
                case UiNative.WM_MBUTTONDOWN:
                case UiNative.WM_MBUTTONUP:
                case UiNative.WM_MBUTTONDBLCLK:
                    return UiMouseButton.Middle;
            }
            return UiMouseButton.None;
        }
    }
}