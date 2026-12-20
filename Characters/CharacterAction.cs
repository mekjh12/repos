namespace Characters
{
    /// <summary>
    /// 캐릭터의 기본 행동. 이동 속도로 정해진다.
    /// - 행동을 늘릴 때는 여기에 더하고 `Character.UpdateAction` 에서 정한다
    /// </summary>
    public enum CharacterAction
    {
        Idle = 0,   // 서 있음
        Walk = 1,   // 걷기 (`CharacterKind.WalkSpeed` 이하)
        Run = 2     // 달리기 (`CharacterKind.WalkSpeed` 초과)
    }
}