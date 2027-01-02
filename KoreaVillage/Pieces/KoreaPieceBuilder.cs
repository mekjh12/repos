using Structures;
using OpenGL;
using System;
using System.Collections.Generic;

namespace KoreaVillage
{
    /// <summary>
    /// # 한옥 부재의 모양 (KoreaPieceBuilder)
    /// 기와집과 초가집 부재, 마당 살림, 마을 시설, 다리의 윤곽을 `PieceMesher` 의 도구로 만든다
    ///
    /// ## 재질
    /// - 재질 번호는 `MATERIALS` 의 순서이다. 텍스처가 없는 면은 `NO_LAYER`
    ///
    /// ## LOD
    /// 종류마다 네 벌을 만든다. 멀리서 1 ~ 2 픽셀이 안 되는 것을 뺀다 (빼는 것의 크기는 `PieceLook.GetLodDetail`, 바꾸는 거리는 `StructureRenderer`)
    /// | LOD | 내용 |
    /// |---|---|
    /// | 0 | 모두 |
    /// | 1 | 수키와와 서까래를 빼고 기와 텍스처로 대신한다. 인방은 앞뒤 면만 |
    /// | 2 | 벽은 두께 없는 면 한 장이고 인방을 섞은 색을 입힌다. 지붕은 기와면, 처마 끝, 옆 마구리, 박공, 용마루만 |
    /// | 3 | 벽, 기와면, 박공, 용마루가 저마다 면 한 장. 이어 붙인 부재(`PieceRun`)를 가로로 늘여 그리므로 늘여도 되는 면만 쓴다 |
    ///
    /// ---
    /// > 추녀가 있는 지붕(팔작, 모퉁이, 사모)은 `KoreaPieceBuilder.Roof.cs`, 난간과 홍살문은 `KoreaPieceBuilder.Wood.cs`,
    /// > 초가지붕은 `KoreaPieceBuilder.Thatch.cs`, 흙벽과 싸리울은 `KoreaPieceBuilder.Mud.cs`, 마당 살림과 마을 시설은 `KoreaPieceBuilder.Props.cs`,
    /// > 궁의 기둥, 공포, 벽과 문은 `KoreaPieceBuilder.Palace.cs`, 궁의 지붕은 `KoreaPieceBuilder.PalaceRoof.cs`, 월대와 마당은 `KoreaPieceBuilder.Terrace.cs`, 궁담은 `KoreaPieceBuilder.PalaceFence.cs`, 육축과 홍예는 `KoreaPieceBuilder.Fort.cs`, 전각의 속은 `KoreaPieceBuilder.PalaceInterior.cs`, 문짝은 `KoreaPieceBuilder.Door.cs`, 다리는 `KoreaPieceBuilder.Bridge.cs`, 길가의 것은 `KoreaPieceBuilder.Roadside.cs` 에 있다
    /// > 바깥 크기는 `PieceKind` 의 값을 따른다. 처마, 주춧돌, 대문 지붕처럼 조금 튀어나온 것은 충돌에 넣지 않는다
    /// ! 창호, 마루, 박석 그림은 부재의 치수에 맞춰 그려져 있다. 치수를 바꾸면 그림도 바꿔야 한다
    /// </summary>
    public sealed partial class KoreaPieceBuilder : PieceMesher
    {
        // 재질 번호. MATERIALS 의 순서와 같아야 한다 (장대석 2, 나무 4, 막돌 13, 바위 16 은 PieceMesher 에 있다)
        internal const float LAYER_YARD_WALL = 0.0f;   // 토석담
        internal const float LAYER_PAVING = 1.0f;      // 박석 바닥 (한 칸에 3 x 3)
        private const float LAYER_PLASTER = 3.0f;      // 회벽
        private const float LAYER_DECK = 5.0f;         // 우물마루 (한 칸)
        private const float LAYER_GATE_PLANK = 6.0f;   // 대문 널
        private const float LAYER_PAPER_DOOR = 7.0f;   // 띠살 창호 (윗면에서 0.28 ~ 1.93 m 아래)
        private const float LAYER_ROOF_TILE = 8.0f;    // 기와 (골 간격 0.3 m)
        private const float LAYER_RIDGE_TILE = 9.0f;   // 용마루 적새
        internal const float LAYER_THATCH = 10.0f;     // 볏짚 이엉 (한 켜 0.4 m)
        private const float LAYER_MUD = 11.0f;         // 황토 흙벽
        internal const float LAYER_BRUSH = 12.0f;      // 싸리울 (윗면에서 0.3, 1.0 m 아래에 띠)
        private const float LAYER_LOG_END = 14.0f;     // 장작 마구리
        private const float LAYER_ONGGI = 15.0f;       // 옹기
        internal const float LAYER_RED_WOOD = 17.0f;   // 석간주(붉은 칠) 나무. 17 ~ 20 은 StructureInstanced.vert 가 나무로 본다
        private const float LAYER_DANCHEONG = 18.0f;   // 단청한 창방, 평방, 도리
        private const float LAYER_BRACKET = 19.0f;     // 공포
        private const float LAYER_LATTICE = 20.0f;     // 빗살창
        private const float LAYER_ROUGH_PAVING = 21.0f;   // 거친 박석
        private const float LAYER_PALACE_WALL = 22.0f;    // 궁담의 사고석 (한 켜 0.2 m)
        internal const float LAYER_FORT_STONE = 23.0f;    // 육축과 성벽의 성돌 (한 켜 0.4 m)

        private const float EAVE = 0.9f;               // 지붕 처마가 벽 중심선 밖으로 나온 길이 (m)
        private const float ROOF_RIDGE = 1.75f;        // 기둥 위에서 기와면 꼭대기까지의 높이 (m)
        private const float ROOF_SHEET = 0.16f;        // 지붕면의 두께 (m)
        private const float TILE_PITCH = 0.3f;         // 수키와 골 사이의 간격 (m). 한 칸이 정수 배여야 이음새가 맞는다
        private const int TILE_ROW_SIDES = 4;          // 수키와의 둥근 면을 나누는 수
        private const float TILE_ROW_STRIP = 0.0625f;  // 기와 그림에서 수키와가 차지하는 폭의 절반 (m)

        private static readonly int[] ROOF_SEGMENTS = { 8, 4, 2, 1 };   // LOD 마다 지붕 한 면을 곡선으로 나누는 수

        /// <summary>재질 이름. 순서가 재질 번호이다 (`Res\Structure\{이름}_color.png`)</summary>
        public static readonly string[] MATERIALS =
        {
            "yardwall", "paving", "stonebase", "plaster", "wood", "deck", "gateplank", "changho", "rooftile", "ridgetile",
            "thatch", "mudwall", "brush", "fieldstone", "logend", "onggi", ROCK_MATERIAL,
            "redwood", "dancheong", "bracket", "latticedoor", "roughpaving", "palacewall", "fortstone", "coffer", "throne"
        };

        /// <summary>
        /// 시차로 파이는 깊이. 재질의 실제 깊이(`reliefM`)에 곱하는 값이고, 여기에 다시 `StructureRenderer.Parallax` 를 곱한다. 없는 재질은 시차가 없다
        /// > 이음줄이 가는 것, 골이 이미 메시로 있는 것(기와), 둥근 메시에 입히는 것(막돌, 옹기)은 얕게 한다
        /// </summary>
        public static readonly IReadOnlyDictionary<string, float> PARALLAX_MATERIALS = new Dictionary<string, float>
        {
            { "yardwall", 1.0f }, { "paving", 0.45f }, { "stonebase", 0.6f }, { "plaster", 1.0f },
            { "wood", 1.0f }, { "deck", 0.45f }, { "gateplank", 0.5f }, { "changho", 0.8f },
            { "rooftile", 0.5f }, { "ridgetile", 0.8f }, { "thatch", 1.0f }, { "mudwall", 0.6f },
            { "brush", 0.5f }, { "fieldstone", 0.18f }, { "logend", 0.8f }, { "onggi", 0.4f },
            { "redwood", 1.0f }, { "dancheong", 0.5f }, { "bracket", 0.5f }, { "latticedoor", 0.8f }, { "roughpaving", 0.6f }, { "palacewall", 0.8f }, { "fortstone", 0.8f }, { "coffer", 0.8f }, { "throne", 0.6f }
        };
        private static readonly Vertex3f WOOD = new Vertex3f(0.70f, 0.65f, 0.62f);         // 기둥, 보 (어두운 나무)
        private static readonly Vertex3f WOOD_LIGHT = new Vertex3f(0.95f, 0.92f, 0.88f);   // 머름, 서까래 (밝은 나무)
        private static readonly Vertex3f WALL_FAR = new Vertex3f(0.865f, 0.834f, 0.815f);  // LOD2 회벽에 곱하는 색. 인방이 차지하는 넓이만큼 어둡다
        private static readonly Vertex3f WALL_MERGED = new Vertex3f(0.82f, 0.79f, 0.76f);  // LOD3 회벽에 곱하는 색. 먼 존에서는 벽 옆의 기둥도 빼므로 그만큼 더 어둡다
        private static readonly Vertex3f DOOR_FAR = new Vertex3f(0.61f, 0.55f, 0.50f);     // LOD3 창호문에서 회벽 색에 곱하는 값. 닫힌 문의 창호와 나무의 평균이다
        private static readonly Vertex3f RIDGE_FAR = new Vertex3f(0.40f, 0.41f, 0.43f);    // LOD3 용마루에서 회벽 색에 곱하는 값. 회줄과 적새의 평균이다
        private static readonly Vertex3f GATE_FAR = new Vertex3f(0.96f, 1.09f, 1.31f);     // LOD2 대문의 양옆에서 나무 색에 곱하는 값. 회벽, 기둥, 아랫돌의 평균이다
        private static readonly Vertex3f DECK_FAR = new Vertex3f(0.61f, 0.58f, 0.56f);     // LOD2 마루 옆면. 귀틀과 어두운 마루 밑의 평균이다

        /// <summary>재질 이름</summary>
        public override string[] Materials => MATERIALS;

        /// <summary>시차를 쓰는 재질</summary>
        public override IReadOnlyDictionary<string, float> ParallaxMaterials => PARALLAX_MATERIALS;

        /// <summary>한옥의 부재, 살림, 다리를 종류에 맞는 모양으로 만든다.</summary>
        protected override void Build(PieceKind kind)
        {
            if (kind == KoreaPieces.Platform) BuildPlatform(kind);
            else if (kind == KoreaPieces.Column) BuildColumn(kind);
            else if (kind == KoreaPieces.PlasterWall) BuildPlasterWall(kind);
            else if (kind == KoreaPieces.PaperDoor) BuildPaperDoor(kind);
            else if (kind == KoreaPieces.WoodDeck) BuildWoodDeck(kind);
            else if (kind == KoreaPieces.TileRoof) BuildTileRoof(kind);
            else if (kind == KoreaPieces.YardWall) BuildYardWall(kind);
            else if (kind == KoreaPieces.Gate) BuildGate(kind);
            else if (kind == KoreaPieces.HipRoof) BuildHipRoof(kind);
            else if (kind == KoreaPieces.CornerRoof) BuildCornerRoof(kind);
            else if (kind == KoreaPieces.PavilionRoof) BuildPavilionRoof(kind);
            else if (kind == KoreaPieces.Railing) BuildRailing(kind);
            else if (kind == KoreaPieces.RedGate) BuildRedGate(kind);
            else if (kind == KoreaPieces.ThatchRoof) BuildThatchRoof(kind);
            else if (kind == KoreaPieces.ThatchEnd) BuildThatchEnd(kind);
            else if (kind == KoreaPieces.ThatchCorner) BuildThatchCorner(kind);
            else if (kind == KoreaPieces.MudWall) BuildMudWall(kind);
            else if (kind == KoreaPieces.MudWindow) BuildMudWindow(kind);
            else if (kind == KoreaPieces.MudDoor) BuildMudDoor(kind);
            else if (kind == KoreaPieces.PlankDoor) BuildPlankDoor(kind);
            else if (kind == KoreaPieces.EarthPlatform) BuildEarthPlatform(kind);
            else if (kind == KoreaPieces.BrushFence) BuildBrushFence(kind);
            else if (kind == KoreaPieces.BrushGate) BuildBrushGate(kind);
            else if (kind == KoreaPieces.JarStand) BuildJarStand(kind);
            else if (kind == KoreaPieces.Well) BuildWell(kind);
            else if (kind == KoreaPieces.LowTable) BuildLowTable(kind);
            else if (kind == KoreaPieces.Firewood) BuildFirewood(kind);
            else if (kind == KoreaPieces.Haystack) BuildHaystack(kind);
            else if (kind == KoreaPieces.Chimney) BuildChimney(kind);
            else if (kind == KoreaPieces.Guardians) BuildGuardians(kind);
            else if (kind == KoreaPieces.SpiritPole) BuildSpiritPole(kind);
            else if (kind == KoreaPieces.StoneTower) BuildStoneTower(kind);
            else if (kind == KoreaPieces.StoneStairs) BuildStoneStairs(kind);
            else if (kind == KoreaPieces.SteppingStone || kind == KoreaPieces.TrailStep) BuildSteppingStone(kind);
            else if (kind == KoreaPieces.BridgeDeck) BuildBridgeDeck(kind);
            else if (kind == KoreaPieces.BridgeLeg) BuildBridgeLeg(kind);
            else if (kind == KoreaPieces.LandingDeck) BuildLandingDeck(kind);
            else if (kind == KoreaPieces.LandingPile) BuildLandingPile(kind);
            else if (kind == KoreaPieces.MilePost) BuildMilePost(kind);
            else if (kind == KoreaPieces.SpiritShrine) BuildSpiritShrine(kind);
            else if (kind == KoreaPieces.SpiritFlag) BuildSpiritFlag(kind);
            else if (kind == KoreaPieces.InnLantern) BuildInnLantern(kind);
            else if (kind == KoreaPieces.FieldWall) BuildFieldWall(kind);
            else if (KoreaPieces.IsPalace(kind)) BuildPalace(kind);
            else throw new ArgumentException("메시가 없는 종류입니다: " + kind.Name, nameof(kind));
        }

        /// <summary>기단: 윗면은 박석, 옆면은 장대석</summary>
        private void BuildPlatform(PieceKind kind)
        {
            float half = kind.Width * 0.5f;

            AddBox(-half, half, -half, half, -kind.Thickness, 0.0f, WHITE, LAYER_STONE_BASE, _lod >= 2 ? Faces.Sides : Faces.Sides | Faces.Bottom);   // 밑면은 위층 바닥을 올려다볼 때 보인다
            AddTop(half, half, WHITE, LAYER_PAVING);
        }

        /// <summary>기둥: 네모기둥과 주춧돌</summary>
        private void BuildColumn(PieceKind kind)
        {
            const float BASE_HALF = 0.2f;
            const float BASE_HEIGHT = 0.16f;
            float half = kind.Width * 0.5f;

            if (_lod == 3)
            {
                AddPanel(-half, half, 0.0f, -kind.Thickness, 0.0f, WOOD, LAYER_WOOD);
                AddSheet(P(0.0f, -half, -kind.Thickness), P(0.0f, half, -kind.Thickness), P(0.0f, half, 0.0f), P(0.0f, -half, 0.0f), WOOD, LAYER_WOOD, AXIS_X, AXIS_Z);
                return;
            }
            if (_lod == 2)
            {
                AddWood(-half, half, -half, half, -kind.Thickness, 0.0f, WOOD, Faces.Sides);
                return;
            }
            AddWood(-half, half, -half, half, -kind.Thickness + BASE_HEIGHT, 0.0f, WOOD, _lod == 0 ? Faces.All : Faces.Sides);
            AddBox(-BASE_HALF, BASE_HALF, -BASE_HALF, BASE_HALF, -kind.Thickness, -kind.Thickness + BASE_HEIGHT, WHITE, LAYER_PAVING, _lod == 0 ? Faces.All : Faces.Sides);
        }

        /// <summary>회벽: 나무 인방 세 줄 사이를 회로 채운다</summary>
        private void BuildPlasterWall(PieceKind kind)
        {
            float half = kind.Width * 0.5f;
            float depth = kind.Depth * 0.5f;
            float bottom = -kind.Thickness;

            if (_lod >= 2)
            {
                AddPanel(-half, half, 0.0f, bottom, 0.0f, _lod == 2 ? WALL_FAR : WALL_MERGED, LAYER_PLASTER);
                return;
            }
            Faces faces = _lod == 0 ? Faces.All : Faces.Front | Faces.Back;
            AddBox(-half, half, -depth * 0.55f, depth * 0.55f, bottom, 0.0f, WHITE, LAYER_PLASTER, faces);
            AddWood(-half, half, -depth, depth, -0.18f, 0.0f, WOOD, faces);                                      // 상방
            AddWood(-half, half, -depth * 0.85f, depth * 0.85f, bottom + 1.05f, bottom + 1.17f, WOOD, faces);    // 중방
            AddWood(-half, half, -depth, depth, bottom, bottom + 0.18f, WOOD, faces);                            // 하방
            AddWood(-0.05f, 0.05f, -depth * 0.8f, depth * 0.8f, bottom, 0.0f, WOOD, faces);                      // 가운데 벽선
        }

        /// <summary>창호문: 가운데는 여닫는 문짝, 양옆은 띠살 창호. 창살은 텍스처에 그려져 있다</summary>
        private void BuildPaperDoor(PieceKind kind)
        {
            const float LINTEL = 0.28f;
            const float SILL = 0.5f;
            float half = kind.Width * 0.5f;
            float open = kind.OpeningWidth * 0.5f;
            float depth = kind.Depth * 0.5f;
            float bottom = -kind.Thickness;

            if (_lod == 3)
            {
                AddPanel(-half, half, 0.0f, bottom, 0.0f, DOOR_FAR, LAYER_PLASTER);
                return;
            }
            if (_lod == 2)
            {
                AddPanel(-half, half, 0.0f, -LINTEL, 0.0f, WOOD, LAYER_WOOD);
                for (int side = -1; side <= 1; side += 2)
                {
                    float x0 = side < 0 ? -half : open;
                    float x1 = side < 0 ? -open : half;
                    AddPanel(x0, x1, 0.0f, bottom, bottom + SILL, Shade(WOOD_LIGHT, 0.95f), LAYER_WOOD);
                    AddPanel(x0, x1, 0.0f, bottom + SILL, -LINTEL, Shade(WHITE, 0.92f), LAYER_PAPER_DOOR);
                }
                AddPaperLeaves(kind, LINTEL);
                return;
            }
            Faces faces = _lod == 0 ? Faces.All : Faces.Front | Faces.Back;
            AddWood(-half, half, -depth, depth, -LINTEL, 0.0f, WOOD, _lod == 0 ? Faces.All : faces | Faces.Bottom);      // 상방

            for (int side = -1; side <= 1; side += 2)
            {
                float x0 = side < 0 ? -half : open;
                float x1 = side < 0 ? -open : half;

                AddWood(x0, x1, -depth, depth, bottom, bottom + 0.12f, WOOD, faces);                      // 하방
                AddWood(x0 + 0.03f, x1 - 0.03f, -depth * 0.5f, depth * 0.5f, bottom, bottom + SILL, WOOD_LIGHT, faces);      // 머름
                AddWood(x0, x1, -depth, depth, bottom + SILL, bottom + SILL + 0.07f, WOOD, faces);
                AddBox(x0 + 0.03f, x1 - 0.03f, -0.02f, 0.02f, bottom + SILL, -LINTEL, WHITE, LAYER_PAPER_DOOR, faces);       // 창호
                AddWood(x0, x0 + 0.06f, -depth * 0.97f, depth * 0.97f, bottom, -LINTEL, WOOD, faces | (_lod == 0 ? Faces.All : Faces.Ends));     // 문설주
                AddWood(x1 - 0.06f, x1, -depth * 0.97f, depth * 0.97f, bottom, -LINTEL, WOOD, faces | (_lod == 0 ? Faces.All : Faces.Ends));
            }
            AddPaperLeaves(kind, LINTEL);
        }

        /// <summary>대청마루: 우물마루 윗면과 둘레의 귀틀</summary>
        private void BuildWoodDeck(PieceKind kind)
        {
            const float FRAME = 0.12f;
            const float BEAM = 0.16f;
            float half = kind.Width * 0.5f;
            float inner = half - FRAME;

            if (_lod >= 2)
            {
                AddBox(-half, half, -half, half, -kind.Thickness, 0.0f, DECK_FAR, LAYER_WOOD, Faces.Sides);
                AddTop(half, half, WHITE, LAYER_DECK);
                return;
            }
            AddBox(-half + 0.04f, half - 0.04f, -half + 0.04f, half - 0.04f, -kind.Thickness, -BEAM * 0.5f, Shade(WOOD, 0.45f), LAYER_WOOD, _lod == 0 ? Faces.All : Faces.Sides);   // 마루 밑 (어둡게)

            for (int side = -1; side <= 1; side += 2)
            {
                float near = side < 0 ? -half : inner;
                AddWood(-half, half, near, near + FRAME, -BEAM, 0.0f, WOOD_LIGHT, Faces.All & ~Faces.Top);
                AddWood(near, near + FRAME, -inner, inner, -BEAM, 0.0f, WOOD_LIGHT, Faces.All & ~Faces.Top);
            }
            AddTop(half, half, WHITE, LAYER_DECK);
        }

        /// <summary>기와지붕: 안으로 휜 두 지붕면, 수키와 골, 용마루, 서까래, 도리와 대들보, 막힌 끝의 박공</summary>
        private void BuildTileRoof(PieceKind kind)
        {
            float half = kind.Width * 0.5f;
            float wall = kind.Depth * 0.5f;
            float length = wall + EAVE;
            float support = -kind.Rise;     // 기둥 윗면의 높이

            int segments = ROOF_SEGMENTS[_lod];

            // 도리 다섯 줄과, 양 끝의 대들보 반쪽
            for (int i = -1; i <= 1; i += 2)
            {
                AddPurlin(-half, half, i * wall, false, support);
                AddPurlin(-half, half, i * MIDDLE_PURLIN, false, support + MIDDLE_PURLIN_Z);
                float outer = IsOpen(i) ? half : half - 0.03f;      // 막힌 끝에서는 박공 안쪽에 둔다
                AddFrame(i < 0 ? -outer : outer - BEAM_HALF, i < 0 ? -outer + BEAM_HALF : outer, false, support);
            }
            AddPurlin(-half, half, 0.0f, false, support + RIDGE_PURLIN_Z);

            for (int side = -1; side <= 1; side += 2)
            {
                float run = 0.0f;           // 용마루에서 지붕면을 따라 내려온 거리. 기와 무늬가 토막 사이에서 이어지게 한다
                for (int i = 0; i < segments; i++)
                {
                    float y0 = side * length * i / segments;
                    float y1 = side * length * (i + 1) / segments;
                    float z0 = support + RoofHeight(Math.Abs(y0) / length);
                    float z1 = support + RoofHeight(Math.Abs(y1) / length);
                    Vertex3f up = P(0.0f, y0 - y1, z0 - z1);      // 용마루 쪽
                    Vertex3f sheet = P(0.0f, 0.0f, -ROOF_SHEET);

                    AddSheet(P(-half, y0, z0), P(half, y0, z0), P(half, y1, z1), P(-half, y1, z1), WHITE, LAYER_ROOF_TILE, AXIS_Z, up, null, run);   // 기와면
                    if (_lod < 2) AddSheet(Add(P(-half, y0, z0), sheet), Add(P(half, y0, z0), sheet), Add(P(half, y1, z1), sheet), Add(P(-half, y1, z1), sheet),
                        Shade(WHITE, 0.72f), LAYER_PLASTER, P(0.0f, 0.0f, -1.0f), up, null, run);                                                   // 처마 밑
                    for (int end = -1; end <= 1 && _lod < 3; end += 2)                                                                             // 옆 마구리
                    {
                        if (IsOpen(end)) continue;
                        float x = end * (half + 0.005f);          // 용마루의 옆면과 겹쳐 지글거리지 않게 조금 내민다
                        AddSheet(P(x, y0, z0), P(x, y1, z1), Add(P(x, y1, z1), sheet), Add(P(x, y0, z0), sheet), WOOD_LIGHT, LAYER_WOOD, P(end, 0.0f, 0.0f), up, null, run);
                    }

                    if (_lod == 0)
                    {
                        bool isEave = i == segments - 1;
                        float rafter = isEave ? 0.85f : 1.0f;     // 서까래는 처마 끝보다 조금 안쪽에서 끝난다
                        AddTileRows(half, y0, z0, y1, z1, run, isEave);
                        AddRafters(half, y0, z0 - ROOF_SHEET, y0 + (y1 - y0) * rafter, z0 + (z1 - z0) * rafter - ROOF_SHEET, run, isEave);
                    }
                    run += Length(up);

                    // 박공: 벽 중심선 안쪽만, 기둥 윗면에서 지붕면 밑까지 (LOD2 는 아래에서 한 장으로 만든다)
                    if (_lod >= 2) continue;
                    float g0 = Math.Min(Math.Abs(y0), wall) * side;
                    float g1 = Math.Min(Math.Abs(y1), wall) * side;
                    if (g0 == g1) continue;
                    float top0 = support + RoofHeight(Math.Abs(g0) / length) - ROOF_SHEET;
                    float top1 = support + RoofHeight(Math.Abs(g1) / length) - ROOF_SHEET;
                    for (int end = -1; end <= 1; end += 2)
                    {
                        if (IsOpen(end)) continue;
                        float x = end * (half - 0.02f);
                        AddSheet(P(x, g0, support), P(x, g1, support), P(x, g1, top1), P(x, g0, top0), WHITE, LAYER_PLASTER, P(end, 0.0f, 0.0f), AXIS_Z);
                    }
                }

                if (_lod == 2)
                {
                    // 박공을 한 장으로. 지붕면 밑까지 막는다
                    for (int end = -1; end <= 1; end += 2)
                    {
                        if (IsOpen(end)) continue;
                        float x = end * (half - 0.02f);
                        AddSheet(P(x, 0.0f, support), P(x, side * wall, support), P(x, side * wall, support + RoofHeight(wall / length) - ROOF_SHEET * 0.5f),
                            P(x, 0.0f, support + RoofHeight(0.0f) - ROOF_SHEET * 0.5f), WHITE, LAYER_PLASTER, P(end, 0.0f, 0.0f), AXIS_Z);
                    }
                }

                if (_lod == 3) continue;

                // 처마 끝 기와 마구리
                float eave = support + RoofHeight(1.0f);
                AddSheet(P(-half, side * length, eave), P(half, side * length, eave),
                         P(half, side * length, eave - ROOF_SHEET), P(-half, side * length, eave - ROOF_SHEET), WHITE, LAYER_RIDGE_TILE, P(0.0f, side, 0.0f), AXIS_Z);
            }

            float ridge = support + ROOF_RIDGE;
            if (_lod == 3)
            {
                // 박공은 삼각형 하나로 둔다
                for (int end = -1; end <= 1; end += 2)
                {
                    if (IsOpen(end)) continue;
                    float x = end * (half - 0.02f);
                    AddSheet(P(x, -wall, support), P(x, wall, support), P(x, 0.0f, ridge - ROOF_SHEET * 0.5f), P(x, 0.0f, ridge - ROOF_SHEET * 0.5f),
                        WHITE, LAYER_PLASTER, P(end, 0.0f, 0.0f), AXIS_Z);
                }
            }
            AddMainRidge(-half, half, false, ridge);
        }

        /// <summary>만드는 중인 지붕의 끝(+x 는 1, -x 는 -1)이 열려 있는가</summary>
        private bool IsOpen(int end)
        {
            return _openEnds == PieceModel.BOTH_OPEN || (_openEnds == PieceModel.ONE_OPEN && end < 0);
        }

        /// <summary>담장: 토석담 텍스처를 입힌 몸통과 기와 지붕</summary>
        private void BuildYardWall(PieceKind kind)
        {
            const float CAP = 0.36f;
            float half = kind.Width * 0.5f;
            float depth = kind.Depth * 0.5f;

            AddBox(-half, half, -depth, depth, -kind.Thickness, -CAP + 0.05f, WHITE, LAYER_YARD_WALL, _lod == 0 ? Faces.All : _lod < 3 ? Faces.Sides : Faces.Front | Faces.Back);
            AddSmallRoof(half, depth + 0.16f, -CAP, 0.0f);
        }

        /// <summary>대문: 양쪽 문설주와 벽, 안으로 열리는 널문 두 짝, 작은 기와지붕</summary>
        private void BuildGate(PieceKind kind)
        {
            const float ROOF = 0.6f;
            const float LEAF = 0.05f;
            float half = kind.Width * 0.5f;
            float open = kind.OpeningWidth * 0.5f;
            float depth = kind.Depth * 0.5f;
            float bottom = -kind.Thickness;

            if (_lod >= 2)
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    AddPanel(side < 0 ? -half : open, side < 0 ? -open : half, 0.0f, bottom, -ROOF, GATE_FAR, LAYER_WOOD);
                }
                AddPlankLeaves(kind, LEAF, -ROOF - 0.305f, 3, 0.75f);
                AddPanel(-open, open, 0.0f, -ROOF - 0.3f, -ROOF, WOOD, LAYER_WOOD);
                AddSmallRoof(half, depth + 0.5f, -ROOF, 0.0f);
                return;
            }

            Faces faces = _lod == 0 ? Faces.All : Faces.Sides;     // 위아래는 지붕과 땅에 가려진다
            for (int side = -1; side <= 1; side += 2)
            {
                float x0 = side < 0 ? -half : open;
                float x1 = side < 0 ? -open : half;
                float in0 = x0 + 0.03f;     // 문설주와 바깥 기둥의 면과 겹치지 않게 안으로 들인다
                float in1 = x1 - 0.03f;
                AddBox(in0, in1, -depth * 0.6f, depth * 0.6f, bottom, -ROOF, WHITE, LAYER_PLASTER, faces);
                AddWood(side < 0 ? -open - 0.18f : open, side < 0 ? -open : open + 0.18f, -depth, depth, bottom, -ROOF, WOOD, faces);      // 문설주
                AddWood(side < 0 ? -half : half - 0.12f, side < 0 ? -half + 0.12f : half, -depth, depth, bottom, -ROOF, WOOD, faces);      // 바깥 기둥
                AddBox(in0, in1, -depth * 0.8f, depth * 0.8f, bottom, bottom + 0.39f, WHITE, LAYER_STONE_BASE);                        // 아랫돌
            }
            AddPlankLeaves(kind, LEAF, -ROOF - 0.305f, 3, 0.75f);        // 안으로 열린다
            AddWood(-half, half, -depth * 1.03f, depth * 1.03f, -ROOF - 0.3f, -ROOF, WOOD);        // 문 위 인방
            AddSmallRoof(half, depth + 0.5f, -ROOF, 0.0f);
        }

        /// <summary>담장과 대문에 얹는 작은 맞배 기와지붕</summary>
        /// <param name="half">가로 절반</param>
        /// <param name="reach">가운데에서 처마 끝까지</param>
        /// <param name="eaveZ">처마 높이</param>
        /// <param name="topZ">용마루 윗면 높이</param>
        private void AddSmallRoof(float half, float reach, float eaveZ, float topZ)
        {
            const float SHEET = 0.07f;
            float ridge = topZ - 0.1f;

            for (int side = -1; side <= 1; side += 2)
            {
                float y = side * reach;
                Vertex3f up = P(0.0f, -y, ridge - eaveZ - SHEET);
                AddSheet(P(-half, 0.0f, ridge), P(half, 0.0f, ridge), P(half, y, eaveZ + SHEET), P(-half, y, eaveZ + SHEET), WHITE, LAYER_ROOF_TILE, AXIS_Z, up, null, 0.0f);
                if (_lod < 2) AddSheet(P(-half, 0.0f, eaveZ), P(half, 0.0f, eaveZ), P(half, y, eaveZ), P(-half, y, eaveZ), Shade(WHITE, 0.6f), LAYER_PLASTER, P(0.0f, 0.0f, -1.0f), AXIS_Y);
                if (_lod < 3) AddSheet(P(-half, y, eaveZ), P(half, y, eaveZ), P(half, y, eaveZ + SHEET), P(-half, y, eaveZ + SHEET), WHITE, LAYER_RIDGE_TILE, P(0.0f, side, 0.0f), AXIS_Z);
                for (int end = -1; end <= 1 && _lod < 2; end += 2)
                    AddSheet(P(end * half, 0.0f, ridge), P(end * half, y, eaveZ + SHEET), P(end * half, y, eaveZ), P(end * half, 0.0f, eaveZ),
                        Shade(WHITE, 0.65f), LAYER_PLASTER, P(end, 0.0f, 0.0f), AXIS_Z);
                if (_lod == 0) AddTileRows(half, 0.0f, ridge, y, eaveZ + SHEET, 0.0f, true);
            }
            if (_lod == 0) AddTileRow(P(-half, 0.0f, ridge - 0.04f), P(half, 0.0f, ridge - 0.04f), AXIS_Y, 0.09f, topZ - ridge + 0.04f, TILE_PITCH * 0.5f, 0.0f, true, true);
            else if (_lod < 3) AddBox(-half, half, -0.08f, 0.08f, ridge - 0.04f, topZ - 0.02f, WHITE, LAYER_ROOF_TILE, Faces.Sides | Faces.Top);
        }

        /// <summary>지붕면 한 토막에 수키와 골을 세운다. (y0, z0) 에서 (y1, z1) 로 흘러내린다.</summary>
        /// <param name="run">(y0, z0) 이 용마루에서 지붕면을 따라 내려온 거리</param>
        /// <param name="isEave">처마 끝 토막인가. 끝을 막는다</param>
        private void AddTileRows(float half, float y0, float z0, float y1, float z1, float run, bool isEave)
        {
            int rows = (int)Math.Round(half * 2.0f / TILE_PITCH);

            for (int i = 0; i < rows; i++)
            {
                float x = -half + (i + 0.5f) * TILE_PITCH;
                AddTileRow(P(x, y0, z0), P(x, y1, z1), AXIS_X, 0.065f, 0.06f, x, run, false, isEave);
            }
        }

        /// <summary>둥근 기와 한 줄. 바닥 가운데 선이 `from` 에서 `to` 로 간다.</summary>
        /// <param name="side">줄의 옆 방향 (길이 1)</param>
        /// <param name="radius">폭의 절반</param>
        /// <param name="height">높이</param>
        /// <param name="u">기와 그림에서 수키와 한가운데의 가로 자리 (m)</param>
        /// <param name="v">from 의 세로 자리 (m)</param>
        /// <param name="closeFrom">from 쪽 끝을 막는가</param>
        /// <param name="closeTo">to 쪽 끝을 막는가</param>
        private void AddTileRow(Vertex3f from, Vertex3f to, Vertex3f side, float radius, float height, float u, float v, bool closeFrom, bool closeTo)
        {
            Vertex3f up = Sub(from, to);
            Vertex3f[] arc = new Vertex3f[TILE_ROW_SIDES + 1];
            for (int i = 0; i <= TILE_ROW_SIDES; i++)
            {
                double angle = Math.PI * i / TILE_ROW_SIDES;
                arc[i] = Add(Scale(side, -radius * (float)Math.Cos(angle)), P(0.0f, 0.0f, height * (float)Math.Sin(angle)));
            }

            for (int i = 0; i < TILE_ROW_SIDES; i++)
            {
                // 둥근 면을 펴면 그림의 수키와 폭보다 넓다. 그림 밖으로 나가지 않게 면마다 자리를 안쪽으로 당긴다
                float width = Length(Sub(arc[i + 1], arc[i]));
                float center = (i + 0.5f - TILE_ROW_SIDES * 0.5f) * width;
                float limit = Math.Max(0.0f, TILE_ROW_STRIP - width * 0.5f);
                center = Math.Max(-limit, Math.Min(limit, center));

                Vertex3f outward = Add(arc[i], arc[i + 1]);
                AddSheet(Add(from, arc[i]), Add(from, arc[i + 1]), Add(to, arc[i + 1]), Add(to, arc[i]), WHITE, LAYER_ROOF_TILE, outward, up, u + center, v);

                if (closeFrom) AddSheet(from, Add(from, arc[i]), Add(from, arc[i + 1]), from, Shade(WHITE, 1.2f), LAYER_ROOF_TILE, up, AXIS_Z, u, 0.15f);
                if (closeTo) AddSheet(to, Add(to, arc[i]), Add(to, arc[i + 1]), to, Shade(WHITE, 1.2f), LAYER_ROOF_TILE, Scale(up, -1.0f), AXIS_Z, u, 0.15f);
            }
        }

        /// <summary>지붕면 한 토막의 밑에 서까래를 댄다. (y0, z0) 에서 (y1, z1) 로 흘러내린다. 높이는 지붕면 밑이다.</summary>
        /// <param name="run">(y0, z0) 이 용마루에서 지붕면을 따라 내려온 거리</param>
        /// <param name="isEave">처마 끝 토막인가. 끝을 막는다</param>
        private void AddRafters(float half, float y0, float z0, float y1, float z1, float run, bool isEave)
        {
            const int COUNT = 6;
            const float RADIUS = 0.05f;
            Vertex3f up = P(0.0f, y0 - y1, z0 - z1);

            for (int i = 0; i < COUNT; i++)
            {
                float x = -half + (i + 0.5f) * half * 2.0f / COUNT;
                float v = run + 0.53f * i;    // 서까래마다 다른 결
                Vertex3f a0 = P(x - RADIUS, y0, z0), a1 = P(x - RADIUS, y1, z1);
                Vertex3f b0 = P(x + RADIUS, y0, z0), b1 = P(x + RADIUS, y1, z1);
                Vertex3f c0 = P(x + RADIUS, y0, z0 - RADIUS * 2.0f), c1 = P(x + RADIUS, y1, z1 - RADIUS * 2.0f);
                Vertex3f d0 = P(x - RADIUS, y0, z0 - RADIUS * 2.0f), d1 = P(x - RADIUS, y1, z1 - RADIUS * 2.0f);

                AddSheet(b0, c0, c1, b1, WOOD_LIGHT, LAYER_WOOD, AXIS_X, up, null, v);
                AddSheet(c0, d0, d1, c1, WOOD_LIGHT, LAYER_WOOD, P(0.0f, 0.0f, -1.0f), up, null, v);
                AddSheet(d0, a0, a1, d1, WOOD_LIGHT, LAYER_WOOD, P(-1.0f, 0.0f, 0.0f), up, null, v);
                if (isEave) AddSheet(a1, b1, c1, d1, Shade(WOOD_LIGHT, 1.3f), LAYER_WOOD, Scale(up, -1.0f), AXIS_Z, null, v);
            }
        }

        /// <summary>기둥 윗면에서 잰 기와면의 높이. t 는 용마루 0, 처마 끝 1. 처마 쪽이 완만하게 휜다.</summary>
        private static float RoofHeight(float t)
        {
            float u = 1.0f - t;
            return ROOF_RIDGE * (0.6f * u + 0.4f * u * u) - 0.05f * t;
        }

        /// <summary>용마루에서 처마 쪽으로 run (m) 만큼 내려온 자리의 지붕면의 높이. 기둥 윗면에서 잰다. 처마보다 멀면 처마 끝의 높이이다</summary>
        internal static float GetRoofHeight(PieceKind kind, float run)
        {
            return kind.IsThatched ? ThatchHeight(Math.Min(run, THATCH_LENGTH)) : RoofHeight(Math.Min(run / ROOF_LENGTH, 1.0f));
        }
    }
}
