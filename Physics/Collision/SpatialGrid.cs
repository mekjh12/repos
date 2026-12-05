using OpenGL;
using System;
using System.Collections.Generic;
using ZetaExt;

namespace Physics.Collision
{
    /// <summary>
    /// 충돌 검사를 위한 강체들을 관리하는 공간 분할 그리드 시스템
    /// </summary>
    public class SpatialGrid
    {
        List<RigidBody> _bodies;          // 관리할 강체 목록
        GridCell[] _cells;                // 공간을 분할한 그리드 셀 배열
        List<RigidBodyPair> _pairs;       // 충돌 가능성이 있는 강체 쌍 목록

        Vertex2f _minRegion;              // 그리드 영역의 최소 좌표
        Vertex2f _maxRegion;              // 그리드 영역의 최대 좌표
        Vertex2f _cellSize;               // 각 셀의 크기
        Vertex2i _size;                   // 그리드의 가로/세로 셀 개수

        // 디버깅용 카운터들
        uint _collisionTests;             // 실행된 충돌 테스트 횟수
        uint _totalCells;                 // 전체 셀 개수
        uint _hashChecks;                 // 해시 체크 횟수
        Dictionary<string, bool> _checked; // 이미 검사한 강체 쌍 기록

        /// <summary>
        /// 셀의 크기
        /// </summary>
        public Vertex2f CellSize
        {
            get => _cellSize;
            set => _cellSize = value;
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
            // 그리드를 설정한다.
            Vertex2f region = _maxRegion - _minRegion;
            int gridWidth = (int)(region.x / _cellSize.x);
            int gridHeight = (int)(region.y / _cellSize.y);
            _size = new Vertex2i(gridWidth, gridHeight);
            _totalCells = (uint)(gridWidth * gridHeight);
            _cells = new GridCell[gridWidth * gridHeight];

            // 보관된 강체를 그리드에 나누어 담는다.
            for (int i = 0; i < _bodies.Count; i++)
            {
                RigidBody body = _bodies[i];
                if (body == null) continue;
                if (body.AABB == null) continue;

                float px = body.Position.x;
                float py = body.Position.y;

                // 강체의 중심이 그리드의 범위를 벗어나면 무시한다.
                if (px < _minRegion.x || px > _maxRegion.x || py < _minRegion.y || py > _maxRegion.y) continue;

                // 강체가 겹쳐지는 셀의 범위를 중심 기준으로 계산한다.
                float hx = body.AABB.Size.x * 0.5f;
                float hy = body.AABB.Size.y * 0.5f;

                Vertex2i idxMin = new Vertex2i(
                    Math.Max(0, (int)((px - hx - _minRegion.x) / _cellSize.x)),
                    Math.Max(0, (int)((py - hy - _minRegion.y) / _cellSize.y)));
                Vertex2i idxMax = new Vertex2i(
                    Math.Min(gridWidth - 1, (int)((px + hx - _minRegion.x) / _cellSize.x)),
                    Math.Min(gridHeight - 1, (int)((py + hy - _minRegion.y) / _cellSize.y)));

                // 겹쳐진 셀에 모두 강체를 추가한다.
                for (int y = idxMin.y; y <= idxMax.y; y++)
                {
                    for (int x = idxMin.x; x <= idxMax.x; x++)
                    {
                        int idx = x + y * gridWidth;

                        if (_cells[idx] == null)
                        {
                            _cells[idx] = new GridCell();
                        }

                        _cells[idx].Add(body);
                    }
                }
            }

            // 그리드에 분배된 강체를 가지고 충돌쌍을 검출한다.
            QueryForCollisionPairs();
        }

        /// <summary>
        /// 같은 셀에 있는 강체 중 AABB가 겹치는 쌍을 검출한다.
        /// </summary>
        private void QueryForCollisionPairs()
        {
            _checked = new Dictionary<string, bool>();
            _pairs.Clear();

            _collisionTests = 0;
            _hashChecks = 0;

            for (int i = 0; i < _size.y; i++)
            {
                for (int j = 0; j < _size.x; j++)
                {
                    GridCell cell = _cells[i * _size.x + j];
                    if (cell == null) continue;

                    // 셀 안에 강체가 2개 이상 있어야 충돌이 가능하다.
                    if (cell.Count < 2) continue;

                    for (int k = 0; k < cell.Count; k++)
                    {
                        RigidBody rigidA = cell[k];
                        for (int l = k + 1; l < cell.Count; l++)
                        {
                            RigidBody rigidB = cell[l];

                            string hashA = rigidA.Guid + ":" + rigidB.Guid;
                            string hashB = rigidB.Guid + ":" + rigidA.Guid;
                            _hashChecks += 2;

                            if (!_checked.ContainsKey(hashA) && !_checked.ContainsKey(hashB))
                            {
                                _checked.Add(hashA, true);
                                _checked.Add(hashB, true);

                                _collisionTests++;

                                if (rigidA.AABB.CollisionTest(rigidB.AABB))
                                {
                                    _pairs.Add(new RigidBodyPair(rigidA, rigidB));
                                }
                            }
                        }
                    }
                }
            }
        }

        /// <summary>
        /// 디버깅을 위한 맵 그리기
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
    }
}