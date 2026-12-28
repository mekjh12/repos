using OpenGL;
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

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

        /// <summary>
        /// 커서를 제자리에 잡아 둔 채 움직인 만큼 카메라를 돌린다. 커서를 되돌릴 때 오는 이동은 움직인 거리가 0 이라 돌지 않는다
        /// </summary>
        private void RotateWithHeldCursor(MouseEventArgs e)
        {
            // 창 밖에서 떼거나 다른 창으로 넘어가면 버튼을 뗀 것을 알 수 없다
            if ((MouseButtons & MouseButtons.Right) == 0)
            {
                MouseMode = MOUSE_GAME_MODE.NONE;
                return;
            }

            int deltaX = e.X - _heldCursor.X, deltaY = e.Y - _heldCursor.Y;
            if (deltaX == 0 && deltaY == 0) return;

            _camera?.Yaw(-deltaX * MouseSensitivity);
            _camera?.Pitch(deltaY * MouseSensitivity);
            Cursor.Position = PointToScreen(_heldCursor);
            Mouse.PrevPosition = new Vertex2i(_heldCursor.X, _heldCursor.Y);
        }
    }
}