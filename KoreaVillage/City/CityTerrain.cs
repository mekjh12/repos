using Structures;
using System;

namespace KoreaVillage
{
    /// <summary>
    /// # 도성을 둘 땅의 그림 (CityTerrain)
    /// 둘레를 `CELL` 간격으로 읽어 둔다: 높이, 성벽을 놓을 수 없는 곳(물, 논밭, 지은 것), 길
    /// 자리를 찾는 동안 같은 곳을 수십만 번 보므로, 지형에 바로 묻지 않고 여기서 본다
    /// </summary>
    internal sealed class CityTerrain
    {
        public const float CELL = 4.0f;             // 칸 하나의 크기 (m)
        private const float KEEP = 16.0f;           // 캐릭터의 둘레로 성벽을 놓지 않는 거리 (m)

        private readonly IVillageGround _ground;                    // 땅
        private readonly Func<double, double, string> _blockQuery;  // 성벽을 놓을 수 없는 까닭. 없으면 null
        private readonly double _originX, _originY;                 // 첫 칸의 자리 (월드)
        private readonly int _side;                                 // 한 변의 칸 수
        private readonly float[] _heights;                          // 높이 (NaN = 지형이 없음)
        private readonly bool[] _isBlocked;                         // 성벽을 놓을 수 없는가
        private readonly bool[] _isWay;                             // 길 위인가
        private int _row;                                           // 다음에 읽을 줄

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="reach">읽는 범위의 한 변의 절반 (m)</param>
        public CityTerrain(IVillageGround ground, Func<double, double, string> blockQuery, double centerX, double centerY, float reach)
        {
            _ground = ground;
            _blockQuery = blockQuery;
            _side = (int)(reach * 2.0f / CELL) + 1;
            _originX = centerX - reach;
            _originY = centerY - reach;
            _heights = new float[_side * _side];
            _isBlocked = new bool[_side * _side];
            _isWay = new bool[_side * _side];
        }

        /// <summary>한 줄을 읽는다. 다 읽었으면 true.</summary>
        public bool ReadRow()
        {
            if (_row >= _side) return true;

            double y = _originY + _row * (double)CELL;
            for (int i = 0; i < _side; i++)
            {
                double x = _originX + i * (double)CELL;
                int index = _row * _side + i;
                _heights[index] = _ground.SampleHeight((float)x, (float)y) ?? float.NaN;
                _isBlocked[index] = _blockQuery(x, y) != null;
                _isWay[index] = _ground.GetWayDistance(x, y) < 0.0f;
            }
            return ++_row >= _side;
        }

        /// <summary>이미 지은 것과 캐릭터의 둘레를 막는다. 다 읽은 뒤에 부른다.</summary>
        public void BlockStructures(StructureStore store, double playerX, double playerY)
        {
            const float GAP = 3.0f;     // 지은 것의 둘레로 막는 폭 (m)
            foreach (StructureZone zone in store.Zones)
            {
                double zoneX = zone.ZoneX * (double)store.ZoneSize, zoneY = zone.ZoneY * (double)store.ZoneSize;
                foreach (Building building in zone.Buildings) Block(zoneX + building.LocalX, zoneY + building.LocalY, building.Blueprint.Radius + GAP);
                foreach (Piece piece in zone.Pieces) if (!piece.Kind.IsRock) Block(zoneX + piece.LocalX, zoneY + piece.LocalY, piece.Kind.Radius + GAP);
            }
            Block(playerX, playerY, KEEP);
        }

        /// <summary>높이. 지형이 없으면 NaN</summary>
        public float GetHeight(double x, double y)
        {
            double u = (x - _originX) / CELL, v = (y - _originY) / CELL;
            int i = (int)Math.Floor(u), j = (int)Math.Floor(v);
            if (i < 0 || j < 0 || i >= _side - 1 || j >= _side - 1) return float.NaN;
            float s = (float)(u - i), t = (float)(v - j);
            int index = j * _side + i;
            return (_heights[index] * (1.0f - s) + _heights[index + 1] * s) * (1.0f - t) + (_heights[index + _side] * (1.0f - s) + _heights[index + _side + 1] * s) * t;
        }

        /// <summary>성벽을 놓을 수 없는 곳인가. 지형이 없는 곳도 그렇다</summary>
        public bool IsBlocked(double x, double y)
        {
            int index = GetIndex(x, y);
            return index < 0 || _isBlocked[index] || float.IsNaN(_heights[index]);
        }

        /// <summary>길 위인가</summary>
        public bool IsWay(double x, double y)
        {
            int index = GetIndex(x, y);
            return index >= 0 && _isWay[index];
        }

        /// <summary>집을 지을 만한 곳인가: 비어 있고 비탈이 완만하다</summary>
        public bool IsBuildable(double x, double y)
        {
            const float REACH = 8.0f;           // 비탈을 재는 거리 (m)
            const float MAX_SLOPE = 0.22f;      // 가장 가파른 비탈. 집터 하나의 높이 차이가 5 m 안이어야 한다
            if (IsBlocked(x, y) || IsWay(x, y)) return false;
            float dx = GetHeight(x + REACH, y) - GetHeight(x - REACH, y), dy = GetHeight(x, y + REACH) - GetHeight(x, y - REACH);
            return dx * dx + dy * dy < MAX_SLOPE * MAX_SLOPE * 4.0f * REACH * REACH;       // NaN 이면 거짓이다
        }

        private void Block(double x, double y, float radius)
        {
            int i0 = Math.Max(0, (int)Math.Ceiling((x - radius - _originX) / CELL)), i1 = Math.Min(_side - 1, (int)Math.Floor((x + radius - _originX) / CELL));
            int j0 = Math.Max(0, (int)Math.Ceiling((y - radius - _originY) / CELL)), j1 = Math.Min(_side - 1, (int)Math.Floor((y + radius - _originY) / CELL));
            for (int j = j0; j <= j1; j++)
                for (int i = i0; i <= i1; i++)
                {
                    double dx = _originX + i * (double)CELL - x, dy = _originY + j * (double)CELL - y;
                    if (dx * dx + dy * dy <= radius * radius) _isBlocked[j * _side + i] = true;
                }
        }

        private int GetIndex(double x, double y)
        {
            int i = (int)Math.Round((x - _originX) / CELL), j = (int)Math.Round((y - _originY) / CELL);
            return i < 0 || j < 0 || i >= _side || j >= _side ? -1 : j * _side + i;
        }
    }
}
