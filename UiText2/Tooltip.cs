using System;

namespace UiText2
{
    /// <summary>
    /// 글자 폭에 맞춘 말풍선. 입력은 통과시킨다(히트테스트에 걸리지 않는다).
    /// UiRoot 가 Overlay 에 하나를 두고 재사용한다. Show 로 커서 근처에 표시하고 Hide 로 숨긴다.
    /// 화면 가장자리에서는 안쪽으로 밀리고, 아래가 넘치면 커서 위로 뒤집힌다.
    /// </summary>
    public class Tooltip : UiControl
    {
        // ── 상수 ──
        private const float HEIGHT = 0.032f;           // 말풍선 높이 (화면 높이 대비)
        private const float PAD_X = 0.008f;            // 좌우 여백 (화면 너비 대비)
        private const float CURSOR_OFFSET_X = 0.010f;  // 커서에서 오른쪽으로 띄우는 거리 (화면 너비 대비)
        private const float CURSOR_OFFSET_Y = 0.030f;  // 커서에서 아래로 띄우는 거리 (화면 높이 대비)
        private const float FLIP_GAP = 0.008f;         // 위로 뒤집을 때 커서와의 간격 (화면 높이 대비)

        // ── 멤버변수 ──
        private readonly TextControl _label;   // 글자
        private UiStyle _style;                // 외형 (null 이 되지 않는다)
        private Rect _box;                     // 표시 영역 (화면 0~1)
        private bool _shown;                   // 표시 중인가
        private float _appliedTextRatio = -1f; // 라벨 FontSize 에 반영한 TextHeightRatio

        // ── 속성 ──

        /// <summary>외형. null 을 넣으면 UiStyle.Default.</summary>
        public UiStyle Style
        {
            get { return _style; }
            set { _style = value ?? UiStyle.Default; }
        }

        /// <summary>표시 중인가.</summary>
        public bool IsShown
        {
            get { return _shown; }
        }

        // ── 생성자 ──

        /// <param name="maxChars">최대 글자 수(메시 버퍼 크기). 더 긴 설명은 잘린다.</param>
        public Tooltip(string name = "tooltip", int maxChars = 128)
            : base(name)
        {
            IsVisible = false;
            _style = UiStyle.Default;

            _label = new TextControl(name + "_label", maxChars, 1f);
            _label.HAlign = UiHAlign.Left;
            _label.VAlign = UiVAlign.Middle;
            _label.FontFamily = FontFamilySet.Fallback;
        }

        // ── 공개함수 ──

        /// <summary>글자를 넣고 커서(0~1) 근처에 표시한다. 같은 프레임에 그려지도록 바로 Arrange 한다.</summary>
        public void Show(string text, float cursorX, float cursorY)
        {
            _label.SetText(text ?? string.Empty);
            SyncFontSize();

            float w = _label.MeasureWidth(HEIGHT) + 2f * PAD_X;
            if (w > 1f) w = 1f;
            float h = HEIGHT;

            float x = cursorX + CURSOR_OFFSET_X;
            float y = cursorY + CURSOR_OFFSET_Y;

            if (x + w > 1f) x = 1f - w;                    // 오른쪽이 넘치면 안쪽으로
            if (x < 0f) x = 0f;
            if (y + h > 1f) y = cursorY - FLIP_GAP - h;    // 아래가 넘치면 커서 위로
            if (y < 0f) y = 0f;

            _box = new Rect(x, y, w, h);
            _shown = true;
            IsVisible = true;
            Arrange(Rect.Full);
        }

        /// <summary>숨긴다.</summary>
        public void Hide()
        {
            _shown = false;
            IsVisible = false;
        }

        /// <summary>World 를 표시 영역으로 정하고 라벨을 배치한다(부모 영역은 쓰지 않는다).</summary>
        public override void Arrange(Rect parentWorld)
        {
            World = _box;
            _label.Arrange(new Rect(_box.X + PAD_X, _box.Y, _box.W - 2f * PAD_X, _box.H));
        }

        /// <summary>배경 → 테두리 → 글자 순으로 그린다.</summary>
        public override void Render()
        {
            if (!_shown || !IsVisible) return;

            Rect world = World;
            if (world.W <= 0f || world.H <= 0f) return;

            UiStyle style = _style;
            RectRenderer rr = RectRenderer.Shared;

            rr.Draw(world, style.BackColors.Normal);
            if (style.BorderThickness > 0f)
                rr.DrawOutline(world, style.BorderColors.Normal, style.BorderThickness);

            _label.Color = style.TextColors.Normal;
            _label.Render();
        }

        public override void Dispose()
        {
            _label.Dispose();
        }

        // ── 비공개함수 ──

        /// <summary>스타일의 TextHeightRatio 가 바뀌었으면 라벨 FontSize 를 다시 계산한다.</summary>
        private void SyncFontSize()
        {
            float ratio = _style.TextHeightRatio;
            if (ratio == _appliedTextRatio) return;

            _appliedTextRatio = ratio;
            // 라벨 높이 = 말풍선 높이, 글자 높이 = FontSize × LINE_HEIGHT × 라벨 높이
            _label.FontSize = ratio > 0f ? (float)(ratio / TextMeshCreator.LINE_HEIGHT) : 0f;
        }
    }
}