using System;

namespace UiText2
{
    /// <summary>컨트롤의 상호작용 상태. 여러 상태가 동시에 켜질 수 있다.</summary>
    [Flags]
    public enum UiControlState
    {
        None = 0,
        Hover = 1,    // 마우스가 위에 있음
        Pressed = 2,  // 눌린 채로 그 위에 있음
        Focused = 4,  // 키보드 포커스 (확장 단계용)
        Disabled = 8  // 비활성 (자신 또는 부모가 꺼짐 — UiControl.State 가 계산해서 붙인다)
    }
}