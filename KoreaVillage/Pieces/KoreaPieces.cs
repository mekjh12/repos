using Structures;
using System.Collections.Generic;

namespace KoreaVillage
{
    /// <summary>
    /// # 한국 마을의 부재 (KoreaPieces)
    /// 양반 기와집과 초가집의 부재, 마당 살림과 마을 시설, 다리의 표. 게임을 시작할 때 `Register` 로 엔진에 알린다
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
    /// 초가의 지붕(초가지붕, 초가 끝지붕, 초가 모퉁이지붕)도 자리와 방향이 위의 기와지붕, 팔작지붕, 모퉁이지붕과 같다. 기와와는 이어지지 않는다 (`PieceKind.IsThatched`)
    ///
    /// ---
    /// > 번호(`PieceKind.Id`)의 규칙은 `PieceKind` 에 있다. 바위(34 ~ 40)는 `RockKinds` 가 가진다
    /// > 겉모양은 `KoreaPieceBuilder` 가 만든다
    /// </summary>
    public static class KoreaPieces
    {
        public const float KAN = 2.4f;              // 기둥 사이 한 칸 (m)
        public const float COLUMN_HEIGHT = 2.5f;    // 기둥과 벽의 높이 (m). 같아야 지붕이 고르게 얹힌다
        public const float STAIR_RISE = 0.3f;       // 돌계단 한 단의 높이 (m). 캐릭터가 한 번에 오르는 0.4 m 보다 낮아야 한다
        public const float STAIR_RUN = 0.32f;       // 돌계단 한 단의 깊이 (m). 캐릭터의 반지름보다 커야 두 단 위에 막히지 않는다
        public const float LANTERN_REACH = 0.55f;   // 주등의 장대에서 등의 가운데까지 (m)
        public const float LANTERN_DROP = 0.75f;    // 주등의 꼭대기에서 등의 가운데까지 (m)
        private const float WALL_LINTEL = 0.35f;    // 벽에 난 문 위 인방의 높이 (m)
        private const float GATE_LINTEL = 0.9f;     // 대문 위 인방과 지붕의 높이 (m)

        private const float PALACE_LINTEL = 0.4f;        // 사분합문 위 인방의 높이 (m)
        private const float PALACE_GATE_LINTEL = 0.8f;   // 궁판문 위 홍살과 인방의 높이 (m)

        // 겉모양. 아래의 부재보다 먼저 만들어져야 하므로 위에 둔다
        private static readonly PieceLook YARD_WALL_LOOK = new PieceLook(KoreaPieceBuilder.LAYER_YARD_WALL, isTextureWorldAligned: true);   // 기와를 얹은 담장과 토방
        private static readonly PieceLook BRACKET_LOOK = new PieceLook(PieceMesher.LAYER_STONE_BASE, 0.25f);                               // 다포 띠. 공포의 단이 0.2 m 이다. 벽처럼 멀리까지 자세히 그리지 않는다
        private static readonly PieceLook BRUSH_FENCE_LOOK = new PieceLook(KoreaPieceBuilder.LAYER_BRUSH);                                  // 싸리울
        private static readonly PieceLook BRUSH_GATE_LOOK = new PieceLook(KoreaPieceBuilder.LAYER_BRUSH, PieceLook.FRAME_DETAIL);          // 사립문
        private static readonly PieceLook FIELD_WALL_LOOK = new PieceLook(PieceMesher.LAYER_FIELD_STONE, isTextureWorldAligned: true);          // 막돌 돌담
        private static readonly PieceLook ROUND_PROP_LOOK = new PieceLook(PieceMesher.LAYER_FIELD_STONE, isRound: true);                    // 우물, 짚가리, 돌탑

        /// <summary>기단 (화강석)</summary>
        public static readonly PieceKind Platform = new PieceKind(1, "기단", PieceRole.Floor, KAN, KAN, 0.3f, 0.3f);

        /// <summary>기둥 (주춧돌 포함)</summary>
        public static readonly PieceKind Column = new PieceKind(2, "기둥", PieceRole.Post, 0.24f, 0.24f, COLUMN_HEIGHT, COLUMN_HEIGHT, isCarrier: true, postSpan: KAN);

        /// <summary>회벽</summary>
        public static readonly PieceKind PlasterWall = new PieceKind(3, "회벽", PieceRole.Wall, KAN, 0.12f, COLUMN_HEIGHT, COLUMN_HEIGHT, isCarrier: true);

        /// <summary>창호문. 가운데 1.2 m 에 띠살문 두 짝이 있다</summary>
        public static readonly PieceKind PaperDoor = new PieceKind(4, "창호문", PieceRole.Wall, KAN, 0.12f, COLUMN_HEIGHT, COLUMN_HEIGHT, openingWidth: 1.2f, isCarrier: true, isDoor: true, lintelHeight: WALL_LINTEL, opensOutward: true);

        /// <summary>대청마루. 기단 위로 0.35 m (캐릭터가 바로 올라설 수 있는 높이)</summary>
        public static readonly PieceKind WoodDeck = new PieceKind(5, "대청마루", PieceRole.Deck, KAN, KAN, 0.35f, 0.35f);

        /// <summary>기와지붕 (맞배, 앞뒤 두 칸). 기둥 위에서 용마루까지 2.1 m</summary>
        public static readonly PieceKind TileRoof = new PieceKind(6, "기와지붕", PieceRole.Roof, KAN, KAN * 2.0f, 2.1f, 2.35f, roofForm: RoofForm.Gable, volume: RoofVolume.Instance);

        /// <summary>기와를 얹은 담장</summary>
        public static readonly PieceKind YardWall = new PieceKind(7, "담장", PieceRole.Wall, KAN, 0.36f, 1.7f, 1.7f, isFence: true, look: YARD_WALL_LOOK);

        /// <summary>대문. 가운데 1.6 m 에 널문 두 짝이 있다. 처음에는 열려 있다</summary>
        public static readonly PieceKind Gate = new PieceKind(8, "대문", PieceRole.Wall, KAN, 0.3f, 3.1f, 3.1f, openingWidth: 1.6f, isFence: true, isSingle: true, isDoor: true, isOpenAtFirst: true, lintelHeight: GATE_LINTEL);

        /// <summary>팔작지붕의 끝 칸. 옆으로도 처마가 돌고, 위쪽에 세모난 합각이 남는다</summary>
        public static readonly PieceKind HipRoof = new PieceKind(9, "팔작지붕", PieceRole.Roof, KAN, KAN * 2.0f, 2.1f, 2.35f, isSingle: true, turnSymmetry: 1, roofForm: RoofForm.Hip, volume: RoofVolume.Instance);

        /// <summary>ㄱ자로 꺾이는 곳의 지붕</summary>
        public static readonly PieceKind CornerRoof = new PieceKind(10, "모퉁이지붕", PieceRole.Roof, KAN * 2.0f, KAN * 2.0f, 2.1f, 2.35f, isSingle: true, turnSymmetry: 1, roofForm: RoofForm.Corner, volume: RoofVolume.Instance);

        /// <summary>정자의 사모지붕. 네 면이 꼭대기 하나로 모인다</summary>
        public static readonly PieceKind PavilionRoof = new PieceKind(11, "사모지붕", PieceRole.Roof, KAN * 2.0f, KAN * 2.0f, 2.1f, 2.35f, isSingle: true, turnSymmetry: 4, roofForm: RoofForm.Pavilion, volume: RoofVolume.Instance);

        /// <summary>난간. 넘어갈 수 없다</summary>
        public static readonly PieceKind Railing = new PieceKind(12, "난간", PieceRole.Rail, KAN, 0.1f, 0.85f, 0.85f);

        /// <summary>홍살문. 두 칸 너비이고 가운데 4.2 m 가 열려 있다</summary>
        public static readonly PieceKind RedGate = new PieceKind(13, "홍살문", PieceRole.Wall, KAN * 2.0f, 0.3f, 4.8f, 4.8f, openingWidth: 4.2f, isFence: true, isSingle: true);

        /// <summary>초가지붕. 기와지붕처럼 한 칸씩 잇는다</summary>
        public static readonly PieceKind ThatchRoof = new PieceKind(14, "초가지붕", PieceRole.Roof, KAN, KAN * 2.0f, 2.1f, 2.4f, isThatched: true, roofForm: RoofForm.Gable, volume: RoofVolume.Instance);

        /// <summary>초가의 끝 칸. 모퉁이가 둥글게 돈다. 두 개를 등지게 놓으면 두 칸짜리 지붕이 된다</summary>
        public static readonly PieceKind ThatchEnd = new PieceKind(15, "초가 끝지붕", PieceRole.Roof, KAN, KAN * 2.0f, 2.1f, 2.4f, isSingle: true, turnSymmetry: 1, isThatched: true, roofForm: RoofForm.Hip, volume: RoofVolume.Instance);

        /// <summary>초가의 ㄱ자로 꺾이는 곳</summary>
        public static readonly PieceKind ThatchCorner = new PieceKind(16, "초가 모퉁이지붕", PieceRole.Roof, KAN * 2.0f, KAN * 2.0f, 2.1f, 2.4f, isSingle: true, turnSymmetry: 1, isThatched: true, roofForm: RoofForm.Corner, volume: RoofVolume.Instance);

        /// <summary>황토 흙벽</summary>
        public static readonly PieceKind MudWall = new PieceKind(17, "흙벽", PieceRole.Wall, KAN, 0.14f, COLUMN_HEIGHT, COLUMN_HEIGHT, isCarrier: true);

        /// <summary>한지를 바른 작은 창(봉창)이 있는 흙벽. 막혀 있다</summary>
        public static readonly PieceKind MudWindow = new PieceKind(18, "봉창 흙벽", PieceRole.Wall, KAN, 0.14f, COLUMN_HEIGHT, COLUMN_HEIGHT, isCarrier: true);

        /// <summary>띠살문이 밖으로 열리는 흙벽. -y 쪽이 바깥이고 가운데 1.2 m 가 문이다</summary>
        public static readonly PieceKind MudDoor = new PieceKind(19, "방문", PieceRole.Wall, KAN, 0.14f, COLUMN_HEIGHT, COLUMN_HEIGHT, openingWidth: 1.2f, isCarrier: true, turnSymmetry: 1, isDoor: true, lintelHeight: WALL_LINTEL);

        /// <summary>널빤지 문이 안으로 열리는 흙벽 (부엌, 헛간). -y 쪽이 바깥이고 가운데 1.2 m 가 문이다</summary>
        public static readonly PieceKind PlankDoor = new PieceKind(20, "널문", PieceRole.Wall, KAN, 0.14f, COLUMN_HEIGHT, COLUMN_HEIGHT, openingWidth: 1.2f, isCarrier: true, turnSymmetry: 1, isDoor: true, lintelHeight: WALL_LINTEL);

        /// <summary>토방. 돌을 두르고 흙을 다진 기단. 기단과 크기가 같아 나란히 이을 수 있다</summary>
        public static readonly PieceKind EarthPlatform = new PieceKind(21, "토방", PieceRole.Floor, KAN, KAN, 0.3f, 0.3f, look: YARD_WALL_LOOK);

        /// <summary>싸리울. 넘어갈 수 없다</summary>
        public static readonly PieceKind BrushFence = new PieceKind(22, "싸리울", PieceRole.Wall, KAN, 0.12f, 1.5f, 1.5f, isFence: true, look: BRUSH_FENCE_LOOK);

        /// <summary>사립문. 가운데 1.4 m 에 싸리로 엮은 문짝 하나가 있다. 처음에는 열려 있다</summary>
        public static readonly PieceKind BrushGate = new PieceKind(23, "사립문", PieceRole.Wall, KAN, 0.12f, 1.7f, 1.7f, openingWidth: 1.4f, isFence: true, isSingle: true, isDoor: true, isOpenAtFirst: true, look: BRUSH_GATE_LOOK);

        /// <summary>장독대. 크고 작은 항아리 일곱. +y 쪽에 큰 것이 있다</summary>
        public static readonly PieceKind JarStand = new PieceKind(24, "장독대", PieceRole.Prop, 2.0f, 1.4f, 1.0f, 1.0f, isSingle: true, turnSymmetry: 1);

        /// <summary>우물. 우물 정(井) 자 귀틀을 얹었다</summary>
        public static readonly PieceKind Well = new PieceKind(25, "우물", PieceRole.Prop, 1.7f, 1.7f, 0.75f, 0.75f, isSingle: true, turnSymmetry: 4, look: ROUND_PROP_LOOK);

        /// <summary>평상. 올라설 수 있다</summary>
        public static readonly PieceKind LowTable = new PieceKind(26, "평상", PieceRole.Prop, 2.4f, 1.6f, 0.38f, 0.38f, isSingle: true);

        /// <summary>장작더미</summary>
        public static readonly PieceKind Firewood = new PieceKind(27, "장작더미", PieceRole.Prop, 1.8f, 0.7f, 1.25f, 1.25f, isSingle: true);

        /// <summary>짚가리</summary>
        public static readonly PieceKind Haystack = new PieceKind(28, "짚가리", PieceRole.Prop, 2.2f, 2.2f, 2.7f, 2.7f, isSingle: true, turnSymmetry: 4, look: ROUND_PROP_LOOK);

        /// <summary>마당 굴뚝</summary>
        public static readonly PieceKind Chimney = new PieceKind(29, "굴뚝", PieceRole.Prop, 0.7f, 0.7f, 2.7f, 2.7f, isSingle: true, turnSymmetry: 2, hasSpot: true);

        /// <summary>장승 한 쌍. -y 쪽을 보고, 사이로 지나갈 수 있다</summary>
        public static readonly PieceKind Guardians = new PieceKind(30, "장승", PieceRole.Prop, 2.0f, 0.4f, 2.7f, 2.7f, openingWidth: 1.2f, isSingle: true, turnSymmetry: 1);

        /// <summary>솟대. 오리가 +x 를 본다</summary>
        public static readonly PieceKind SpiritPole = new PieceKind(31, "솟대", PieceRole.Prop, 0.3f, 0.3f, 4.8f, 4.8f, isSingle: true, turnSymmetry: 1);

        /// <summary>돌탑</summary>
        public static readonly PieceKind StoneTower = new PieceKind(32, "돌탑", PieceRole.Prop, 1.9f, 1.9f, 2.4f, 2.4f, isSingle: true, turnSymmetry: 4, look: ROUND_PROP_LOOK);

        /// <summary>돌계단 네 단. +y 쪽이 높다. 윗면은 이어진 기단의 높이이고, 첫 단은 그보다 한 단 낮다</summary>
        public static readonly PieceKind StoneStairs = new PieceKind(33, "돌계단", PieceRole.Stair, KAN, STAIR_RUN * 4.0f, STAIR_RISE * 4.0f, STAIR_RISE * 4.0f + 0.1f, isFence: true, isSingle: true, turnSymmetry: 1, stepCount: 4);

        /// <summary>징검다리의 디딤돌. 가로가 건너는 쪽이다. 몸체가 물속으로 길게 내려간다</summary>
        public static readonly PieceKind SteppingStone = new PieceKind(41, "디딤돌", PieceRole.Bridge, 0.72f, 0.62f, 0.25f, 1.9f, isSingle: true);

        /// <summary>산길 돌계단의 한 단. 가로가 길을 가로지른다. 저절로 놓이며 메뉴에는 없다</summary>
        public static readonly PieceKind TrailStep = new PieceKind(103, "산길 돌계단", PieceRole.Bridge, 1.25f, 0.5f, 0.1f, 0.55f, isSingle: true);

        /// <summary>이정표 장승 하나. -y 쪽을 보고, 가슴의 판에 가는 곳을 적었다. 갈림목에 저절로 선다 (`RoadsideField`)</summary>
        public static readonly PieceKind MilePost = new PieceKind(104, "이정표 장승", PieceRole.Prop, 0.9f, 0.9f, 2.5f, 2.5f, isSingle: true, turnSymmetry: 1, look: ROUND_PROP_LOOK);

        /// <summary>서낭당. 고갯마루의 한 칸짜리 당집. -y 쪽이 앞이다</summary>
        public static readonly PieceKind SpiritShrine = new PieceKind(105, "서낭당", PieceRole.Prop, 2.4f, 1.9f, 2.6f, 2.6f, isSingle: true, turnSymmetry: 1);

        /// <summary>서낭대. 오색천과 금줄을 맨 장대</summary>
        public static readonly PieceKind SpiritFlag = new PieceKind(106, "서낭대", PieceRole.Prop, 0.3f, 0.3f, 4.2f, 4.2f, isSingle: true, turnSymmetry: 1);

        /// <summary>주등. 주막 앞의 장대에 건 등. 등은 -y 쪽으로 `LANTERN_REACH` 만큼 나온다. 밤에는 불이 켜진다</summary>
        public static readonly PieceKind InnLantern = new PieceKind(107, "주등", PieceRole.Prop, 0.3f, 0.3f, 3.0f, 3.0f, isSingle: true, turnSymmetry: 1);

        /// <summary>돌담. 막돌로 낮게 쌓은 담. 고샅의 양옆에 저절로 선다 (`RoadsideField`)</summary>
        public static readonly PieceKind FieldWall = new PieceKind(108, "돌담", PieceRole.Wall, KAN, 0.5f, 1.2f, 1.2f, isFence: true, look: FIELD_WALL_LOOK);

        /// <summary>섶다리의 상판 한 칸. 가로가 건너는 쪽이다</summary>
        public static readonly PieceKind BridgeDeck = new PieceKind(42, "섶다리 상판", PieceRole.Bridge, KAN, 1.4f, 0.34f, 0.34f, isSingle: true);

        /// <summary>섶다리의 다리. 상판의 이음매를 받친다. 몸체가 강바닥 속까지 내려간다</summary>
        public static readonly PieceKind BridgeLeg = new PieceKind(43, "섶다리 다리", PieceRole.Bridge, 0.24f, 1.5f, 0.5f, 6.5f, isSingle: true, legSpread: 0.36f, legRadius: 0.13f);

        /// <summary>나루터의 판. 가로가 물로 나가는 쪽이다. 널을 가로로 깔았다</summary>
        public static readonly PieceKind LandingDeck = new PieceKind(101, "나루터 판", PieceRole.Bridge, KAN, 1.8f, 0.14f, 0.14f, isSingle: true);

        /// <summary>나루터의 말뚝. 판의 이음매를 받치고 양옆으로 머리가 올라온다. 몸체가 강바닥 속까지 내려간다</summary>
        public static readonly PieceKind LandingPile = new PieceKind(102, "나루터 말뚝", PieceRole.Bridge, 0.24f, 2.1f, 0.5f, 6.5f, isSingle: true);

        /// <summary>궁기둥 밑토막. 주춧돌 위의 붉은 둥근 기둥. 큰 칸(4.8 m)마다 선다</summary>
        public static readonly PieceKind PalaceColumn = new PieceKind(44, "궁기둥", PieceRole.Post, 0.5f, 0.5f, 3.0f, 3.0f, isCarrier: true, postSpan: KAN * 2.0f);

        /// <summary>궁기둥 위토막. 밑토막 위에 얹으면 4.8 m 이다</summary>
        public static readonly PieceKind PalaceColumnTop = new PieceKind(45, "궁기둥 위토막", PieceRole.Post, 0.48f, 0.48f, 1.8f, 1.8f, isCarrier: true, postSpan: KAN * 2.0f, isStacked: true);

        /// <summary>다포 띠. 창방과 평방 위에 공포를 짜고 도리를 얹었다</summary>
        public static readonly PieceKind BracketStrip = new PieceKind(46, "다포 띠", PieceRole.Wall, KAN, 0.6f, 1.2f, 1.2f, isCarrier: true, isStacked: true, isCap: true, look: BRACKET_LOOK);

        /// <summary>기둥머리의 다포. 네 방향과 모서리로 뻗는다</summary>
        public static readonly PieceKind BracketHead = new PieceKind(47, "다포 귀", PieceRole.Post, 0.9f, 0.9f, 1.2f, 1.2f, isCarrier: true, postSpan: KAN * 2.0f, isStacked: true, isCap: true);

        /// <summary>익공 띠. 회랑과 침전의 낮은 공포</summary>
        public static readonly PieceKind IkgongStrip = new PieceKind(48, "익공 띠", PieceRole.Wall, KAN, 0.4f, 0.6f, 0.6f, isCarrier: true, isStacked: true, isCap: true);

        /// <summary>궁벽. 아래는 돌, 위는 회벽에 붉은 틀</summary>
        public static readonly PieceKind PalaceWall = new PieceKind(49, "궁벽", PieceRole.Wall, KAN, 0.2f, 3.0f, 3.0f, isCarrier: true);

        /// <summary>궁창호. 머름 위의 빗살창. 막혀 있다</summary>
        public static readonly PieceKind PalaceLattice = new PieceKind(50, "궁창호", PieceRole.Wall, KAN, 0.2f, 3.0f, 3.0f, isCarrier: true);

        /// <summary>사분합문. 두 칸 너비이고 가운데 두 짝(2.4 m)이 밖(-y)으로 열린다</summary>
        public static readonly PieceKind PalaceDoor = new PieceKind(51, "사분합문", PieceRole.Wall, KAN * 2.0f, 0.2f, 3.0f, 3.0f, openingWidth: KAN, isCarrier: true, turnSymmetry: 1, isDoor: true, lintelHeight: PALACE_LINTEL);

        /// <summary>교창. 궁벽과 문 위, 위층에 두르는 낮은 빛창</summary>
        public static readonly PieceKind PalaceTransom = new PieceKind(52, "교창", PieceRole.Wall, KAN, 0.2f, 1.8f, 1.8f, isCarrier: true, isStacked: true);

        /// <summary>궁판문. 홍살을 얹은 중문. 붉은 널문 두 짝이 안(+y)으로 열린다</summary>
        public static readonly PieceKind PalaceGate = new PieceKind(53, "궁판문", PieceRole.Wall, KAN * 2.0f, 0.3f, 3.0f, 3.0f, openingWidth: KAN, isCarrier: true, isSingle: true, turnSymmetry: 1, isDoor: true, lintelHeight: PALACE_GATE_LINTEL);

        /// <summary>궁의 부재인가. 지붕(`PalaceRoofPieces`)과 마당(`PalaceTerracePieces`), 담과 회랑(`PalaceYardPieces`), 궁문의 돌(`PalaceFortPieces`), 다진 마당(`PalaceGroundPieces`), 전각의 속(`PalaceInteriorPieces`)도 그렇다</summary>
        public static bool IsPalace(PieceKind kind)
        {
            return kind.Id >= PalaceColumn.Id && kind.Id <= PalaceInteriorPieces.Canopy.Id;
        }

        /// <summary>
        /// 바위를 함께 담아 모든 부재를 엔진에 알린다. 프로그램을 시작할 때 맨 먼저 한 번 부른다.
        /// </summary>
        public static void Register()
        {
            // 이 순서가 `PieceKind.All` 의 순서이다. 화면의 메뉴가 이 순서에 맞춰져 있으므로 뒤에만 덧붙인다
            List<PieceKind> kinds = new List<PieceKind>
            {
                Platform, Column, PlasterWall, PaperDoor, WoodDeck, TileRoof, YardWall, Gate,
                HipRoof, CornerRoof, PavilionRoof, Railing, RedGate, ThatchRoof, ThatchEnd, ThatchCorner,
                MudWall, MudWindow, MudDoor, PlankDoor, EarthPlatform, BrushFence, BrushGate, JarStand,
                Well, LowTable, Firewood, Haystack, Chimney, Guardians, SpiritPole, StoneTower,
                StoneStairs, RockKinds.RoundRock, RockKinds.EdgedRock, RockKinds.FlatRock, RockKinds.StandingRock, RockKinds.GreatRock, RockKinds.WideRock, RockKinds.Rubble,
                SteppingStone, BridgeDeck, BridgeLeg,
                PalaceColumn, PalaceColumnTop, BracketStrip, BracketHead, IkgongStrip, PalaceWall, PalaceLattice, PalaceDoor, PalaceTransom, PalaceGate
            };
            kinds.AddRange(PalaceRoofPieces.All);
            kinds.AddRange(PalaceTerracePieces.All);
            kinds.AddRange(PalaceYardPieces.All);
            kinds.AddRange(PalaceFortPieces.All);
            kinds.AddRange(PalaceGroundPieces.All);
            kinds.AddRange(PalaceInteriorPieces.All);
            kinds.Add(LandingDeck);
            kinds.Add(LandingPile);
            kinds.Add(TrailStep);
            kinds.AddRange(new[] { MilePost, SpiritShrine, SpiritFlag, InnLantern, FieldWall });
            PieceKind.Register(kinds);
        }
    }
}
