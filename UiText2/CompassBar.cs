using OpenGL;
using System;

namespace UiText2
{
    /// <summary>
    /// # 방위띠 (CompassBar)
    /// 보고 있는 쪽을 가로띠로 보인다. 몸을 돌리면 글자와 눈금이 옆으로 흐르고, 한가운데가 지금 보는 쪽이다
    ///
    /// - 여덟 방위의 글자와 15도마다의 눈금. 양 끝으로 갈수록 옅어진다
    /// - 해가 떠 있으면 해가 있는 쪽에 점을 찍는다 (`Sun`)
    /// - 글자의 메시는 한 번만 만들고 자리만 옮긴다. 프레임마다 새로 만드는 것이 없다
    /// > 각도는 모두 나침반의 것이다: 북 = 0, 동 = 90, 남 = 180, 서 = 270
    /// </summary>
    public sealed class CompassBar : UiControl
    {
        private const float LETTER_FONT_SIZE = (float)(1.0 / TextMeshCreator.LINE_HEIGHT);  // 글자 줄 높이 = 글자 영역의 높이
        private const float VISIBLE_DEGREES = 180.0f;   // 띠의 한쪽 끝에서 다른 끝까지의 각도
        private const float TICK_DEGREES = 15.0f;       // 눈금 사이의 각도
        private const float LETTER_TOP = 0.06f;         // 글자 영역의 위 (띠의 높이 대비)
        private const float MAIN_HEIGHT = 0.68f;        // 동서남북 글자의 높이 (띠의 높이 대비)
        private const float SUB_HEIGHT = 0.50f;         // 그 사이 방위 글자의 높이 (띠의 높이 대비)
        private const float TICK_HEIGHT = 0.16f;        // 눈금의 높이 (띠의 높이 대비). 띠의 아래에 붙는다
        private const float SUN_SIZE = 0.20f;           // 해를 나타내는 점의 크기 (띠의 높이 대비)
        private const float FADE_BEGIN = 0.55f;         // 가운데에서 이만큼 벗어나면 (0 ~ 1) 옅어지기 시작한다
        private static readonly string[] NAMES = { "북", "북동", "동", "남동", "남", "남서", "서", "북서" };    // 북쪽부터 45도마다의 이름

        private readonly TextControl[] _letters = new TextControl[NAMES.Length];    // 방위의 글자

        /// <summary>보고 있는 쪽 (나침반의 도)</summary>
        public float Heading { get; set; }

        /// <summary>해가 있는 쪽 (나침반의 도). 해가 졌으면 null</summary>
        public float? Sun { get; set; }

        /// <summary>띠의 바탕색</summary>
        public Vertex4f BackColor { get; set; } = new Vertex4f(0.0f, 0.0f, 0.0f, 0.35f);

        /// <summary>글자와 눈금의 색</summary>
        public Vertex4f LetterColor { get; set; } = new Vertex4f(1.0f, 1.0f, 1.0f, 1.0f);

        /// <summary>북쪽 글자의 색</summary>
        public Vertex4f NorthColor { get; set; } = new Vertex4f(1.0f, 0.45f, 0.35f, 1.0f);

        /// <summary>해의 색</summary>
        public Vertex4f SunColor { get; set; } = new Vertex4f(1.0f, 0.85f, 0.25f, 1.0f);

        public CompassBar(string name) : base(name)
        {
            for (int i = 0; i < _letters.Length; i++)
            {
                _letters[i] = new TextControl(name + "_" + i, maxChars: 4, fontSize: LETTER_FONT_SIZE) { HAlign = UiHAlign.Center };
                _letters[i].SetText(NAMES[i]);
            }
        }

        public override void Render()
        {
            if (!IsVisible) return;

            UiRenderState.Begin();
            try
            {
                RectRenderer.Shared.Draw(World, BackColor);
                RenderTicks();
                RenderLetters();
                RenderMarks();
            }
            finally
            {
                UiRenderState.End();
            }
        }

        public override void Dispose()
        {
            for (int i = 0; i < _letters.Length; i++) _letters[i].Dispose();
        }

        /// <summary>눈금을 그린다. 글자가 있는 45도마다는 건너뛰지 않고 조금 길게 한다</summary>
        private void RenderTicks()
        {
            int first = (int)Math.Ceiling((Heading - VISIBLE_DEGREES * 0.5f) / TICK_DEGREES);
            int last = (int)Math.Floor((Heading + VISIBLE_DEGREES * 0.5f) / TICK_DEGREES);
            for (int i = first; i <= last; i++)
            {
                if (!TryPlace(i * TICK_DEGREES, out float x, out float alpha)) continue;

                float height = World.H * (i % 3 == 0 ? TICK_HEIGHT * 1.5f : TICK_HEIGHT);
                DrawBar(x, World.Y + World.H - height, height, WithAlpha(LetterColor, alpha * 0.6f));
            }
        }

        private void RenderLetters()
        {
            for (int i = 0; i < _letters.Length; i++)
            {
                if (!TryPlace(i * 360.0f / _letters.Length, out float x, out float alpha)) continue;

                bool isMain = i % 2 == 0;
                float height = World.H * (isMain ? MAIN_HEIGHT : SUB_HEIGHT);
                float width = World.H * 2.0f;       // 두 글자가 넉넉히 들어가는 폭
                float top = World.Y + World.H * (LETTER_TOP + (MAIN_HEIGHT - (isMain ? MAIN_HEIGHT : SUB_HEIGHT)) * 0.5f);
                _letters[i].Color = WithAlpha(i == 0 ? NorthColor : LetterColor, isMain ? alpha : alpha * 0.75f);
                _letters[i].Render(new Rect(x - width * 0.5f, top, width, height));
            }
        }

        /// <summary>해와, 지금 보는 쪽을 가리키는 가운데 선</summary>
        private void RenderMarks()
        {
            if (Sun.HasValue && TryPlace(Sun.Value, out float x, out float alpha))
            {
                float height = World.H * SUN_SIZE, width = height / UiScreen.Aspect;
                RectRenderer.Shared.Draw(new Rect(x - width * 0.5f, World.Y + World.H - height, width, height), WithAlpha(SunColor, alpha));
            }
            DrawBar(World.X + World.W * 0.5f, World.Y + World.H, World.H * 0.22f, NorthColor);
        }

        /// <summary>그 각도가 띠의 어디에 오는지 구한다. 띠를 벗어나면 false</summary>
        private bool TryPlace(float degrees, out float x, out float alpha)
        {
            float away = (degrees - Heading) % 360.0f;
            if (away > 180.0f) away -= 360.0f;
            else if (away < -180.0f) away += 360.0f;

            float part = away / (VISIBLE_DEGREES * 0.5f);       // -1 = 왼쪽 끝, 1 = 오른쪽 끝
            x = World.X + World.W * (0.5f + part * 0.5f);
            alpha = Math.Max(0.0f, Math.Min(1.0f, (1.0f - Math.Abs(part)) / (1.0f - FADE_BEGIN)));
            return alpha > 0.0f;
        }

        /// <summary>두 픽셀 너비의 세로 막대</summary>
        private static void DrawBar(float x, float y, float height, Vertex4f color)
        {
            RectRenderer.Shared.Draw(new Rect(x - UiScreen.OnePixelX, y, UiScreen.OnePixelX * 2.0f, height), color);
        }

        private static Vertex4f WithAlpha(Vertex4f color, float alpha) => new Vertex4f(color.x, color.y, color.z, color.w * alpha);
    }
}
