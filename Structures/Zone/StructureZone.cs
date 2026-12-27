using System;
using System.Collections.Generic;
using System.Threading;

namespace Structures
{
    /// <summary>
    /// # 구조물 존 (StructureZone)
    /// 존(256 m) 하나의 구조물. 중심이 이 존에 있는 조각과 건물만 가진다. 이웃 존과 아무것도 나누지 않으므로 따로 읽고 버릴 수 있다
    ///
    /// ## 셀 색인
    /// 조각을 중심이 들어 있는 4 m 셀 하나에만 적는다. 같은 셀의 조각은 배열에서 이어져 있다
    /// - 셀 i 의 조각 = `_cellItems` 의 [`_cellStart[i]`, `_cellStart[i + 1]`)
    /// - 넣거나 빼면 다음에 찾을 때 이 존의 색인만 다시 만든다
    ///
    /// ## 지운 바위
    /// 저절로 난 바위(`RockField`)는 저장하지 않는다. 사용자가 지운 것의 번호만 `RemovedIds` 에 적어 두고 다시 만들 때 뺀다
    ///
    /// ## 쓰지 않고 보관하는 것
    /// 파일에 있었지만 이 프로그램이 모르는 것은 버리지 않고 두었다가 그대로 다시 저장한다
    /// - `UnknownBuildings` 도면을 찾을 수 없는 건물. 도면 파일을 되돌려 놓으면 다시 나온다
    /// - `UnknownPieces` 모르는 종류의 조각
    ///
    /// ---
    /// ! 셀 밖으로 튀어나온 조각도 있다. 찾을 때는 `PieceKind.MaxRadius` 만큼 넓게 살펴야 한다 (`StructureStore.CollectNear` 가 한다)
    /// </summary>
    public sealed class StructureZone : IStructureContent
    {
        public const int CELLS_PER_SIDE = 64;     // 존 한 변의 셀 수 (256 m / 64 = 4 m)

        private const uint FIRST_USER_ID = 0x80000000;                       // 사용자가 놓은 조각과 건물의 첫 번호. 이보다 작은 번호는 저절로 난 바위의 것이다
        private const int CELL_COUNT = CELLS_PER_SIDE * CELLS_PER_SIDE;     // 존의 셀 수

        private static int s_version;                                       // 마지막으로 쓴 버전. 모든 존이 함께 쓴다 (파일 스레드에서도 올린다)

        private readonly float _cellSize;                                   // 셀 한 변 (m)
        private readonly List<Piece> _pieces = new List<Piece>();           // 이 존의 조각
        private readonly List<Building> _buildings = new List<Building>();  // 이 존의 건물
        private readonly int[] _cellStart = new int[CELL_COUNT + 1];        // 셀마다 _cellItems 에서 시작하는 자리
        private int[] _cellItems = new int[16];                             // 셀 순서로 늘어놓은 조각 번호 (_pieces 의 번호)
        private bool _isIndexStale;                                         // 조각이 바뀌어 색인을 다시 만들어야 하는가
        private uint _nextId = FIRST_USER_ID;                               // 다음에 놓을 조각이나 건물의 번호
        private List<Chimney> _chimneys;                                    // 이 존의 굴뚝 (null = 아직 뽑지 않음)
        private int _chimneyVersion;                                        // _chimneys 를 뽑은 때의 버전

        /// <summary>존 X</summary>
        public int ZoneX { get; }

        /// <summary>존 Y</summary>
        public int ZoneY { get; }

        /// <summary>조각이나 건물을 넣거나 뺄 때마다 새로 받는 값. 다른 존과도 겹치지 않는다. 렌더러와 나무가 다시 올려야 하는지 알아보는 데 쓴다</summary>
        internal int Version { get; private set; }

        int IStructureContent.Version => Version;

        /// <summary>이 존의 조각 목록</summary>
        public IReadOnlyList<Piece> Pieces => _pieces;

        /// <summary>이 존의 건물 목록</summary>
        public IReadOnlyList<Building> Buildings => _buildings;

        /// <summary>그릴 조각 수. 조각과, 건물마다의 부재를 더한 것이다</summary>
        public int DrawCount { get; private set; }

        int IStructureContent.DrawCount => DrawCount;

        /// <summary>저절로 난 바위 가운데 지운 것의 번호 (`RockField`)</summary>
        public uint[] RemovedIds { get; set; } = new uint[0];

        /// <summary>도면을 찾을 수 없는 건물 기록 (보관만 한다)</summary>
        public byte[] UnknownBuildings { get; set; } = new byte[0];

        /// <summary>모르는 종류의 조각 기록 (보관만 한다)</summary>
        public byte[] UnknownPieces { get; set; } = new byte[0];

        /// <summary>저장할 것이 하나도 없는가</summary>
        public bool IsEmpty => _pieces.Count == 0 && _buildings.Count == 0
            && RemovedIds.Length == 0 && UnknownBuildings.Length == 0 && UnknownPieces.Length == 0;

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="zoneSize">존 한 변의 길이 (m)</param>
        public StructureZone(int zoneX, int zoneY, int zoneSize)
        {
            ZoneX = zoneX;
            ZoneY = zoneY;
            _cellSize = zoneSize / (float)CELLS_PER_SIDE;
        }

        /// <summary>조각을 넣는다. 번호가 없으면 새로 준다.</summary>
        public void Add(Piece piece)
        {
            if (piece.Id == 0) piece.Id = _nextId;
            ReserveId(piece.Id);

            _pieces.Add(piece);
            _isIndexStale = true;
            DrawCount++;
            Touch();
        }

        /// <summary>건물을 넣는다. 번호가 없으면 새로 준다.</summary>
        public void AddBuilding(Building building)
        {
            if (building.Id == 0) building.Id = _nextId;
            ReserveId(building.Id);

            _buildings.Add(building);
            DrawCount += building.Blueprint.Pieces.Count;
            Touch();
        }

        /// <summary>이미 쓰인 번호를 새로 놓는 것에 다시 주지 않게 한다. (읽었지만 모르는 기록의 번호)</summary>
        public void ReserveId(uint id)
        {
            if (id >= _nextId) _nextId = id + 1;
        }

        /// <summary>이 존의 굴뚝. 존이 바뀌었을 때만 새로 뽑는다. 돌려준 목록은 고치지 않는다.</summary>
        internal List<Chimney> GetChimneys()
        {
            if (_chimneys == null || _chimneyVersion != Version)
            {
                _chimneys = Chimney.Collect(this);
                _chimneyVersion = Version;
            }
            return _chimneys;
        }

        /// <summary>조각을 뺀다. 이 존에 없으면 false.</summary>
        internal bool Remove(Piece piece)
        {
            if (!_pieces.Remove(piece)) return false;

            _isIndexStale = true;
            DrawCount--;
            Touch();
            return true;
        }

        /// <summary>건물을 뺀다. 이 존에 없으면 false.</summary>
        internal bool RemoveBuilding(Building building)
        {
            if (!_buildings.Remove(building)) return false;

            DrawCount -= building.Blueprint.Pieces.Count;
            Touch();
            return true;
        }

        /// <summary>
        /// 중심이 사각형 근처에 있는 조각을 덧붙인다. 셀 단위라 사각형에서 셀 하나만큼 벗어난 것도 들어온다.
        /// </summary>
        /// <param name="minX">존 원점 기준 범위 (m). 존 밖으로 나가도 된다</param>
        /// <param name="output">덧붙일 목록 (비우지 않는다)</param>
        internal void Collect(float minX, float minY, float maxX, float maxY, List<Piece> output)
        {
            if (_isIndexStale) RebuildIndex();

            int cellMinX = ToCell(minX), cellMaxX = ToCell(maxX);
            int cellMinY = ToCell(minY), cellMaxY = ToCell(maxY);

            for (int cy = cellMinY; cy <= cellMaxY; cy++)
            {
                // 가로로 이어진 셀은 배열에서도 이어져 있다
                int first = _cellStart[cy * CELLS_PER_SIDE + cellMinX];
                int end = _cellStart[cy * CELLS_PER_SIDE + cellMaxX + 1];
                for (int i = first; i < end; i++) output.Add(_pieces[_cellItems[i]]);
            }
        }

        /// <summary>내용이 바뀌었음을 남긴다.</summary>
        private void Touch()
        {
            Version = Interlocked.Increment(ref s_version);
        }

        /// <summary>셀 색인을 다시 만든다. (개수를 세고, 시작 자리를 정하고, 채운다)</summary>
        private void RebuildIndex()
        {
            Array.Clear(_cellStart, 0, _cellStart.Length);
            if (_cellItems.Length < _pieces.Count) _cellItems = new int[Math.Max(_pieces.Count, _cellItems.Length * 2)];

            for (int i = 0; i < _pieces.Count; i++) _cellStart[GetCellIndex(_pieces[i]) + 1]++;
            for (int i = 0; i < CELL_COUNT; i++) _cellStart[i + 1] += _cellStart[i];

            // 뒤에서부터 채우면 끝 자리가 하나씩 줄어 마지막에 시작 자리가 된다. 셀 i 의 끝 자리는 _cellStart[i + 1] 에 있다
            for (int i = _pieces.Count - 1; i >= 0; i--) _cellItems[--_cellStart[GetCellIndex(_pieces[i]) + 1]] = i;
            for (int i = 0; i < CELL_COUNT; i++) _cellStart[i] = _cellStart[i + 1];
            _cellStart[CELL_COUNT] = _pieces.Count;

            _isIndexStale = false;
        }

        private int GetCellIndex(Piece piece)
        {
            return ToCell(piece.LocalY) * CELLS_PER_SIDE + ToCell(piece.LocalX);
        }

        /// <summary>존 원점 기준 위치의 셀 번호. 존 밖이면 가장자리 셀이다.</summary>
        private int ToCell(float local)
        {
            return Math.Max(0, Math.Min(CELLS_PER_SIDE - 1, (int)Math.Floor(local / _cellSize)));
        }
    }
}