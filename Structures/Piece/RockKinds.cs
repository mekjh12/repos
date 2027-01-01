namespace Structures
{
    /// <summary>
    /// # 바위의 종류 (RockKinds)
    /// 자연의 것이라 엔진이 가진다. 모양은 `RockShape`, 저절로 놓는 것은 `RockPlanner` 가 한다.
    /// ! 게임이 `PieceKind.Register` 에 넣는 목록에 함께 담아야 놓고 읽고 그릴 수 있다
    /// </summary>
    public static class RockKinds
    {
        /// <summary>둥근 바위. 모서리가 닳았다</summary>
        public static readonly PieceKind RoundRock = new PieceKind(34, "둥근 바위", PieceRole.Rock, 1.6f, 1.3f, 0.9f, 1.7f);

        /// <summary>모난 바위. 절벽에서 떨어져 나온 덩이</summary>
        public static readonly PieceKind EdgedRock = new PieceKind(35, "모난 바위", PieceRole.Rock, 2.0f, 1.6f, 1.2f, 2.3f);

        /// <summary>넓적한 바위. 앉기 좋은 높이이다</summary>
        public static readonly PieceKind FlatRock = new PieceKind(36, "넓적 바위", PieceRole.Rock, 2.8f, 2.0f, 0.6f, 1.7f);

        /// <summary>선바위. 사람보다 높이 솟았다</summary>
        public static readonly PieceKind StandingRock = new PieceKind(37, "선바위", PieceRole.Rock, 1.5f, 1.2f, 2.4f, 3.5f);

        /// <summary>큰 바위. -x 쪽의 낮은 덩이를 딛고 오른다</summary>
        public static readonly PieceKind GreatRock = new PieceKind(38, "큰 바위", PieceRole.Rock, 4.2f, 3.4f, 2.7f, 4.7f);

        /// <summary>너럭바위. 여럿이 앉을 만큼 넓고 평평하다</summary>
        public static readonly PieceKind WideRock = new PieceKind(39, "너럭바위", PieceRole.Rock, 5.0f, 4.0f, 1.0f, 2.7f);

        /// <summary>돌무더기. 크고 작은 돌이 쌓였다</summary>
        public static readonly PieceKind Rubble = new PieceKind(40, "돌무더기", PieceRole.Rock, 3.4f, 2.6f, 0.7f, 1.5f);
    }
}
