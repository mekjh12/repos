using Structures;
using System;

namespace KoreaVillage
{
    // 궁문. 가로 33.6 m 의 육축에 홍예 셋을 내고, 그 위에 다섯 칸 문루를 올린다. 담의 줄이 육축의 가운데를 지난다
    //   왼쪽부터 (칸): 육축 2, 홍예 3, 큰 홍예 4, 홍예 3, 육축 2
    //   앞뒤 (칸): -2 ~ 2 육축, 2 ~ 4.7 등성계단 (양 끝)
    public sealed partial class PalaceYardPlanner
    {
        private const int TOWER_START = 2;              // 문루의 왼쪽 끝 (궁문의 왼쪽에서, 칸)
        private const int TOWER_COUNT = 10;             // 문루의 가로 (칸)
        private const float PARAPET_INSET = 0.11f;      // 여장을 육축의 끝에서 들이는 길이 (칸)

        /// <summary>궁문만 세울 자리. 전각을 겨눴으면 전각의 축에 맞추고, 아니면 보는 사람의 앞에 둔다</summary>
        private static PalaceYardPlan AimGreatGate(bool hasHall, Hall hall, double viewerX, double viewerY, double aimX, double aimY)
        {
            double half = GREAT_GATE_COUNT * KAN * 0.5, depth = PalaceFortPieces.FORT_DEPTH * 0.5, yaw, centerX, centerY;
            if (hasHall)
            {
                // 보는 사람이 선 깊이에서, 전각의 가운데를 지나는 축 위
                yaw = hall.Yaw + FindFront(hall, viewerX, viewerY) * Math.PI * 0.5;
                double reach = Math.Sqrt((aimX - viewerX) * (aimX - viewerX) + (aimY - viewerY) * (aimY - viewerY)) + depth;
                double along = -(viewerX - hall.X) * Math.Sin(yaw) + (viewerY - hall.Y) * Math.Cos(yaw) + reach;
                centerX = hall.X - Math.Sin(yaw) * along;
                centerY = hall.Y + Math.Cos(yaw) * along;
            }
            else
            {
                double step = YAW_STEP * Math.PI / 180.0;
                yaw = Math.Round((Math.Atan2(aimY - viewerY, aimX - viewerX) - Math.PI * 0.5) / step) * step;
                centerX = aimX - Math.Sin(yaw) * depth;
                centerY = aimY + Math.Cos(yaw) * depth;
            }
            return new PalaceYardPlan(PalaceYardForm.GreatGate, centerX - Math.Cos(yaw) * half, centerY - Math.Sin(yaw) * half,
                (float)Math.IEEERemainder(yaw, Math.PI * 2.0), GREAT_GATE_COUNT, 4, null);
        }

        /// <summary>궁문을 짠다.</summary>
        /// <param name="along">왼쪽 끝 (칸)</param>
        /// <param name="groundZ">고른 땅의 높이 (월드)</param>
        private string BuildGreatGate(int along, float groundZ)
        {
            float top = groundZ + PalaceFortPieces.FORT_HEIGHT;
            if (!AddFort(PalaceFortPieces.Base, along + 1.0, top) || !AddFort(PalaceFortPieces.Arch, along + 3.5, top) || !AddFort(PalaceFortPieces.GreatArch, along + 7.0, top)
                || !AddFort(PalaceFortPieces.Arch, along + 10.5, top) || !AddFort(PalaceFortPieces.Base, along + 13.0, top)) return "지형 높이가 없음";

            // 홍예 밑의 박석
            PieceKind paving = PalaceTerracePieces.RoughPaving;
            foreach (double x in new[] { 3.5, 7.0, 10.5 })
                for (int side = -1; side <= 1; side += 2)
                    Add(paving, along + x, side, groundZ + paving.Rise, groundZ + paving.Rise - paving.Thickness - FOUNDATION, 0, true);

            // 여장. 뒤의 양 끝은 계단이 닿으므로 비운다. 모퉁이에서 윗면이 겹쳐 지글거리지 않게 옆의 것을 조금 높인다
            float parapet = top + PalaceFortPieces.Parapet.Rise;
            for (int i = 0; i < GREAT_GATE_COUNT; i++)
            {
                AddSide(PalaceFortPieces.Parapet, 0, along + i + 0.5f, -2.0f + PARAPET_INSET, parapet, 0);
                if (i > 0 && i < GREAT_GATE_COUNT - 1) AddSide(PalaceFortPieces.Parapet, 0, along + i + 0.5f, 2.0f - PARAPET_INSET, parapet, 0);
            }
            for (int i = 0; i < 4; i++)
            {
                if (_plan.IsOnRampart && (i == 1 || i == 2)) continue;      // 성벽의 윗길이 들어온다
                AddSide(PalaceFortPieces.Parapet, 0, along + PARAPET_INSET, i - 1.5f, parapet + 0.012f, 1);
                AddSide(PalaceFortPieces.Parapet, 0, along + GREAT_GATE_COUNT - PARAPET_INSET, i - 1.5f, parapet + 0.012f, 1);
            }

            PieceKind stairs = PalaceFortPieces.Stairs;
            float back = 2.0f + stairs.Depth * 0.5f / KAN;
            for (int side = 0; side < 2; side++)
                Add(stairs, along + 0.5 + side * (GREAT_GATE_COUNT - 1), back, top, top - stairs.Thickness, 2, true);

            BuildTower(along + TOWER_START, top + KoreaPieces.Platform.Rise);
            return null;
        }

        /// <summary>문루: 다섯 칸 x 한 칸, 다포를 얹은 우진각지붕. 앞뒤로 문과 창이 번갈아 있다</summary>
        /// <param name="along">왼쪽 끝 (칸)</param>
        /// <param name="floorZ">기단의 윗면 (월드)</param>
        private void BuildTower(int along, float floorZ)
        {
            PieceKind platform = KoreaPieces.Platform;
            for (int y = -1; y <= 1; y++)
                for (int x = 0; x <= TOWER_COUNT; x++) Add(platform, along + x, y, floorZ, floorZ - platform.Thickness, 0, false);

            float wallTop = floorZ + KoreaPieces.PalaceColumn.Rise, top = wallTop + KoreaPieces.BracketStrip.Rise;
            for (int row = -1; row <= 1; row += 2)
            {
                int quarter = row < 0 ? 0 : 2;      // 문은 밖으로 열린다
                for (int i = 0; i <= TOWER_COUNT; i += 2)
                {
                    AddSide(KoreaPieces.PalaceColumn, 0, along + i, row, wallTop, 0);
                    AddSide(KoreaPieces.BracketHead, 0, along + i, row, top, 0);
                }
                for (int i = 0; i < TOWER_COUNT; i++)
                {
                    bool isDoor = i / 2 % 2 == 0;
                    if (!isDoor) AddSide(KoreaPieces.PalaceLattice, 0, along + i + 0.5f, row, wallTop, quarter);
                    else if (i % 2 == 0) AddSide(KoreaPieces.PalaceDoor, 0, along + i + 1, row, wallTop, quarter);
                    AddSide(KoreaPieces.BracketStrip, 0, along + i + 0.5f, row, top, 0);
                }
            }
            for (int side = 0; side < 2; side++)
                for (int row = 0; row < 2; row++)
                {
                    AddSide(KoreaPieces.PalaceLattice, 0, along + side * TOWER_COUNT, row - 0.5f, wallTop, 1);
                    AddSide(KoreaPieces.BracketStrip, 0, along + side * TOWER_COUNT, row - 0.5f, top, 1);
                }

            _plan.ToWorld(along, -1.0, out double originX, out double originY);
            _roofPlanner.AppendRoof(PalaceRoofForm.Ujingak, originX, originY, _plan.Yaw, TOWER_COUNT, 2, top, _output);
        }

        /// <summary>육축이나 홍예 하나. 기초는 그 자리의 가장 낮은 땅까지 내려간다. 지형 높이가 없으면 false</summary>
        private bool AddFort(PieceKind kind, double x, float topZ)
        {
            _plan.ToWorld(x, 0.0, out double worldX, out double worldY);
            if (!_placer.ProbeGround(kind, worldX, worldY, _plan.Yaw, out float lowest, out _)) return false;
            Add(kind, x, 0.0, topZ, Math.Min(topZ - kind.Thickness, lowest) - FOUNDATION, 0, true);
            return true;
        }
    }
}
