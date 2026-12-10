namespace UiText2
{
    /// <summary>
    /// 같은 RadioGroup 안에서 하나만 켜지는 버튼. 클릭으로는 켜기만 하고 끌 수는 없다.
    /// Group 이 null 이면 단독으로 동작(켜기만 가능). 켜지면 상자 안에 작은 강조색 사각형(점)이 그려진다.
    /// </summary>
    public class RadioButton : ToggleBase
    {
        // ── 상수 ──
        private const float INDICATOR_INSET = 0.33f; // 점 표시를 상자에서 안쪽으로 줄이는 비율 (CheckBox 보다 작게)

        // ── 속성 ──

        /// <summary>소속 그룹(없으면 null). RadioGroup.Add / Remove 가 설정한다.</summary>
        public RadioGroup Group { get; internal set; }

        // ── 생성자 ──

        /// <param name="maxChars">라벨 최대 글자 수(메시 버퍼 크기)</param>
        public RadioButton(string name, string text = "", int maxChars = 32)
            : base(name, text, maxChars)
        {
        }

        // ── 보호함수 ──

        /// <summary>이미 켜져 있으면 무시. 아니면 그룹에 선택을 요청한다(그룹이 없으면 직접 켠다).</summary>
        protected override void OnUserClick()
        {
            if (IsChecked) return;

            RadioGroup group = Group;
            if (group != null)
                group.SelectByUser(this);
            else
                SetCheckedByUser(true);
        }

        /// <summary>상자 안쪽에 작은 강조색 사각형을 채운다.</summary>
        protected override void DrawIndicator(Rect box, UiStyle style, UiControlState state)
        {
            RectRenderer.Shared.Draw(Inset(box, INDICATOR_INSET), style.AccentColors.Get(state));
        }

        /// <summary>코드 대입: 켜면 그룹의 다른 버튼을 이벤트 없이 끈다.</summary>
        protected override void ApplyCheckedFromCode(bool value)
        {
            RadioGroup group = Group;
            if (value && group != null)
                group.SelectSilent(this);
            else
                SetCheckedSilent(value);
        }
    }
}