using Structures;
using System;
using System.Collections.Generic;
using Terrain.Edit;

namespace KoreaVillage
{
    /// <summary>
    /// # 궁 한 번에 짓기 (PalaceMaker)
    /// 궁문에서 후원까지 한 축에 늘어놓는다. 땅을 고르고 놓는 것은 부르는 쪽이 한다
    ///
    /// ## 배치 (앞에서부터, 110.4 x 278.4 m)
    /// | 구역 | 자리 (칸) | 있는 것 |
    /// |---|---|---|
    /// | 앞마당 | 0 ~ 18 | 궁문, 어도, 회화나무 |
    /// | 정전 | 18 ~ 56 | 회랑과 중문, 박석 마당, 품계석, 두 단 월대, 이층 팔작 정전 |
    /// | 석축 1 | 59 ~ 61 | 땅이 높아지면 돌로 쌓고 계단을 셋 놓는다 |
    /// | 편전 | 62 ~ 82 | 회랑과 중문, 한 단 월대, 단층 팔작 |
    /// | 석축 2 | 83 ~ 85 | 위와 같다 |
    /// | 침전 | 87 ~ 105 | 궁담과 문, 가운데 팔작 전각과 좌우의 맞배 전각 |
    /// | 후원 | 106 ~ 116 | 정자, 나무. 땅을 고르지 않는다 |
    ///
    /// ## 땅
    /// - 정전, 편전, 침전의 땅은 저마다 한 높이이고, 뒤로 갈수록 같거나 1.2 m 씩 두 단까지 높아진다
    /// - 높이는 정전 구역의 평균에서 시작해, 뒤의 구역의 평균에 가장 가까운 단을 고른다. 그래서 뒤가 조금 높은 땅이 가장 좋다
    ///
    /// ## 순서
    /// 1. `Survey` : 땅을 재고 놓을 수 있는지 본다
    /// 2. `Build` : 조각을 모두 짠다. 겹치는 것이 있는지 먼저 보고, 땅을 고른 뒤 다시 부른다
    /// 3. `Trees` : 심을 나무
    ///
    /// ---
    /// > 놓은 조각은 낱개로 저장된다. 바깥 궁담을 찍어 안의 것까지 모두 찾을 수 있다 (`CollectInside`)
    /// ! 메인 스레드 전용이다
    /// </summary>
    public sealed class PalaceMaker
    {
        public const int COUNT_X = 46;                  // 궁의 가로 (칸)
        public const int COUNT_Y = 116;                 // 궁의 앞뒤 (칸)
        public const float MAX_CHANGE = 6.0f;           // 깎거나 돋우는 가장 큰 높이 (m)
        private const float KAN = KoreaPieces.KAN;      // 한 칸 (m)
        private const int AXIS = COUNT_X / 2;           // 가운데 축 (칸)
        private const float STEP = PalaceTerracePieces.TERRACE_HEIGHT;      // 구역 사이의 한 단 (m)
        private const int MAX_STEPS = 2;                // 구역 사이의 가장 많은 단의 수
        private const float SURVEY_STEP = 1.5f;         // 땅을 재는 간격 (칸)
        private const float STONE_LIP = 0.05f;          // 석축의 윗면이 땅보다 높은 길이 (m)
        private const int WALL_1 = 59;                  // 정전과 편전 사이 석축의 앞 (칸)
        private const int WALL_2 = 83;                  // 편전과 침전 사이 석축의 앞 (칸)
        private const int WALL_DEPTH = 2;               // 석축의 앞뒤 (칸)
        private const int GARDEN = 106;                 // 후원의 앞 (칸)
        private const double PAVILION_Y = 111.0;        // 정자의 가운데 (칸)

        private static readonly double[] WALL_STAIRS = { 5.0, AXIS, COUNT_X - 5.0 };       // 석축에 계단을 놓는 자리 (칸)

        private readonly StructureStore _store;                         // 구조물 저장소
        private readonly PalaceRoofPlanner _roofPlanner;                // 지붕 짜기
        private readonly PalaceYardPlanner _yardPlanner;                // 회랑과 궁담, 궁문 짜기
        private readonly Func<float, float, float?> _heightQuery;       // 월드 (x, y) 의 지형 높이 (없으면 null)
        private readonly Func<double, double, string> _blockQuery;      // 월드 (x, y) 에 놓을 수 없는 까닭 (물, 길, 논밭). 없으면 null
        private readonly List<Piece> _part = new List<Piece>();         // 도구가 짠 조각 (재사용)
        private readonly List<Piece> _near = new List<Piece>();         // 둘레의 조각 (재사용)
        private readonly List<Building> _nearBuildings = new List<Building>();      // 둘레의 건물 (재사용)
        private readonly List<GeneratedTree> _trees = new List<GeneratedTree>();    // 심을 나무

        /// <summary>마지막으로 짠 궁에 심을 나무. `TreeStreamer.PlantGenerated` 에 넘긴다</summary>
        public IReadOnlyList<GeneratedTree> Trees => _trees;

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="store">구조물 저장소</param>
        /// <param name="roofPlanner">궁 지붕 짜기</param>
        /// <param name="yardPlanner">회랑과 궁담 짜기</param>
        /// <param name="heightQuery">월드 (x, y) 의 지형 높이. 없으면 null 을 돌려준다</param>
        /// <param name="blockQuery">월드 (x, y) 에 놓을 수 없는 까닭. 놓을 수 있으면 null 을 돌려준다</param>
        public PalaceMaker(StructureStore store, PalaceRoofPlanner roofPlanner, PalaceYardPlanner yardPlanner, Func<float, float, float?> heightQuery, Func<double, double, string> blockQuery)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _roofPlanner = roofPlanner ?? throw new ArgumentNullException(nameof(roofPlanner));
            _yardPlanner = yardPlanner ?? throw new ArgumentNullException(nameof(yardPlanner));
            _heightQuery = heightQuery ?? throw new ArgumentNullException(nameof(heightQuery));
            _blockQuery = blockQuery ?? throw new ArgumentNullException(nameof(blockQuery));
        }

        /// <summary>궁문의 가운데와 방향으로 자리를 만들고 땅을 잰다.</summary>
        /// <param name="gateX">궁문의 가운데 X (월드)</param>
        /// <param name="gateY">궁문의 가운데 Y (월드)</param>
        /// <param name="yaw">방향 (라디안). 밖에서 궁문을 바라볼 때 오른쪽이 +x 이다</param>
        public PalaceSite Survey(double gateX, double gateY, float yaw)
        {
            double half = COUNT_X * KAN * 0.5;
            PalaceSite site = new PalaceSite(new PalaceYardPlan(PalaceYardForm.GreatFence, gateX - Math.Cos(yaw) * half, gateY - Math.Sin(yaw) * half, yaw, COUNT_X, COUNT_Y, null));
            site.Problem = MeasureSections(site) ?? FindBlock(site.Wall) ?? FindStructure(site.Wall);
            return site;
        }

        /// <summary>궁의 조각을 모두 짠다.</summary>
        /// <param name="output">만든 조각. 비우고 채운다</param>
        /// <returns>만들 수 없는 까닭. 만들었으면 null</returns>
        public string Build(PalaceSite site, List<Piece> output)
        {
            output.Clear();
            _trees.Clear();
            if (site.Problem != null) return site.Problem;

            PalaceYardPlan wall = site.Wall;
            PalaceHallBuilder builder = new PalaceHallBuilder(_store, _roofPlanner, output);
            float front = site.Sections[0].Height, middle = site.Sections[1].Height, rear = site.Sections[2].Height;
            string problem = AddYard(wall, front, output)
                ?? AddYard(PalaceHallBuilder.Inside(wall, AXIS - 15, 18, 30, 38), front, output)
                ?? AddYard(PalaceHallBuilder.Inside(wall, AXIS - 11, 62, 22, 20), middle, output)
                ?? AddYard(PalaceHallBuilder.Inside(wall, AXIS - 17, 87, 34, 18, 0, PalaceYardForm.Fence), rear, output);
            if (problem != null) return problem;

            BuildThroneHall(wall, front, builder);
            BuildStoneWall(wall, WALL_1, front, middle, builder);
            BuildCouncilHall(wall, middle, builder);
            BuildStoneWall(wall, WALL_2, middle, rear, builder);
            BuildLivingHalls(wall, rear, builder);
            builder.BuildPavilion(PalaceHallBuilder.Inside(wall, AXIS - 1, PAVILION_Y - 1.0, 2, 2), site.Sections[3].Height);

            PlanTrees(wall);
            AddPackedYard(wall, 0, WALL_1 + WALL_DEPTH, front, builder);
            AddPackedYard(wall, WALL_1 + WALL_DEPTH, WALL_2 + WALL_DEPTH, middle, builder);
            AddPackedYard(wall, WALL_2 + WALL_DEPTH, GARDEN, rear, builder);
            return null;
        }

        /// <summary>구역의 땅을 고르는 터</summary>
        public static TerrainPad GetPad(PalaceSite site, PalaceSection section)
        {
            site.Wall.ToWorld((section.MinX + section.MaxX) * 0.5, (section.MinY + section.MaxY) * 0.5, out double x, out double y);
            return new TerrainPad(PadMode.Level, (float)x, (float)y, site.Wall.Yaw, (section.MaxX - section.MinX) * 0.5f * KAN, (section.MaxY - section.MinY) * 0.5f * KAN, section.Height);
        }

        /// <summary>
        /// 조각 하나에서 이어진 담이나 회랑을 찾고, 그것이 두른 네모 안의 궁 부재까지 모두 모은다. 담이나 회랑이 아니면 비어 있다.
        /// </summary>
        /// <param name="start">바깥 궁담이나 궁문의 아무 조각</param>
        /// <param name="output">비우고 채운다</param>
        public void CollectInside(Piece start, List<Piece> output)
        {
            const float MARGIN = 1.2f;      // 네모의 밖으로 더 보는 폭 (m)
            _yardPlanner.Collect(start, output);
            if (output.Count == 0) return;

            // 이어진 것을 감싸는 네모
            double originX = GetX(start), originY = GetY(start), cos = Math.Cos(start.Yaw), sin = Math.Sin(start.Yaw);
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            foreach (Piece piece in output)
            {
                double dx = GetX(piece) - originX, dy = GetY(piece) - originY, x = dx * cos + dy * sin, y = -dx * sin + dy * cos;
                minX = Math.Min(minX, x);
                maxX = Math.Max(maxX, x);
                minY = Math.Min(minY, y);
                maxY = Math.Max(maxY, y);
            }

            double middleX = (minX + maxX) * 0.5, middleY = (minY + maxY) * 0.5, halfX = (maxX - minX) * 0.5 + MARGIN, halfY = (maxY - minY) * 0.5 + MARGIN;
            double centerX = originX + middleX * cos - middleY * sin, centerY = originY + middleX * sin + middleY * cos;
            float reachX = (float)(Math.Abs(cos) * halfX + Math.Abs(sin) * halfY), reachY = (float)(Math.Abs(sin) * halfX + Math.Abs(cos) * halfY);
            HashSet<Piece> found = new HashSet<Piece>(output);
            _store.CollectNear(centerX, centerY, reachX, reachY, _near);
            foreach (Piece piece in _near)
            {
                if (!KoreaPieces.IsPalace(piece.Kind) && piece.Kind != KoreaPieces.Platform) continue;
                double dx = GetX(piece) - centerX, dy = GetY(piece) - centerY;
                if (Math.Abs(dx * cos + dy * sin) <= halfX && Math.Abs(-dx * sin + dy * cos) <= halfY && found.Add(piece)) output.Add(piece);
            }
        }

        // ── 땅 재기 ──────────────────────────────────────────────────

        /// <summary>구역마다 높이를 정한다. 놓을 수 없으면 까닭</summary>
        private string MeasureSections(PalaceSite site)
        {
            PalaceSection[] sections =
            {
                new PalaceSection { MinX = -1.0f, MaxX = COUNT_X + 1.0f, MinY = -3.5f, MaxY = WALL_1 + WALL_DEPTH },
                new PalaceSection { MinX = -1.0f, MaxX = COUNT_X + 1.0f, MinY = WALL_1 + WALL_DEPTH, MaxY = WALL_2 + WALL_DEPTH },
                new PalaceSection { MinX = -1.0f, MaxX = COUNT_X + 1.0f, MinY = WALL_2 + WALL_DEPTH, MaxY = GARDEN },
                new PalaceSection { MinX = AXIS - 2.5f, MaxX = AXIS + 2.5f, MinY = (float)PAVILION_Y - 2.5f, MaxY = (float)PAVILION_Y + 2.5f }
            };
            string problem = null;
            for (int i = 0; i < sections.Length; i++)
            {
                if (!TryMeasure(site.Wall, sections[i], out float average, out float lowest, out float highest)) return "지형 높이가 없음. 더 가까이 간다";

                // 뒤의 구역은 앞보다 낮아지지 않고, 석축의 단에 맞춘다. 정자는 제 땅의 평균이다
                bool isStepped = i == 1 || i == 2;
                float height = isStepped ? sections[i - 1].Height + Math.Max(0, Math.Min(MAX_STEPS, (int)Math.Round((average - sections[i - 1].Height) / STEP))) * STEP : average;
                sections[i].Height = height;
                sections[i].Cut = Math.Max(0.0f, highest - height);
                sections[i].Fill = Math.Max(0.0f, height - lowest);
                if (problem != null) continue;
                if (sections[i].Cut > MAX_CHANGE) problem = $"{sections[i].Cut:F1} m 를 깎아야 함 (최대 {MAX_CHANGE:F0} m)";
                else if (sections[i].Fill > MAX_CHANGE) problem = $"{sections[i].Fill:F1} m 를 돋워야 함 (최대 {MAX_CHANGE:F0} m)";
            }
            site.Sections = sections;
            return problem;
        }

        private bool TryMeasure(PalaceYardPlan wall, PalaceSection section, out float average, out float lowest, out float highest)
        {
            average = 0.0f;
            lowest = float.MaxValue;
            highest = float.MinValue;
            int stepsX = (int)Math.Ceiling((section.MaxX - section.MinX) / SURVEY_STEP), stepsY = (int)Math.Ceiling((section.MaxY - section.MinY) / SURVEY_STEP);
            double sum = 0.0;
            for (int j = 0; j <= stepsY; j++)
                for (int i = 0; i <= stepsX; i++)
                {
                    wall.ToWorld(section.MinX + (section.MaxX - section.MinX) * i / stepsX, section.MinY + (section.MaxY - section.MinY) * j / stepsY, out double x, out double y);
                    float? height = _heightQuery((float)x, (float)y);
                    if (!height.HasValue) return false;
                    sum += height.Value;
                    lowest = Math.Min(lowest, height.Value);
                    highest = Math.Max(highest, height.Value);
                }
            average = (float)(sum / ((stepsX + 1) * (stepsY + 1)));
            return true;
        }

        /// <summary>네모 안에 물이나 길, 논밭이 있으면 그 까닭</summary>
        private string FindBlock(PalaceYardPlan wall)
        {
            const int SPACING = 2;      // 살피는 간격 (칸)
            for (int j = -4; j <= COUNT_Y + 2; j += SPACING)
                for (int i = -2; i <= COUNT_X + 2; i += SPACING)
                {
                    wall.ToWorld(i, j, out double x, out double y);
                    string block = _blockQuery(x, y);
                    if (block != null) return block;
                }
            return null;
        }

        /// <summary>네모 안에 이미 지은 것이 있으면 그 까닭. 바위는 비켜나거나 남으므로 보지 않는다</summary>
        private string FindStructure(PalaceYardPlan wall)
        {
            wall.ToWorld(COUNT_X * 0.5, COUNT_Y * 0.5, out double x, out double y);
            Footprint area = new Footprint(x, y, (COUNT_X + 4) * KAN, (COUNT_Y + 6) * KAN, wall.Yaw);
            area.GetExtent(out float extentX, out float extentY);
            _store.CollectBuildingsNear(x, y, extentX, extentY, _nearBuildings);
            foreach (Building building in _nearBuildings)
                if (area.IsOverlapping(Footprint.Of(building, _store.ZoneSize), 0.0f)) return $"이미 지은 것이 있음 ({building.Blueprint.Name})";
            _store.CollectNear(x, y, extentX, extentY, _near);
            foreach (Piece piece in _near)
                if (!piece.Kind.IsRock && area.IsOverlapping(Footprint.Of(piece, _store.ZoneSize), 0.0f)) return $"이미 지은 것이 있음 ({piece.Kind.Name})";
            return null;
        }

        // ── 짓기 ─────────────────────────────────────────────────────

        /// <summary>회랑이나 궁담 하나를 두른다.</summary>
        private string AddYard(PalaceYardPlan plan, float groundZ, List<Piece> output)
        {
            string problem = _yardPlanner.Build(plan, groundZ, _part);
            output.AddRange(_part);
            _part.Clear();
            return problem;
        }

        /// <summary>정전: 두 단 월대 위의 이층 팔작. 앞에는 박석과 품계석, 궁문까지는 어도</summary>
        private void BuildThroneHall(PalaceYardPlan wall, float groundZ, PalaceHallBuilder builder)
        {
            const int STAIRS = 1 | 2 | 8;       // 앞과 양옆
            float lower = builder.BuildTerrace(PalaceHallBuilder.Inside(wall, AXIS - 9, 35, 18, 16), groundZ, true, STAIRS);
            float upper = builder.BuildTerrace(PalaceHallBuilder.Inside(wall, AXIS - 7, 37, 14, 12), lower, false, STAIRS);
            builder.BuildHall(PalaceHallBuilder.Inside(wall, AXIS - 5, 39, 10, 8), upper, PalaceRoofForm.TwoStory, true, PalaceInteriorLevel.Canopy);

            // 박석 마당. 회랑의 기단 밑까지 깐다
            for (int y = 22; y < 35; y += 2)
                for (int x = AXIS - 12; x <= AXIS + 12; x += 2) AddPaving(wall, x, y, groundZ, builder);
            for (int y = 3; y < 18; y += 2) AddPaving(wall, AXIS, y, groundZ, builder);      // 어도

            PieceKind stone = PalaceTerracePieces.RankStone;
            float top = groundZ + PalaceTerracePieces.RoughPaving.Rise + stone.Rise;
            for (int i = 0; i < 9; i++)
                for (int side = -1; side <= 1; side += 2)
                    builder.Add(wall, stone, AXIS + side * 3.0, 23.5 + i, top, top - stone.Thickness, 0, false);
        }

        private static void AddPaving(PalaceYardPlan wall, double x, double y, float groundZ, PalaceHallBuilder builder)
        {
            PieceKind paving = PalaceTerracePieces.RoughPaving;
            float top = groundZ + paving.Rise;
            builder.Add(wall, paving, x, y, top, top - paving.Thickness - PiecePlacer.FOUNDATION_DEPTH, 0, true);
        }

        /// <summary>편전: 한 단 월대 위의 단층 팔작</summary>
        private void BuildCouncilHall(PalaceYardPlan wall, float groundZ, PalaceHallBuilder builder)
        {
            float top = builder.BuildTerrace(PalaceHallBuilder.Inside(wall, AXIS - 5, 70, 10, 8), groundZ, true, 1);
            builder.BuildHall(PalaceHallBuilder.Inside(wall, AXIS - 3, 72, 6, 4), top, PalaceRoofForm.Paljak, true, PalaceInteriorLevel.Throne);
            for (int y = 66; y < 70; y += 2) AddPaving(wall, AXIS, y - 0.35, groundZ, builder);
        }

        /// <summary>침전: 가운데의 팔작 전각과, 마당을 마주 보는 좌우의 맞배 전각</summary>
        private void BuildLivingHalls(PalaceYardPlan wall, float groundZ, PalaceHallBuilder builder)
        {
            float top = builder.BuildTerrace(PalaceHallBuilder.Inside(wall, AXIS - 7, 96, 14, 8), groundZ, true, 1);
            builder.BuildHall(PalaceHallBuilder.Inside(wall, AXIS - 5, 98, 10, 4), top, PalaceRoofForm.Paljak, false, PalaceInteriorLevel.Ceiling);
            for (int side = -1; side <= 1; side += 2)
            {
                // 앞이 마당을 보게 돌린다. 왼쪽 전각은 왼쪽 앞 모퉁이가 마당 쪽의 앞이다
                int quarter = side < 0 ? 1 : 3;
                double x = AXIS + side * 10.0, y = side < 0 ? 90.0 : 98.0;
                float sideTop = builder.BuildTerrace(PalaceHallBuilder.Inside(wall, x, y, 8, 6, quarter), groundZ, true, 1);
                builder.BuildHall(PalaceHallBuilder.Inside(wall, x + side, y - side, 6, 4, quarter), sideTop, PalaceRoofForm.Matbae, false, PalaceInteriorLevel.Ceiling);
            }
            for (int y = 90; y < 96; y += 2) AddPaving(wall, AXIS, y - 0.35, groundZ, builder);
        }

        /// <summary>두 구역 사이의 석축. 높이가 같으면 아무것도 놓지 않는다.</summary>
        /// <param name="y">석축의 앞 (칸)</param>
        private void BuildStoneWall(PalaceYardPlan wall, int y, float lowZ, float highZ, PalaceHallBuilder builder)
        {
            int steps = (int)Math.Round((highZ - lowZ) / STEP);
            if (steps <= 0) return;

            PieceKind terrace = PalaceTerracePieces.Terrace, rail = PalaceTerracePieces.StoneRail;
            float top = highZ + STONE_LIP;
            for (int x = 1; x < COUNT_X; x += 2) builder.Add(wall, terrace, x, y + 1, top, lowZ - PiecePlacer.FOUNDATION_DEPTH, 0, true);
            for (int x = 0; x < COUNT_X; x++)
                if (!Array.Exists(WALL_STAIRS, at => Math.Abs(x + 0.5 - at) < 1.0)) builder.Add(wall, rail, x + 0.5, y, top + rail.Rise, top, 0, false);
            foreach (double at in WALL_STAIRS) builder.AddStairs(wall, 0, at, y, top, steps, true);
        }

        /// <summary>구역의 풀과 나무를 치우고 흙바닥으로 만든다. 심을 나무가 선 자리는 비운다.</summary>
        private void AddPackedYard(PalaceYardPlan wall, int fromY, int toY, float groundZ, PalaceHallBuilder builder)
        {
            const int SIZE = 4;         // 한 장의 크기 (칸)
            PieceKind yard = PalaceGroundPieces.PackedYard;
            float top = groundZ - PalaceGroundPieces.DEPTH;
            for (int y = fromY; y < toY; y += SIZE)
                for (int x = 0; x < COUNT_X; x += SIZE)
                {
                    double centerX = Math.Min(x, COUNT_X - SIZE) + SIZE * 0.5, centerY = Math.Min(y, toY - SIZE) + SIZE * 0.5;
                    if (!HasTree(wall, centerX, centerY, SIZE * 0.5)) builder.Add(wall, yard, centerX, centerY, top, top - yard.Thickness, 0, true);
                }
        }

        private bool HasTree(PalaceYardPlan wall, double x, double y, double half)
        {
            wall.ToWorld(x, y, out double worldX, out double worldY);
            double cos = Math.Cos(wall.Yaw), sin = Math.Sin(wall.Yaw);
            foreach (GeneratedTree tree in _trees)
            {
                double dx = (tree.X - worldX) / KAN, dy = (tree.Y - worldY) / KAN;
                if (Math.Abs(dx * cos + dy * sin) < half && Math.Abs(-dx * sin + dy * cos) < half) return true;
            }
            return false;
        }

        // ── 나무 ─────────────────────────────────────────────────────

        /// <summary>앞마당의 회화나무, 침전 뒤의 매화, 후원의 나무를 정한다. 같은 자리면 늘 같은 나무가 나온다</summary>
        private void PlanTrees(PalaceYardPlan wall)
        {
            const int GARDEN_TREES = 34;        // 후원에 심어 보는 나무의 수
            const double PAVILION_GAP = 3.2;    // 정자의 가운데에서 비우는 거리 (칸)
            Random random = new Random((int)Math.Round(wall.X) * 397 ^ (int)Math.Round(wall.Y));
            foreach (double x in new[] { 6.0, COUNT_X - 6.0 })
                foreach (double y in new[] { 6.0, 14.0 }) AddTree(wall, x, y, TreeSpecies.Sophora, random);

            TreeSpecies[] species = { TreeSpecies.RedPine, TreeSpecies.RedPine, TreeSpecies.Maple, TreeSpecies.Maehwa, TreeSpecies.CrapeMyrtle, TreeSpecies.Zelkova };
            for (int i = 0; i < GARDEN_TREES; i++)
            {
                double x = 1.5 + random.NextDouble() * (COUNT_X - 3.0), y = GARDEN + 0.8 + random.NextDouble() * (COUNT_Y - GARDEN - 2.3);
                if (Math.Abs(x - AXIS) < PAVILION_GAP && Math.Abs(y - PAVILION_Y) < PAVILION_GAP) continue;
                if (_trees.Exists(tree => IsNear(wall, tree, x, y, 1.9))) continue;
                AddTree(wall, x, y, species[random.Next(species.Length)], random);
            }
        }

        private static bool IsNear(PalaceYardPlan wall, GeneratedTree tree, double x, double y, double reach)
        {
            wall.ToWorld(x, y, out double worldX, out double worldY);
            double dx = tree.X - worldX, dy = tree.Y - worldY;
            return dx * dx + dy * dy < reach * KAN * reach * KAN;
        }

        private void AddTree(PalaceYardPlan wall, double x, double y, TreeSpecies species, Random random)
        {
            wall.ToWorld(x, y, out double worldX, out double worldY);
            _trees.Add(new GeneratedTree { X = worldX, Y = worldY, Species = (byte)species, Yaw = (byte)random.Next(256), Scale = (byte)random.Next(60, 200), Clearing = 4 });
        }

        private double GetX(Piece piece) => piece.ZoneX * (double)_store.ZoneSize + piece.LocalX;

        private double GetY(Piece piece) => piece.ZoneY * (double)_store.ZoneSize + piece.LocalY;
    }
}
