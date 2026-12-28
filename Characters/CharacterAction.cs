namespace Characters
{
    /// <summary>
    /// 캐릭터의 기본 행동. 이동 속도와 바닥에 서 있는지로 정해진다.
    /// - 행동을 늘릴 때는 여기에 더하고 `Character.UpdateAction` 에서 정한다
    /// </summary>
    public enum CharacterAction
    {
        Idle = 0,   // 서 있음
        Walk = 1,   // 걷기 (`CharacterKind.WalkSpeed` 이하)
        Run = 2,    // 달리기 (`CharacterKind.WalkSpeed` 초과)
        Fall = 3,   // 떨어지는 중 (`CharacterMotion.IsGrounded` 가 false)
        Roll = 4,   // 가파른 비탈에서 구르는 중 (`CharacterMotion.IsRolling`)
        Jump = 5,   // 점프해서 공중에 있는 중 (`CharacterMotion.IsJumping`)
        Turn = 6    // 걸으며 크게 도는 중 (`CharacterKind.TurnLeftMotion` 이 있는 종류만)
    }
}