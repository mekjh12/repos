namespace UiText2
{
    /// <summary>UI 입력 이벤트 종류. 마우스 이동은 기록하지 않는다(커서 위치는 프레임마다 재샘플).</summary>
    public enum UiInputEventType
    {
        Down,      // 버튼 눌림(더블클릭 메시지 포함)
        Up,        // 버튼 뗌
        Wheel,     // 휠 회전
        Leave,     // 마우스가 창을 떠남
        CancelAll  // 캡처/포커스 상실 — 눌린 상태를 모두 취소
    }
}