using System;
using System.Runtime.InteropServices;

namespace UiText2
{
    /// <summary>Win32 마우스 메시지 상수, P/Invoke, lParam/wParam 해석 도우미. UiText2 가 WinForms 에 의존하지 않도록 값만 다룬다.</summary>
    public static class UiNative
    {
        // ── 상수 ──
        public const int WM_KILLFOCUS = 0x0008;        // 포커스 상실
        public const int WM_MOUSEMOVE = 0x0200;        // 이동 (기록하지 않음, 참고용)
        public const int WM_LBUTTONDOWN = 0x0201;      // 왼쪽 누름
        public const int WM_LBUTTONUP = 0x0202;        // 왼쪽 뗌
        public const int WM_LBUTTONDBLCLK = 0x0203;    // 왼쪽 더블클릭 (Down 으로 취급)
        public const int WM_RBUTTONDOWN = 0x0204;      // 오른쪽 누름
        public const int WM_RBUTTONUP = 0x0205;        // 오른쪽 뗌
        public const int WM_RBUTTONDBLCLK = 0x0206;    // 오른쪽 더블클릭 (Down 으로 취급)
        public const int WM_MBUTTONDOWN = 0x0207;      // 가운데 누름
        public const int WM_MBUTTONUP = 0x0208;        // 가운데 뗌
        public const int WM_MBUTTONDBLCLK = 0x0209;    // 가운데 더블클릭 (Down 으로 취급)
        public const int WM_MOUSEWHEEL = 0x020A;       // 휠 (lParam 은 스크린 좌표!)
        public const int WM_CAPTURECHANGED = 0x0215;   // 캡처 변경 (lParam = 새 캡처 창)
        public const int WM_MOUSELEAVE = 0x02A3;       // 마우스가 클라이언트를 떠남
        public const int WHEEL_DELTA = 120;            // 휠 1노치 단위
        public const int MK_LBUTTON = 0x0001;          // wParam 플래그: 왼쪽 눌림
        public const int MK_RBUTTON = 0x0002;          // wParam 플래그: 오른쪽 눌림
        public const int MK_SHIFT = 0x0004;            // wParam 플래그: Shift
        public const int MK_CONTROL = 0x0008;          // wParam 플래그: Ctrl
        public const int MK_MBUTTON = 0x0010;          // wParam 플래그: 가운데 눌림

        // ── 구조체 ──
        [StructLayout(LayoutKind.Sequential)]
        public struct POINT
        {
            public int X; // 가로
            public int Y; // 세로
        }

        // ── 정적함수 ──

        /// <summary>스크린 좌표의 현재 커서 위치를 얻는다.</summary>
        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT point);

        /// <summary>스크린 좌표를 해당 창의 클라이언트 좌표로 바꾼다.</summary>
        [DllImport("user32.dll")]
        private static extern bool ScreenToClient(IntPtr hWnd, ref POINT point);

        /// <summary>현재 커서 위치를 hwnd 클라이언트 기준 픽셀로 얻는다. 실패하면 false.</summary>
        public static bool GetCursorClient(IntPtr hwnd, out int x, out int y)
        {
            x = 0;
            y = 0;
            if (hwnd == IntPtr.Zero)
                return false;

            POINT p;
            if (!GetCursorPos(out p))
                return false;
            if (!ScreenToClient(hwnd, ref p))
                return false;

            x = p.X;
            y = p.Y;
            return true;
        }

        /// <summary>lParam 의 X (부호 있는 16비트 — 창 밖 드래그 시 음수).</summary>
        public static int GetX(IntPtr lParam)
        {
            return (short)(lParam.ToInt64() & 0xFFFF);
        }

        /// <summary>lParam 의 Y (부호 있는 16비트).</summary>
        public static int GetY(IntPtr lParam)
        {
            return (short)((lParam.ToInt64() >> 16) & 0xFFFF);
        }

        /// <summary>wParam 상위 워드의 휠 델타(120 단위, 부호 있음).</summary>
        public static int GetWheelDelta(IntPtr wParam)
        {
            return (short)((wParam.ToInt64() >> 16) & 0xFFFF);
        }

        /// <summary>wParam 에 Ctrl 이 포함되어 있는가.</summary>
        public static bool IsCtrl(IntPtr wParam)
        {
            return (wParam.ToInt64() & MK_CONTROL) != 0;
        }

        /// <summary>wParam 에 Shift 가 포함되어 있는가.</summary>
        public static bool IsShift(IntPtr wParam)
        {
            return (wParam.ToInt64() & MK_SHIFT) != 0;
        }
    }
}