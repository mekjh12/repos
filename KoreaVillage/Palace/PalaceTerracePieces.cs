using Structures;
using System.Collections.Generic;

namespace KoreaVillage
{
    /// <summary>
    /// # 궁의 마당 부재 (PalaceTerracePieces)
    /// 전각이 올라서는 월대와 그 둘레의 돌
    ///
    /// | 부재 | 크기 (m) | 놓는 곳 |
    /// |---|---|---|
    /// | 월대 | 4.8 x 4.8 x 1.2 | 땅. 옆의 월대와 높이를 맞춘다. Shift 로 한 단 더 쌓는다 |
    /// | 박석 마당 | 4.8 x 4.8 x 0.1 | 땅 |
    /// | 돌난간 | 2.4, 높이 0.9 | 월대의 변 |
    /// | 어계 | 4.8, 네 단 1.2 | 월대의 변 |
    /// | 품계석 | 높이 0.8 | 마당 |
    /// </summary>
    public static class PalaceTerracePieces
    {
        private const float KAN = KoreaPieces.KAN;          // 한 칸 (m)
        public const float TERRACE_HEIGHT = 1.2f;           // 월대 한 단의 높이 (m)
        private const float ROYAL_STAIR_RUN = 0.4f;         // 어계 한 단의 깊이 (m)

        /// <summary>월대</summary>
        public static readonly PieceKind Terrace = new PieceKind(78, "월대", PieceRole.Floor, KAN * 2.0f, KAN * 2.0f, TERRACE_HEIGHT, TERRACE_HEIGHT);

        /// <summary>박석을 깐 마당. 마당의 것이라 도면에 넣지 않는다 (`PieceKind.IsFence`)</summary>
        public static readonly PieceKind RoughPaving = new PieceKind(79, "박석 마당", PieceRole.Floor, KAN * 2.0f, KAN * 2.0f, 0.1f, 0.1f, isFence: true);

        /// <summary>돌난간. 넘어갈 수 없다</summary>
        public static readonly PieceKind StoneRail = new PieceKind(80, "돌난간", PieceRole.Rail, KAN, 0.24f, 0.9f, 0.9f);

        /// <summary>가운데에 판돌이 놓인 넓은 계단. +y 쪽이 높다</summary>
        public static readonly PieceKind RoyalStairs = new PieceKind(81, "어계", PieceRole.Stair, KAN * 2.0f, ROYAL_STAIR_RUN * 4.0f, TERRACE_HEIGHT, TERRACE_HEIGHT + 0.1f, isFence: true, isSingle: true, turnSymmetry: 1, stepCount: 4);

        /// <summary>품계석. 벼슬의 차례대로 서던 자리를 알린다</summary>
        public static readonly PieceKind RankStone = new PieceKind(82, "품계석", PieceRole.Prop, 0.56f, 0.4f, 0.8f, 0.8f, isSingle: true);

        /// <summary>모든 종류. 번호의 순서</summary>
        public static readonly IReadOnlyList<PieceKind> All = new[] { Terrace, RoughPaving, StoneRail, RoyalStairs, RankStone };
    }
}
