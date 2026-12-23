using System.Collections.Generic;

namespace Structures
{
    /// <summary>
    /// 부재의 역할. 어디에 얹히고 어디에 붙는지가 다르다 (`StructureStore`, `PieceSnapper`)
    /// </summary>
    public enum PieceRole
    {
        Floor,      // 기단. 땅에 깔고 옆 기단과 높이를 맞춘다
        Deck,       // 마루. 기단 위에 올린다
        Wall,       // 벽, 문, 담. 기단이나 땅 위에 선다
        Post,       // 기둥. 기단의 모퉁이에 선다
        Roof        // 지붕. 기둥이나 벽 위에만 얹힌다
    }

    /// <summary>
    /// # 부재 종류 (PieceKind)
    /// 같은 종류의 조각이 함께 쓰는 값. 조각마다 따로 저장하지 않는다. 지금은 양반 기와집의 부재 8가지이다
    ///
    /// ## 치수
    /// - 기둥 사이 한 칸 = `KAN` (8자, 약 2.4 m). 모든 부재가 이 격자에 맞는다
    /// - 벽과 기둥의 **중심선**이 기단의 변과 모퉁이에 온다
    /// - 지붕은 앞뒤 두 칸을 덮는 맞배지붕이다. 도리 방향으로 한 칸씩 잇는다. 처마는 크기에 넣지 않는다
    ///
    /// ---
    /// > 겉모양은 `PieceMeshBuilder` 가 만든다
    /// TODO: 팔작지붕과 모퉁이
    /// </summary>
    public sealed class PieceKind
    {
        public const float KAN = 2.4f;              // 기둥 사이 한 칸 (m)
        public const float COLUMN_HEIGHT = 2.5f;    // 기둥과 벽의 높이 (m). 같아야 지붕이 고르게 얹힌다

        /// <summary>기단 (화강석)</summary>
        public static readonly PieceKind Platform = new PieceKind("기단", PieceRole.Floor, KAN, KAN, 0.3f, 0.3f);

        /// <summary>기둥 (주춧돌 포함)</summary>
        public static readonly PieceKind Column = new PieceKind("기둥", PieceRole.Post, 0.24f, 0.24f, COLUMN_HEIGHT, COLUMN_HEIGHT, isCarrier: true);

        /// <summary>회벽</summary>
        public static readonly PieceKind PlasterWall = new PieceKind("회벽", PieceRole.Wall, KAN, 0.12f, COLUMN_HEIGHT, COLUMN_HEIGHT, isCarrier: true);

        /// <summary>창호문. 가운데 1.2 m 가 열려 있다</summary>
        public static readonly PieceKind PaperDoor = new PieceKind("창호문", PieceRole.Wall, KAN, 0.12f, COLUMN_HEIGHT, COLUMN_HEIGHT, openingWidth: 1.2f, isCarrier: true);

        /// <summary>대청마루. 기단 위로 0.35 m (캐릭터가 바로 올라설 수 있는 높이)</summary>
        public static readonly PieceKind WoodDeck = new PieceKind("대청마루", PieceRole.Deck, KAN, KAN, 0.35f, 0.35f);

        /// <summary>기와지붕 (맞배, 앞뒤 두 칸). 기둥 위에서 용마루까지 2.1 m</summary>
        public static readonly PieceKind TileRoof = new PieceKind("기와지붕", PieceRole.Roof, KAN, KAN * 2.0f, 2.1f, 2.35f);

        /// <summary>기와를 얹은 담장</summary>
        public static readonly PieceKind YardWall = new PieceKind("담장", PieceRole.Wall, KAN, 0.36f, 1.7f, 1.7f);

        /// <summary>대문. 가운데 1.6 m 가 열려 있다</summary>
        public static readonly PieceKind Gate = new PieceKind("대문", PieceRole.Wall, KAN, 0.3f, 3.1f, 3.1f, openingWidth: 1.6f);

        /// <summary>모든 종류 (핫바에 놓는 순서)</summary>
        public static readonly IReadOnlyList<PieceKind> All = new[]
        {
            Platform, Column, PlasterWall, PaperDoor, WoodDeck, TileRoof, YardWall, Gate
        };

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

        /// <summary>
        /// 생성자
        /// </summary>
        private PieceKind(string name, PieceRole role, float width, float depth, float rise, float thickness,
            float openingWidth = 0.0f, bool isCarrier = false)
        {
            Name = name;
            Role = role;
            Width = width;
            Depth = depth;
            Rise = rise;
            Thickness = thickness;
            OpeningWidth = openingWidth;
            IsCarrier = isCarrier;
        }
    }
}