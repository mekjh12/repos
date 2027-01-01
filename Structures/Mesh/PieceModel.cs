using System;
using System.Collections.Generic;
using System.Linq;

namespace Structures
{
    /// <summary>
    /// # 부재의 모델 (PieceModel)
    /// 같은 종류라도 둘레에 따라 다르게 그리는 것이 있다. 그리는 메시 하나하나에 번호를 붙이고, 조각마다 어느 것을 쓸지 정한다
    ///
    /// ## 기와지붕과 초가지붕의 끝
    /// 지붕의 끝은 박공(벽)으로 막는다. 옆에 지붕이 이어지면 막지 않아야 안에서 대들보가 보인다
    /// | 모델 | 끝 |
    /// |---|---|
    /// | 종류 그대로 | 양쪽 막힘 (혼자 놓은 것, 멀리서 이어 붙인 것, 놓기 전 미리보기) |
    /// | `ONE_OPEN` | -x 쪽이 열림. +x 쪽이 열려야 하면 180도 돌려서 쓴다 |
    /// | `BOTH_OPEN` | 양쪽 열림 |
    ///
    /// > 번호는 `PieceKind.All` 의 순서가 먼저이고, 그 뒤에 `_openable` 의 순서대로 이 두 개씩 온다. 저장하지 않는 값이라 바뀌어도 된다
    /// </summary>
    internal static class PieceModel
    {
        public const int CLOSED = 0;            // 양쪽이 막힌 지붕, 또는 지붕이 아닌 것
        public const int ONE_OPEN = 1;          // -x 쪽이 열린 지붕
        public const int BOTH_OPEN = 2;         // 양쪽이 열린 지붕

        private const float LEVEL_RANGE = 0.05f;    // 높이 차이가 이 안이면 이어진 지붕으로 본다 (m)
        private const float LOOK_OUT = 0.1f;        // 끝에서 이만큼 밖을 살펴 이웃 지붕을 찾는다 (m)

        private static PieceKind[] _openable;                       // 끝이 열리는 종류 (맞배)
        private static Dictionary<PieceKind, int> _kindModels;      // 종류 -> 모델 번호

        /// <summary>모델의 수</summary>
        public static int Count => PieceKind.All.Count + _openable.Length * BOTH_OPEN;

        /// <summary>모델 번호를 정한다. `PieceKind.Register` 가 부른다</summary>
        public static void Build()
        {
            _openable = PieceKind.All.Where(k => k.RoofForm == RoofForm.Gable).ToArray();
            _kindModels = MakeKindModels();
        }

        /// <summary>모델의 종류</summary>
        public static PieceKind GetKind(int model)
        {
            return model < PieceKind.All.Count ? PieceKind.All[model] : _openable[(model - PieceKind.All.Count) / BOTH_OPEN];
        }

        /// <summary>모델의 열린 끝 (`CLOSED`, `ONE_OPEN`, `BOTH_OPEN`)</summary>
        public static int GetOpenEnds(int model)
        {
            return model < PieceKind.All.Count ? CLOSED : (model - PieceKind.All.Count) % BOTH_OPEN + 1;
        }

        /// <summary>둘레의 지붕에 따라 모델이 달라지는 종류인가</summary>
        public static bool HasOpenEnds(PieceKind kind)
        {
            return Array.IndexOf(_openable, kind) >= 0;
        }

        /// <summary>종류의 기본 모델</summary>
        public static int Of(PieceKind kind)
        {
            return _kindModels[kind];
        }

        /// <summary>
        /// 둘레의 지붕을 보고 조각의 모델을 정한다.
        /// </summary>
        /// <param name="piece">조각</param>
        /// <param name="near">둘레의 조각. 자기가 들어 있어도 된다</param>
        /// <param name="zoneSize">존 한 변 (m)</param>
        /// <param name="isTurned">180도 돌려 그려야 하는가</param>
        public static int Of(Piece piece, IReadOnlyList<Piece> near, int zoneSize, out bool isTurned)
        {
            isTurned = false;
            int openable = Array.IndexOf(_openable, piece.Kind);
            if (openable < 0) return _kindModels[piece.Kind];

            bool isLeftOpen = IsJoined(piece, -1.0f, near, zoneSize);
            bool isRightOpen = IsJoined(piece, 1.0f, near, zoneSize);
            if (!isLeftOpen && !isRightOpen) return _kindModels[piece.Kind];

            isTurned = !isLeftOpen;
            return PieceKind.All.Count + openable * BOTH_OPEN - 1 + (isLeftOpen && isRightOpen ? BOTH_OPEN : ONE_OPEN);
        }

        /// <summary>
        /// 지붕의 한쪽 끝이 다른 지붕에 이어지거나 그 속으로 들어가 있는가. 끝의 가운데와 양옆, 세 곳의 바로 밖이 모두 다른 지붕의 자리여야 한다
        /// </summary>
        /// <param name="side">+x 쪽 끝이면 1, -x 쪽 끝이면 -1</param>
        private static bool IsJoined(Piece piece, float side, IReadOnlyList<Piece> near, int zoneSize)
        {
            double cos = Math.Cos(piece.Yaw);
            double sin = Math.Sin(piece.Yaw);
            double x = side * (piece.Kind.Width * 0.5 + LOOK_OUT);

            for (int i = -1; i <= 1; i++)
            {
                double y = i * (piece.Kind.Depth * 0.5 - LOOK_OUT);
                double worldX = piece.ZoneX * (double)zoneSize + piece.LocalX + x * cos - y * sin;
                double worldY = piece.ZoneY * (double)zoneSize + piece.LocalY + x * sin + y * cos;
                if (!IsUnderRoof(piece, worldX, worldY, near, zoneSize)) return false;
            }
            return true;
        }

        /// <summary>자기 말고 같은 높이, 같은 재료(기와, 볏짚)의 지붕이 이 자리를 덮는가</summary>
        private static bool IsUnderRoof(Piece self, double worldX, double worldY, IReadOnlyList<Piece> near, int zoneSize)
        {
            for (int i = 0; i < near.Count; i++)
            {
                Piece other = near[i];
                if (other == self || other.Kind.Role != PieceRole.Roof || other.Kind.RoofForm == RoofForm.Band || other.Kind.IsThatched != self.Kind.IsThatched) continue;
                if (Math.Abs(other.TopZ - self.TopZ) > LEVEL_RANGE) continue;

                double dx = worldX - other.ZoneX * (double)zoneSize - other.LocalX;
                double dy = worldY - other.ZoneY * (double)zoneSize - other.LocalY;
                double cos = Math.Cos(other.Yaw);
                double sin = Math.Sin(other.Yaw);
                if (Math.Abs(dx * cos + dy * sin) <= other.Kind.Width * 0.5 && Math.Abs(-dx * sin + dy * cos) <= other.Kind.Depth * 0.5) return true;
            }
            return false;
        }

        private static Dictionary<PieceKind, int> MakeKindModels()
        {
            Dictionary<PieceKind, int> models = new Dictionary<PieceKind, int>();
            for (int i = 0; i < PieceKind.All.Count; i++) models.Add(PieceKind.All[i], i);
            return models;
        }
    }
}