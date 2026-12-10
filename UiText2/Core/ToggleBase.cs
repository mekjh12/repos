using System;

namespace UiText2
{
    /// <summary>
    /// CheckBox / RadioButton 공통: [정사각형 표시 상자] + 오른쪽 라벨.
    /// 켜졌을 때의 표시 모양(체크/점)만 자식이 그린다. 컨트롤 전체(상자+글자)가 클릭 영역이다.
    /// 값 변경 알림은 사용자가 조작했을 때만 발생한다: 이벤트 Changed, 그리고 그 프레임에만 true 인 WasChanged.
    /// 코드에서 IsChecked 를 대입하면 이벤트 없이 값만 바뀐다(게임 상태와 UI 를 맞추는 용도).
    /// </summary>
    public abstract class ToggleBase : UiControl
    {
        // ── 상수 ──
        protected const float BOX_HEIGHT_RATIO = 0.7f; // 표시 상자 한 변 / 컨트롤 높이
        protected const float GAP_HEIGHT_RATIO = 0.3f; // 상자와 글자 사이 간격 / 컨트롤 높이

        // ── 멤버변수 ──
        private readonly TextControl _label;   // 상자 오른쪽 라벨
        private UiStyle _style;                // 현재 스타일 (null 이 되지 않는다)
        private bool _isChecked;               // 현재 켜짐 여부
        private int _changedFrame = -1;        // 사용자 조작으로 바뀐 마지막 UiRoot.CurrentFrame
        private float _appliedTextRatio = -1f; // 라벨 FontSize 에 반영한 TextHeightRatio
        private Rect _box;                     // Arrange 로 계산한 표시 상자 영역 (화면 0~1)

        // ── 속성 ──

        /// <summary>외형. null 을 넣으면 UiStyle.Default. 바꾸려면 Clone() 한 새 인스턴스를 대입한다.</summary>
        public UiStyle Style
        {
            get { return _style; }
            set { _style = value ?? UiStyle.Default; }
        }

        /// <summary>라벨 글자. 같은 값이면 무시한다.</summary>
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

        /// <summary>켜짐 여부. 코드에서 대입하면 이벤트 없이 값만 바뀐다(UI 동기화용).</summary>
        public bool IsChecked
        {
            get { return _isChecked; }
            set { ApplyCheckedFromCode(value); }
        }

        /// <summary>이번 프레임에 사용자가 값을 바꿨는가.</summary>
        public bool WasChanged
        {
            get { return _changedFrame == UiRoot.CurrentFrame; }
        }

        // ── 이벤트 ──

        /// <summary>사용자 조작으로 값이 바뀌었을 때만 발생한다. 코드 대입으로는 발생하지 않는다.</summary>
        public event Action<ToggleBase> Changed;

        // ── 생성자 ──

        /// <param name="maxChars">라벨 최대 글자 수(메시 버퍼 크기)</param>
        protected ToggleBase(string name, string text, int maxChars)
            : base(name)
        {
            HitTestVisible = true;
            _style = UiStyle.Default;

            _label = new TextControl(name + "_label", maxChars, 1f);
            _label.HAlign = UiHAlign.Left;
            _label.VAlign = UiVAlign.Middle;
            _label.Bounds = Rect.Full;

            if (!string.IsNullOrEmpty(text))
                _label.SetText(text);
        }

        // ── 공개함수 ──

        /// <summary>char[] 로 라벨을 바꾼다. string 할당이 없다.</summary>
        public void SetText(char[] source, int length)
        {
            _label.SetText(source, length);
        }

        /// <summary>자신의 World 를 계산하고 표시 상자(정사각형)와 라벨 영역을 정한다.</summary>
        public override void Arrange(Rect parentWorld)
        {
            base.Arrange(parentWorld);

            Rect w = World;

            // 상자: 높이의 BOX_HEIGHT_RATIO, 화면에서 정사각형이 되도록 가로는 Aspect 로 보정
            float boxH = w.H * BOX_HEIGHT_RATIO;
            float boxW = boxH / UiScreen.Aspect;
            if (boxW > w.W) boxW = w.W;
            _box = new Rect(w.X, w.Y + (w.H - boxH) * 0.5f, boxW, boxH);

            // 라벨: 상자 오른쪽부터 끝까지
            float gap = w.H * GAP_HEIGHT_RATIO / UiScreen.Aspect;
            float labelX = w.X + boxW + gap;
            float labelW = w.X + w.W - labelX;
            if (labelW < 0f) labelW = 0f;
            _label.Arrange(new Rect(labelX, w.Y, labelW, w.H));
        }

        /// <summary>상자 배경 → 테두리 → (켜졌으면) 표시 → 라벨 순으로 그린다.</summary>
        public override void Render()
        {
            if (!IsVisible) return;

            Rect world = World;
            if (world.W <= 0f || world.H <= 0f) return;

            UiControlState state = State;
            UiStyle style = _style;
            RectRenderer rr = RectRenderer.Shared;
            Rect box = _box;

            rr.Draw(box, style.BackColors.Get(state));

            if (style.BorderThickness > 0f)
                rr.DrawOutline(box, style.BorderColors.Get(state), style.BorderThickness);

            if (_isChecked)
                DrawIndicator(box, style, state);

            SyncLabelFontSize();
            _label.Color = style.TextColors.Get(state);
            _label.Render();
        }

        /// <summary>왼쪽 버튼 클릭이면 자식의 OnUserClick 을 부른다.</summary>
        public override void OnClick(UiMouseButton button)
        {
            if ((button & UiMouseButton.Left) == UiMouseButton.None) return;
            if (!IsEffectivelyEnabled) return;

            OnUserClick();
        }

        public override void Dispose()
        {
            Changed = null;
            _label.Dispose();
        }

        // ── 내부/보호함수 ──

        /// <summary>사용자 조작으로 값을 바꾼다: changedFrame 기록 + Changed 발생. 값이 같으면 무시.</summary>
        internal void SetCheckedByUser(bool value)
        {
            if (_isChecked == value) return;

            _isChecked = value;
            _changedFrame = UiRoot.CurrentFrame;

            Action<ToggleBase> handler = Changed;
            if (handler != null)
                handler(this);
        }

        /// <summary>이벤트 없이 값만 바꾼다. RadioGroup 이 다른 버튼을 끌 때 쓴다.</summary>
        internal void SetCheckedSilent(bool value)
        {
            _isChecked = value;
        }

        /// <summary>코드에서 IsChecked 를 대입했을 때. RadioButton 은 그룹 규칙을 위해 재정의한다.</summary>
        protected virtual void ApplyCheckedFromCode(bool value)
        {
            _isChecked = value;
        }

        /// <summary>켜진 상태의 표시(체크/점)를 그린다. 켜졌을 때만 호출된다.</summary>
        protected abstract void DrawIndicator(Rect box, UiStyle style, UiControlState state);

        /// <summary>사용자 클릭 처리. CheckBox 는 뒤집고, RadioButton 은 그룹에 선택을 요청한다.</summary>
        protected abstract void OnUserClick();

        // ── 비공개함수 ──

        /// <summary>스타일의 TextHeightRatio 가 바뀌었으면 라벨 FontSize 를 다시 계산한다.</summary>
        private void SyncLabelFontSize()
        {
            float ratio = _style.TextHeightRatio;
            if (ratio == _appliedTextRatio) return;

            _appliedTextRatio = ratio;
            // 라벨 높이 = 컨트롤 높이, 글자 높이 = FontSize × LINE_HEIGHT × 라벨 높이
            _label.FontSize = ratio > 0f ? (float)(ratio / TextMeshCreator.LINE_HEIGHT) : 0f;
        }

        // ── 정적함수 ──

        /// <summary>사각형을 가장자리에서 ratio(0~0.5) 만큼 안쪽으로 줄인다. (비율은 각 변 길이 기준)</summary>
        protected static Rect Inset(Rect r, float ratio)
        {
            return new Rect(
                r.X + r.W * ratio,
                r.Y + r.H * ratio,
                r.W * (1f - 2f * ratio),
                r.H * (1f - 2f * ratio));
        }
    }
}