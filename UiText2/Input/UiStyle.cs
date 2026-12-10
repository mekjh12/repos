using OpenGL;

namespace UiText2
{
    /// <summary>
    /// 컨트롤의 외형 정의(상태별 색, 테두리 두께, 글자 크기 비율).
    /// 컨트롤은 참조만 하며, 바꾸려면 Clone() 한 새 인스턴스를 대입한다. 공용 Default 는 수정하지 않는다.
    /// </summary>
    public class UiStyle
    {
        // ── 구조체 ──

        /// <summary>상태별 색 4개 묶음.</summary>
        public struct StateColors
        {
            public Vertex4f Normal;   // 평상시
            public Vertex4f Hover;    // 마우스 올림
            public Vertex4f Pressed;  // 눌림
            public Vertex4f Disabled; // 비활성

            public StateColors(Vertex4f normal, Vertex4f hover, Vertex4f pressed, Vertex4f disabled)
            {
                Normal = normal;
                Hover = hover;
                Pressed = pressed;
                Disabled = disabled;
            }

            /// <summary>상태 플래그에서 색을 고른다. 우선순위: Disabled > Pressed > Hover > Normal.</summary>
            public Vertex4f Get(UiControlState state)
            {
                if ((state & UiControlState.Disabled) != 0) return Disabled;
                if ((state & UiControlState.Pressed) != 0) return Pressed;
                if ((state & UiControlState.Hover) != 0) return Hover;
                return Normal;
            }
        }

        // ── 멤버변수 ──
        private static readonly UiStyle _default = new UiStyle(); // 공용 기본 스타일

        // ── 속성 ──

        /// <summary>공용 기본 스타일. 수정하지 말고 Clone() 해서 쓴다.</summary>
        public static UiStyle Default { get { return _default; } }

        /// <summary>배경색(상태별).</summary>
        public StateColors BackColors { get; set; }

        /// <summary>테두리 색(상태별).</summary>
        public StateColors BorderColors { get; set; }

        /// <summary>글자 색(상태별).</summary>
        public StateColors TextColors { get; set; }

        /// <summary>강조색(상태별). 체크 표시·라디오 점·슬라이더 채움/손잡이에 쓴다.</summary>
        public StateColors AccentColors { get; set; }

        /// <summary>테두리 두께. 화면 높이 대비 비율(RectRenderer.DrawOutline 과 같은 단위). 0 이면 테두리 없음.</summary>
        public float BorderThickness { get; set; }

        /// <summary>글자 높이 / 컨트롤 높이 비율(0~1). 컨트롤이 화면에 비례하므로 글자도 컨트롤에 비례한다.</summary>
        public float TextHeightRatio { get; set; }

        // ── 생성자 ──

        /// <summary>기본 색·두께·비율로 초기화한다.</summary>
        public UiStyle()
        {
            BackColors = new StateColors(
                new Vertex4f(0.20f, 0.22f, 0.28f, 0.90f),
                new Vertex4f(0.28f, 0.32f, 0.42f, 0.95f),
                new Vertex4f(0.12f, 0.14f, 0.20f, 1.00f),
                new Vertex4f(0.15f, 0.15f, 0.15f, 0.60f));

            BorderColors = new StateColors(
                new Vertex4f(0.60f, 0.65f, 0.75f, 1.00f),
                new Vertex4f(0.80f, 0.85f, 1.00f, 1.00f),
                new Vertex4f(0.50f, 0.55f, 0.65f, 1.00f),
                new Vertex4f(0.35f, 0.35f, 0.35f, 0.80f));

            TextColors = new StateColors(
                new Vertex4f(1.00f, 1.00f, 1.00f, 1.00f),
                new Vertex4f(1.00f, 1.00f, 1.00f, 1.00f),
                new Vertex4f(0.85f, 0.85f, 0.85f, 1.00f),
                new Vertex4f(0.50f, 0.50f, 0.50f, 1.00f));

            AccentColors = new StateColors(
                new Vertex4f(0.35f, 0.70f, 1.00f, 1.00f),
                new Vertex4f(0.55f, 0.82f, 1.00f, 1.00f),
                new Vertex4f(0.25f, 0.55f, 0.90f, 1.00f),
                new Vertex4f(0.35f, 0.40f, 0.45f, 0.80f));

            BorderThickness = 0.003f;  // 720p 기준 약 2px
            TextHeightRatio = 0.6f;
        }

        // ── 공개함수 ──

        /// <summary>복사본을 만든다. 공용 Default 를 바탕으로 변형할 때 사용.</summary>
        public UiStyle Clone()
        {
            UiStyle copy = new UiStyle();
            copy.BackColors = BackColors;
            copy.BorderColors = BorderColors;
            copy.TextColors = TextColors;
            copy.AccentColors = AccentColors;
            copy.BorderThickness = BorderThickness;
            copy.TextHeightRatio = TextHeightRatio;
            return copy;
        }
    }
}