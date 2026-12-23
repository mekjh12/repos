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
        Rail        // 난간. 기단이나 마루의 변에 선다
    }

    /// <summary>
    /// # 부재 종류 (PieceKind)
    /// 같은 종류의 조각이 함께 쓰는 값. 조각마다 따로 저장하지 않는다. 지금은 양반 기와집의 부재들이다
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
    /// ## 번호 (`Id`)
    /// 파일에 저장하는 값이다. `All` 의 순서와 상관없다
    /// ! 한 번 쓴 번호는 바꾸지 않고, 부재를 없애도 다시 쓰지 않는다. 저장된 구조물의 부재가 바뀐다
    ///
    /// ---
    /// > 겉모양은 `PieceMeshBuilder` 가 만든다
    /// </summary>
    public sealed class PieceKind
    {
        public const float KAN = 2.4f;              // 기둥 사이 한 칸 (m)
        public const float COLUMN_HEIGHT = 2.5f;    // 기둥과 벽의 높이 (m). 같아야 지붕이 고르게 얹힌다

        /// <summary>기단 (화강석)</summary>
        public static readonly PieceKind Platform = new PieceKind(1, "기단", PieceRole.Floor, KAN, KAN, 0.3f, 0.3f);

        /// <summary>기둥 (주춧돌 포함)</summary>
        public static readonly PieceKind Column = new PieceKind(2, "기둥", PieceRole.Post, 0.24f, 0.24f, COLUMN_HEIGHT, COLUMN_HEIGHT, isCarrier: true);

        /// <summary>회벽</summary>
        public static readonly PieceKind PlasterWall = new PieceKind(3, "회벽", PieceRole.Wall, KAN, 0.12f, COLUMN_HEIGHT, COLUMN_HEIGHT, isCarrier: true);

        /// <summary>창호문. 가운데 1.2 m 가 열려 있다</summary>
        public static readonly PieceKind PaperDoor = new PieceKind(4, "창호문", PieceRole.Wall, KAN, 0.12f, COLUMN_HEIGHT, COLUMN_HEIGHT, openingWidth: 1.2f, isCarrier: true);

        /// <summary>대청마루. 기단 위로 0.35 m (캐릭터가 바로 올라설 수 있는 높이)</summary>
        public static readonly PieceKind WoodDeck = new PieceKind(5, "대청마루", PieceRole.Deck, KAN, KAN, 0.35f, 0.35f);

        /// <summary>기와지붕 (맞배, 앞뒤 두 칸). 기둥 위에서 용마루까지 2.1 m</summary>
        public static readonly PieceKind TileRoof = new PieceKind(6, "기와지붕", PieceRole.Roof, KAN, KAN * 2.0f, 2.1f, 2.35f);

        /// <summary>기와를 얹은 담장</summary>
        public static readonly PieceKind YardWall = new PieceKind(7, "담장", PieceRole.Wall, KAN, 0.36f, 1.7f, 1.7f, isFence: true);

        /// <summary>대문. 가운데 1.6 m 가 열려 있다</summary>
        public static readonly PieceKind Gate = new PieceKind(8, "대문", PieceRole.Wall, KAN, 0.3f, 3.1f, 3.1f, openingWidth: 1.6f, isFence: true, isSingle: true);

        /// <summary>팔작지붕의 끝 칸. 옆으로도 처마가 돌고, 위쪽에 세모난 합각이 남는다</summary>
        public static readonly PieceKind HipRoof = new PieceKind(9, "팔작지붕", PieceRole.Roof, KAN, KAN * 2.0f, 2.1f, 2.35f, isSingle: true, turnSymmetry: 1);

        /// <summary>ㄱ자로 꺾이는 곳의 지붕</summary>
        public static readonly PieceKind CornerRoof = new PieceKind(10, "모퉁이지붕", PieceRole.Roof, KAN * 2.0f, KAN * 2.0f, 2.1f, 2.35f, isSingle: true, turnSymmetry: 1);

        /// <summary>정자의 사모지붕. 네 면이 꼭대기 하나로 모인다</summary>
        public static readonly PieceKind PavilionRoof = new PieceKind(11, "사모지붕", PieceRole.Roof, KAN * 2.0f, KAN * 2.0f, 2.1f, 2.35f, isSingle: true, turnSymmetry: 4);

        /// <summary>난간. 넘어갈 수 없다</summary>
        public static readonly PieceKind Railing = new PieceKind(12, "난간", PieceRole.Rail, KAN, 0.1f, 0.85f, 0.85f);

        /// <summary>홍살문. 두 칸 너비이고 가운데 4.2 m 가 열려 있다</summary>
        public static readonly PieceKind RedGate = new PieceKind(13, "홍살문", PieceRole.Wall, KAN * 2.0f, 0.3f, 4.8f, 4.8f, openingWidth: 4.2f, isFence: true, isSingle: true);

        /// <summary>모든 종류. 뒤에만 덧붙인다</summary>
        public static readonly IReadOnlyList<PieceKind> All = new[]
        {
            Platform, Column, PlasterWall, PaperDoor, WoodDeck, TileRoof, YardWall, Gate,
            HipRoof, CornerRoof, PavilionRoof, Railing, RedGate
        };

        /// <summary>가장 큰 부재의 `Radius` (m). 둘레의 조각을 찾을 때 이만큼 넓게 살핀다</summary>
        public static readonly float MaxRadius = GetMaxRadius();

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

        /// <summary>지붕을 받칠 수 있는가 (기둥, 벽, 창호문)</summary>
        public bool IsCarrier { get; }

        /// <summary>집이 아니라 마당을 두르는 것인가 (담장, 대문). 비탈에서 땅을 따라가므로 도면에 넣지 않는다</summary>
        public bool IsFence { get; }

        /// <summary>이어 붙일 수 없는가. 멀리서 그릴 때 옆의 것과 하나로 늘이지 않는다 (`PieceRunMerger`)</summary>
        public bool IsSingle { get; }

        /// <summary>한 바퀴 도는 동안 모양과 자리가 같아지는 횟수. 4 = 90도마다, 2 = 180도마다, 1 = 방향이 하나뿐</summary>
        public int TurnSymmetry { get; }

        /// <summary>위에서 볼 때 중심에서 모퉁이까지의 거리 (m)</summary>
        public float Radius { get; }

        /// <summary>
        /// 생성자
        /// </summary>
        private PieceKind(int id, string name, PieceRole role, float width, float depth, float rise, float thickness,
            float openingWidth = 0.0f, bool isCarrier = false, bool isFence = false, bool isSingle = false, int turnSymmetry = 0)
        {
            Id = id;
            Name = name;
            Role = role;
            Width = width;
            Depth = depth;
            Rise = rise;
            Thickness = thickness;
            OpeningWidth = openingWidth;
            IsCarrier = isCarrier;
            IsFence = isFence;
            IsSingle = isSingle || role == PieceRole.Post;
            TurnSymmetry = turnSymmetry > 0 ? turnSymmetry : role == PieceRole.Floor || role == PieceRole.Deck || role == PieceRole.Post ? 4 : 2;
            Radius = (float)Math.Sqrt(width * width + depth * depth) * 0.5f;
        }

        /// <summary>번호로 종류를 찾는다. 없는 번호이면 null.</summary>
        public static PieceKind Find(int id)
        {
            for (int i = 0; i < All.Count; i++)
                if (All[i].Id == id) return All[i];
            return null;
        }

        private static float GetMaxRadius()
        {
            float max = 0.0f;
            for (int i = 0; i < All.Count; i++) max = Math.Max(max, All[i].Radius);
            return max;
        }
    }
}