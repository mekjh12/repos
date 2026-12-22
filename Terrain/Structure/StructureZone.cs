using System.Collections.Generic;

namespace Terrain.Structures
{
    /// <summary>
    /// # 구조물 존 (StructureZone)
    /// 존(256 m) 하나의 구조물. 조각 목록과 4 m 셀 색인을 가진다
    ///
    /// | 이름 | 담는 것 |
    /// |---|---|
    /// | `Pieces` | 이 존이 주인인 조각 (한 조각은 한 존에만 있다) |
    /// | 셀 | 그 셀에 걸친 조각의 참조 (이웃 존이 주인인 조각도 들어온다) |
    ///
    /// > 셀 목록은 처음 쓸 때 만든다. 빈 셀은 null 이다
    /// </summary>
    public sealed class StructureZone
    {
        public const int CELLS_PER_SIDE = 64;     // 존 한 변의 셀 수 (256 m / 64 = 4 m)

        private readonly List<StructurePiece> _pieces = new List<StructurePiece>();     // 이 존이 주인인 조각
        private readonly List<StructurePiece>[] _cells
            = new List<StructurePiece>[CELLS_PER_SIDE * CELLS_PER_SIDE];                // 셀별 조각 참조 (행 우선, 빈 셀은 null)

        /// <summary>존 X</summary>
        public int ZoneX { get; }

        /// <summary>존 Y</summary>
        public int ZoneY { get; }

        /// <summary>이 존이 주인인 조각 목록</summary>
        public IReadOnlyList<StructurePiece> Pieces => _pieces;

        /// <summary>
        /// 생성자
        /// </summary>
        internal StructureZone(int zoneX, int zoneY)
        {
            ZoneX = zoneX;
            ZoneY = zoneY;
        }

        /// <summary>
        /// 셀에 걸친 조각 목록. 없으면 null.
        /// </summary>
        /// <param name="cellX">존 안의 셀 X (0 ~ 63)</param>
        /// <param name="cellY">존 안의 셀 Y (0 ~ 63)</param>
        public IReadOnlyList<StructurePiece> GetCell(int cellX, int cellY)
        {
            return _cells[cellY * CELLS_PER_SIDE + cellX];
        }

        /// <summary>주인 조각으로 추가한다.</summary>
        internal void AddPiece(StructurePiece piece)
        {
            _pieces.Add(piece);
        }

        /// <summary>셀에 조각의 참조를 적는다.</summary>
        internal void AddToCell(int cellX, int cellY, StructurePiece piece)
        {
            int index = cellY * CELLS_PER_SIDE + cellX;
            if (_cells[index] == null) _cells[index] = new List<StructurePiece>(4);
            _cells[index].Add(piece);
        }
    }
}