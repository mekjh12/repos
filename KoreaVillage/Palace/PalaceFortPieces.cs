using Structures;
using System.Collections.Generic;

namespace KoreaVillage
{
    /// <summary>
    /// # 궁문의 돌 부재 (PalaceFortPieces)
    /// 문루를 받치는 높은 돌대(육축)와 그 위의 담. 성벽의 문도 이것을 쓴다
    ///
    /// | 부재 | 크기 (m) | 쓰임 |
    /// |---|---|---|
    /// | 육축 | 4.8 x 9.6 x 6.0 | 위를 걸을 수 있다. x 방향으로 잇는다 |
    /// | 홍예 | 7.2 x 9.6 x 6.0 | 너비 4.2, 높이 4.5 m 의 무지개문. 밑으로 지나가고 위로도 걷는다 |
    /// | 큰 홍예 | 9.6 x 9.6 x 6.0 | 너비 4.8, 높이 5.0 m. 가운데의 문 |
    /// | 여장 | 2.4 x 0.5 x 1.2 | 육축의 변에 세우는 낮은 담. 총안이 셋 있다 |
    /// | 등성계단 | 2.4 x 6.4 x 6.0 | 육축으로 오르는 스무 단. +y 쪽이 높다 |
    ///
    /// ## 충돌
    /// 육축과 홍예의 역할은 바닥(`PieceRole.Floor`)이다. 발이 윗면의 높이에 있으면 딛고, 밑에 있으면 벽이 된다.
    /// 홍예는 뚫린 곳(`PieceKind.OpeningWidth`)으로 지나간다. 따로 만든 규칙은 없다
    /// </summary>
    public static class PalaceFortPieces
    {
        private const float KAN = KoreaPieces.KAN;          // 한 칸 (m)
        public const float FORT_HEIGHT = 6.0f;              // 육축의 높이 (m)
        public const float FORT_DEPTH = KAN * 4.0f;         // 육축의 앞뒤 (m)
        public const int STAIR_STEPS = 20;                  // 등성계단의 단 수

        private static readonly PieceLook LOOK = new PieceLook(KoreaPieceBuilder.LAYER_FORT_STONE, isTextureWorldAligned: true);    // 돌의 줄이 이웃한 것과 이어진다

        /// <summary>육축</summary>
        public static readonly PieceKind Base = new PieceKind(88, "육축", PieceRole.Floor, KAN * 2.0f, FORT_DEPTH, FORT_HEIGHT, FORT_HEIGHT, turnSymmetry: 2, look: LOOK);

        /// <summary>무지개문을 낸 육축</summary>
        public static readonly PieceKind Arch = new PieceKind(89, "홍예", PieceRole.Floor, KAN * 3.0f, FORT_DEPTH, FORT_HEIGHT, FORT_HEIGHT, openingWidth: 4.2f, isSingle: true, turnSymmetry: 2, lintelHeight: 1.5f, look: LOOK);

        /// <summary>가운데에 두는 큰 무지개문</summary>
        public static readonly PieceKind GreatArch = new PieceKind(90, "큰 홍예", PieceRole.Floor, KAN * 4.0f, FORT_DEPTH, FORT_HEIGHT, FORT_HEIGHT, openingWidth: 4.8f, isSingle: true, turnSymmetry: 2, lintelHeight: 1.0f, look: LOOK);

        /// <summary>여장. 넘어갈 수 없다</summary>
        public static readonly PieceKind Parapet = new PieceKind(91, "여장", PieceRole.Rail, KAN, 0.5f, 1.2f, 1.2f, look: LOOK);

        /// <summary>등성계단</summary>
        public static readonly PieceKind Stairs = new PieceKind(92, "등성계단", PieceRole.Stair, KAN, KoreaPieces.STAIR_RUN * STAIR_STEPS, FORT_HEIGHT, FORT_HEIGHT + 0.1f,
            isFence: true, isSingle: true, turnSymmetry: 1, stepCount: STAIR_STEPS, look: LOOK);

        /// <summary>모든 종류. 번호의 순서</summary>
        public static readonly IReadOnlyList<PieceKind> All = new[] { Base, Arch, GreatArch, Parapet, Stairs };

        /// <summary>궁문의 돌 부재인가</summary>
        public static bool IsFort(PieceKind kind)
        {
            return kind.Id >= Base.Id && kind.Id <= Stairs.Id;
        }
    }
}
