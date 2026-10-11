using OpenGL;
using System;

namespace UiText2
{
    /// <summary>
    /// 텍스트 하나를 소유하는 UI 컨트롤.
    /// </summary>
    public class TextControl : UiControl
    {
        // GL 컨텍스트/셰이더 등록보다 먼저 static 생성자가 돌지 않도록 lazy 초기화.
        private static FontRenderer _fontRenderer;
        private static FontRenderer Renderer
            => _fontRenderer ?? (_fontRenderer = new FontRenderer());

        private readonly Text _text;

        public int ActiveVertexCount => _text.ActiveVertexCount;

        public FontFamily FontFamily
        {
            get => _text.FontFamily;
            set => _text.FontFamily = value;
        }

        public Vertex4f Color
        {
            get => _text.Color;
            set => _text.Color = value;
        }

        public string Value => _text.Value;

        public TextControl(string name, int maxChars = 64, float fontSize = 1.0f)
            : base(name)
        {
            _text = new Text(name, maxChars, fontSize);
        }

        /// <summary>string 으로 설정. (Text.SetText 에 위임 — 중복 구현 제거)</summary>
        public void SetText(string text, float boundsH = 1.0f)
            => _text.SetText(text, boundsH);

        /// <summary>char[] 로 설정. string 할당이 발생하지 않는다.</summary>
        public void SetText(char[] source, int length, float boundsH = 1.0f)
            => _text.SetText(source, length, boundsH);

        public override void Render(Rect parentBounds)
        {
            if (!IsVisible) return;
            Rect world = ResolveWorld(parentBounds);
            Renderer.Render(_text, world);
        }

        public void Rebuild()
        {
            _text.FontFamily?.Apply(_text, Bounds.H);
        }

        public override void Dispose()
        {
            _text.Dispose();
        }
    }
}