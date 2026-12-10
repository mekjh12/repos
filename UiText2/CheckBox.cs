namespace UiText2
{
    /// <summary>
    /// 클릭할 때마다 켜짐/꺼짐이 바뀌는 체크박스. 켜지면 상자 안에 강조색 사각형이 채워진다.
    /// 알림: 이벤트 Changed(사용자 조작만), WasChanged. 코드에서 IsChecked 를 대입하면 이벤트 없음.
    /// </summary>
    public class CheckBox : ToggleBase
    {
        // ── 상수 ──
        private const float INDICATOR_INSET = 0.22f; // 체크 표시를 상자에서 안쪽으로 줄이는 비율

        // ── 생성자 ──

        /// <param name="maxChars">라벨 최대 글자 수(메시 버퍼 크기)</param>
        public CheckBox(string name, string text = "", bool isChecked = false, int maxChars = 32)
            : base(name, text, maxChars)
        {
            IsChecked = isChecked;
        }

        // ── 보호함수 ──

        /// <summary>클릭하면 현재 값을 뒤집는다(사용자 조작).</summary>
        protected override void OnUserClick()
        {
            SetCheckedByUser(!IsChecked);
        }

        /// <summary>상자 안쪽에 강조색 사각형을 채운다.</summary>
        protected override void DrawIndicator(Rect box, UiStyle style, UiControlState state)
        {
            RectRenderer.Shared.Draw(Inset(box, INDICATOR_INSET), style.AccentColors.Get(state));
        }
    }
}