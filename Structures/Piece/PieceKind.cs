using System;
using System.Collections.Generic;

namespace Structures
{
    /// <summary>
    /// 부재의 역할. 어디에 얹히고 어디에 붙는지가 다르다 (`PiecePlacer`, `PieceSnapper`)
    /// </summary>
    public enum PieceRole
    {
        Floor,      // 기단. 땅에 깔고 옆 기단과 높이를 맞춘다
        Deck,       // 마루. 기단 위에 올린다
        Wall,       // 벽, 문, 담. 기단이나 땅 위에 선다
        Post,       // 기둥. 기단의 모퉁이에 선다
        Roof,       // 지붕. 기둥이나 벽 위에만 얹힌다
        Rail,       // 난간. 기단이나 마루의 변에 선다
        Prop,       // 살림과 마을 시설. 땅, 기단, 마루 어디에나 놓고 옆의 것에 붙지 않는다
        Stair,      // 돌계단. 기단이나 다른 돌계단에서 내려온다
        Rock,       // 바위. 땅에 박히고 옆의 것에 붙지 않는다. 크기를 바꿀 수 있고(`Piece.Scale`) 윗면이 고르지 않다 (`RockShape`)
        Bridge      // 다리. 낱개로 놓지 않고 `BridgePlanner` 가 강에 맞춰 여럿을 한 번에 놓는다. 올라설 수 있다
    }

    /// <summary>
    /// 지붕의 모양. 이어지는 쪽과 지붕면의 높이가 다르다 (`PieceSnapper`, `RoofVolume`). 볏짚 지붕인지는 `PieceKind.IsThatched` 로 가른다
    /// </summary>
    public enum RoofForm
    {
        None,       // 지붕이 아니다
        Gable,      // 맞배. 양쪽으로 이어지고, 이어지지 않은 끝은 박공이다
        Hip,        // 팔작, 초가 끝. -x 쪽으로만 이어진다
        Corner,     // 모퉁이. -x 와 -y 쪽으로 이어진다
        Pavilion    // 사모. 이어지지 않는다
    }

    /// <summary>
    /// # 부재 종류 (PieceKind)
    /// 같은 종류의 조각이 함께 쓰는 값. 조각마다 따로 저장하지 않는다. 양반 기와집과 초가집의 부재, 마당 살림과 마을 시설, 바위, 다리가 있다
    ///
    /// ## 치수
    /// - 기둥 사이 한 칸 = `KAN` (8자, 약 2.4 m). 모든 부재가 이 격자에 맞는다
    /// - 벽과 기둥의 **중심선**이 기단의 변과 모퉁이에 온다
    /// - 지붕은 모두 앞뒤 두 칸을 덮는다. 처마는 크기에 넣지 않는다
    ///
    /// ## 지붕을 짜 맞추기
    /// | 부재 | 크기 | 방향 (회전 전) |
    /// |---|---|---|
    /// | 기와지붕 | 1 x 2 칸 | 용마루가 x 방향. 도리 방향으로 한 칸씩 잇는다 |
    /// | 팔작지붕 | 1 x 2 칸 | 지붕의 끝 칸. **+x 쪽이 바깥**이고 -x 쪽에 기와지붕이 이어진다 |
    /// | 모퉁이지붕 | 2 x 2 칸 | ㄱ자로 꺾이는 곳. **-x 쪽과 -y 쪽**에 지붕이 이어진다 |
    /// | 사모지붕 | 2 x 2 칸 | 혼자 쓰는 정자 지붕. 네 방향이 같다 |
    ///
    /// 초가의 지붕(초가지붕, 초가 끝지붕, 초가 모퉁이지붕)도 자리와 방향이 위의 기와지붕, 팔작지붕, 모퉁이지붕과 같다. 기와와는 이어지지 않는다 (`IsThatched`)
    ///
    /// ## 번호 (`Id`)
    /// 파일에 저장하는 값이다. `All` 의 순서와 상관없다
    /// ! 한 번 쓴 번호는 바꾸지 않고, 부재를 없애도 다시 쓰지 않는다. 저장된 구조물의 부재가 바뀐다
    ///
    /// ---
    /// > 겉모양은 `KoreaPieceBuilder` 가 만든다
    /// </summary>
    public sealed class PieceKind
    {
        public const float KAN = 2.4f;              // 기둥 사이 한 칸 (m)
        public const float COLUMN_HEIGHT = 2.5f;    // 기둥과 벽의 높이 (m). 같아야 지붕이 고르게 얹힌다
        public const float STAIR_RISE = 0.3f;       // 돌계단 한 단의 높이 (m). 캐릭터가 한 번에 오르는 0.4 m 보다 낮아야 한다
        public const float STAIR_RUN = 0.32f;       // 돌계단 한 단의 깊이 (m). 캐릭터의 반지름보다 커야 두 단 위에 막히지 않는다
        public const int ROCK_SCALE_MIN = 40;       // 바위의 가장 작은 크기 (%)
        public const int ROCK_SCALE_MAX = 220;      // 바위의 가장 큰 크기 (%). 파일에 한 바이트로 적으므로 255 를 넘지 않는다
        private const float WALL_LINTEL = 0.35f;    // 벽에 난 문 위 인방의 높이 (m)

        /// <summary>기단 (화강석)</summary>
        public static readonly PieceKind Platform = new PieceKind(1, "기단", PieceRole.Floor, KAN, KAN, 0.3f, 0.3f);

        /// <summary>기둥 (주춧돌 포함)</summary>
        public static readonly PieceKind Column = new PieceKind(2, "기둥", PieceRole.Post, 0.24f, 0.24f, COLUMN_HEIGHT, COLUMN_HEIGHT, isCarrier: true);

        /// <summary>회벽</summary>
        public static readonly PieceKind PlasterWall = new PieceKind(3, "회벽", PieceRole.Wall, KAN, 0.12f, COLUMN_HEIGHT, COLUMN_HEIGHT, isCarrier: true);

        /// <summary>창호문. 가운데 1.2 m 에 띠살문 두 짝이 있다</summary>
        public static readonly PieceKind PaperDoor = new PieceKind(4, "창호문", PieceRole.Wall, KAN, 0.12f, COLUMN_HEIGHT, COLUMN_HEIGHT, openingWidth: 1.2f, isCarrier: true, isDoor: true, opensOutward: true);

        /// <summary>대청마루. 기단 위로 0.35 m (캐릭터가 바로 올라설 수 있는 높이)</summary>
        public static readonly PieceKind WoodDeck = new PieceKind(5, "대청마루", PieceRole.Deck, KAN, KAN, 0.35f, 0.35f);

        /// <summary>기와지붕 (맞배, 앞뒤 두 칸). 기둥 위에서 용마루까지 2.1 m</summary>
        public static readonly PieceKind TileRoof = new PieceKind(6, "기와지붕", PieceRole.Roof, KAN, KAN * 2.0f, 2.1f, 2.35f, roofForm: RoofForm.Gable);

        /// <summary>기와를 얹은 담장</summary>
        public static readonly PieceKind YardWall = new PieceKind(7, "담장", PieceRole.Wall, KAN, 0.36f, 1.7f, 1.7f, isFence: true, look: PieceLook.YardWall);

        /// <summary>대문. 가운데 1.6 m 에 널문 두 짝이 있다. 처음에는 열려 있다</summary>
        public static readonly PieceKind Gate = new PieceKind(8, "대문", PieceRole.Wall, KAN, 0.3f, 3.1f, 3.1f, openingWidth: 1.6f, isFence: true, isSingle: true, isDoor: true, isOpenAtFirst: true, lintelHeight: 0.9f);

        /// <summary>팔작지붕의 끝 칸. 옆으로도 처마가 돌고, 위쪽에 세모난 합각이 남는다</summary>
        public static readonly PieceKind HipRoof = new PieceKind(9, "팔작지붕", PieceRole.Roof, KAN, KAN * 2.0f, 2.1f, 2.35f, isSingle: true, turnSymmetry: 1, roofForm: RoofForm.Hip);

        /// <summary>ㄱ자로 꺾이는 곳의 지붕</summary>
        public static readonly PieceKind CornerRoof = new PieceKind(10, "모퉁이지붕", PieceRole.Roof, KAN * 2.0f, KAN * 2.0f, 2.1f, 2.35f, isSingle: true, turnSymmetry: 1, roofForm: RoofForm.Corner);

        /// <summary>정자의 사모지붕. 네 면이 꼭대기 하나로 모인다</summary>
        public static readonly PieceKind PavilionRoof = new PieceKind(11, "사모지붕", PieceRole.Roof, KAN * 2.0f, KAN * 2.0f, 2.1f, 2.35f, isSingle: true, turnSymmetry: 4, roofForm: RoofForm.Pavilion);

        /// <summary>난간. 넘어갈 수 없다</summary>
        public static readonly PieceKind Railing = new PieceKind(12, "난간", PieceRole.Rail, KAN, 0.1f, 0.85f, 0.85f);

        /// <summary>홍살문. 두 칸 너비이고 가운데 4.2 m 가 열려 있다</summary>
        public static readonly PieceKind RedGate = new PieceKind(13, "홍살문", PieceRole.Wall, KAN * 2.0f, 0.3f, 4.8f, 4.8f, openingWidth: 4.2f, isFence: true, isSingle: true);

        /// <summary>초가지붕. 기와지붕처럼 한 칸씩 잇는다</summary>
        public static readonly PieceKind ThatchRoof = new PieceKind(14, "초가지붕", PieceRole.Roof, KAN, KAN * 2.0f, 2.1f, 2.4f, isThatched: true, roofForm: RoofForm.Gable);

        /// <summary>초가의 끝 칸. 모퉁이가 둥글게 돈다. 두 개를 등지게 놓으면 두 칸짜리 지붕이 된다</summary>
        public static readonly PieceKind ThatchEnd = new PieceKind(15, "초가 끝지붕", PieceRole.Roof, KAN, KAN * 2.0f, 2.1f, 2.4f, isSingle: true, turnSymmetry: 1, isThatched: true, roofForm: RoofForm.Hip);

        /// <summary>초가의 ㄱ자로 꺾이는 곳</summary>
        public static readonly PieceKind ThatchCorner = new PieceKind(16, "초가 모퉁이지붕", PieceRole.Roof, KAN * 2.0f, KAN * 2.0f, 2.1f, 2.4f, isSingle: true, turnSymmetry: 1, isThatched: true, roofForm: RoofForm.Corner);

        /// <summary>황토 흙벽</summary>
        public static readonly PieceKind MudWall = new PieceKind(17, "흙벽", PieceRole.Wall, KAN, 0.14f, COLUMN_HEIGHT, COLUMN_HEIGHT, isCarrier: true);

        /// <summary>한지를 바른 작은 창(봉창)이 있는 흙벽. 막혀 있다</summary>
        public static readonly PieceKind MudWindow = new PieceKind(18, "봉창 흙벽", PieceRole.Wall, KAN, 0.14f, COLUMN_HEIGHT, COLUMN_HEIGHT, isCarrier: true);

        /// <summary>띠살문이 밖으로 열리는 흙벽. -y 쪽이 바깥이고 가운데 1.2 m 가 문이다</summary>
        public static readonly PieceKind MudDoor = new PieceKind(19, "방문", PieceRole.Wall, KAN, 0.14f, COLUMN_HEIGHT, COLUMN_HEIGHT, openingWidth: 1.2f, isCarrier: true, turnSymmetry: 1, isDoor: true);

        /// <summary>널빤지 문이 안으로 열리는 흙벽 (부엌, 헛간). -y 쪽이 바깥이고 가운데 1.2 m 가 문이다</summary>
        public static readonly PieceKind PlankDoor = new PieceKind(20, "널문", PieceRole.Wall, KAN, 0.14f, COLUMN_HEIGHT, COLUMN_HEIGHT, openingWidth: 1.2f, isCarrier: true, turnSymmetry: 1, isDoor: true);

        /// <summary>토방. 돌을 두르고 흙을 다진 기단. 기단과 크기가 같아 나란히 이을 수 있다</summary>
        public static readonly PieceKind EarthPlatform = new PieceKind(21, "토방", PieceRole.Floor, KAN, KAN, 0.3f, 0.3f, look: PieceLook.YardWall);

        /// <summary>싸리울. 넘어갈 수 없다</summary>
        public static readonly PieceKind BrushFence = new PieceKind(22, "싸리울", PieceRole.Wall, KAN, 0.12f, 1.5f, 1.5f, isFence: true, look: PieceLook.BrushFence);

        /// <summary>사립문. 가운데 1.4 m 에 싸리로 엮은 문짝 하나가 있다. 처음에는 열려 있다</summary>
        public static readonly PieceKind BrushGate = new PieceKind(23, "사립문", PieceRole.Wall, KAN, 0.12f, 1.7f, 1.7f, openingWidth: 1.4f, isFence: true, isSingle: true, isDoor: true, isOpenAtFirst: true, look: PieceLook.BrushGate);

        /// <summary>장독대. 크고 작은 항아리 일곱. +y 쪽에 큰 것이 있다</summary>
        public static readonly PieceKind JarStand = new PieceKind(24, "장독대", PieceRole.Prop, 2.0f, 1.4f, 1.0f, 1.0f, isSingle: true, turnSymmetry: 1);

        /// <summary>우물. 우물 정(井) 자 귀틀을 얹었다</summary>
        public static readonly PieceKind Well = new PieceKind(25, "우물", PieceRole.Prop, 1.7f, 1.7f, 0.75f, 0.75f, isSingle: true, turnSymmetry: 4, look: PieceLook.RoundProp);

        /// <summary>평상. 올라설 수 있다</summary>
        public static readonly PieceKind LowTable = new PieceKind(26, "평상", PieceRole.Prop, 2.4f, 1.6f, 0.38f, 0.38f, isSingle: true);

        /// <summary>장작더미</summary>
        public static readonly PieceKind Firewood = new PieceKind(27, "장작더미", PieceRole.Prop, 1.8f, 0.7f, 1.25f, 1.25f, isSingle: true);

        /// <summary>짚가리</summary>
        public static readonly PieceKind Haystack = new PieceKind(28, "짚가리", PieceRole.Prop, 2.2f, 2.2f, 2.7f, 2.7f, isSingle: true, turnSymmetry: 4, look: PieceLook.RoundProp);

        /// <summary>마당 굴뚝</summary>
        public static readonly PieceKind Chimney = new PieceKind(29, "굴뚝", PieceRole.Prop, 0.7f, 0.7f, 2.7f, 2.7f, isSingle: true, turnSymmetry: 2, hasSpot: true);

        /// <summary>장승 한 쌍. -y 쪽을 보고, 사이로 지나갈 수 있다</summary>
        public static readonly PieceKind Guardians = new PieceKind(30, "장승", PieceRole.Prop, 2.0f, 0.4f, 2.7f, 2.7f, openingWidth: 1.2f, isSingle: true, turnSymmetry: 1);

        /// <summary>솟대. 오리가 +x 를 본다</summary>
        public static readonly PieceKind SpiritPole = new PieceKind(31, "솟대", PieceRole.Prop, 0.3f, 0.3f, 4.8f, 4.8f, isSingle: true, turnSymmetry: 1);

        /// <summary>돌탑</summary>
        public static readonly PieceKind StoneTower = new PieceKind(32, "돌탑", PieceRole.Prop, 1.9f, 1.9f, 2.4f, 2.4f, isSingle: true, turnSymmetry: 4, look: PieceLook.RoundProp);

        /// <summary>돌계단 네 단. +y 쪽이 높다. 윗면은 이어진 기단의 높이이고, 첫 단은 그보다 한 단 낮다</summary>
        public static readonly PieceKind StoneStairs = new PieceKind(33, "돌계단", PieceRole.Stair, KAN, STAIR_RUN * 4.0f, STAIR_RISE * 4.0f, STAIR_RISE * 4.0f + 0.1f, isFence: true, isSingle: true, turnSymmetry: 1, stepCount: 4);

        /// <summary>둥근 바위. 모서리가 닳았다</summary>
        public static readonly PieceKind RoundRock = new PieceKind(34, "둥근 바위", PieceRole.Rock, 1.6f, 1.3f, 0.9f, 1.7f);

        /// <summary>모난 바위. 절벽에서 떨어져 나온 덩이</summary>
        public static readonly PieceKind EdgedRock = new PieceKind(35, "모난 바위", PieceRole.Rock, 2.0f, 1.6f, 1.2f, 2.3f);

        /// <summary>넓적한 바위. 앉기 좋은 높이이다</summary>
        public static readonly PieceKind FlatRock = new PieceKind(36, "넓적 바위", PieceRole.Rock, 2.8f, 2.0f, 0.6f, 1.7f);

        /// <summary>선바위. 사람보다 높이 솟았다</summary>
        public static readonly PieceKind StandingRock = new PieceKind(37, "선바위", PieceRole.Rock, 1.5f, 1.2f, 2.4f, 3.5f);

        /// <summary>큰 바위. -x 쪽의 낮은 덩이를 딛고 오른다</summary>
        public static readonly PieceKind GreatRock = new PieceKind(38, "큰 바위", PieceRole.Rock, 4.2f, 3.4f, 2.7f, 4.7f);

        /// <summary>너럭바위. 여럿이 앉을 만큼 넓고 평평하다</summary>
        public static readonly PieceKind WideRock = new PieceKind(39, "너럭바위", PieceRole.Rock, 5.0f, 4.0f, 1.0f, 2.7f);

        /// <summary>돌무더기. 크고 작은 돌이 쌓였다</summary>
        public static readonly PieceKind Rubble = new PieceKind(40, "돌무더기", PieceRole.Rock, 3.4f, 2.6f, 0.7f, 1.5f);

        /// <summary>징검다리의 디딤돌. 가로가 건너는 쪽이다. 몸체가 물속으로 길게 내려간다</summary>
        public static readonly PieceKind SteppingStone = new PieceKind(41, "디딤돌", PieceRole.Bridge, 0.72f, 0.62f, 0.25f, 1.9f, isSingle: true);

        /// <summary>섶다리의 상판 한 칸. 가로가 건너는 쪽이다</summary>
        public static readonly PieceKind BridgeDeck = new PieceKind(42, "섶다리 상판", PieceRole.Bridge, KAN, 1.4f, 0.34f, 0.34f, isSingle: true);

        /// <summary>섶다리의 다리. 상판의 이음매를 받친다. 몸체가 강바닥 속까지 내려간다</summary>
        public static readonly PieceKind BridgeLeg = new PieceKind(43, "섶다리 다리", PieceRole.Bridge, 0.24f, 1.5f, 0.5f, 6.5f, isSingle: true, legSpread: 0.36f, legRadius: 0.13f);

        /// <summary>모든 종류. 뒤에만 덧붙인다</summary>
        public static readonly IReadOnlyList<PieceKind> All = new[]
        {
            Platform, Column, PlasterWall, PaperDoor, WoodDeck, TileRoof, YardWall, Gate,
            HipRoof, CornerRoof, PavilionRoof, Railing, RedGate,
            ThatchRoof, ThatchEnd, ThatchCorner, MudWall, MudWindow, MudDoor, PlankDoor, EarthPlatform, BrushFence, BrushGate,
            JarStand, Well, LowTable, Firewood, Haystack, Chimney, Guardians, SpiritPole, StoneTower, StoneStairs,
            RoundRock, EdgedRock, FlatRock, StandingRock, GreatRock, WideRock, Rubble,
            SteppingStone, BridgeDeck, BridgeLeg
        };

        /// <summary>가장 큰 부재의 반지름 (m). 바위는 가장 크게 키웠을 때이다. 둘레의 조각을 찾을 때 이만큼 넓게 살핀다</summary>
        public static readonly float MaxRadius = GetMaxRadius();

        /// <summary>크기 밖으로 가장 멀리 나온 길이 (m). 광선 둘레의 조각을 찾을 때 이만큼 넓게 살핀다</summary>
        public static readonly float MaxOverhang = GetMaxOverhang();

        /// <summary>파일에 저장하는 번호 (1 부터). 부재마다 다르고 바뀌지 않는다</summary>
        public int Id { get; }

        /// <summary>이름 (HUD 표시용)</summary>
        public string Name { get; }

        /// <summary>역할 (어디에 얹히고 어디에 붙는가)</summary>
        public PieceRole Role { get; }

        /// <summary>회전 전 가로 (x 방향, m)</summary>
        public float Width { get; }

        /// <summary>회전 전 세로 (y 방향, m)</summary>
        public float Depth { get; }

        /// <summary>놓인 면(땅, 기단, 기둥 위)에서 윗면까지의 높이 (m)</summary>
        public float Rise { get; }

        /// <summary>윗면에서 아래로 몸체의 높이 (m). 이보다 아래는 기초로 그린다. 지붕은 처마가 처지는 만큼 `Rise` 보다 크다</summary>
        public float Thickness { get; }

        /// <summary>가운데에 지나갈 수 있게 뚫린 너비 (m). 0 이면 막혀 있다</summary>
        public float OpeningWidth { get; }

        /// <summary>여닫는 문인가. 닫혀 있으면 뚫린 곳으로 지나갈 수 없다 (`StructureDoors`)</summary>
        public bool IsDoor { get; }

        /// <summary>놓았을 때 열려 있는 문인가. 방문은 닫혀 있고, 대문과 사립문은 열려 있다</summary>
        public bool IsOpenAtFirst { get; }

        /// <summary>지붕을 받칠 수 있는가 (기둥, 벽, 창호문)</summary>
        public bool IsCarrier { get; }

        /// <summary>집이 아니라 마당에 있는 것인가 (담장, 대문, 돌계단). 비탈에서 땅을 따라가므로 도면에 넣지 않는다</summary>
        public bool IsFence { get; }

        /// <summary>이어 붙일 수 없는가. 멀리서 그릴 때 옆의 것과 하나로 늘이지 않는다 (`PieceRunMerger`)</summary>
        public bool IsSingle { get; }

        /// <summary>계단의 단 수. 계단이 아니면 0</summary>
        public int StepCount { get; }

        /// <summary>볏짚을 덮은 지붕인가. 기와를 덮은 지붕과는 서로 이어지지 않는다</summary>
        public bool IsThatched { get; }

        /// <summary>한 바퀴 도는 동안 모양과 자리가 같아지는 횟수. 4 = 90도마다, 2 = 180도마다, 1 = 방향이 하나뿐</summary>
        public int TurnSymmetry { get; }

        /// <summary>자리를 알리는 부재인가. 존이 그 자리를 따로 뽑아 둔다 (`PieceSpot`)</summary>
        public bool HasSpot { get; }

        /// <summary>지붕의 모양. 지붕이 아니면 `RoofForm.None`</summary>
        public RoofForm RoofForm { get; }

        /// <summary>상자가 아닌 속 모양 (지붕). 상자이거나 바위이면 null</summary>
        public IPieceVolume Volume { get; }

        /// <summary>크기(`Width`, `Depth`) 밖으로 나온 길이 (m). 지붕의 처마</summary>
        public float Overhang => Volume == null ? 0.0f : Volume.Overhang;

        /// <summary>뚫린 곳 위에 남는 인방의 높이 (m). 0 이면 위까지 뚫렸다</summary>
        public float LintelHeight { get; }

        /// <summary>앞뒤가 같은 문이라 도면에서 집의 바깥쪽으로 열리게 돌려 그리는가 (`Blueprint`)</summary>
        public bool OpensOutward { get; }

        /// <summary>같은 것끼리 세우는 간격 (m). 기둥만 있고 나머지는 0</summary>
        public float PostSpan => Role == PieceRole.Post ? KAN : 0.0f;

        /// <summary>계단 한 단의 높이 (m). 계단이 아니면 0</summary>
        public float StairRise => StepCount > 0 ? Rise / StepCount : 0.0f;

        /// <summary>계단 한 단의 깊이 (m). 계단이 아니면 0</summary>
        public float StairRun => StepCount > 0 ? Depth / StepCount : 0.0f;

        /// <summary>물에 잠기는 통나무 두 개의, 가운데에서 떨어진 거리 (`Depth` 에 대한 비율). 통나무 다리가 아니면 0</summary>
        public float LegSpread { get; }

        /// <summary>통나무 둘레의 물살의 반지름 (m). 통나무 다리가 아니면 0</summary>
        public float LegRadius { get; }

        /// <summary>겉모양의 값 (기초 재질, 둥근 기초, LOD 를 바꾸는 크기)</summary>
        public PieceLook Look { get; }

        /// <summary>바위인가</summary>
        public bool IsRock => Role == PieceRole.Rock;

        /// <summary>위에서 볼 때 중심에서 모퉁이까지의 거리 (m)</summary>
        public float Radius { get; }

        /// <summary>
        /// 생성자
        /// </summary>
        private PieceKind(int id, string name, PieceRole role, float width, float depth, float rise, float thickness,
            float openingWidth = 0.0f, bool isCarrier = false, bool isFence = false, bool isSingle = false, int turnSymmetry = 0,
            bool isThatched = false, int stepCount = 0, bool isDoor = false, bool isOpenAtFirst = false, bool hasSpot = false,
            RoofForm roofForm = RoofForm.None, float lintelHeight = 0.0f, bool opensOutward = false, float legSpread = 0.0f, float legRadius = 0.0f,
            PieceLook look = null)
        {
            Id = id;
            Name = name;
            Role = role;
            Width = width;
            Depth = depth;
            Rise = rise;
            Thickness = thickness;
            OpeningWidth = openingWidth;
            IsDoor = isDoor;
            IsOpenAtFirst = isOpenAtFirst;
            IsCarrier = isCarrier;
            IsFence = isFence;
            IsSingle = isSingle || role == PieceRole.Post || role == PieceRole.Rock;
            IsThatched = isThatched;
            StepCount = stepCount;
            HasSpot = hasSpot;
            RoofForm = roofForm;
            Volume = roofForm == RoofForm.None ? null : RoofVolume.Instance;
            LintelHeight = isCarrier ? WALL_LINTEL : lintelHeight;
            OpensOutward = opensOutward;
            LegSpread = legSpread;
            LegRadius = legRadius;
            Look = look ?? PieceLook.Of(role);
            TurnSymmetry = turnSymmetry > 0 ? turnSymmetry : role == PieceRole.Rock ? 1 : role == PieceRole.Floor || role == PieceRole.Deck || role == PieceRole.Post ? 4 : 2;
            Radius = (float)Math.Sqrt(width * width + depth * depth) * 0.5f;
        }

        /// <summary>번호로 종류를 찾는다. 없는 번호이면 null.</summary>
        public static PieceKind Find(int id)
        {
            for (int i = 0; i < All.Count; i++)
                if (All[i].Id == id) return All[i];
            return null;
        }

        private static float GetMaxOverhang()
        {
            float max = 0.0f;
            for (int i = 0; i < All.Count; i++) max = Math.Max(max, All[i].Overhang);
            return max;
        }

        private static float GetMaxRadius()
        {
            float max = 0.0f;
            for (int i = 0; i < All.Count; i++) max = Math.Max(max, All[i].Radius * (All[i].IsRock ? ROCK_SCALE_MAX * 0.01f : 1.0f));
            return max;
        }
    }
}