using Structures;
using System;
using System.Collections.Generic;

namespace KoreaVillage
{
    /// <summary>
    /// # 전각과 월대 짓기 (PalaceHallBuilder)
    /// 네모(`PalaceYardPlan`)를 받아 전각 한 채나 월대 한 단의 조각을 짠다. 네모의 앞(-y)이 전각의 앞이다
    ///
    /// ## 전각
    /// - 네모는 바깥 기둥의 줄이다. 기단은 사방으로 반 칸(1.2 m) 더 나온다
    /// - 앞은 칸마다 사분합문, 뒤는 가운데만 문이고 나머지는 벽, 옆은 창호이다
    /// - 높은 전각은 기둥을 4.8 m 로 하고 문 위에 교창을 둔다
    /// - 안에는 반자와 대들보를 넣고, 정전과 편전에는 어좌도 놓는다 (`PalaceInteriorPlanner`)
    /// </summary>
    internal sealed class PalaceHallBuilder
    {
        private const float KAN = KoreaPieces.KAN;              // 한 칸 (m)

        private readonly StructureStore _store;                 // 구조물 저장소. 존의 크기만 쓴다
        private readonly PalaceRoofPlanner _roofPlanner;        // 지붕 짜기
        private readonly PalaceInteriorPlanner _interiorPlanner;    // 안을 꾸미기
        private List<Piece> _output;                            // 만든 조각

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="store">구조물 저장소</param>
        /// <param name="roofPlanner">궁 지붕 짜기</param>
        /// <param name="output">만든 조각을 더할 목록</param>
        public PalaceHallBuilder(StructureStore store, PalaceRoofPlanner roofPlanner, List<Piece> output)
        {
            _store = store;
            _roofPlanner = roofPlanner;
            _interiorPlanner = new PalaceInteriorPlanner(store);
            _output = output;
        }

        /// <summary>네모 안에 작은 네모를 만든다.</summary>
        /// <param name="parent">큰 네모</param>
        /// <param name="x">작은 네모의 왼쪽 앞 모퉁이 X (큰 네모의 칸)</param>
        /// <param name="y">작은 네모의 왼쪽 앞 모퉁이 Y (큰 네모의 칸)</param>
        /// <param name="quarter">큰 네모에서 반시계로 90도씩 돌린 횟수</param>
        public static PalaceYardPlan Inside(PalaceYardPlan parent, double x, double y, int countX, int countY, int quarter = 0, PalaceYardForm form = PalaceYardForm.Corridor)
        {
            parent.ToWorld(x, y, out double worldX, out double worldY);
            float yaw = (float)Math.IEEERemainder(parent.Yaw + quarter * Math.PI * 0.5, Math.PI * 2.0);
            return new PalaceYardPlan(form, worldX, worldY, yaw, countX, countY, null);
        }

        /// <summary>전각 한 채를 짓는다.</summary>
        /// <param name="plan">바깥 기둥의 네모. 칸의 수는 짝수이다</param>
        /// <param name="baseZ">기단을 놓을 높이 (월드). 월대의 윗면</param>
        /// <param name="form">지붕의 모양</param>
        /// <param name="isTall">기둥을 이어 4.8 m 로 하는가</param>
        /// <param name="interior">안을 꾸미는 정도</param>
        public void BuildHall(PalaceYardPlan plan, float baseZ, PalaceRoofForm form, bool isTall, PalaceInteriorLevel interior)
        {
            float floorZ = baseZ + KoreaPieces.Platform.Rise, wallTop = floorZ + KoreaPieces.PalaceColumn.Rise;
            float headTop = isTall ? wallTop + KoreaPieces.PalaceColumnTop.Rise : wallTop, top = headTop + KoreaPieces.BracketStrip.Rise;
            AddFloor(plan, floorZ, false, 0.0f);

            for (int k = 0; k < 4; k++)
            {
                int count = plan.GetCount(k);
                for (int i = 0; i < count; i += 2)
                {
                    AddSide(plan, KoreaPieces.PalaceColumn, k, i, 0.0, wallTop, k);
                    if (isTall) AddSide(plan, KoreaPieces.PalaceColumnTop, k, i, 0.0, headTop, k);
                    AddSide(plan, KoreaPieces.BracketHead, k, i, 0.0, top, k);

                    bool isDoor = k == 0 || (k == 2 && i == (count - 1) / 4 * 2);
                    if (isDoor) AddSide(plan, KoreaPieces.PalaceDoor, k, i + 1, 0.0, wallTop, k);
                    for (int half = 0; half < 2; half++)
                    {
                        if (!isDoor) AddSide(plan, k == 2 ? KoreaPieces.PalaceWall : KoreaPieces.PalaceLattice, k, i + half + 0.5, 0.0, wallTop, k);
                        if (isTall) AddSide(plan, KoreaPieces.PalaceTransom, k, i + half + 0.5, 0.0, headTop, k);
                        AddSide(plan, KoreaPieces.BracketStrip, k, i + half + 0.5, 0.0, top, k);
                    }
                }
            }
            _roofPlanner.AppendRoof(form, plan.X, plan.Y, plan.Yaw, plan.CountX, plan.CountY, top, _output, floorZ);
            _interiorPlanner.Append(new PalaceHall(plan, floorZ, top, form == PalaceRoofForm.TwoStory ? top + PalaceRoofPlanner.UPPER_RISE : (float?)null), interior, _output);
        }

        /// <summary>벽이 없는 정자를 짓는다.</summary>
        /// <param name="groundZ">땅의 높이 (월드)</param>
        public void BuildPavilion(PalaceYardPlan plan, float groundZ)
        {
            float floorZ = groundZ + KoreaPieces.Platform.Rise, wallTop = floorZ + KoreaPieces.PalaceColumn.Rise, top = wallTop + KoreaPieces.BracketStrip.Rise;
            AddFloor(plan, floorZ, true, groundZ);
            for (int k = 0; k < 4; k++)
            {
                int count = plan.GetCount(k);
                for (int i = 0; i < count; i += 2)
                {
                    AddSide(plan, KoreaPieces.PalaceColumn, k, i, 0.0, wallTop, k);
                    AddSide(plan, KoreaPieces.BracketHead, k, i, 0.0, top, k);
                }
                for (int i = 0; i < count; i++) AddSide(plan, KoreaPieces.BracketStrip, k, i + 0.5, 0.0, top, k);
            }
            _roofPlanner.AppendRoof(PalaceRoofForm.Ujingak, plan.X, plan.Y, plan.Yaw, plan.CountX, plan.CountY, top, _output);
        }

        /// <summary>월대 한 단을 쌓고 난간을 두른다.</summary>
        /// <param name="plan">월대의 네모. 칸의 수는 짝수이다</param>
        /// <param name="baseZ">월대가 놓이는 높이 (월드)</param>
        /// <param name="isGrounded">땅에 닿는가. 아니면 아래 월대 위이다</param>
        /// <param name="stairs">어계를 놓는 변 (비트 k = 변 k)</param>
        /// <returns>윗면의 높이 (월드)</returns>
        public float BuildTerrace(PalaceYardPlan plan, float baseZ, bool isGrounded, int stairs)
        {
            PieceKind terrace = PalaceTerracePieces.Terrace, rail = PalaceTerracePieces.StoneRail;
            float top = baseZ + terrace.Rise;
            for (int y = 1; y < plan.CountY; y += 2)
                for (int x = 1; x < plan.CountX; x += 2)
                    Add(plan, terrace, x, y, top, top - terrace.Thickness - (isGrounded ? PiecePlacer.FOUNDATION_DEPTH : 0.0f), 0, isGrounded);

            for (int k = 0; k < 4; k++)
            {
                int count = plan.GetCount(k);
                bool hasStairs = (stairs & 1 << k) != 0;
                if (hasStairs) AddStairs(plan, k, count * 0.5, 0.0, top, 1, isGrounded);
                for (int i = 0; i < count; i++)
                    if (!hasStairs || Math.Abs(i + 0.5 - count * 0.5) > 1.0) AddSide(plan, rail, k, i + 0.5, 0.0, top + rail.Rise, k);
            }
            return top;
        }

        /// <summary>변에 어계를 댄다. 높으면 아래로 이어 놓는다.</summary>
        /// <param name="top">닿을 윗면 (월드)</param>
        /// <param name="flights">이어 놓는 수. 하나가 1.2 m 이다</param>
        public void AddStairs(PalaceYardPlan plan, int k, double along, double inward, float top, int flights, bool isGrounded)
        {
            PieceKind stairs = PalaceTerracePieces.RoyalStairs;
            float ground = top - flights * stairs.Rise;
            for (int i = 0; i < flights; i++)
            {
                float flightTop = top - i * stairs.Rise;
                plan.GetSidePoint(k, along, inward - (i + 0.5) * stairs.Depth / KAN, out double x, out double y);
                Add(plan, stairs, x, y, flightTop, isGrounded ? ground - PiecePlacer.FOUNDATION_DEPTH : flightTop - stairs.Thickness, k, isGrounded);
            }
        }

        /// <summary>네모를 기단으로 덮는다. 사방으로 반 칸 더 나온다</summary>
        private void AddFloor(PalaceYardPlan plan, float floorZ, bool isGrounded, float groundZ)
        {
            PieceKind platform = KoreaPieces.Platform;
            for (int y = 0; y <= plan.CountY; y++)
                for (int x = 0; x <= plan.CountX; x++)
                    Add(plan, platform, x, y, floorZ, isGrounded ? groundZ - PiecePlacer.FOUNDATION_DEPTH : floorZ - platform.Thickness, 0, isGrounded);
        }

        /// <summary>k 번째 변을 따라 along, 안으로 inward 인 자리에 조각을 더한다</summary>
        public void AddSide(PalaceYardPlan plan, PieceKind kind, int k, double along, double inward, float topZ, int quarter)
        {
            plan.GetSidePoint(k, along, inward, out double x, out double y);
            Add(plan, kind, x, y, topZ, topZ - kind.Thickness, quarter, false);
        }

        /// <summary>네모의 자리(칸)에 조각을 더한다</summary>
        public void Add(PalaceYardPlan plan, PieceKind kind, double x, double y, float topZ, float bottomZ, int quarter, bool isGrounded)
        {
            _output.Add(Create(_store, plan, kind, x, y, topZ, bottomZ, quarter, isGrounded));
        }

        /// <summary>네모의 자리(칸)에 놓일 조각을 만든다</summary>
        internal static Piece Create(StructureStore store, PalaceYardPlan plan, PieceKind kind, double x, double y, float topZ, float bottomZ, int quarter, bool isGrounded)
        {
            plan.ToWorld(x, y, out double worldX, out double worldY);
            int zoneX = store.ToZone(worldX), zoneY = store.ToZone(worldY);
            return new Piece(kind, zoneX, zoneY, (float)(worldX - zoneX * (double)store.ZoneSize), (float)(worldY - zoneY * (double)store.ZoneSize),
                topZ, bottomZ, (float)Math.IEEERemainder(plan.Yaw + quarter * Math.PI * 0.5, Math.PI * 2.0), isGrounded);
        }
    }
}
