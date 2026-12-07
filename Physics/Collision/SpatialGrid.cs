using OpenGL;
using Physics.Mathematics;
using System;
using System.Collections.Generic;

namespace Physics.Collision
{
    /// <summary>
    /// 충돌 검사를 위한 강체들을 관리하는 공간 분할 그리드 시스템.<br/>
    /// 매 스텝 힙 할당이 없다. 셀 배열·셀·항목 배열·쌍 목록은 모두 재사용하고,
    /// 같은 쌍이 여러 셀에서 중복 검사되는 것은 해시 대신 "소유 셀 규칙"으로 막는다.<br/>
    /// 소유 셀 규칙: 두 강체가 함께 들어 있는 셀 중 래스터 순서(y, x)로 가장 앞선 셀,
    /// 즉 (max(minX_A, minX_B), max(minY_A, minY_B)) 에서만 그 쌍을 검사한다.
    /// </summary>
    public class SpatialGrid
    {
        readonly List<RigidBody> _bodies;          // 관리할 강체 목록
        readonly List<RigidBodyPair> _pairs;       // 충돌 가능성이 있는 강체 쌍 목록 (재사용)
        GridCell[] _cells;                         // 공간을 분할한 그리드 셀 배열 (셀은 처음 쓸 때 한 번만 만든다)
        int[] _usedCells;                          // 이번 스텝에 강체가 들어간 셀 인덱스 목록 (재사용)
        int _usedCount;                            // _usedCells의 유효 개수

        Vertex2f _minRegion;                       // 그리드 영역의 최소 좌표
        Vertex2f _maxRegion;                       // 그리드 영역의 최대 좌표
        Vertex2f _cellSize;                        // 각 셀의 크기
        Vertex2i _size;                            // 그리드의 가로/세로 셀 개수
        bool _gridDirty = true;                    // 셀 크기가 바뀌어 그리드를 다시 만들어야 하는지 여부

        // 디버깅용 카운터들
        uint _collisionTests;                      // 실행된 AABB 겹침 검사 횟수
        uint _totalCells;                          // 전체 셀 개수

        /// <summary>
        /// 셀의 크기
        /// </summary>
        public Vertex2f CellSize
        {
            get => _cellSize;
            set
            {
                _cellSize = value;
                _gridDirty = true;
            }
        }

        /// <summary>
        /// 광역 충돌 검출쌍
        /// </summary>
        public List<RigidBodyPair> CollisedRigidBodyPaired => _pairs;

        /// <summary>
        /// 전체 셀의 개수
        /// </summary>
        public int TotalCell => (int)_totalCells;

        /// <summary>
        /// 마지막 Update에서 실행한 AABB 겹침 검사 횟수
        /// </summary>
        public int CollisionTestCount => (int)_collisionTests;

        /// <summary>
        /// 생성자
        /// </summary>
        public SpatialGrid(float minX = -10.0f, float minY = -10.0f, float maxX = 10.0f, float maxY = 10.0f)
        {
            _minRegion = new Vertex2f(minX, minY);
            _maxRegion = new Vertex2f(maxX, maxY);
            _cellSize = Vertex2f.One;
            _pairs = new List<RigidBodyPair>();
            _bodies = new List<RigidBody>();
        }

        /// <summary>
        /// 강체를 추가한다.
        /// </summary>
        public void Add(RigidBody r)
        {
            _bodies.Add(r);
        }

        /// <summary>
        /// 보관된 강체를 제거한다.
        /// </summary>
        public void Remove(RigidBody r)
        {
            _bodies.Remove(r);
        }

        /// <summary>
        /// 보관된 강체를 셀에 분배한 후 광역 충돌쌍을 검출한다.
        /// </summary>
        public void Update(float duration)
        {
            EnsureGrid();
            ClearUsedCells();

            _pairs.Clear();
            _collisionTests = 0;

            if (_size.x <= 0 || _size.y <= 0) return;

            // 보관된 강체를 그리드에 나누어 담는다.
            for (int i = 0; i < _bodies.Count; i++)
            {
                Distribute(_bodies[i]);
            }

            // 그리드에 분배된 강체를 가지고 충돌쌍을 검출한다.
            QueryForCollisionPairs();
        }

        /// <summary>
        /// 디버깅을 위한 맵 그리기 (문자열을 만들므로 디버그 전용)
        /// </summary>
        public void ToMap()
        {
            if (_cells == null) return;

            for (int i = 0; i < _size.y; i++)
            {
                string line = "";
                for (int j = 0; j < _size.x; j++)
                {
                    GridCell cell = _cells[_size.x * i + j];
                    line += (cell == null ? 0 : cell.Count) + " ";
                }
                Console.WriteLine(line);
            }
        }

        /// <summary>
        /// 셀 크기가 바뀐 경우에만 그리드 배열을 다시 만든다. (평소에는 아무것도 하지 않는다.)
        /// </summary>
        private void EnsureGrid()
        {
            if (!_gridDirty) return;
            _gridDirty = false;

            Vertex2f region = _maxRegion - _minRegion;
            int gridWidth = (int)(region.x / _cellSize.x);
            int gridHeight = (int)(region.y / _cellSize.y);
            if (gridWidth < 0) gridWidth = 0;
            if (gridHeight < 0) gridHeight = 0;

            _size = new Vertex2i(gridWidth, gridHeight);
            _totalCells = (uint)(gridWidth * gridHeight);
            _cells = new GridCell[gridWidth * gridHeight];
            _usedCells = new int[gridWidth * gridHeight];
            _usedCount = 0;
        }

        /// <summary>
        /// 지난 스텝에 쓴 셀만 비운다. (전체 셀을 훑지 않는다.)
        /// </summary>
        private void ClearUsedCells()
        {
            for (int i = 0; i < _usedCount; i++)
            {
                _cells[_usedCells[i]].Clear();
            }

            _usedCount = 0;
        }

        /// <summary>
        /// 강체의 AABB가 걸친 셀마다 강체를 담는다.
        /// </summary>
        private void Distribute(RigidBody body)
        {
            if (body == null) return;
            if (!body.HasBounds) return;

            // 강체가 겹쳐지는 셀의 범위를 AABB 자체로 계산한다. (원뿔처럼 중심 대칭이 아닌 경우도 정확하다.)
            // 그리드 영역 밖으로 나간 강체도 가장자리 셀로 모아 충돌 검사에서 빠지지 않게 한다.
            Aabb box = body.AABB;
            int minX = ClampCell((box.Min.x - _minRegion.x) / _cellSize.x, _size.x);
            int minY = ClampCell((box.Min.y - _minRegion.y) / _cellSize.y, _size.y);
            int maxX = ClampCell((box.Max.x - _minRegion.x) / _cellSize.x, _size.x);
            int maxY = ClampCell((box.Max.y - _minRegion.y) / _cellSize.y, _size.y);

            // 겹쳐진 셀에 모두 강체를 추가한다.
            for (int y = minY; y <= maxY; y++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    int idx = x + y * _size.x;

                    GridCell cell = _cells[idx];
                    if (cell == null)
                    {
                        cell = new GridCell();
                        _cells[idx] = cell;
                    }

                    // 비어 있던 셀이 처음 쓰이면 사용 목록에 올린다.
                    if (cell.Count == 0)
                    {
                        _usedCells[_usedCount++] = idx;
                    }

                    cell.Add(body, box, minX, minY);
                }
            }
        }

        /// <summary>
        /// 같은 셀에 있는 강체 중 AABB가 겹치는 쌍을 검출한다.
        /// </summary>
        private void QueryForCollisionPairs()
        {
            // 사용된 셀만 래스터 순서(y, x)로 훑는다. 정수 배열 정렬이라 할당이 없다.
            Array.Sort(_usedCells, 0, _usedCount);

            for (int u = 0; u < _usedCount; u++)
            {
                int idx = _usedCells[u];
                GridCell cell = _cells[idx];
                int count = cell.Count;

                // 셀 안에 강체가 2개 이상 있어야 충돌이 가능하다.
                if (count < 2) continue;

                int cellX = idx % _size.x;
                int cellY = idx / _size.x;
                GridCell.Entry[] entries = cell.Entries;

                for (int k = 0; k < count; k++)
                {
                    for (int l = k + 1; l < count; l++)
                    {
                        // 이 쌍의 소유 셀이 아니면 다른 셀에서 이미 검사했거나 검사할 것이다.
                        if (Math.Max(entries[k].MinX, entries[l].MinX) != cellX) continue;
                        if (Math.Max(entries[k].MinY, entries[l].MinY) != cellY) continue;

                        _collisionTests++;

                        if (Aabb.Overlaps(in entries[k].Box, in entries[l].Box))
                        {
                            _pairs.Add(new RigidBodyPair(entries[k].Body, entries[l].Body));
                        }
                    }
                }
            }
        }

        /// <summary>
        /// 셀 좌표(실수)를 [0, size-1] 범위의 셀 번호로 바꾼다. 범위 밖이면 가장자리 셀이 된다.
        /// </summary>
        private static int ClampCell(float cell, int size)
        {
            // float를 int로 바꿀 때 너무 큰 값이 넘치지 않도록 먼저 범위를 줄인다.
            if (!(cell > 0.0f)) return 0;
            if (cell >= size) return size - 1;
            return (int)cell;
        }
    }
}