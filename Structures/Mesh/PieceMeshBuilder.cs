using OpenGL;
using System;
using System.Collections.Generic;

namespace Structures
{
    /// <summary>
    /// # 부재 메시 만들기 (PieceMeshBuilder)
    /// 기와집과 초가집 부재의 윤곽을 상자와 면으로 만들고, 면마다 재질 텍스처를 정한다. 사각형 하나 = 꼭짓점 4개 + 인덱스 6개
    ///
    /// ## 좌표
    /// - 가운데가 (0, 0), **윗면이 z = 0** 이고 아래로 내려간다. (`Piece.TopZ` 에 맞춘다)
    /// - x 는 가로(벽 방향, 도리 방향), y 는 세로(벽 두께, 지붕이 흘러내리는 방향)
    ///
    /// ## 꼭짓점 (float 18개)
    /// | 속성 | 값 |
    /// |---|---|
    /// | 위치 3 | 메시 좌표 (m) |
    /// | 색 3 | 텍스처에 곱하는 색. 텍스처가 없으면 그대로 쓴다 |
    /// | 법선 3 | 바깥쪽 |
    /// | 접선 3 | 텍스처의 가로 방향 |
    /// | 재질 3 | 재질 번호, 텍스처를 미는 거리 가로, 세로 (m) |
    /// | 돌쩌귀 3 | 문짝이 도는 축의 X, Y (m) 와 활짝 열린 각도 (라디안). 문짝이 아니면 0 (`PieceMeshBuilder.Door.cs`) |
    ///
    /// ## 재질
    /// - 재질 번호는 `MATERIALS` 의 순서이다. 텍스처가 없는 면은 `NO_LAYER`
    /// - 텍스처 좌표는 위치에서 구하므로 면마다 **텍스처의 위쪽** 만 정하면 된다. 나무는 위쪽이 결 방향이다
    ///
    /// ## LOD
    /// 종류마다 네 벌을 만든다. 멀리서 1 ~ 2 픽셀이 안 되는 것을 뺀다 (빼는 것의 크기는 `GetLodDetail`, 바꾸는 거리는 `StructureRenderer`)
    /// | LOD | 내용 |
    /// |---|---|
    /// | 0 | 모두 |
    /// | 1 | 수키와와 서까래를 빼고 기와 텍스처로 대신한다. 인방은 앞뒤 면만 |
    /// | 2 | 벽은 두께 없는 면 한 장이고 인방을 섞은 색을 입힌다. 지붕은 기와면, 처마 끝, 옆 마구리, 박공, 용마루만 |
    /// | 3 | 벽, 기와면, 박공, 용마루가 저마다 면 한 장. 이어 붙인 부재(`PieceRun`)를 가로로 늘여 그리므로 늘여도 되는 면만 쓴다 |
    ///
    /// ---
    /// > 추녀가 있는 지붕(팔작, 모퉁이, 사모)은 `PieceMeshBuilder.Roof.cs`, 난간과 홍살문은 `PieceMeshBuilder.Wood.cs`,
    /// > 초가지붕은 `PieceMeshBuilder.Thatch.cs`, 흙벽과 싸리울은 `PieceMeshBuilder.Mud.cs`, 마당 살림과 마을 시설은 `PieceMeshBuilder.Props.cs`,
    /// > 바위는 `PieceMeshBuilder.Rock.cs`, 다리는 `PieceMeshBuilder.Bridge.cs` 에 있다
    /// > 바깥 크기는 `PieceKind` 의 값을 따른다. 처마, 주춧돌, 대문 지붕처럼 조금 튀어나온 것은 충돌에 넣지 않는다
    /// ! 창호, 마루, 박석 그림은 부재의 치수에 맞춰 그려져 있다. 치수를 바꾸면 그림도 바꿔야 한다
    /// ! 면의 감는 방향은 맞추지 않으므로 면 제거를 끄고 그린다
    /// </summary>
    public sealed partial class PieceMeshBuilder
    {
        public const int FLOATS_PER_VERTEX = 18;       // 꼭짓점 하나의 float 수 (위치 3, 색 3, 법선 3, 접선 3, 재질 3, 돌쩌귀 3)
        public const float NO_LAYER = -1.0f;           // 텍스처가 없는 면의 재질 번호
        public const float MIN_FOUNDATION = 0.01f;     // 이보다 얇은 기초는 그리지 않는다 (m). StructureCull.comp 와 같게
        private const float ROUND_FOUNDATION = 0.96f;  // 둥근 기초의 반지름 / 부재 너비의 절반
        public const int LOD_COUNT = 4;                // 종류마다 만드는 메시의 수
        public const string ROCK_MATERIAL = "rock";    // 바위 재질의 이름. 그림은 `Res\Structure` 가 아니라 테마의 `Ground` 에 있다

        // 재질 번호. MATERIALS 의 순서와 같아야 한다
        private const float LAYER_YARD_WALL = 0.0f;    // 토석담
        private const float LAYER_PAVING = 1.0f;       // 박석 바닥 (한 칸에 3 x 3)
        private const float LAYER_STONE_BASE = 2.0f;   // 장대석 (한 줄 0.3 m)
        private const float LAYER_PLASTER = 3.0f;      // 회벽
        internal const float LAYER_WOOD = 4.0f;        // 기둥, 보, 서까래
        private const float LAYER_DECK = 5.0f;         // 우물마루 (한 칸)
        private const float LAYER_GATE_PLANK = 6.0f;   // 대문 널
        private const float LAYER_PAPER_DOOR = 7.0f;   // 띠살 창호 (윗면에서 0.28 ~ 1.93 m 아래)
        private const float LAYER_ROOF_TILE = 8.0f;    // 기와 (골 간격 0.3 m)
        private const float LAYER_RIDGE_TILE = 9.0f;   // 용마루 적새
        internal const float LAYER_THATCH = 10.0f;     // 볏짚 이엉 (한 켜 0.4 m)
        private const float LAYER_MUD = 11.0f;         // 황토 흙벽
        private const float LAYER_BRUSH = 12.0f;       // 싸리울 (윗면에서 0.3, 1.0 m 아래에 띠)
        private const float LAYER_FIELD_STONE = 13.0f; // 막돌 (진흙 없이 쌓은 돌)
        private const float LAYER_LOG_END = 14.0f;     // 장작 마구리
        private const float LAYER_ONGGI = 15.0f;       // 옹기
        private const float LAYER_ROCK = 16.0f;        // 바위. 그림은 테마의 것을 쓴다. Structure.frag 와 같게

        private const float EAVE = 0.9f;               // 지붕 처마가 벽 중심선 밖으로 나온 길이 (m)
        private const float ROOF_RIDGE = 1.75f;        // 기둥 위에서 기와면 꼭대기까지의 높이 (m)
        private const float ROOF_SHEET = 0.16f;        // 지붕면의 두께 (m)
        private const float TILE_PITCH = 0.3f;         // 수키와 골 사이의 간격 (m). 한 칸이 정수 배여야 이음새가 맞는다
        private const int TILE_ROW_SIDES = 4;          // 수키와의 둥근 면을 나누는 수
        private const float TILE_ROW_STRIP = 0.0625f;  // 기와 그림에서 수키와가 차지하는 폭의 절반 (m)

        /// <summary>상자에서 만들 면</summary>
        [Flags]
        private enum Faces
        {
            Top = 1,            // +z
            Bottom = 2,         // -z
            Front = 4,          // -y
            Back = 8,           // +y
            Left = 16,          // -x
            Right = 32,         // +x
            Ends = Left | Right,
            Sides = Front | Back | Ends,
            All = Top | Bottom | Sides
        }

        private static readonly int[] ROOF_SEGMENTS = { 8, 4, 2, 1 };   // LOD 마다 지붕 한 면을 곡선으로 나누는 수

        /// <summary>재질 이름. 순서가 재질 번호이다 (`Res\Structure\{이름}_color.png`)</summary>
        public static readonly string[] MATERIALS =
        {
            "yardwall", "paving", "stonebase", "plaster", "wood", "deck", "gateplank", "changho", "rooftile", "ridgetile",
            "thatch", "mudwall", "brush", "fieldstone", "logend", "onggi", ROCK_MATERIAL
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
            { "brush", 0.5f }, { "fieldstone", 0.18f }, { "logend", 0.8f }, { "onggi", 0.4f }
        };

        private static readonly Vertex3f WHITE = new Vertex3f(1.0f, 1.0f, 1.0f);           // 텍스처 색 그대로
        private static readonly Vertex3f WOOD = new Vertex3f(0.70f, 0.65f, 0.62f);         // 기둥, 보 (어두운 나무)
        private static readonly Vertex3f WOOD_LIGHT = new Vertex3f(0.95f, 0.92f, 0.88f);   // 머름, 서까래 (밝은 나무)
        private static readonly Vertex3f WALL_FAR = new Vertex3f(0.865f, 0.834f, 0.815f);  // LOD2 회벽에 곱하는 색. 인방이 차지하는 넓이만큼 어둡다
        private static readonly Vertex3f WALL_MERGED = new Vertex3f(0.82f, 0.79f, 0.76f);  // LOD3 회벽에 곱하는 색. 먼 존에서는 벽 옆의 기둥도 빼므로 그만큼 더 어둡다
        private static readonly Vertex3f DOOR_FAR = new Vertex3f(0.61f, 0.55f, 0.50f);     // LOD3 창호문에서 회벽 색에 곱하는 값. 닫힌 문의 창호와 나무의 평균이다
        private static readonly Vertex3f RIDGE_FAR = new Vertex3f(0.40f, 0.41f, 0.43f);    // LOD3 용마루에서 회벽 색에 곱하는 값. 회줄과 적새의 평균이다
        private static readonly Vertex3f GATE_FAR = new Vertex3f(0.96f, 1.09f, 1.31f);     // LOD2 대문의 양옆에서 나무 색에 곱하는 값. 회벽, 기둥, 아랫돌의 평균이다
        private static readonly Vertex3f DECK_FAR = new Vertex3f(0.61f, 0.58f, 0.56f);     // LOD2 마루 옆면. 귀틀과 어두운 마루 밑의 평균이다

        private static readonly Vertex3f AXIS_X = new Vertex3f(1.0f, 0.0f, 0.0f);          // 가로
        private static readonly Vertex3f AXIS_Y = new Vertex3f(0.0f, 1.0f, 0.0f);          // 세로
        private static readonly Vertex3f AXIS_Z = new Vertex3f(0.0f, 0.0f, 1.0f);          // 높이

        private readonly List<float> _vertices = new List<float>(131072);    // 만드는 중인 꼭짓점
        private readonly List<uint> _indices = new List<uint>(16384);         // 만드는 중인 인덱스 (삼각형 목록)
        private int _lod;                                                    // 만드는 중인 LOD
        private int _openEnds;                                               // 만드는 중인 지붕의 열린 끝 (`PieceModel`)
        private Vertex3f _hinge;                                             // 만드는 중인 문짝의 돌쩌귀 자리 X, Y 와 활짝 열린 각도 (라디안). 문짝이 아니면 0
        private int _woodCount;                                              // 이 종류에서 지금까지 만든 나무 수. 나무마다 다른 결을 쓰게 한다

        /// <summary>지금까지 만든 꼭짓점 수</summary>
        public int VertexCount => _vertices.Count / FLOATS_PER_VERTEX;

        /// <summary>지금까지 만든 인덱스 수</summary>
        public int IndexCount => _indices.Count;

        /// <summary>
        /// 종류 하나의 메시를 뒤에 덧붙인다.
        /// </summary>
        /// <param name="kind">종류</param>
        /// <param name="lod">자세한 정도 (0 ~ `LOD_COUNT` - 1). 0 이 가장 자세하다</param>
        /// <param name="openEnds">기와지붕과 초가지붕에서 박공으로 막지 않을 끝 (`PieceModel`). 나머지 종류는 쓰지 않는다</param>
        internal void Append(PieceKind kind, int lod, int openEnds = PieceModel.CLOSED)
        {
            if (lod < 0 || lod >= LOD_COUNT) throw new ArgumentOutOfRangeException(nameof(lod));

            _lod = lod;
            _woodCount = 0;
            _openEnds = openEnds;
            if (kind == PieceKind.Platform) BuildPlatform(kind);
            else if (kind == PieceKind.Column) BuildColumn(kind);
            else if (kind == PieceKind.PlasterWall) BuildPlasterWall(kind);
            else if (kind == PieceKind.PaperDoor) BuildPaperDoor(kind);
            else if (kind == PieceKind.WoodDeck) BuildWoodDeck(kind);
            else if (kind == PieceKind.TileRoof) BuildTileRoof(kind);
            else if (kind == PieceKind.YardWall) BuildYardWall(kind);
            else if (kind == PieceKind.Gate) BuildGate(kind);
            else if (kind == PieceKind.HipRoof) BuildHipRoof(kind);
            else if (kind == PieceKind.CornerRoof) BuildCornerRoof(kind);
            else if (kind == PieceKind.PavilionRoof) BuildPavilionRoof(kind);
            else if (kind == PieceKind.Railing) BuildRailing(kind);
            else if (kind == PieceKind.RedGate) BuildRedGate(kind);
            else if (kind == PieceKind.ThatchRoof) BuildThatchRoof(kind);
            else if (kind == PieceKind.ThatchEnd) BuildThatchEnd(kind);
            else if (kind == PieceKind.ThatchCorner) BuildThatchCorner(kind);
            else if (kind == PieceKind.MudWall) BuildMudWall(kind);
            else if (kind == PieceKind.MudWindow) BuildMudWindow(kind);
            else if (kind == PieceKind.MudDoor) BuildMudDoor(kind);
            else if (kind == PieceKind.PlankDoor) BuildPlankDoor(kind);
            else if (kind == PieceKind.EarthPlatform) BuildEarthPlatform(kind);
            else if (kind == PieceKind.BrushFence) BuildBrushFence(kind);
            else if (kind == PieceKind.BrushGate) BuildBrushGate(kind);
            else if (kind == PieceKind.JarStand) BuildJarStand(kind);
            else if (kind == PieceKind.Well) BuildWell(kind);
            else if (kind == PieceKind.LowTable) BuildLowTable(kind);
            else if (kind == PieceKind.Firewood) BuildFirewood(kind);
            else if (kind == PieceKind.Haystack) BuildHaystack(kind);
            else if (kind == PieceKind.Chimney) BuildChimney(kind);
            else if (kind == PieceKind.Guardians) BuildGuardians(kind);
            else if (kind == PieceKind.SpiritPole) BuildSpiritPole(kind);
            else if (kind == PieceKind.StoneTower) BuildStoneTower(kind);
            else if (kind == PieceKind.StoneStairs) BuildStoneStairs(kind);
            else if (kind == PieceKind.SteppingStone) BuildSteppingStone(kind);
            else if (kind == PieceKind.BridgeDeck) BuildBridgeDeck(kind);
            else if (kind == PieceKind.BridgeLeg) BuildBridgeLeg(kind);
            else if (kind.IsRock) BuildRock(kind);
            else throw new ArgumentException("메시가 없는 종류입니다: " + kind.Name, nameof(kind));
        }

        /// <summary>
        /// -1 ~ 1 크기의 상자를 뒤에 덧붙인다. (기초, 미리보기 모서리)
        /// </summary>
        public void AppendUnitCube()
        {
            AddBox(-1.0f, 1.0f, -1.0f, 1.0f, -1.0f, 1.0f, WHITE, NO_LAYER);
        }

        /// <summary>
        /// 둥근 살림(짚가리, 우물, 돌탑)의 기초로 늘여 쓰는 -1 ~ 1 높이의 원기둥을 더한다. 밑면은 땅속이라 만들지 않는다.
        /// </summary>
        public void AppendUnitCylinder()
        {
            const int SIDES = 20;
            for (int k = 0; k < SIDES; k++)
            {
                double angle0 = Math.PI * 2.0 * k / SIDES, angle1 = Math.PI * 2.0 * (k + 1) / SIDES;
                float x0 = (float)Math.Cos(angle0), y0 = (float)Math.Sin(angle0), x1 = (float)Math.Cos(angle1), y1 = (float)Math.Sin(angle1);
                Vertex3f shift0 = P(NO_LAYER, (float)angle0, 0.0f), shift1 = P(NO_LAYER, (float)angle1, 0.0f);      // 그림이 둘레를 따라 돌게 가로로 민다
                Vertex3f low0 = P(x0 * ROUND_FOUNDATION, y0 * ROUND_FOUNDATION, -1.0f), low1 = P(x1 * ROUND_FOUNDATION, y1 * ROUND_FOUNDATION, -1.0f);
                Vertex3f high0 = P(low0.x, low0.y, 1.0f), high1 = P(low1.x, low1.y, 1.0f);

                uint first = (uint)VertexCount;
                AddVertex(low0, WHITE, P(x0, y0, 0.0f), P(-y0, x0, 0.0f), shift0);
                AddVertex(low1, WHITE, P(x1, y1, 0.0f), P(-y1, x1, 0.0f), shift1);
                AddVertex(high1, WHITE, P(x1, y1, 0.0f), P(-y1, x1, 0.0f), shift1);
                AddVertex(high0, WHITE, P(x0, y0, 0.0f), P(-y0, x0, 0.0f), shift0);
                AddVertex(P(0.0f, 0.0f, 1.0f), WHITE, AXIS_Z, AXIS_X, P(NO_LAYER, 0.0f, 0.0f));
                AddVertex(high0, WHITE, AXIS_Z, AXIS_X, P(NO_LAYER, 0.0f, 0.0f));
                AddVertex(high1, WHITE, AXIS_Z, AXIS_X, P(NO_LAYER, 0.0f, 0.0f));
                _indices.AddRange(new[] { first, first + 1, first + 2, first, first + 2, first + 3, first + 4, first + 5, first + 6 });
            }
        }

        /// <summary>
        /// 만든 꼭짓점을 배열로 돌려준다.
        /// </summary>
        public float[] ToVertexArray()
        {
            return _vertices.ToArray();
        }

        /// <summary>
        /// 만든 인덱스를 배열로 돌려준다.
        /// </summary>
        public uint[] ToIndexArray()
        {
            return _indices.ToArray();
        }

        /// <summary>
        /// first 번째부터의 꼭짓점이 가운데 축에서 가장 멀리 떨어진 거리 (수평, m). 처마처럼 튀어나온 것과 문짝이 도는 자리까지 잰다.
        /// </summary>
        public float GetRadius(int first)
        {
            float max = 0.0f;
            for (int i = first * FLOATS_PER_VERTEX; i < _vertices.Count; i += FLOATS_PER_VERTEX)
            {
                for (int step = 0; step <= GetSwingSteps(i); step++)
                {
                    GetSwungPosition(i, step, out float x, out float y);
                    max = Math.Max(max, x * x + y * y);
                }
            }
            return (float)Math.Sqrt(max);
        }

        /// <summary>first 번째부터의 꼭짓점을 감싸는 상자 (메시 좌표). 문짝이 도는 자리까지 감싼다. 꼭짓점이 없으면 원점의 점이다.</summary>
        internal void GetBounds(int first, out Vertex3f min, out Vertex3f max)
        {
            min = new Vertex3f(0.0f, 0.0f, 0.0f);
            max = min;
            for (int i = first * FLOATS_PER_VERTEX; i < _vertices.Count; i += FLOATS_PER_VERTEX)
            {
                for (int step = 0; step <= GetSwingSteps(i); step++)
                {
                    bool isFirst = i == first * FLOATS_PER_VERTEX && step == 0;
                    float z = _vertices[i + 2];
                    GetSwungPosition(i, step, out float x, out float y);
                    min = isFirst ? new Vertex3f(x, y, z) : new Vertex3f(Math.Min(min.x, x), Math.Min(min.y, y), Math.Min(min.z, z));
                    max = isFirst ? new Vertex3f(x, y, z) : new Vertex3f(Math.Max(max.x, x), Math.Max(max.y, y), Math.Max(max.z, z));
                }
            }
        }

        /// <summary>
        /// 땅까지 내려가는 기초에 입힐 재질 번호. 담장과 싸리울은 몸통이 그대로 내려가고, 토방은 토석담, 살림은 막돌, 나머지는 장대석이다.
        /// </summary>
        public static float GetFoundationLayer(PieceKind kind)
        {
            if (kind == PieceKind.BrushFence || kind == PieceKind.BrushGate) return LAYER_BRUSH;
            if (kind.Role == PieceRole.Prop) return LAYER_FIELD_STONE;
            return kind == PieceKind.YardWall || kind == PieceKind.EarthPlatform ? LAYER_YARD_WALL : LAYER_STONE_BASE;
        }

        /// <summary>
        /// 몸체가 둥근 부재인가. 기초도 둥글게 깔아 네모난 모서리가 밖으로 나오지 않게 한다.
        /// </summary>
        public static bool IsRound(PieceKind kind)
        {
            return kind == PieceKind.Haystack || kind == PieceKind.Well || kind == PieceKind.StoneTower;
        }

        /// <summary>
        /// 텍스처의 세로 기준이 월드 높이인가. 비탈에서 한 단씩 어긋나도 무늬가 이어져야 하는 담장과 토방만 그렇다.
        /// 나머지는 조각의 윗면이 기준이라 어느 높이에 놓아도 돌 줄과 창살의 자리가 맞는다.
        /// </summary>
        public static bool IsTextureWorldAligned(PieceKind kind)
        {
            return kind == PieceKind.YardWall || kind == PieceKind.EarthPlatform;
        }

        /// <summary>
        /// lod 에서 다음 LOD 로 갈 때 없어지는 세부의 크기 (m). 이것이 화면에서 몇 픽셀 안 되는 거리에서 바꾼다.
        /// - 밝은 회벽 위의 어두운 나무는 1 픽셀이 안 되어도 눈에 띈다. 벽과 문은 LOD1 도 가벼우므로 실제 크기(0.18)보다 크게 잡아 오래 남긴다
        /// </summary>
        /// <param name="kind">종류</param>
        /// <param name="lod">지금 LOD (0 ~ 2)</param>
        public static float GetLodDetail(PieceKind kind, int lod)
        {
            if (kind.IsRock) return lod == 0 ? 0.03f : lod == 1 ? 0.08f : 0.2f;                                      // 겉면의 굴곡. 바위의 크기를 곱해 쓴다
            if (lod == 0) return 0.06f;                                                                             // 수키와의 높이, 인방이 튀어나온 깊이
            if (lod == 2) return 1.0f;                                                                              // 처마 두께, 용마루의 줄. 900 m 쯤에서 바꾸려고 정한 값이다
            return kind.Role == PieceRole.Wall && kind != PieceKind.YardWall && kind != PieceKind.BrushFence ? 0.4f : 0.18f;     // 벽의 뼈대, 나머지는 처마 두께와 주춧돌
        }

        /// <summary>
        /// 멀리서 깊이의 눈금이 모자랄 때 이 종류의 면을 앞(+)이나 뒤(-)로 보는 정도. (`StructureInstanced.vert` 의 `GetDepthOrder`)
        /// - 벽의 뼈대와 기둥은 회벽보다 앞, 지붕의 겉면은 그 속의 도리와 서까래보다 앞이다
        /// </summary>
        /// <param name="kind">종류</param>
        /// <param name="isWood">나무 면인가. 아니면 그 밖의 면</param>
        public static float GetDepthOrder(PieceKind kind, bool isWood)
        {
            switch (kind.Role)
            {
                case PieceRole.Roof: return isWood ? -1.0f : 1.0f;
                case PieceRole.Wall:
                case PieceRole.Post: return isWood ? 1.0f : 0.0f;
                default: return 0.0f;
            }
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

        /// <summary>긴 쪽으로 결이 가는 나무 상자. 만들 때마다 그림의 다른 자리를 쓴다.</summary>
        private void AddWood(float x0, float x1, float y0, float y1, float z0, float z1, Vertex3f color, Faces faces = Faces.All)
        {
            float x = x1 - x0, y = y1 - y0, z = z1 - z0;
            Vertex3f grain = x >= y && x >= z ? AXIS_X : (y >= z ? AXIS_Y : AXIS_Z);
            float shift = 0.61f * _woodCount++;
            AddBox(x0, x1, y0, y1, z0, z1, color, LAYER_WOOD, faces, grain, shift);
        }

        /// <summary>축에 나란한 상자</summary>
        /// <param name="faces">만들 면. 다른 재질을 입히거나 보이지 않는 면을 뺀다</param>
        /// <param name="grain">텍스처의 위쪽을 맞출 축. 주지 않으면 옆면은 +z, 윗면은 +y 이다</param>
        /// <param name="shift">텍스처를 가로로 미는 거리 (m)</param>
        private void AddBox(float x0, float x1, float y0, float y1, float z0, float z1, Vertex3f color, float layer,
            Faces faces = Faces.All, Vertex3f grain = default(Vertex3f), float shift = 0.0f)
        {
            if ((faces & Faces.Top) != 0) AddBoxFace(P(x0, y0, z1), P(x1, y0, z1), P(x1, y1, z1), P(x0, y1, z1), color, layer, P(0, 0, 1), P(0, 1, 0), grain, shift);
            if ((faces & Faces.Bottom) != 0) AddBoxFace(P(x0, y0, z0), P(x1, y0, z0), P(x1, y1, z0), P(x0, y1, z0), color, layer, P(0, 0, -1), P(0, -1, 0), grain, shift);
            if ((faces & Faces.Front) != 0) AddBoxFace(P(x0, y0, z0), P(x1, y0, z0), P(x1, y0, z1), P(x0, y0, z1), color, layer, P(0, -1, 0), P(0, 0, 1), grain, shift);
            if ((faces & Faces.Back) != 0) AddBoxFace(P(x0, y1, z0), P(x1, y1, z0), P(x1, y1, z1), P(x0, y1, z1), color, layer, P(0, 1, 0), P(0, 0, 1), grain, shift);
            if ((faces & Faces.Left) != 0) AddBoxFace(P(x0, y0, z0), P(x0, y1, z0), P(x0, y1, z1), P(x0, y0, z1), color, layer, P(-1, 0, 0), P(0, 0, 1), grain, shift);
            if ((faces & Faces.Right) != 0) AddBoxFace(P(x1, y0, z0), P(x1, y1, z0), P(x1, y1, z1), P(x1, y0, z1), color, layer, P(1, 0, 0), P(0, 0, 1), grain, shift);
        }

        /// <summary>상자의 한 면. 결 방향이 면에 누워 있으면 텍스처의 위쪽을 결에 맞추고, 아니면(마구리) up 을 쓴다.</summary>
        private void AddBoxFace(Vertex3f a, Vertex3f b, Vertex3f c, Vertex3f d, Vertex3f color, float layer, Vertex3f normal, Vertex3f up, Vertex3f grain, float shift)
        {
            if (Length(grain) > 0.5f && Math.Abs(Dot(grain, normal)) < 0.5f) up = grain;
            AddFace(a, b, c, d, color, normal, Cross(up, normal), layer, shift, 0.0f);
        }

        /// <summary>벽 방향으로 선, 두께 없는 면 한 장. 앞뒤에서 모두 보인다</summary>
        private void AddPanel(float x0, float x1, float y, float z0, float z1, Vertex3f color, float layer)
        {
            AddFace(P(x0, y, z0), P(x1, y, z0), P(x1, y, z1), P(x0, y, z1), color, P(0, -1, 0), AXIS_X, layer, 0.0f, 0.0f);
        }

        /// <summary>z = 0 에 놓인 윗면</summary>
        private void AddTop(float halfX, float halfY, Vertex3f color, float layer)
        {
            AddFace(P(-halfX, -halfY, 0), P(halfX, -halfY, 0), P(halfX, halfY, 0), P(-halfX, halfY, 0), color, AXIS_Z, AXIS_X, layer, 0.0f, 0.0f);
        }

        /// <summary>기울어진 사각형 면</summary>
        /// <param name="outward">대강의 바깥쪽. 법선의 부호를 정한다</param>
        /// <param name="up">대강의 텍스처 위쪽. 면에 눕혀서 쓴다</param>
        /// <param name="centerU">a 와 b 의 가운데에 올 텍스처 가로 자리 (m). 없으면 위치에서 구한 그대로</param>
        /// <param name="startV">a 에 올 텍스처 세로 자리 (m, 아래로 +). 없으면 위치에서 구한 그대로</param>
        private void AddSheet(Vertex3f a, Vertex3f b, Vertex3f c, Vertex3f d, Vertex3f color, float layer,
            Vertex3f outward, Vertex3f up, float? centerU = null, float? startV = null)
        {
            Vertex3f normal = Normalize(Cross(Sub(c, a), Sub(d, b)));
            if (Dot(normal, outward) < 0.0f) normal = Scale(normal, -1.0f);
            up = Normalize(Sub(up, Scale(normal, Dot(up, normal))));
            Vertex3f tangent = Cross(up, normal);

            float shiftU = centerU.HasValue ? centerU.Value - (Dot(a, tangent) + Dot(b, tangent)) * 0.5f : 0.0f;
            float shiftV = startV.HasValue ? startV.Value + Dot(a, up) : 0.0f;
            AddFace(a, b, c, d, color, normal, tangent, layer, shiftU, shiftV);
        }

        /// <summary>사각형 면</summary>
        /// <param name="normal">바깥쪽 법선 (길이 1)</param>
        /// <param name="tangent">텍스처의 가로 방향. 밖에서 볼 때 오른쪽 (길이 1)</param>
        /// <param name="layer">재질 번호 (없으면 `NO_LAYER`)</param>
        /// <param name="shiftU">텍스처를 가로로 미는 거리 (m)</param>
        /// <param name="shiftV">텍스처를 세로로 미는 거리 (m)</param>
        private void AddFace(Vertex3f a, Vertex3f b, Vertex3f c, Vertex3f d, Vertex3f color, Vertex3f normal, Vertex3f tangent, float layer, float shiftU, float shiftV)
        {
            Vertex3f material = P(layer, shiftU, shiftV);
            uint first = (uint)VertexCount;
            AddVertex(a, color, normal, tangent, material);
            AddVertex(b, color, normal, tangent, material);
            AddVertex(c, color, normal, tangent, material);
            AddVertex(d, color, normal, tangent, material);

            _indices.Add(first);
            _indices.Add(first + 1);
            _indices.Add(first + 2);
            _indices.Add(first);
            _indices.Add(first + 2);
            _indices.Add(first + 3);
        }

        private void AddVertex(Vertex3f p, Vertex3f color, Vertex3f normal, Vertex3f tangent, Vertex3f material)
        {
            AddVector(p);
            AddVector(color);
            AddVector(normal);
            AddVector(tangent);
            AddVector(material);
            AddVector(_hinge);
        }

        private void AddVector(Vertex3f v)
        {
            _vertices.Add(v.x);
            _vertices.Add(v.y);
            _vertices.Add(v.z);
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

        /// <summary>텍스처에 곱하는 색을 밝거나 어둡게 한다. 1 을 넘어도 된다.</summary>
        private static Vertex3f Shade(Vertex3f color, float amount) => Scale(color, amount);

        private static Vertex3f P(float x, float y, float z) => new Vertex3f(x, y, z);

        private static Vertex3f Add(Vertex3f a, Vertex3f b) => new Vertex3f(a.x + b.x, a.y + b.y, a.z + b.z);

        private static Vertex3f Sub(Vertex3f a, Vertex3f b) => new Vertex3f(a.x - b.x, a.y - b.y, a.z - b.z);

        private static Vertex3f Scale(Vertex3f a, float s) => new Vertex3f(a.x * s, a.y * s, a.z * s);

        private static float Dot(Vertex3f a, Vertex3f b) => a.x * b.x + a.y * b.y + a.z * b.z;

        private static Vertex3f Cross(Vertex3f a, Vertex3f b)
            => new Vertex3f(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);

        private static float Length(Vertex3f a) => (float)Math.Sqrt(Dot(a, a));

        private static Vertex3f Normalize(Vertex3f a) => Scale(a, 1.0f / Length(a));
    }
}