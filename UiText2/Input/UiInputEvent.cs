namespace UiText2
{
    /// <summary>입력 큐에 기록되는 이벤트 1건. 값 형식이라 할당이 없다.</summary>
    public struct UiInputEvent
    {
        // ── 멤버변수 ──
        public UiInputEventType Type; // 이벤트 종류
        public UiMouseButton Button;  // Down/Up 의 버튼 (그 외 None)
        public int PixelX;            // 클라이언트 기준 X 픽셀 (좌상단 0,0)
        public int PixelY;            // 클라이언트 기준 Y 픽셀
        public int WheelNotches;      // Wheel 의 노치 수 (위로 +, 아래로 -)
        public bool Ctrl;             // 발생 시점의 Ctrl 상태
        public bool Shift;            // 발생 시점의 Shift 상태

        // ── 생성자 ──
        public UiInputEvent(UiInputEventType type, UiMouseButton button, int pixelX, int pixelY,
                            int wheelNotches, bool ctrl, bool shift)
        {
            Type = type;
            Button = button;
            PixelX = pixelX;
            PixelY = pixelY;
            WheelNotches = wheelNotches;
            Ctrl = ctrl;
            Shift = shift;
        }
    }
}