using Structures;
using System.Collections.Generic;

namespace KoreaVillage
{
    /// <summary>
    /// # 궁 지붕의 부재 (PalaceRoofPieces)
    /// 지붕을 2.4 m 로 자른 조각의 표. 손으로 하나씩 놓지 않고 `PalaceRoofPlanner` 가 공포의 네모에 맞춰 한 번에 놓는다
    ///
    /// | 부재 | 자리 | 방향 (회전 전) |
    /// |---|---|---|
    /// | 처마띠, 속띠 | 처마와 나란한 줄 | 밖이 -y |
    /// | 귀처마, 귀속띠 | 네 귀 | 밖이 -x 와 -y |
    /// | 합각, 박공 | 지붕 옆의 세모난 벽을 2.4 m 씩 나눈 것 | 밖이 -y. `왼` 은 +x 로 갈수록 높다 |
    /// | 용마루 | 꼭대기 | x 방향 |
    /// | 취두 | 용마루의 끝 | 밖이 +x |
    ///
    /// > 회랑이 꺾이는 안쪽의 조각(회첨)은 `PalaceYardPieces` 에 있다
    /// > 모두 `RoofForm.Band` 이다. 마을의 기와지붕과 이어지지 않는다
    /// </summary>
    public static class PalaceRoofPieces
    {
        public const int MAX_RINGS = 4;             // 띠의 최대 수. 앞뒤 19.2 m 까지 덮는다
        public const int MAX_GABLE_RINGS = 2;       // 맞배지붕의 띠의 최대 수. 앞뒤 9.6 m 까지 덮는다
        internal const float GABLE_VERGE = 0.55f;   // 합각 밖으로 내민 지붕의 길이 (m)
        internal const float SIDE_VERGE = 0.95f;    // 맞배지붕의 박공 밖으로 내민 지붕의 길이 (m)
        internal const float RIDGE_HEIGHT = 0.8f;   // 용마루의 높이 (m)
        private const float KAN = KoreaPieces.KAN;  // 한 칸 (m)
        private const float UNDER = 0.5f;           // 지붕면 밑의 서까래와 도리까지의 두께 (m)
        private const float EAVE_DROP = 1.05f;      // 처마 끝이 기둥 줄의 기와면보다 내려오는 깊이. 두께까지 (m)

        private static readonly PieceLook LOOK = new PieceLook(PieceMesher.LAYER_STONE_BASE, 0.25f);    // 궁 지붕. 처마가 두꺼워 조금 더 멀리까지 자세히 그린다

        /// <summary>가운데의 처마띠</summary>
        public static readonly PieceKind Eave = MakeBand(54, "처마띠", PalaceRoofPart.Strip, 0);

        /// <summary>왼쪽(-x)에 귀가 있는 처마띠. 귀 쪽으로 휜다</summary>
        public static readonly PieceKind EaveStart = MakeBand(55, "처마띠 왼끝", PalaceRoofPart.Start, 0);

        /// <summary>오른쪽(+x)에 귀가 있는 처마띠</summary>
        public static readonly PieceKind EaveEnd = MakeBand(56, "처마띠 오른끝", PalaceRoofPart.End, 0);

        /// <summary>밖에서부터 센 귀의 조각. 0 은 귀처마</summary>
        public static readonly IReadOnlyList<PieceKind> Corners = new[]
        {
            MakeBand(57, "귀처마", PalaceRoofPart.Corner, 0), MakeBand(61, "귀속띠 1", PalaceRoofPart.Corner, 1),
            MakeBand(62, "귀속띠 2", PalaceRoofPart.Corner, 2), MakeBand(63, "귀속띠 3", PalaceRoofPart.Corner, 3)
        };

        /// <summary>밖에서부터 센 띠. 0 은 처마띠</summary>
        public static readonly IReadOnlyList<PieceKind> Strips = new[]
        {
            Eave, MakeBand(58, "속띠 1", PalaceRoofPart.Strip, 1), MakeBand(59, "속띠 2", PalaceRoofPart.Strip, 2), MakeBand(60, "속띠 3", PalaceRoofPart.Strip, 3)
        };

        /// <summary>용마루 한 칸</summary>
        public static readonly PieceKind Ridge = new PieceKind(64, "궁 용마루", PieceRole.Roof, KAN, 0.5f, RIDGE_HEIGHT, RIDGE_HEIGHT + 0.3f, roofForm: RoofForm.Band, look: LOOK);

        /// <summary>용마루 끝의 취두</summary>
        public static readonly PieceKind RidgeEnd = new PieceKind(65, "취두", PieceRole.Roof, 1.1f, 0.5f, RIDGE_HEIGHT, RIDGE_HEIGHT + 0.3f, isSingle: true, turnSymmetry: 1, roofForm: RoofForm.Band, look: LOOK);

        /// <summary>네모난 정자의 꼭대기에 얹는 절병통</summary>
        public static readonly PieceKind Finial = new PieceKind(66, "절병통", PieceRole.Roof, 0.9f, 0.9f, 1.5f, 1.8f, isSingle: true, turnSymmetry: 4, roofForm: RoofForm.Band, look: LOOK);

        /// <summary>합각의 왼쪽. 밖에서부터 센 띠의 번호 1 ~ 3 이 0 ~ 2 에 있다</summary>
        public static readonly IReadOnlyList<PieceKind> GableLefts = new[] { MakeGable(67, "합각 왼 1", 1, true), MakeGable(68, "합각 왼 2", 2, true), MakeGable(69, "합각 왼 3", 3, true) };

        /// <summary>합각의 오른쪽</summary>
        public static readonly IReadOnlyList<PieceKind> GableRights = new[] { MakeGable(70, "합각 오른 1", 1, true), MakeGable(71, "합각 오른 2", 2, true), MakeGable(72, "합각 오른 3", 3, true) };

        /// <summary>맞배지붕 박공의 왼쪽. 밖에서부터 센 띠의 번호와 같다</summary>
        public static readonly IReadOnlyList<PieceKind> SideLefts = new[] { MakeGable(73, "박공 왼 0", 0, false), MakeGable(74, "박공 왼 1", 1, false) };

        /// <summary>맞배지붕 박공의 오른쪽</summary>
        public static readonly IReadOnlyList<PieceKind> SideRights = new[] { MakeGable(75, "박공 오른 0", 0, false), MakeGable(76, "박공 오른 1", 1, false) };

        /// <summary>이층 전각의 위층 기둥을 땅까지 잇는 안기둥 토막</summary>
        public static readonly PieceKind InnerColumn = new PieceKind(77, "안기둥", PieceRole.Post, 0.46f, 0.46f, KAN, KAN, isCarrier: true, postSpan: KAN * 2.0f, isStacked: true);

        /// <summary>모든 지붕 조각과 안기둥. `PieceKind.All` 의 순서이다</summary>
        internal static IReadOnlyList<PieceKind> All => new[]
        {
            Eave, EaveStart, EaveEnd, Corners[0], Strips[1], Strips[2], Strips[3], Corners[1], Corners[2], Corners[3], Ridge, RidgeEnd, Finial,
            GableLefts[0], GableLefts[1], GableLefts[2], GableRights[0], GableRights[1], GableRights[2], SideLefts[0], SideLefts[1], SideRights[0], SideRights[1], InnerColumn
        };

        /// <summary>밖에서 ring 번째 띠의 안쪽 끝이 공포 윗면에서 솟은 높이 (m)</summary>
        public static float GetTop(int ring)
        {
            return PalaceRoofPatch.BASE + PalaceRoofPatch.GetProfile((ring + 1) * KAN);
        }

        /// <summary>띠와 귀</summary>
        internal static PieceKind MakeBand(int id, string name, PalaceRoofPart part, int ring)
        {
            PalaceRoofPatch patch = new PalaceRoofPatch(part, ring);
            float fall = patch.Top - (ring == 0 ? PalaceRoofPatch.BASE - EAVE_DROP : GetTop(ring - 1) - UNDER);
            return new PieceKind(id, name, PieceRole.Roof, KAN, KAN, patch.Top, fall, isSingle: part != PalaceRoofPart.Strip, turnSymmetry: 1,
                roofForm: RoofForm.Band, look: LOOK, volume: patch);
        }

        /// <summary>합각(isUpper)이나 맞배지붕 박공의 한 칸</summary>
        private static PieceKind MakeGable(int id, string name, int ring, bool isUpper)
        {
            float top = GetTop(ring);
            float height = isUpper ? top - GetTop(0) + UNDER : top;
            return new PieceKind(id, name, PieceRole.Roof, KAN, 0.5f, top, height, isSingle: true, turnSymmetry: 1, roofForm: RoofForm.Band, look: LOOK);
        }
    }
}
