using OpenGL;
using System;

namespace UiText2
{
    /// <summary>
    /// 텍스트 하나를 소유하는 UI 컨트롤.
    /// 글자 크기는 FontSize × LINE_HEIGHT × World.H 이므로
    /// FontSize 를 1 / LINE_HEIGHT 로 두면 글자 줄 높이가 컨트롤 높이와 같다.
    /// 정렬은 World 영역 안에서 렌더 시점에 계산한다. (Text.Position 은 쓰지 않는다)
    /// 글자가 영역보다 크면 왼쪽·위쪽에 맞춰 고정한다.
    /// </summary>
    public class TextControl : UiControl
    {
        // ── 멤버변수 ─────────────────────────────────────────────────
        // GL 컨텍스트/셰이더 등록보다 먼저 static 생성자가 돌지 않도록 lazy 초기화.
        private static FontRenderer _fontRenderer;   // 공용 렌더러
        private readonly Text _text;                  // 소유한 텍스트

        // ── 속성 ─────────────────────────────────────────────────────

        private static FontRenderer Renderer
            => _fontRenderer ?? (_fontRenderer = new FontRenderer());

        /// <summary>실제로 그릴 정점 수</summary>
        public int ActiveVertexCount => _text.ActiveVertexCount;

        /// <summary>폰트. null 이면 FontFamilySet.Fallback 을 쓴다.</summary>
        public FontFamily FontFamily
        {
            get => _text.FontFamily;
            set => _text.FontFamily = value;
        }

        /// <summary>글자 색</summary>
        public Vertex4f Color
        {
            get => _text.Color;
            set => _text.Color = value;
        }

        /// <summary>글자 크기 배율. 1 / LINE_HEIGHT 면 줄 높이가 컨트롤 높이와 같다.</summary>
        public float FontSize
        {
            get => _text.FontSize;
            set => _text.FontSize = value;
        }

        /// <summary>마지막으로 string 으로 설정된 값</summary>
        public string Value => _text.Value;

        /// <summary>가로 정렬. 기본 Left.</summary>
        public UiHAlign HAlign { get; set; } = UiHAlign.Left;

        /// <summary>세로 정렬. 기본 Top.</summary>
        public UiVAlign VAlign { get; set; } = UiVAlign.Top;

        // ── 생성자 ───────────────────────────────────────────────────

        public TextControl(string name, int maxChars = 64, float fontSize = 1.0f)
            : base(name)
        {
            _text = new Text(name, maxChars, fontSize);
        }

        // ── 공개함수 ─────────────────────────────────────────────────

        /// <summary>string 으로 설정한다. (GL 호출 없음)</summary>
        public void SetText(string text)
        {
            _text.SetText(text);
        }

        /// <summary>char[] 로 설정한다. string 할당이 발생하지 않는다.</summary>
        public void SetText(char[] source, int length)
        {
            _text.SetText(source, length);
        }

        [Obsolete("boundsH 는 더 이상 쓰지 않습니다. SetText(string) 을 사용하세요.")]
        public void SetText(string text, float boundsH)
        {
            _text.SetText(text);
        }

        [Obsolete("boundsH 는 더 이상 쓰지 않습니다. SetText(char[], int) 를 사용하세요.")]
        public void SetText(char[] source, int length, float boundsH)
        {
            _text.SetText(source, length);
        }

        /// <summary>
        /// 컨트롤 높이가 height(화면 0~1)일 때 현재 글자의 가로 폭(화면 0~1)을 잰다.
        /// 현재 FontSize·FontFamily·텍스트 기준이며, 메시가 필요하므로 GL 스레드에서 부른다.
        /// 말풍선·대화상자처럼 글자에 맞춰 크기를 정할 때 쓴다. 메시를 만들 수 없으면 0.
        /// </summary>
        public float MeasureWidth(float height)
        {
            if (!_text.EnsureMesh()) return 0f;

            FontRenderer.CalcScale(_text.FontSize, height, out float scaleX, out float scaleY);
            return _text.EmWidth * scaleX;
        }

        public override void Render()
        {
            if (!IsVisible) return;

            Rect world = World;
            if (world.W <= 0f || world.H <= 0f) return;

            // 글자 폭(EmWidth)은 메시를 만든 뒤에야 알 수 있다.
            if (!_text.EnsureMesh()) return;

            FontRenderer.CalcScale(_text.FontSize, world.H, out float scaleX, out float scaleY);

            float textW = _text.EmWidth * scaleX;
            float textH = _text.EmHeight * scaleY;

            float originX;
            switch (HAlign)
            {
                case UiHAlign.Center: originX = world.X + (world.W - textW) * 0.5f; break;
                case UiHAlign.Right: originX = world.X + world.W - textW; break;
                default: originX = world.X; break;
            }
            if (originX < world.X) originX = world.X;   // 넘치면 왼쪽에 고정

            float originY;
            switch (VAlign)
            {
                case UiVAlign.Middle: originY = world.Y + (world.H - textH) * 0.5f; break;
                case UiVAlign.Bottom: originY = world.Y + world.H - textH; break;
                default: originY = world.Y; break;
            }
            if (originY < world.Y) originY = world.Y;   // 넘치면 위쪽에 고정

            Renderer.Render(_text, originX, originY, scaleX, scaleY);
        }

        [Obsolete("메시는 렌더 직전에 자동으로 만들어집니다. 호출할 필요가 없습니다.")]
        public void Rebuild()
        {
            _text.MarkDirty();
        }

        public override void Dispose()
        {
            _text.Dispose();
        }
    }
}