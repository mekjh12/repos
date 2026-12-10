using OpenGL;
using System;

namespace UiText2
{
    /// <summary>
    /// 타이틀바(제목 + 닫기 버튼)와 본문(Content)을 가진 창.
    /// 타이틀바를 잡고 끌면 이동하고(화면 밖으로는 나가지 않는다), 창의 어디든 누르면 맨 앞으로 온다.
    /// 창 안의 컨트롤은 Content 에 추가한다(Content 기준 0~1 좌표). 크기는 화면에 비례한다.
    /// 닫기 버튼은 창을 숨기고 Closed 를 발생시킨다. 다시 보이려면 Show().
    /// </summary>
    public class Window : Panel
    {
        // ── 상수 ──
        public const float TITLE_HEIGHT = 0.035f;     // 타이틀바 높이 (화면 높이 대비)
        private const float TITLE_PAD = 0.012f;       // 제목 왼쪽 여백 (창 폭 대비)
        private const float CLOSE_SIZE_RATIO = 0.8f;  // 닫기 버튼 한 변 / 타이틀바 높이
        private const float TITLE_TEXT_RATIO = 0.6f;  // 제목 글자 높이 / 타이틀바 높이

        // ── 멤버변수 ──
        private readonly TextControl _title;      // 제목 글자
        private readonly Button _closeButton;     // 닫기 버튼 (X)
        private readonly Panel _content;          // 본문 영역 (타이틀바 아래)
        private UiStyle _style;                   // 테두리·글자 색 (null 이 되지 않는다)
        private bool _dragging;                   // 타이틀바 드래그 중
        private float _grabX;                     // 드래그 시작 시 창 왼쪽 위 → 커서 (화면 0~1)
        private float _grabY;

        // ── 속성 ──

        /// <summary>제목 글자.</summary>
        public string Title
        {
            get { return _title.Value; }
            set
            {
                string v = value ?? string.Empty;
                if (_title.Value == v) return;
                _title.SetText(v);
            }
        }

        /// <summary>본문 패널. 창 안의 컨트롤은 여기에 추가한다.</summary>
        public Panel Content
        {
            get { return _content; }
        }

        /// <summary>외형(테두리·제목 글자 색). null 을 넣으면 UiStyle.Default.</summary>
        public UiStyle Style
        {
            get { return _style; }
            set { _style = value ?? UiStyle.Default; }
        }

        /// <summary>타이틀바 배경색.</summary>
        public Vertex4f TitleColor { get; set; }

        /// <summary>타이틀바로 창을 옮길 수 있는가. 기본 true.</summary>
        public bool IsMovable { get; set; }

        /// <summary>닫기 버튼을 보일지. 기본 true.</summary>
        public bool IsClosable { get; set; }

        /// <summary>타이틀바를 잡고 끄는 중인가.</summary>
        public bool IsDragging
        {
            get { return _dragging; }
        }

        // ── 이벤트 ──

        /// <summary>닫기(Close)가 불렸을 때 발생한다(닫기 버튼 포함).</summary>
        public event Action<Window> Closed;

        // ── 생성자 ──

        public Window(string name, string title = "")
            : base(name)
        {
            HitTestVisible = true;   // 본문 빈 곳을 눌러도 아래로 새지 않는다
            BackgroundColor = new Vertex4f(0.08f, 0.09f, 0.12f, 0.92f);
            TitleColor = new Vertex4f(0.16f, 0.26f, 0.46f, 0.95f);
            IsMovable = true;
            IsClosable = true;
            _style = UiStyle.Default;

            _title = new TextControl(name + "_title", 64, (float)(TITLE_TEXT_RATIO / TextMeshCreator.LINE_HEIGHT));
            _title.HAlign = UiHAlign.Left;
            _title.VAlign = UiVAlign.Middle;
            _title.FontFamily = FontFamilySet.Fallback;
            if (!string.IsNullOrEmpty(title))
                _title.SetText(title);

            _closeButton = new Button(name + "_close", "X", 4);
            _closeButton.Click += b => Close();

            _content = new Panel(name + "_content");

            Add("title", _title);
            Add("close", _closeButton);
            Add("content", _content);
        }

        // ── 공개함수 ──

        /// <summary>보이게 하고 맨 앞으로 가져온다.</summary>
        public void Show()
        {
            IsVisible = true;
            BringToFront();
        }

        /// <summary>숨기고 Closed 를 발생시킨다.</summary>
        public void Close()
        {
            _dragging = false;
            IsVisible = false;

            Action<Window> handler = Closed;
            if (handler != null)
                handler(this);
        }

        /// <summary>World 를 계산하고 타이틀·닫기·본문의 Bounds 를 정한 뒤 자식을 Arrange 한다.</summary>
        public override void Arrange(Rect parentWorld)
        {
            World = ResolveWorld(parentWorld);
            LayoutParts();
            base.Arrange(parentWorld);   // World 를 다시 계산하고 자식 Arrange
        }

        /// <summary>본문 배경 → 타이틀바 배경 → 자식 → 테두리 순으로 그린다.</summary>
        public override void Render()
        {
            if (!IsVisible) return;

            Rect world = World;
            if (world.W <= 0f || world.H <= 0f) return;

            UiRenderState.Begin();
            try
            {
                RectRenderer rr = RectRenderer.Shared;

                if (BackgroundColor.w > 0f)
                    rr.Draw(world, BackgroundColor);

                rr.Draw(GetTitleRect(), TitleColor);

                _title.Color = _style.TextColors.Normal;
                RenderChildren();

                if (_style.BorderThickness > 0f)
                    rr.DrawOutline(world, _style.BorderColors.Normal, _style.BorderThickness);
            }
            finally
            {
                UiRenderState.End();
            }
        }

        /// <summary>창(또는 창 안 컨트롤)을 눌렀을 때 맨 앞으로 온다.</summary>
        public override void OnActivate()
        {
            BringToFront();
        }

        /// <summary>왼쪽 버튼으로 타이틀바를 누르면 드래그를 시작한다.</summary>
        public override void OnMouseDown(UiMouseButton button, float x, float y)
        {
            if ((button & UiMouseButton.Left) == UiMouseButton.None) return;
            if (!IsMovable) return;

            Rect title = GetTitleRect();
            if (x < title.X || x >= title.X + title.W || y < title.Y || y >= title.Y + title.H) return;

            _dragging = true;
            _grabX = x - World.X;
            _grabY = y - World.Y;
        }

        /// <summary>드래그 중이면 창을 옮긴다. 화면 밖으로 나가지 않도록 제한하고, 같은 프레임에 반영되도록 바로 Arrange 한다.</summary>
        public override void OnMouseMove(float x, float y)
        {
            if (!_dragging) return;

            Rect w = World;
            float left = x - _grabX;
            float top = y - _grabY;

            float maxLeft = 1f - w.W;
            float maxTop = 1f - w.H;
            if (left > maxLeft) left = maxLeft;
            if (top > maxTop) top = maxTop;
            if (left < 0f) left = 0f;
            if (top < 0f) top = 0f;

            Rect parentWorld = Parent != null ? Parent.World : Rect.Full;
            if (parentWorld.W <= 0f || parentWorld.H <= 0f) return;

            Rect b = Bounds;
            Bounds = new Rect(
                (left - parentWorld.X) / parentWorld.W,
                (top - parentWorld.Y) / parentWorld.H,
                b.W, b.H);

            Arrange(parentWorld);
        }

        /// <summary>왼쪽 버튼을 떼면(밖에서 떼도, 입력이 취소돼도) 드래그를 끝낸다.</summary>
        public override void OnMouseUp(UiMouseButton button, float x, float y)
        {
            if ((button & UiMouseButton.Left) != UiMouseButton.None)
                _dragging = false;
        }

        public override void Dispose()
        {
            Closed = null;
            base.Dispose();   // 자식(타이틀·닫기·본문)을 모두 해제한다
        }

        // ── 비공개함수 ──

        /// <summary>타이틀바 영역(화면 0~1).</summary>
        private Rect GetTitleRect()
        {
            Rect w = World;
            return new Rect(w.X, w.Y, w.W, TITLE_HEIGHT < w.H ? TITLE_HEIGHT : w.H);
        }

        /// <summary>World 를 기준으로 타이틀·닫기 버튼·본문의 Bounds(창 기준 0~1)를 계산한다.</summary>
        private void LayoutParts()
        {
            Rect w = World;
            if (w.W <= 0f || w.H <= 0f) return;

            float titleH = TITLE_HEIGHT / w.H;           // 타이틀바 높이 (창 기준)
            if (titleH > 1f) titleH = 1f;

            // 닫기 버튼: 타이틀바 안 오른쪽, 화면에서 정사각형
            float closeH = titleH * CLOSE_SIZE_RATIO;
            float gapY = (titleH - closeH) * 0.5f;                   // 위·아래 여백 (창 높이 기준)
            float gapX = gapY * w.H / UiScreen.Aspect / w.W;         // 같은 픽셀 크기의 좌우 여백 (창 폭 기준)
            float closeW = closeH * w.H / UiScreen.Aspect / w.W;     // 정사각형 폭 (창 폭 기준)

            _closeButton.IsVisible = IsClosable;
            _closeButton.Bounds = new Rect(1f - closeW - gapX, gapY, closeW, closeH);

            float titleW = 1f - TITLE_PAD - (IsClosable ? closeW + 2f * gapX : 0f);
            if (titleW < 0f) titleW = 0f;
            _title.Bounds = new Rect(TITLE_PAD, 0f, titleW, titleH);

            float contentH = 1f - titleH;
            if (contentH < 0f) contentH = 0f;
            _content.Bounds = new Rect(0f, titleH, 1f, contentH);
        }
    }
}