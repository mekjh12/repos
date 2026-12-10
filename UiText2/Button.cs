using OpenGL;
using System;

namespace UiText2
{
    /// <summary>
    /// 누르는 버튼. 배경·테두리·글자 색은 UiStyle 의 상태별 색(Normal/Hover/Pressed/Disabled)을 따른다.
    /// 상태는 UiRoot 가 State 에 넣어 주므로 Button 은 OnClick 만 처리한다.
    /// 클릭 알림: 이벤트 Click, 그리고 클릭된 프레임에만 true 인 WasClicked(별도 초기화 불필요).
    /// 라벨 글자는 SetText(char[], int) 로 무할당 갱신이 가능하다.
    /// </summary>
    public class Button : UiControl
    {
        // ── 멤버변수 ──
        private readonly TextControl _label;   // 가운데 정렬 라벨 (버튼 영역 전체를 쓴다)
        private UiStyle _style;                // 현재 스타일 (null 이 되지 않는다)
        private int _clickedFrame = -1;        // 마지막으로 클릭된 UiRoot.CurrentFrame
        private float _appliedTextRatio = -1f; // 라벨 FontSize 에 반영한 TextHeightRatio (바뀌었을 때만 갱신)

        // ── 속성 ──

        /// <summary>외형. null 을 넣으면 UiStyle.Default. 바꾸려면 Clone() 한 새 인스턴스를 대입한다.</summary>
        public UiStyle Style
        {
            get { return _style; }
            set { _style = value ?? UiStyle.Default; }
        }

        /// <summary>버튼 글자. 같은 값이면 무시한다.</summary>
        public string Text
        {
            get { return _label.Value; }
            set
            {
                string v = value ?? string.Empty;
                if (_label.Value == v) return;
                _label.SetText(v);
            }
        }

        /// <summary>글자 폰트. null 이면 FontFamilySet.Fallback.</summary>
        public FontFamily FontFamily
        {
            get { return _label.FontFamily; }
            set { _label.FontFamily = value; }
        }

        /// <summary>이번 프레임(UiRoot.Update 이후 게임 Update 시점)에 클릭되었는가.</summary>
        public bool WasClicked
        {
            get { return _clickedFrame == UiRoot.CurrentFrame; }
        }

        /// <summary>마지막으로 클릭된 마우스 버튼.</summary>
        public UiMouseButton LastClickButton { get; private set; }

        /// <summary>클릭으로 인정하는 마우스 버튼. 기본 Left.</summary>
        public UiMouseButton AcceptedButtons { get; set; }

        // ── 이벤트 ──

        /// <summary>클릭 시 발생. 누른 컨트롤 위에서 뗐을 때만(밖에서 떼면 발생하지 않음).</summary>
        public event Action<Button> Click;

        // ── 생성자 ──

        /// <param name="maxChars">라벨 최대 글자 수(메시 버퍼 크기)</param>
        public Button(string name, string text = "", int maxChars = 32)
            : base(name)
        {
            HitTestVisible = true;
            AcceptedButtons = UiMouseButton.Left;
            _style = UiStyle.Default;

            _label = new TextControl(name + "_label", maxChars, 1f);
            _label.HAlign = UiHAlign.Center;
            _label.VAlign = UiVAlign.Middle;
            _label.Bounds = Rect.Full;

            if (!string.IsNullOrEmpty(text))
                _label.SetText(text);
        }

        // ── 공개함수 ──

        /// <summary>char[] 로 글자를 바꾼다. string 할당이 없다.</summary>
        public void SetText(char[] source, int length)
        {
            _label.SetText(source, length);
        }

        /// <summary>자신의 World 를 계산하고 라벨을 같은 영역으로 Arrange 한다.</summary>
        public override void Arrange(Rect parentWorld)
        {
            base.Arrange(parentWorld);
            _label.Arrange(World);
        }

        /// <summary>상태별 배경 → 테두리 → 라벨 순으로 그린다.</summary>
        public override void Render()
        {
            if (!IsVisible) return;

            Rect world = World;
            if (world.W <= 0f || world.H <= 0f) return;

            UiControlState state = State;
            UiStyle style = _style;
            RectRenderer rr = RectRenderer.Shared;

            rr.Draw(world, style.BackColors.Get(state));

            if (style.BorderThickness > 0f)
                rr.DrawOutline(world, style.BorderColors.Get(state), style.BorderThickness);

            SyncLabelFontSize();
            _label.Color = style.TextColors.Get(state);
            _label.Render();
        }

        /// <summary>AcceptedButtons 에 포함된 버튼이면 클릭 프레임을 기록하고 Click 이벤트를 발생시킨다.</summary>
        public override void OnClick(UiMouseButton button)
        {
            if ((button & AcceptedButtons) == UiMouseButton.None) return;
            if (!IsEffectivelyEnabled) return;

            LastClickButton = button;
            _clickedFrame = UiRoot.CurrentFrame;

            Action<Button> handler = Click;
            if (handler != null)
                handler(this);
        }

        public override void Dispose()
        {
            Click = null;
            _label.Dispose();
        }

        // ── 비공개함수 ──

        /// <summary>스타일의 TextHeightRatio 가 바뀌었으면 라벨 FontSize 를 다시 계산한다.</summary>
        private void SyncLabelFontSize()
        {
            float ratio = _style.TextHeightRatio;
            if (ratio == _appliedTextRatio) return;

            _appliedTextRatio = ratio;
            // 라벨 높이 = 버튼 높이, 글자 높이 = FontSize × LINE_HEIGHT × 라벨 높이
            _label.FontSize = ratio > 0f ? (float)(ratio / TextMeshCreator.LINE_HEIGHT) : 0f;
        }
    }
}