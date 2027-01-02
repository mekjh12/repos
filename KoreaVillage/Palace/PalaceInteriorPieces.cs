using Structures;
using System.Collections.Generic;

namespace KoreaVillage
{
    /// <summary>
    /// # 전각 안의 부재 (PalaceInteriorPieces)
    /// 손으로 하나씩 놓지 않고 `PalaceInteriorPlanner` 가 전각의 네모에 맞춰 한 번에 놓는다
    ///
    /// | 부재 | 크기 (m) | 막는가 |
    /// |---|---|---|
    /// | 반자 | 2.4 x 2.4 | 머리 위만 |
    /// | 대들보 | 2.4 x 0.44 x 0.6 | 머리 위만 |
    /// | 어좌 단 | 4.8 x 3.6 x 0.8 | 올라선다 |
    /// | 어좌 계단 | 1.8 x 1.2 x 0.8 | 올라선다 |
    /// | 어좌 | 2.6 x 1.2 x 2.5 | 막는다. 뒤에 일월오봉 병풍이 있다 |
    /// | 닫집 | 4.8 x 3.6 x 3.7 | 양옆의 기둥 줄만 |
    ///
    /// > 반자와 대들보는 지붕의 조각(`RoofForm.Band`)이다. 지붕을 통째로 지우면 함께 지워진다
    /// > 모두 밖에서 보이지 않으므로 멀어지면 그리지 않는다 (`PieceLook.IsIndoor`)
    /// </summary>
    public static class PalaceInteriorPieces
    {
        private const float KAN = KoreaPieces.KAN;              // 한 칸 (m)
        public const float DAIS_HEIGHT = 0.8f;                  // 어좌 단의 높이 (m)
        public const float DAIS_DEPTH = KAN * 1.5f;             // 어좌 단의 앞뒤 (m)
        internal const float BEAM_HEIGHT = 0.6f;                // 대들보의 높이 (m). 둘을 쌓으면 이층 전각의 아래층 지붕이 먹는 높이이다
        internal const float THRONE_DEPTH = 1.2f;               // 어좌의 앞뒤 (m)

        private static readonly PieceLook LOOK = new PieceLook(KoreaPieceBuilder.LAYER_RED_WOOD, 0.13f, isIndoor: true);       // 약 80 m 밖에서는 그리지 않는다

        /// <summary>우물반자. 격자의 반자틀 안에 연꽃을 그린 천장</summary>
        public static readonly PieceKind Ceiling = new PieceKind(94, "반자", PieceRole.Roof, KAN, KAN, 0.16f, 0.16f, isSingle: true, turnSymmetry: 4, roofForm: RoofForm.Band, look: LOOK);

        /// <summary>대들보. 가로가 길이이다</summary>
        public static readonly PieceKind Beam = new PieceKind(95, "대들보", PieceRole.Roof, KAN, 0.44f, BEAM_HEIGHT, BEAM_HEIGHT, isSingle: true, roofForm: RoofForm.Band, look: LOOK);

        /// <summary>어좌를 올리는 단. 앞(-y)의 난간이 계단의 폭만큼 열려 있다</summary>
        public static readonly PieceKind Dais = new PieceKind(96, "어좌 단", PieceRole.Floor, KAN * 2.0f, DAIS_DEPTH, DAIS_HEIGHT, DAIS_HEIGHT, isSingle: true, turnSymmetry: 1, look: LOOK);

        /// <summary>단의 앞에 대는 계단. +y 쪽이 높다. 두 단이 걸음 높이(0.4 m)보다 낮아야 걸리지 않는다</summary>
        public static readonly PieceKind Steps = new PieceKind(97, "어좌 계단", PieceRole.Stair, 1.8f, 1.2f, DAIS_HEIGHT, DAIS_HEIGHT, isSingle: true, turnSymmetry: 1, stepCount: 5, look: LOOK);

        /// <summary>어좌와 그 뒤의 일월오봉 병풍. -y 를 본다</summary>
        public static readonly PieceKind Throne = new PieceKind(98, "어좌", PieceRole.Prop, 2.6f, THRONE_DEPTH, 2.5f, 2.5f, isSingle: true, turnSymmetry: 1, look: LOOK);

        /// <summary>어좌 위의 닫집. 네 기둥이 단의 모퉁이에 선다</summary>
        public static readonly PieceKind Canopy = new PieceKind(99, "닫집", PieceRole.Prop, KAN * 2.0f, DAIS_DEPTH, 3.7f, 3.7f, openingWidth: 4.3f, isSingle: true, turnSymmetry: 1, look: LOOK);

        /// <summary>모든 종류. 번호의 순서</summary>
        public static readonly IReadOnlyList<PieceKind> All = new[] { Ceiling, Beam, Dais, Steps, Throne, Canopy };

        /// <summary>전각 안의 부재인가</summary>
        public static bool IsInterior(PieceKind kind)
        {
            return kind.Id >= Ceiling.Id && kind.Id <= Canopy.Id;
        }
    }
}
