using OpenGL;
using Structures;
using System;
using System.Collections.Generic;

namespace KoreaVillage
{
    /// <summary>
    /// # 전각 안 꾸미기 (PalaceInteriorPlanner)
    /// 전각 한 채의 반자, 대들보, 어좌의 조각을 짠다. 놓는 것은 부르는 쪽이 한다
    ///
    /// ## 높이
    /// | 것 | 윗면 |
    /// |---|---|
    /// | 반자 | 공포의 윗면. 지붕의 서까래 바로 밑 |
    /// | 대들보 | 기둥머리에서 0.6 m. 큰 칸(4.8 m)마다 앞에서 뒤로 건넨다 |
    /// | 이층의 안쪽 도리 | 아래층 반자의 끝에서 위층 벽의 밑까지 대들보 셋을 쌓아 막는다 |
    ///
    /// 이층 전각은 가운데가 위층까지 트여 있고, 어좌는 그 밑에 놓인다
    ///
    /// ! 메인 스레드 전용이다
    /// </summary>
    public sealed class PalaceInteriorPlanner
    {
        private const float KAN = KoreaPieces.KAN;          // 한 칸 (m)
        private const float CEILING_DROP = 0.01f;           // 반자를 공포의 윗면에서 내리는 깊이 (m). 도리의 윗면과 겹치지 않는다
        private const float CANOPY_ROOM = 5.5f;             // 닫집을 세우는 데 필요한, 바닥에서 공포의 윗면까지의 높이 (m)

        private readonly StructureStore _store;             // 구조물 저장소
        private List<Piece> _output;                        // 만든 조각
        private PalaceYardPlan _plan;                       // 짜는 중인 전각의 네모

        /// <summary>
        /// 생성자
        /// </summary>
        public PalaceInteriorPlanner(StructureStore store)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
        }

        /// <summary>꾸미는 정도의 이름</summary>
        public static string GetName(PalaceInteriorLevel level)
        {
            return level == PalaceInteriorLevel.Ceiling ? "반자와 대들보" : level == PalaceInteriorLevel.Throne ? "어좌까지" : "어좌와 닫집까지";
        }

        /// <summary>그만큼 꾸밀 수 없는 까닭. 꾸밀 수 있으면 null</summary>
        public static string FindProblem(PalaceHall hall, PalaceInteriorLevel level)
        {
            if (hall.Plan.CountX % 2 != 0 || hall.Plan.CountY % 2 != 0) return "한 변이 4.8 m 의 배수여야 한다";
            if (level == PalaceInteriorLevel.Ceiling) return null;
            if (hall.Plan.CountX < 4 || hall.Plan.CountY < 4) return "어좌를 놓기에 좁음 (9.6 x 9.6 m 부터)";
            bool isLow = level == PalaceInteriorLevel.Canopy && (hall.UpperSupport ?? hall.Support) - hall.FloorZ < CANOPY_ROOM;
            return isLow ? "닫집을 세우기에 천장이 낮음. 기둥 위토막을 얹은 전각에 세운다" : null;
        }

        /// <summary>전각 안의 조각을 짜서 더한다.</summary>
        /// <param name="output">만든 조각을 더할 목록. 비우지 않는다</param>
        public void Append(PalaceHall hall, PalaceInteriorLevel level, List<Piece> output)
        {
            _output = output;
            _plan = hall.Plan;
            int countX = _plan.CountX, countY = _plan.CountY;
            if (hall.UpperSupport.HasValue)
            {
                AddCeiling(0, 0, countX, countY, hall.Support, true);
                AddCeiling(1, 1, countX - 1, countY - 1, hall.UpperSupport.Value, false);
                AddInnerWall(hall.Support);
                AddBeams(2, countX - 1, 1, countY - 1, hall.UpperSupport.Value - KoreaPieces.BracketStrip.Rise);
            }
            else
            {
                AddCeiling(0, 0, countX, countY, hall.Support, false);
                AddBeams(2, countX - 1, 0, countY, hall.Support - KoreaPieces.BracketStrip.Rise);
            }
            if (level != PalaceInteriorLevel.Ceiling) AddThrone(hall, level == PalaceInteriorLevel.Canopy);
            _output = null;
            _plan = null;
        }

        /// <summary>전각 안에 이미 있는, 꾸민 조각을 모은다.</summary>
        /// <param name="output">비우고 채운다</param>
        public void Collect(PalaceHall hall, List<Piece> output)
        {
            const float SLACK = 0.1f;       // 둘레와 위아래로 더 보는 폭 (m)
            PalaceYardPlan plan = hall.Plan;
            plan.ToWorld(plan.CountX * 0.5, plan.CountY * 0.5, out double x, out double y);
            float reach = (plan.Width + plan.Depth) * 0.5f;
            _store.CollectNear(x, y, reach, reach, output);
            double cos = Math.Cos(plan.Yaw), sin = Math.Sin(plan.Yaw);
            float top = (hall.UpperSupport ?? hall.Support) + SLACK;
            output.RemoveAll(piece =>
            {
                if (!PalaceInteriorPieces.IsInterior(piece.Kind) || piece.TopZ > top || piece.BottomZ < hall.FloorZ - SLACK) return true;
                double dx = piece.ZoneX * (double)_store.ZoneSize + piece.LocalX - x, dy = piece.ZoneY * (double)_store.ZoneSize + piece.LocalY - y;
                return Math.Abs(dx * cos + dy * sin) > plan.Width * 0.5f + SLACK || Math.Abs(-dx * sin + dy * cos) > plan.Depth * 0.5f + SLACK;
            });
        }

        /// <summary>미리 보여 줄 줄. 두 점씩 한 줄이다 (월드)</summary>
        public static void AppendOutline(PalaceHall hall, PalaceInteriorLevel level, List<Vertex3f> output)
        {
            PalaceYardPlan plan = hall.Plan;
            AddRect(plan, 0.0, 0.0, plan.CountX, plan.CountY, hall.Support, output);
            if (hall.UpperSupport.HasValue) AddRect(plan, 1.0, 1.0, plan.CountX - 1, plan.CountY - 1, hall.UpperSupport.Value, output);
            if (level == PalaceInteriorLevel.Ceiling) return;

            GetThroneSpot(plan, out double x, out double y);
            double half = PalaceInteriorPieces.DAIS_DEPTH * 0.5 / KAN;
            float top = hall.FloorZ + PalaceInteriorPieces.DAIS_HEIGHT;
            AddRect(plan, x - 1.0, y - half, x + 1.0, y + half, top, output);
            output.Add(plan.At(x, y, top));         // 어좌가 보는 쪽
            output.Add(plan.At(x, y - half - 1.0, top));
            if (level == PalaceInteriorLevel.Canopy) AddRect(plan, x - 1.0, y - half, x + 1.0, y + half, top + PalaceInteriorPieces.Canopy.Rise, output);
        }

        /// <summary>네모를 반자로 덮는다.</summary>
        /// <param name="isRing">둘레의 한 칸만 덮는가 (이층의 아래층)</param>
        private void AddCeiling(int x0, int y0, int x1, int y1, float support, bool isRing)
        {
            for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++)
                    if (!isRing || x == x0 || y == y0 || x == x1 - 1 || y == y1 - 1) Add(PalaceInteriorPieces.Ceiling, x + 0.5, y + 0.5, support - CEILING_DROP, 0);
        }

        /// <summary>큰 칸마다 앞에서 뒤로 대들보를 건넨다.</summary>
        /// <param name="first">첫 기둥의 자리 (칸)</param>
        /// <param name="end">이 자리의 앞까지 (칸)</param>
        /// <param name="headTop">기둥머리의 높이 (월드)</param>
        private void AddBeams(int first, int end, int y0, int y1, float headTop)
        {
            for (int x = first; x < end; x += 2)
                for (int y = y0; y < y1; y++) Add(PalaceInteriorPieces.Beam, x, y + 0.5, headTop + PalaceInteriorPieces.BEAM_HEIGHT, 1);
        }

        /// <summary>이층의 안기둥을 잇는 도리. 아래층 반자의 밑에 하나, 그 위로 위층 벽까지 둘</summary>
        private void AddInnerWall(float support)
        {
            for (int k = 0; k < 4; k++)
            {
                int count = _plan.GetCount(k) - 2;
                for (int i = 0; i < count; i++)
                {
                    _plan.GetSidePoint(k, i + 1.5, 1.0, out double x, out double y);
                    for (int level = 0; level < 3; level++) Add(PalaceInteriorPieces.Beam, x, y, support + level * PalaceInteriorPieces.BEAM_HEIGHT, k);
                }
            }
        }

        /// <summary>어좌의 단과 계단, 어좌, 닫집</summary>
        private void AddThrone(PalaceHall hall, bool hasCanopy)
        {
            const float THRONE_BACK = 0.45f;        // 단의 가운데에서 어좌를 뒤로 물리는 거리 (m)
            GetThroneSpot(_plan, out double x, out double y);
            PieceKind steps = PalaceInteriorPieces.Steps;
            float top = hall.FloorZ + PalaceInteriorPieces.DAIS_HEIGHT;
            Add(PalaceInteriorPieces.Dais, x, y, top, 0);
            Add(steps, x, y - (PalaceInteriorPieces.DAIS_DEPTH + steps.Depth) * 0.5 / KAN, top, 0);
            Add(PalaceInteriorPieces.Throne, x, y + THRONE_BACK / KAN, top + PalaceInteriorPieces.Throne.Rise, 0);
            if (hasCanopy) Add(PalaceInteriorPieces.Canopy, x, y, top + PalaceInteriorPieces.Canopy.Rise, 0);
        }

        private void Add(PieceKind kind, double x, double y, float topZ, int quarter)
        {
            _output.Add(PalaceHallBuilder.Create(_store, _plan, kind, x, y, topZ, topZ - kind.Thickness, quarter, false));
        }

        /// <summary>어좌 단의 가운데 (칸). 뒷문으로 돌아 나갈 길을 비운다</summary>
        private static void GetThroneSpot(PalaceYardPlan plan, out double x, out double y)
        {
            double back = plan.CountY > 4 ? 1.5 : 1.0;      // 뒤의 기둥 줄에서 비우는 폭 (칸)
            x = plan.CountX * 0.5;
            y = plan.CountY - back - PalaceInteriorPieces.DAIS_DEPTH * 0.5 / KAN;
        }

        private static void AddRect(PalaceYardPlan plan, double x0, double y0, double x1, double y1, float z, List<Vertex3f> output)
        {
            Vertex3f[] corners = { plan.At(x0, y0, z), plan.At(x1, y0, z), plan.At(x1, y1, z), plan.At(x0, y1, z) };
            for (int i = 0; i < 4; i++)
            {
                output.Add(corners[i]);
                output.Add(corners[(i + 1) % 4]);
            }
        }
    }
}
