using System;
using System.Collections.Generic;

namespace Terrain.Structures
{
    /// <summary>
    /// # 구조물 저장소 (StructureStore)
    /// 지형 위에 놓은 조각을 존(256 m) -> 셀(4 m) -> 조각으로 보관한다
    ///
    /// ## 놓는 규칙 (`TryPlace`)
    /// 1. 중앙과 네 모퉁이, 다섯 곳의 지형 높이를 읽는다. 한 곳이라도 없으면 놓지 않는다
    /// 2. 윗면 = 가장 높은 값 + `SURFACE_CLEARANCE`
    /// 3. 기초 바닥 = 가장 낮은 값 - `FOUNDATION_DEPTH` (판의 아랫면보다 높으면 판의 아랫면)
    /// 4. 중심이 들어 있는 존에 조각을 넣고, 걸친 셀마다 참조를 적는다
    ///
    /// ## 캐릭터 질의
    /// | 이름 | 답 |
    /// |---|---|
    /// | `GetSupportHeight` | 이 자리에서 디딜 수 있는 가장 높은 윗면 |
    /// | `ResolveCircle` | 올라설 수 없는 옆면에 막혔을 때 밀려난 자리 |
    ///
    /// - 윗면이 `발 높이 + 턱 높이` 이하이면 바닥이고, 그보다 높으면 벽이다. 조각 종류로 나누지 않는다
    ///
    /// ---
    /// > 지형 데이터는 바꾸지 않는다
    /// > 조각이 없는 존은 만들지 않는다
    /// ! 높이 함수는 정밀한 존 높이여야 한다 (`TerrainStreamingManager2.SampleZoneHeight`). `SampleHeight` 는 존이 없으면 32 m 간격 높이를 돌려준다
    /// ! 다섯 곳만 보므로 2 m 보다 큰 조각은 사이의 굴곡을 놓칠 수 있다
    /// TODO: 겹쳐 놓기 막기, 지우기, 파일 저장, 던진 물체 충돌
    /// </summary>
    public sealed class StructureStore
    {
        public const float SURFACE_CLEARANCE = 0.05f;    // 가장 높은 땅에서 윗면까지의 여유 (m)
        public const float FOUNDATION_DEPTH = 0.1f;      // 기초가 가장 낮은 땅보다 더 내려가는 깊이 (m)
        private const int RESOLVE_ITERATIONS = 3;        // 여러 조각에 동시에 닿을 때 밀어내기를 되풀이하는 최대 횟수

        private readonly int _zoneSize;                                 // 존 한 변 (m)
        private readonly float _cellSize;                               // 셀 한 변 (m)
        private readonly Func<float, float, float?> _heightQuery;       // 월드 (x, y) 의 지형 높이 (없으면 null)
        private readonly Dictionary<(int, int), StructureZone> _zones
            = new Dictionary<(int, int), StructureZone>();              // 조각이나 참조가 있는 존만 들어 있다

        /// <summary>놓인 조각 수</summary>
        public int Count { get; private set; }

        /// <summary>존 한 변의 길이 (m)</summary>
        public int ZoneSize => _zoneSize;

        /// <summary>조각이나 참조가 있는 존</summary>
        public Dictionary<(int, int), StructureZone>.ValueCollection Zones => _zones.Values;

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="zoneSize">존 한 변의 길이 (m)</param>
        /// <param name="heightQuery">월드 (x, y) 의 지형 높이. 없으면 null 을 돌려준다</param>
        public StructureStore(int zoneSize, Func<float, float, float?> heightQuery)
        {
            if (zoneSize <= 0) throw new ArgumentOutOfRangeException(nameof(zoneSize));
            if (heightQuery == null) throw new ArgumentNullException(nameof(heightQuery));

            _zoneSize = zoneSize;
            _cellSize = zoneSize / (float)StructureZone.CELLS_PER_SIDE;
            _heightQuery = heightQuery;
        }

        /// <summary>
        /// 조각을 수평으로 놓는다.
        /// </summary>
        /// <param name="kind">종류</param>
        /// <param name="worldX">중심 X (월드)</param>
        /// <param name="worldY">중심 Y (월드)</param>
        /// <param name="yaw">수직축 회전 (라디안)</param>
        /// <param name="piece">놓은 조각. 놓지 못했으면 null</param>
        /// <returns>놓았으면 true. 다섯 곳 중 지형 높이가 없는 곳이 있으면 false</returns>
        public bool TryPlace(StructureKind kind, float worldX, float worldY, float yaw, out StructurePiece piece)
        {
            if (kind == null) throw new ArgumentNullException(nameof(kind));

            piece = null;

            float cos = (float)Math.Cos(yaw);
            float sin = (float)Math.Sin(yaw);
            float halfWidth = kind.Width * 0.5f;
            float halfDepth = kind.Depth * 0.5f;

            float lowest = float.MaxValue;
            float highest = float.MinValue;
            if (!Probe(worldX, worldY, ref lowest, ref highest)) return false;

            for (int i = 0; i < 4; i++)
            {
                float x = (i & 1) == 0 ? -halfWidth : halfWidth;
                float y = (i & 2) == 0 ? -halfDepth : halfDepth;
                if (!Probe(worldX + x * cos - y * sin, worldY + x * sin + y * cos, ref lowest, ref highest)) return false;
            }

            float topZ = highest + SURFACE_CLEARANCE;
            float bottomZ = Math.Min(lowest - FOUNDATION_DEPTH, topZ - kind.Thickness);

            int zoneX = (int)Math.Floor(worldX / _zoneSize);
            int zoneY = (int)Math.Floor(worldY / _zoneSize);
            piece = new StructurePiece(kind, zoneX, zoneY,
                worldX - zoneX * _zoneSize, worldY - zoneY * _zoneSize, topZ, bottomZ, yaw);

            GetOrCreateZone(zoneX, zoneY).AddPiece(piece);

            // 회전한 사각형을 감싸는 축 정렬 범위로 걸친 셀을 정한다
            float extentX = Math.Abs(halfWidth * cos) + Math.Abs(halfDepth * sin);
            float extentY = Math.Abs(halfWidth * sin) + Math.Abs(halfDepth * cos);
            AddToCells(piece, worldX - extentX, worldY - extentY, worldX + extentX, worldY + extentY);

            Count++;
            return true;
        }

        /// <summary>
        /// 월드 위치가 들어 있는 셀의 조각 목록. 없으면 null.
        /// - 셀에 걸친 조각이라 위치가 조각 안이라는 뜻은 아니다
        /// </summary>
        /// <param name="worldX">월드 X</param>
        /// <param name="worldY">월드 Y</param>
        public IReadOnlyList<StructurePiece> GetCellAt(float worldX, float worldY)
        {
            return GetCell((int)Math.Floor(worldX / _cellSize), (int)Math.Floor(worldY / _cellSize));
        }

        /// <summary>
        /// 이 자리에서 디딜 수 있는 가장 높은 윗면. 없으면 null.
        /// </summary>
        /// <param name="worldX">월드 X</param>
        /// <param name="worldY">월드 Y</param>
        /// <param name="maxTopZ">디딜 수 있는 가장 높은 높이 (발 높이 + 턱 높이). 이보다 높은 윗면은 건너뛴다</param>
        public float? GetSupportHeight(float worldX, float worldY, float maxTopZ)
        {
            IReadOnlyList<StructurePiece> pieces = GetCellAt(worldX, worldY);
            if (pieces == null) return null;

            float? best = null;
            for (int i = 0; i < pieces.Count; i++)
            {
                StructurePiece piece = pieces[i];
                if (piece.TopZ > maxTopZ) continue;
                if (best.HasValue && piece.TopZ <= best.Value) continue;

                ToPieceSpace(piece, worldX, worldY, out float x, out float y);
                if (Math.Abs(x) > piece.Kind.Width * 0.5f || Math.Abs(y) > piece.Kind.Depth * 0.5f) continue;

                best = piece.TopZ;
            }
            return best;
        }

        /// <summary>
        /// 세운 원기둥(캐릭터)을 올라설 수 없는 조각 밖으로 민다. 부딪혔으면 true 이고 (resolvedX, resolvedY) 가 밀려난 자리이다.
        /// - 부딪히지 않았으면 false 이고 위치는 입력 그대로이다
        /// </summary>
        /// <param name="worldX">중심 X (월드)</param>
        /// <param name="worldY">중심 Y (월드)</param>
        /// <param name="footZ">발 높이 (월드)</param>
        /// <param name="height">키 (m)</param>
        /// <param name="radius">반지름 (m)</param>
        /// <param name="stepHeight">턱 높이 (m). 윗면이 `footZ + stepHeight` 이하인 조각은 막지 않는다</param>
        /// <param name="resolvedX">밀려난 뒤 X</param>
        /// <param name="resolvedY">밀려난 뒤 Y</param>
        public bool ResolveCircle(float worldX, float worldY, float footZ, float height, float radius, float stepHeight,
            out float resolvedX, out float resolvedY)
        {
            resolvedX = worldX;
            resolvedY = worldY;
            bool hit = false;

            for (int iter = 0; iter < RESOLVE_ITERATIONS; iter++)
            {
                if (!PushOutOnce(ref resolvedX, ref resolvedY, footZ, height, radius, stepHeight)) break;
                hit = true;
            }
            return hit;
        }

        /// <summary>원에 걸친 셀의 조각마다 한 번씩 밀어낸다. 하나라도 밀었으면 true.</summary>
        private bool PushOutOnce(ref float worldX, ref float worldY, float footZ, float height, float radius, float stepHeight)
        {
            int cellMinX = (int)Math.Floor((worldX - radius) / _cellSize);
            int cellMinY = (int)Math.Floor((worldY - radius) / _cellSize);
            int cellMaxX = (int)Math.Floor((worldX + radius) / _cellSize);
            int cellMaxY = (int)Math.Floor((worldY + radius) / _cellSize);
            bool moved = false;

            for (int cy = cellMinY; cy <= cellMaxY; cy++)
            {
                for (int cx = cellMinX; cx <= cellMaxX; cx++)
                {
                    IReadOnlyList<StructurePiece> pieces = GetCell(cx, cy);
                    if (pieces == null) continue;

                    // 같은 조각이 여러 셀에 있어도 한 번 밀려나면 더 겹치지 않으므로 중복을 거르지 않는다
                    for (int i = 0; i < pieces.Count; i++)
                    {
                        StructurePiece piece = pieces[i];
                        if (piece.TopZ <= footZ + stepHeight) continue;   // 올라설 수 있다
                        if (piece.BottomZ >= footZ + height) continue;    // 머리 위에 있다

                        if (PushOutOfPiece(piece, radius, ref worldX, ref worldY)) moved = true;
                    }
                }
            }
            return moved;
        }

        /// <summary>원을 조각의 사각형 밖으로 민다. 겹치지 않으면 false.</summary>
        private bool PushOutOfPiece(StructurePiece piece, float radius, ref float worldX, ref float worldY)
        {
            const float EPSILON = 1.0e-3f;    // 이만큼 이하로 겹친 것은 닿기만 한 것으로 본다 (m)

            ToPieceSpace(piece, worldX, worldY, out float x, out float y);
            float halfX = piece.Kind.Width * 0.5f;
            float halfY = piece.Kind.Depth * 0.5f;

            float pushX, pushY;
            if (Math.Abs(x) < halfX && Math.Abs(y) < halfY)
            {
                // 중심이 안에 있으면 가장 가까운 변으로 나간다
                float outX = halfX - Math.Abs(x);
                float outY = halfY - Math.Abs(y);
                pushX = outX <= outY ? (x < 0.0f ? -1.0f : 1.0f) * (outX + radius) : 0.0f;
                pushY = outX <= outY ? 0.0f : (y < 0.0f ? -1.0f : 1.0f) * (outY + radius);
            }
            else
            {
                float dx = x - Math.Max(-halfX, Math.Min(halfX, x));
                float dy = y - Math.Max(-halfY, Math.Min(halfY, y));
                float distance = (float)Math.Sqrt(dx * dx + dy * dy);
                if (distance >= radius - EPSILON) return false;

                if (distance < EPSILON)
                {
                    // 변 위에 정확히 있으면 방향을 구할 수 없으므로 그 변의 바깥쪽으로 민다
                    bool onX = halfX - Math.Abs(x) <= halfY - Math.Abs(y);
                    dx = onX ? (x < 0.0f ? -1.0f : 1.0f) : 0.0f;
                    dy = onX ? 0.0f : (y < 0.0f ? -1.0f : 1.0f);
                }
                else
                {
                    dx /= distance;
                    dy /= distance;
                }
                pushX = dx * (radius - distance);
                pushY = dy * (radius - distance);
            }

            float cos = (float)Math.Cos(piece.Yaw);
            float sin = (float)Math.Sin(piece.Yaw);
            worldX += pushX * cos - pushY * sin;
            worldY += pushX * sin + pushY * cos;
            return true;
        }

        /// <summary>월드 위치를 조각의 중심과 방향 기준 좌표로 바꾼다.</summary>
        private void ToPieceSpace(StructurePiece piece, float worldX, float worldY, out float x, out float y)
        {
            float dx = worldX - piece.ZoneX * _zoneSize - piece.LocalX;
            float dy = worldY - piece.ZoneY * _zoneSize - piece.LocalY;
            float cos = (float)Math.Cos(piece.Yaw);
            float sin = (float)Math.Sin(piece.Yaw);

            x = dx * cos + dy * sin;
            y = -dx * sin + dy * cos;
        }

        /// <summary>월드 전체 셀 번호로 조각 목록을 가져온다. 없으면 null.</summary>
        private IReadOnlyList<StructurePiece> GetCell(int worldCellX, int worldCellY)
        {
            SplitCell(worldCellX, out int zoneX, out int cellX);
            SplitCell(worldCellY, out int zoneY, out int cellY);

            return _zones.TryGetValue((zoneX, zoneY), out StructureZone zone) ? zone.GetCell(cellX, cellY) : null;
        }

        /// <summary>한 곳의 높이를 읽어 최솟값과 최댓값에 반영한다. 높이가 없으면 false.</summary>
        private bool Probe(float worldX, float worldY, ref float lowest, ref float highest)
        {
            float? height = _heightQuery(worldX, worldY);
            if (!height.HasValue) return false;

            lowest = Math.Min(lowest, height.Value);
            highest = Math.Max(highest, height.Value);
            return true;
        }

        /// <summary>월드 범위에 걸친 모든 셀에 조각의 참조를 적는다. 존 경계를 넘으면 이웃 존의 셀에도 적는다.</summary>
        private void AddToCells(StructurePiece piece, float minX, float minY, float maxX, float maxY)
        {
            int cellMinX = (int)Math.Floor(minX / _cellSize);
            int cellMinY = (int)Math.Floor(minY / _cellSize);
            int cellMaxX = (int)Math.Floor(maxX / _cellSize);
            int cellMaxY = (int)Math.Floor(maxY / _cellSize);

            for (int y = cellMinY; y <= cellMaxY; y++)
            {
                SplitCell(y, out int zoneY, out int localY);

                for (int x = cellMinX; x <= cellMaxX; x++)
                {
                    SplitCell(x, out int zoneX, out int localX);
                    GetOrCreateZone(zoneX, zoneY).AddToCell(localX, localY, piece);
                }
            }
        }

        /// <summary>존을 가져온다. 없으면 만든다.</summary>
        private StructureZone GetOrCreateZone(int zoneX, int zoneY)
        {
            if (!_zones.TryGetValue((zoneX, zoneY), out StructureZone zone))
            {
                zone = new StructureZone(zoneX, zoneY);
                _zones.Add((zoneX, zoneY), zone);
            }
            return zone;
        }

        /// <summary>월드 전체 셀 번호를 존 번호와 존 안의 셀 번호(0 ~ 63)로 나눈다. 음수도 맞게 나눈다.</summary>
        private static void SplitCell(int worldCell, out int zone, out int cell)
        {
            const int SIDE = StructureZone.CELLS_PER_SIDE;

            cell = worldCell % SIDE;
            if (cell < 0) cell += SIDE;
            zone = (worldCell - cell) / SIDE;
        }
    }
}