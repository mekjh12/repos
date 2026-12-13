using OpenGL;
using Physics.Mathematics;
using System;
using System.Collections.Generic;

namespace Physics
{
    /// <summary>
    /// # 공간 분할 그리드 (SpatialGrid)
    /// 강체를 격자 셀에 나누어 담고, 같은 셀에서 AABB 가 겹치는 강체쌍을 광역 충돌 후보로 뽑는다
    ///
    /// ## 두 층
    /// | 층 | 담는 것 | 셀의 목록 | 채우는 때 |
    /// |---|---|---|---|
    /// | 동적층 | 동적·키네마틱 강체 | 동적 목록 | 매 갱신 비우고 다시 채운다 |
    /// | 정적층 | 정적 강체 | 정적 목록 | 등록할 때 한 번 (셀 크기가 바뀌면 다시 넣는다) |
    ///
    /// ## 만드는 쌍
    /// | | 동적 | 키네마틱 | 정적 |
    /// |---|---|---|---|
    /// | **동적** | 만든다 | 만든다 | 만든다 |
    /// | **키네마틱** | | 만들지 않는다 | 만들지 않는다 |
    /// | **정적** | | | 만들지 않는다 |
    ///
    /// ## 흐름 (`Update`)
    /// 1. `EnsureGrid` : 셀 크기가 바뀐 경우에만 셀 배열을 다시 만든다 (정적 강체를 다시 넣는다)
    /// 2. `ClearUsedCells` : 지난 갱신에 쓴 셀의 동적 목록만 비운다
    /// 3. `Distribute` : 동적·키네마틱 강체마다 AABB 가 걸친 셀의 동적 목록에 항목을 담는다
    /// 4. `QueryForCollisionPairs` : 동적 항목이 있는 셀만 훑으며 AABB 가 겹치는 쌍을 `CollisedRigidBodyPaired` 에 모은다
    ///   - 동적 × 동적 (키네마틱끼리는 건너뜀)
    ///   - 동적 × 정적 (키네마틱 × 정적은 건너뜀)
    ///
    /// ## 소유 셀 규칙
    /// 같은 쌍이 여러 셀에서 중복 검사되는 것을 해시 대신 이 규칙으로 막는다
    /// - 두 강체가 함께 들어 있는 셀 중 래스터 순서(y, x)로 가장 앞선 셀에서만 그 쌍을 검사한다
    /// - 그 셀은 `(max(minX_A, minX_B), max(minY_A, minY_B))` 이다
    /// - 정적 항목의 시작 인덱스는 움직이지 않으므로 계속 유효하다
    ///
    /// ## 속성 한눈에 보기
    /// | 이름 | 설명 |
    /// |---|---|
    /// | `CellSize` | 셀의 크기. 바꾸면 다음 `Update` 에서 그리드를 다시 만든다 |
    /// | `CollisedRigidBodyPaired` | 광역 충돌을 통과한 강체쌍 목록 (갱신마다 다시 채워진다) |
    /// | `TotalCell` | 전체 셀의 개수 |
    /// | `StaticBodyCount` | 정적층에 등록된 강체 수 |
    /// | `DynamicTestCount` | 마지막 `Update` 에서 한 동적 × 동적 AABB 겹침 검사 횟수 |
    /// | `StaticTestCount` | 마지막 `Update` 에서 한 동적 × 정적 AABB 겹침 검사 횟수 |
    /// | `CollisionTestCount` | 위 두 검사 횟수의 합 |
    ///
    /// ---
    /// > 참고: 셀 배열, 셀, 항목 배열, 쌍 목록은 모두 재사용하므로 매 갱신 힙 할당이 없다
    /// > 정적 강체는 동적 물체가 없는 셀에서는 훑지 않으므로 큰 평면이 모든 셀에 들어 있어도 비용이 없다
    /// ! 그리드는 x, y 두 축으로만 나눈다. 나머지 축은 나누지 않는다
    /// ! 그리드 영역 밖으로 나간 강체는 가장자리 셀로 모인다 (충돌 검사에서 빠지지 않게 하려는 것)
    /// ! `CellSize` 가 0 이하이면 그리드를 만들 수 없다
    /// ! 정적 강체를 옮겼다면 `UpdateStatic` 을 불러야 한다 (엔진의 `RefreshStaticBody` 가 부른다)
    /// ! 몸체 종류는 등록 뒤에 바뀌지 않아야 한다 (`Add` 와 `Remove` 가 종류로 층을 가른다)
    /// ! `ToMap` 은 문자열을 만들므로 디버그 전용이다
    /// ? `Update` 의 `duration` 은 쓰이지 않는다
    /// TODO: 정적층을 그리드 셀 목록에서 별도 색인으로 분리한다 (로드맵 P3, 해시 격자와 함께)
    /// </summary>
    public class SpatialGrid
    {
        /// <summary>
        /// 정적층에 등록된 강체 한 개의 기록. 그리드를 다시 만들 때 다시 넣고, 뺄 때 걸친 셀 범위를 알려 준다.
        /// </summary>
        class StaticItem
        {
            public RigidBody Body;   // 정적 강체
            public bool Placed;      // 지금 셀의 정적 목록에 들어 있는지
            public int MinX;         // 들어간 셀 범위의 최소 x 인덱스
            public int MinY;         // 들어간 셀 범위의 최소 y 인덱스
            public int MaxX;         // 들어간 셀 범위의 최대 x 인덱스
            public int MaxY;         // 들어간 셀 범위의 최대 y 인덱스
        }

        readonly List<RigidBody> _bodies;          // 관리할 동적·키네마틱 강체 목록
        readonly List<StaticItem> _statics;        // 정적층에 등록된 강체 기록 (정적 강체는 드물어 선형 탐색으로 충분하다)
        readonly List<RigidBodyPair> _pairs;       // 충돌 가능성이 있는 강체 쌍 목록 (재사용)
        GridCell[] _cells;                         // 공간을 분할한 그리드 셀 배열 (셀은 처음 쓸 때 한 번만 만든다)
        int[] _usedCells;                          // 이번 갱신에 동적 강체가 들어간 셀 인덱스 목록 (재사용)
        int _usedCount;                            // _usedCells의 유효 개수

        Vertex2f _minRegion;                       // 그리드 영역의 최소 좌표
        Vertex2f _maxRegion;                       // 그리드 영역의 최대 좌표
        Vertex2f _cellSize;                        // 각 셀의 크기
        Vertex2i _size;                            // 그리드의 가로/세로 셀 개수
        bool _gridDirty = true;                    // 셀 크기가 바뀌어 그리드를 다시 만들어야 하는지 여부

        /// <summary>셀의 크기. 바꾸면 다음 Update 에서 그리드를 다시 만든다.</summary>
        public Vertex2f CellSize
        {
            get => _cellSize;
            set
            {
                _cellSize = value;
                _gridDirty = true;
            }
        }

        /// <summary>광역 충돌을 통과한 강체쌍 목록 (Update 마다 다시 채워진다)</summary>
        public List<RigidBodyPair> CollisedRigidBodyPaired => _pairs;

        /// <summary>전체 셀의 개수</summary>
        public int TotalCell { get; private set; }

        /// <summary>정적층에 등록된 강체 수</summary>
        public int StaticBodyCount => _statics.Count;

        /// <summary>마지막 Update 에서 실행한 동적 × 동적 AABB 겹침 검사 횟수 (디버깅용)</summary>
        public int DynamicTestCount { get; private set; }

        /// <summary>마지막 Update 에서 실행한 동적 × 정적 AABB 겹침 검사 횟수 (디버깅용)</summary>
        public int StaticTestCount { get; private set; }

        /// <summary>마지막 Update 에서 실행한 AABB 겹침 검사 횟수 (동적 × 동적 + 동적 × 정적, 디버깅용)</summary>
        public int CollisionTestCount => DynamicTestCount + StaticTestCount;

        /// <summary>
        /// 생성자. 그리드가 덮을 영역을 정한다.
        /// </summary>
        /// <param name="minX">영역의 최소 x</param>
        /// <param name="minY">영역의 최소 y</param>
        /// <param name="maxX">영역의 최대 x</param>
        /// <param name="maxY">영역의 최대 y</param>
        public SpatialGrid(float minX = -10.0f, float minY = -10.0f, float maxX = 10.0f, float maxY = 10.0f)
        {
            _minRegion = new Vertex2f(minX, minY);
            _maxRegion = new Vertex2f(maxX, maxY);
            _cellSize = Vertex2f.One;
            _pairs = new List<RigidBodyPair>();
            _bodies = new List<RigidBody>();
            _statics = new List<StaticItem>();
        }

        /// <summary>
        /// 강체를 추가한다. 몸체 종류에 따라 정적층 또는 동적층에 들어간다.
        /// - 정적: 지금 한 번 셀의 정적 목록에 넣는다 (AABB 가 계산되어 있어야 한다)
        /// - 동적·키네마틱: 매 갱신 `Distribute` 가 셀에 담는다
        /// </summary>
        /// <param name="r">추가할 강체</param>
        public void Add(RigidBody r)
        {
            if (r == null) return;

            if (r.BodyType == BodyType.Static)
            {
                StaticItem item = new StaticItem { Body = r };
                _statics.Add(item);
                PlaceStatic(item);
                return;
            }

            _bodies.Add(r);
        }

        /// <summary>
        /// 보관된 강체를 제거한다. 없으면 아무것도 하지 않는다.
        /// </summary>
        /// <param name="r">제거할 강체</param>
        public void Remove(RigidBody r)
        {
            if (r == null) return;

            if (r.BodyType == BodyType.Static)
            {
                int index = FindStatic(r);
                if (index < 0) return;

                UnplaceStatic(_statics[index]);
                _statics.RemoveAt(index);
                return;
            }

            _bodies.Remove(r);
        }

        /// <summary>
        /// 정적 강체의 위치·자세가 바뀌었을 때 셀의 정적 목록에서 빼고 지금 AABB 로 다시 넣는다.
        /// - 먼저 강체의 `RefreshDerivedData` 로 AABB 를 다시 계산해 두어야 한다
        /// - 등록되지 않은 강체이면 아무것도 하지 않는다
        /// </summary>
        /// <param name="r">옮긴 정적 강체</param>
        public void UpdateStatic(RigidBody r)
        {
            int index = FindStatic(r);
            if (index < 0) return;

            StaticItem item = _statics[index];
            UnplaceStatic(item);
            PlaceStatic(item);
        }

        /// <summary>
        /// 보관된 강체를 셀에 분배한 후 광역 충돌쌍을 검출한다.
        /// - 결과는 `CollisedRigidBodyPaired` 에 담긴다
        /// ? `duration` 은 쓰이지 않는다
        /// </summary>
        /// <param name="duration">시간 간격(초)</param>
        public void Update(float duration)
        {
            EnsureGrid();
            ClearUsedCells();

            _pairs.Clear();
            DynamicTestCount = 0;
            StaticTestCount = 0;

            if (_size.x <= 0 || _size.y <= 0) return;

            // 보관된 동적·키네마틱 강체를 그리드에 나누어 담는다.
            for (int i = 0; i < _bodies.Count; i++)
            {
                Distribute(_bodies[i]);
            }

            // 그리드에 분배된 강체를 가지고 충돌쌍을 검출한다.
            QueryForCollisionPairs();
        }

        /// <summary>
        /// 셀마다 담긴 강체 수를 콘솔에 표로 찍는다. 정적 강체가 있는 셀은 `동적+정적` 으로 보인다.
        /// ! 문자열을 만들므로 디버그 전용이다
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
                    if (cell == null)
                    {
                        line += "0 ";
                    }
                    else if (cell.StaticCount > 0)
                    {
                        line += cell.DynamicCount + "+" + cell.StaticCount + " ";
                    }
                    else
                    {
                        line += cell.DynamicCount + " ";
                    }
                }
                Console.WriteLine(line);
            }
        }

        /// <summary>
        /// 셀 크기가 바뀐 경우에만 그리드 배열을 다시 만든다. (평소에는 아무것도 하지 않는다.)
        /// - 셀 배열이 새로 만들어지므로 정적 강체를 모두 다시 넣는다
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
            TotalCell = gridWidth * gridHeight;
            _cells = new GridCell[gridWidth * gridHeight];
            _usedCells = new int[gridWidth * gridHeight];
            _usedCount = 0;

            // 예전 셀은 버려졌으므로 빼지 않고 표시만 지운 뒤 모두 다시 넣는다.
            for (int i = 0; i < _statics.Count; i++)
            {
                _statics[i].Placed = false;
                PlaceStatic(_statics[i]);
            }
        }

        /// <summary>
        /// 지난 갱신에 쓴 셀의 동적 목록만 비운다. (전체 셀을 훑지 않는다. 정적 목록은 그대로 둔다.)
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
        /// 동적·키네마틱 강체의 AABB 가 걸친 셀마다 동적 목록에 강체를 담는다.
        /// - 경계가 없거나 null 인 강체는 건너뛴다
        /// </summary>
        /// <param name="body">담을 강체</param>
        private void Distribute(RigidBody body)
        {
            if (body == null) return;
            if (!body.HasBounds) return;

            // 강체가 겹쳐지는 셀의 범위를 AABB 자체로 계산한다. (원뿔처럼 중심 대칭이 아닌 경우도 정확하다.)
            // 그리드 영역 밖으로 나간 강체도 가장자리 셀로 모아 충돌 검사에서 빠지지 않게 한다.
            Aabb box = body.AABB;
            int minX, minY, maxX, maxY;
            GetCellRange(box, out minX, out minY, out maxX, out maxY);

            // 겹쳐진 셀에 모두 강체를 추가한다.
            for (int y = minY; y <= maxY; y++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    int idx = x + y * _size.x;

                    GridCell cell = GetOrCreateCell(idx);

                    // 동적 항목이 처음 들어오는 셀이면 사용 목록에 올린다.
                    if (cell.DynamicCount == 0)
                    {
                        _usedCells[_usedCount++] = idx;
                    }

                    cell.Add(body, box, minX, minY);
                }
            }
        }

        /// <summary>
        /// 동적 항목이 있는 셀만 훑으며 AABB 가 겹치는 쌍을 검출한다.
        /// - 쓴 셀만 래스터 순서(y, x)로 훑는다
        /// - 소유 셀이 아닌 셀에서는 그 쌍을 건너뛴다
        /// - 동적 × 동적 (키네마틱끼리는 건너뜀), 동적 × 정적 (키네마틱은 건너뜀) 순서로 검사한다
        /// </summary>
        private void QueryForCollisionPairs()
        {
            // 사용된 셀만 래스터 순서(y, x)로 훑는다. (정수 배열 정렬이라 할당이 없다.)
            Array.Sort(_usedCells, 0, _usedCount);

            for (int u = 0; u < _usedCount; u++)
            {
                int idx = _usedCells[u];
                GridCell cell = _cells[idx];
                int dynamicCount = cell.DynamicCount;
                int staticCount = cell.StaticCount;

                int cellX = idx % _size.x;
                int cellY = idx / _size.x;
                GridCell.Entry[] dynamics = cell.DynamicEntries;

                // 동적 × 동적 (키네마틱 포함). 항목이 2개 이상 있어야 한다.
                for (int k = 0; k < dynamicCount; k++)
                {
                    for (int l = k + 1; l < dynamicCount; l++)
                    {
                        // 키네마틱끼리는 서로 밀 일이 없다.
                        if (dynamics[k].Type == BodyType.Kinematic && dynamics[l].Type == BodyType.Kinematic) continue;

                        // 이 쌍의 소유 셀이 아니면 다른 셀에서 이미 검사했거나 검사할 것이다.
                        if (Math.Max(dynamics[k].MinX, dynamics[l].MinX) != cellX) continue;
                        if (Math.Max(dynamics[k].MinY, dynamics[l].MinY) != cellY) continue;

                        DynamicTestCount++;

                        if (Aabb.Overlaps(in dynamics[k].Box, in dynamics[l].Box))
                        {
                            _pairs.Add(new RigidBodyPair(dynamics[k].Body, dynamics[l].Body));
                        }
                    }
                }

                // 동적 × 정적. 정적 항목이 없는 셀은 건너뛴다.
                if (staticCount == 0) continue;

                GridCell.Entry[] statics = cell.StaticEntries;

                for (int k = 0; k < dynamicCount; k++)
                {
                    // 키네마틱은 정적에 막히는 것을 컨트롤러가 직접 처리한다.
                    if (dynamics[k].Type == BodyType.Kinematic) continue;

                    for (int s = 0; s < staticCount; s++)
                    {
                        if (Math.Max(dynamics[k].MinX, statics[s].MinX) != cellX) continue;
                        if (Math.Max(dynamics[k].MinY, statics[s].MinY) != cellY) continue;

                        StaticTestCount++;

                        if (Aabb.Overlaps(in dynamics[k].Box, in statics[s].Box))
                        {
                            _pairs.Add(new RigidBodyPair(dynamics[k].Body, statics[s].Body));
                        }
                    }
                }
            }
        }

        /// <summary>
        /// 정적 강체를 지금 AABB 가 걸친 셀의 정적 목록에 넣는다.
        /// - 그리드가 아직 만들어지지 않았거나(`EnsureGrid` 가 나중에 넣는다) AABB 가 없으면 아무것도 하지 않는다
        /// </summary>
        /// <param name="item">정적층 기록</param>
        private void PlaceStatic(StaticItem item)
        {
            if (item.Placed) return;
            if (_gridDirty || _cells == null) return;
            if (_size.x <= 0 || _size.y <= 0) return;
            if (!item.Body.HasBounds) return;

            Aabb box = item.Body.AABB;
            int minX, minY, maxX, maxY;
            GetCellRange(box, out minX, out minY, out maxX, out maxY);

            for (int y = minY; y <= maxY; y++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    GetOrCreateCell(x + y * _size.x).AddStatic(item.Body, box, minX, minY);
                }
            }

            item.MinX = minX;
            item.MinY = minY;
            item.MaxX = maxX;
            item.MaxY = maxY;
            item.Placed = true;
        }

        /// <summary>
        /// 정적 강체를 들어 있던 셀의 정적 목록에서 뺀다. 들어 있지 않으면 아무것도 하지 않는다.
        /// </summary>
        /// <param name="item">정적층 기록</param>
        private void UnplaceStatic(StaticItem item)
        {
            if (!item.Placed) return;

            for (int y = item.MinY; y <= item.MaxY; y++)
            {
                for (int x = item.MinX; x <= item.MaxX; x++)
                {
                    GridCell cell = _cells[x + y * _size.x];
                    if (cell != null) cell.RemoveStatic(item.Body);
                }
            }

            item.Placed = false;
        }

        /// <summary>
        /// 정적층 기록에서 강체의 위치를 찾는다. 없으면 -1
        /// </summary>
        /// <param name="body">찾을 정적 강체</param>
        private int FindStatic(RigidBody body)
        {
            for (int i = 0; i < _statics.Count; i++)
            {
                if (_statics[i].Body == body) return i;
            }

            return -1;
        }

        /// <summary>
        /// AABB 가 걸친 셀 범위(양끝 포함)를 구한다. 그리드 영역 밖이면 가장자리 셀로 모은다.
        /// </summary>
        private void GetCellRange(Aabb box, out int minX, out int minY, out int maxX, out int maxY)
        {
            minX = ClampCell((box.Min.x - _minRegion.x) / _cellSize.x, _size.x);
            minY = ClampCell((box.Min.y - _minRegion.y) / _cellSize.y, _size.y);
            maxX = ClampCell((box.Max.x - _minRegion.x) / _cellSize.x, _size.x);
            maxY = ClampCell((box.Max.y - _minRegion.y) / _cellSize.y, _size.y);
        }

        /// <summary>
        /// 셀을 가져온다. 처음 쓰는 셀이면 만든다.
        /// </summary>
        private GridCell GetOrCreateCell(int idx)
        {
            GridCell cell = _cells[idx];
            if (cell == null)
            {
                cell = new GridCell();
                _cells[idx] = cell;
            }

            return cell;
        }

        /// <summary>
        /// 셀 좌표(실수)를 [0, size-1] 범위의 셀 번호로 바꾼다. 범위 밖이면 가장자리 셀이 된다.
        /// </summary>
        /// <param name="cell">셀 좌표 (영역 최소점 기준, 셀 크기로 나눈 값)</param>
        /// <param name="size">그 축의 셀 개수</param>
        /// <returns>셀 번호</returns>
        private static int ClampCell(float cell, int size)
        {
            // float를 int로 바꿀 때 너무 큰 값이 넘치지 않도록 먼저 범위를 줄인다.
            if (!(cell > 0.0f)) return 0;
            if (cell >= size) return size - 1;
            return (int)cell;
        }
    }
}