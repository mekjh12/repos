using Structures;
using System;

namespace KoreaVillage
{
    /// <summary>
    /// # 지붕의 속 모양 (RoofVolume)
    /// 처마까지 내려오는 지붕면의 높이로 본다. 처마 밑은 비어 있다. 모양(`RoofForm`)과 재료(`PieceKind.IsThatched`)마다 다르다
    /// </summary>
    internal sealed class RoofVolume : IPieceVolume
    {
        private const float EAVE = 0.9f;                // 지붕이 벽 중심선 밖으로 나온 길이 (m)
        private const float EAVE_THICKNESS = 0.3f;      // 처마의 두께 (m)
        private const float RIDGE = 0.3f;               // 용마루 폭의 절반 (m)
        private const float GABLE_END = 0.35f;          // 팔작지붕의 합각이 서는 x (m). 여기까지는 박공지붕과 같다
        private const float THATCH_HIP_START = -0.3f;   // 초가 끝지붕의 용마루가 끝나는 x (m)
        private const float CORNER_REACH = 1.6f;        // 추녀가 들리기 시작하는, 처마 모퉁이까지의 거리 (m)
        private const float CORNER_LIFT = 0.3f;         // 추녀 끝이 들리는 높이 (m)

        /// <summary>상태가 없으므로 하나만 쓴다</summary>
        public static readonly RoofVolume Instance = new RoofVolume();

        /// <summary>처마의 길이 (m)</summary>
        public float Overhang => EAVE;

        /// <summary>처마의 두께 (m)</summary>
        public float Droop => EAVE_THICKNESS;

        /// <summary>
        /// 생성자
        /// </summary>
        private RoofVolume()
        {
        }

        /// <summary>점이 지붕 속인가</summary>
        public bool IsInside(Piece piece, float x, float y, float z, float margin)
        {
            float run = GetRun(piece.Kind, x, y);
            if (run > KoreaPieces.KAN + EAVE) return false;

            float top = run < RIDGE ? piece.TopZ : piece.TopZ - piece.Rise + KoreaPieceBuilder.GetRoofHeight(piece.Kind, run);
            float bottom = run <= KoreaPieces.KAN ? piece.BottomZ : top - EAVE_THICKNESS;      // 벽 안쪽은 천장까지 막힌 것으로 본다
            if (!piece.Kind.IsThatched && IsNearCorner(piece.Kind, x, y)) top += CORNER_LIFT;
            return z >= bottom - margin && z <= top + margin;
        }

        /// <summary>용마루에서 처마 쪽으로 흘러내린 수평 거리 (m). 지붕이 없는 자리이면 처마보다 먼 값을 준다</summary>
        private static float GetRun(PieceKind kind, float x, float y)
        {
            const float NONE = float.MaxValue;
            float halfX = kind.Width * 0.5f;
            float acrossX = Math.Abs(x), acrossY = Math.Abs(y);

            if (kind.RoofForm == RoofForm.Pavilion) return Math.Max(acrossX, acrossY);
            if (x < -halfX) return NONE;
            if (kind.RoofForm == RoofForm.Corner)
            {
                // -x 쪽과 -y 쪽으로 뻗은 두 지붕 가운데 높은 것
                return y < -halfX ? NONE : Math.Min(Math.Max(acrossY, x), Math.Max(acrossX, y));
            }
            if (kind.RoofForm == RoofForm.Hip)
            {
                if (!kind.IsThatched) return x < GABLE_END ? acrossY : Math.Max(acrossY, x + KoreaPieces.KAN - halfX);

                float length = KoreaPieces.KAN + EAVE;
                return Math.Max(acrossY, (x - THATCH_HIP_START) * length / (halfX + EAVE - THATCH_HIP_START));
            }
            return x > halfX ? NONE : acrossY;
        }

        /// <summary>추녀가 들리는, 처마의 모퉁이 둘레인가. 맞배지붕에는 추녀가 없다</summary>
        private static bool IsNearCorner(PieceKind kind, float x, float y)
        {
            if (kind.RoofForm == RoofForm.Gable) return false;
            float edgeX = kind.Width * 0.5f + EAVE - CORNER_REACH, edgeY = kind.Depth * 0.5f + EAVE - CORNER_REACH;
            if (kind.RoofForm == RoofForm.Pavilion) return Math.Abs(x) > edgeX && Math.Abs(y) > edgeY;
            return x > edgeX && (kind.RoofForm == RoofForm.Corner ? y : Math.Abs(y)) > edgeY;
        }
    }
}
