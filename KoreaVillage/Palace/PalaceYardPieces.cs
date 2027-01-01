using Structures;
using System.Collections.Generic;

namespace KoreaVillage
{
    /// <summary>
    /// # 궁의 담과 회랑의 부재 (PalaceYardPieces)
    /// 마당을 두르는 것. 회첨은 `PalaceYardPlanner` 만 놓고, 궁담은 손으로도 놓는다
    ///
    /// | 부재 | 크기 (m) | 방향 (회전 전) |
    /// |---|---|---|
    /// | 궁담 | 2.4 x 0.9 x 3.6 | x 방향으로 잇는다. 비탈에서는 단이 진다 |
    /// | 궁담 기둥 | 1.0 x 1.0 x 3.8 | 담이 꺾이는 곳. 네 방향이 같다 |
    /// | 회첨 | 2.4 x 2.4 | 회랑이 꺾이는 안쪽. 마당이 -x 와 -y |
    /// | 회첨 처마 왼, 오른 | 2.4 x 2.4 | 마당이 -y. `왼` 은 골이 -x 쪽에 있다 |
    /// </summary>
    public static class PalaceYardPieces
    {
        private const float KAN = KoreaPieces.KAN;                  // 한 칸 (m)
        public const float FENCE_HEIGHT = 3.6f;                     // 궁담의 높이 (m)
        public const float FENCE_DEPTH = 0.9f;                      // 궁담의 두께 (m)
        private const float FENCE_POST_HEIGHT = 3.8f;               // 궁담 기둥의 높이 (m)

        private static readonly PieceLook FENCE_LOOK = new PieceLook(PieceMesher.LAYER_STONE_BASE, isTextureWorldAligned: true);    // 궁담. 단이 져도 돌의 줄이 이어진다

        /// <summary>사고석을 쌓고 기와를 얹은 높은 담</summary>
        public static readonly PieceKind Fence = new PieceKind(83, "궁담", PieceRole.Wall, KAN, FENCE_DEPTH, FENCE_HEIGHT, FENCE_HEIGHT, isFence: true, look: FENCE_LOOK);

        /// <summary>담이 꺾이는 곳의 기둥</summary>
        public static readonly PieceKind FencePost = new PieceKind(84, "궁담 기둥", PieceRole.Post, 1.0f, 1.0f, FENCE_POST_HEIGHT, FENCE_POST_HEIGHT, isFence: true, postSpan: KAN, look: FENCE_LOOK);

        /// <summary>회첨. 두 지붕면이 골을 이룬다</summary>
        public static readonly PieceKind Valley = PalaceRoofPieces.MakeBand(85, "회첨", PalaceRoofPart.Valley, 0);

        /// <summary>회첨 옆의 처마띠. 골이 왼쪽(-x)에 있다</summary>
        public static readonly PieceKind ValleyStart = PalaceRoofPieces.MakeBand(86, "회첨 처마 왼", PalaceRoofPart.ValleyStart, 0);

        /// <summary>회첨 옆의 처마띠. 골이 오른쪽(+x)에 있다</summary>
        public static readonly PieceKind ValleyEnd = PalaceRoofPieces.MakeBand(87, "회첨 처마 오른", PalaceRoofPart.ValleyEnd, 0);

        /// <summary>모든 종류. 번호의 순서</summary>
        public static readonly IReadOnlyList<PieceKind> All = new[] { Fence, FencePost, Valley, ValleyStart, ValleyEnd };
    }
}
