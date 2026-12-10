namespace UiText2
{
    /// <summary>
    /// 0~1 정규화 사각형.
    /// Y 축은 top-down: Y=0 이 화면 위쪽, Y=1 이 아래쪽.
    /// (RectRenderer.Draw 의 y0 = 1 - Y*2 와 일치)
    /// </summary>
    public struct Rect
    {
        public float X, Y, W, H;

        public Rect(float x, float y, float w, float h)
        {
            X = x; Y = y; W = w; H = h;
        }

        /// <summary>화면 전체</summary>
        public static readonly Rect Full = new Rect(0.0f, 0.0f, 1.0f, 1.0f);

        // ── Y 는 top-down 이므로 Y=0 쪽이 '위', Y=0.5 쪽이 '아래' ──
        // (기존 코드는 Top/Bottom 이 서로 뒤바뀌어 있었다)

        /// <summary>좌상단 1/4</summary>
        public static readonly Rect TopLeft = new Rect(0.0f, 0.0f, 0.5f, 0.5f);

        /// <summary>우상단 1/4</summary>
        public static readonly Rect TopRight = new Rect(0.5f, 0.0f, 0.5f, 0.5f);

        /// <summary>좌하단 1/4</summary>
        public static readonly Rect BottomLeft = new Rect(0.0f, 0.5f, 0.5f, 0.5f);

        /// <summary>우하단 1/4</summary>
        public static readonly Rect BottomRight = new Rect(0.5f, 0.5f, 0.5f, 0.5f);
    }
}