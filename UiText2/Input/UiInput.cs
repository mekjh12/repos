namespace UiText2
{
    /// <summary>한 프레임의 입력 요약. 게임 쪽 폴링용(이벤트 순서/위치는 UiInputQueue 이벤트 목록을 쓴다).</summary>
    public struct UiInput
    {
        // ── 멤버변수 ──
        public int PixelX;                // 클라이언트 기준 커서 X 픽셀
        public int PixelY;                // 클라이언트 기준 커서 Y 픽셀
        public float X;                   // 정규화 X (0~1, 좌 → 우)
        public float Y;                   // 정규화 Y (0~1, 위 → 아래)
        public bool IsInside;             // 커서가 클라이언트 영역 안인가
        public UiMouseButton ButtonsDown; // 현재 눌려 있는 버튼
        public UiMouseButton Pressed;     // 이번 프레임에 새로 눌린 버튼
        public UiMouseButton Released;    // 이번 프레임에 뗀 버튼
        public int WheelNotches;          // 이번 프레임 휠 노치 합계
        public bool Ctrl;                 // 마지막으로 관찰된 Ctrl 상태
        public bool Shift;                // 마지막으로 관찰된 Shift 상태
        public float DeltaTime;           // 이번 프레임 경과 시간(초)

        // ── 공개함수 ──

        /// <summary>해당 버튼이 지금 눌려 있는가.</summary>
        public bool IsDown(UiMouseButton button)
        {
            return (ButtonsDown & button) != UiMouseButton.None;
        }

        /// <summary>해당 버튼이 이번 프레임에 눌렸는가.</summary>
        public bool WasPressed(UiMouseButton button)
        {
            return (Pressed & button) != UiMouseButton.None;
        }

        /// <summary>해당 버튼이 이번 프레임에 떼어졌는가.</summary>
        public bool WasReleased(UiMouseButton button)
        {
            return (Released & button) != UiMouseButton.None;
        }
    }
}