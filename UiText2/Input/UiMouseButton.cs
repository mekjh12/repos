using System;

namespace UiText2
{
    /// <summary>마우스 버튼 종류. 비트 조합으로 현재 눌린 버튼 집합도 표현한다.</summary>
    [Flags]
    public enum UiMouseButton
    {
        None = 0,
        Left = 1,
        Right = 2,
        Middle = 4
    }
}