using System;
using System.Runtime.InteropServices;

namespace GlWindow
{
    public partial class GlControl3
    {
        // ==================================================================================
        //                              DllImport - 마우스 관련
        // ==================================================================================

        [DllImport("user32.dll")] private static extern int ShowCursor(bool bShow);
        [DllImport("user32.dll")] public static extern Int32 SetCursorPos(Int32 x, Int32 y);

        // ==================================================================================
        //                              입력 처리 메서드
        // ==================================================================================
        // 마우스 위치·클릭은 새 UI(UiInputQueue)가 WndProc 과 GetCursorPos 로 직접 읽는다 (Glcontrol3.uiroot.cs).

        /// <summary>
        /// 시스템 마우스 커서 표시 여부 설정
        /// </summary>
        public void ShowSystemMouse(bool bShow)
        {
            ShowCursor(bShow);
        }

        /// <summary>
        /// 마우스의 표시여부를 설정한다.
        /// </summary>
        public void SetVisibleMouse(bool isVisible)
        {
            _isMouseVisible = isVisible;
        }
    }
}