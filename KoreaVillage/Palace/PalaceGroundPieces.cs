using Structures;
using System.Collections.Generic;

namespace KoreaVillage
{
    /// <summary>
    /// # 궁의 땅 (PalaceGroundPieces)
    /// 보이지 않는 부재. 덮은 자리의 풀과 나무를 치우고 흙바닥으로 만든다 (`StructureYardGround`)
    ///
    /// - 땅속에 조금 묻혀 있어 밟히지도, 막지도, 겨눠지지도 않는다
    /// - 다른 부재와 겹친 것으로 보지 않는다. 그 위에 무엇이든 지을 수 있다
    /// - `PalaceMaker` 만 놓는다
    ///
    /// > 담장으로 막힌 마당을 찾는 길(`StructureYardGround.Flood`)은 2,500 m2 까지라 궁에는 쓸 수 없다
    /// </summary>
    public static class PalaceGroundPieces
    {
        public const float DEPTH = 0.15f;           // 땅에서 윗면까지 묻힌 깊이 (m). 기초가 땅보다 내려가는 0.1 m 보다 깊어야 겹치지 않는다

        /// <summary>다진 마당 9.6 x 9.6 m</summary>
        public static readonly PieceKind PackedYard = new PieceKind(93, "다진 마당", PieceRole.Floor, KoreaPieces.KAN * 4.0f, KoreaPieces.KAN * 4.0f, 0.0f, 0.2f, isFence: true, isSingle: true);

        /// <summary>모든 종류. 번호의 순서</summary>
        public static readonly IReadOnlyList<PieceKind> All = new[] { PackedYard };
    }
}
