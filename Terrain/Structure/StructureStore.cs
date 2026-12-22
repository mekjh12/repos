using System;
using System.Collections.Generic;

namespace Terrain.Structures
{
    /// <summary>
    /// # 구조물 저장소 (StructureStore)
    /// 지형 위에 놓은 조각을 존(256 m) -> 셀(4 m) -> 조각으로 보관한다
    ///
    /// ## 놓는 규칙
    /// `TryCreate` 가 놓일 자리를 계산하고 (미리보기에도 쓴다), `Add` 가 저장한다
    /// 1. 중앙과 네 모퉁이, 다섯 곳의 지형 높이를 읽는다. 한 곳이라도 없으면 놓지 않는다
    /// 2. 땅에 놓을 때의 윗면 = 가장 높은 값 + 종류의 `Rise`
    /// 3. 자리가 겹치는 기존 조각이 있으면 그 위에 놓는다 (아래 표). 바닥끼리는 맞닿기만 해도 겹친 것으로 본다
    /// 4. 기초가 있으면 가장 낮은 땅 - `FOUNDATION_DEPTH` 까지 내려간다
    ///
    /// | 놓는 것 | 겹친 것 | 윗면 | 살피는 높이 |
    /// |---|---|---|---|
    /// | 기단 | 땅에 닿은 기단 | 그 기단과 같은 높이 (이어 붙이기) | 기준 + `ON_FLOOR_REACH` |
    /// | 기단 | 위층 기단 | 그 기단과 같은 높이 | 기준 + `UPPER_REACH` |
    /// | 기단 | 기둥, 벽 | 그 윗면 + 두께 (위층) | 기준 + `UPPER_REACH` |
    /// | 마루 | 기단 | 기단 윗면 + 마루 높이 | 기준 + `ON_FLOOR_REACH` |
    /// | 마루 | 마루 | 같은 높이 | 기준 + `ON_FLOOR_REACH` |
    /// | 벽, 기둥 | 기단 | 기단 윗면 + 벽 높이 | 기준 + `ON_FLOOR_REACH` |
    /// | 벽, 기둥 | 벽 | 벽 윗면 + 벽 높이 | 기준 + `WALL_ON_WALL_REACH` |
    /// | 지붕 | 기둥, 벽 | 가장 높은 것의 윗면 + 지붕 높이 | 기준 + `ROOF_REACH` |
    ///
    /// - 벽과 기둥은 마루를 못 본 체한다. 마루를 먼저 깔아도 기둥 높이가 달라지지 않게 하려는 것이다
    /// - 지붕은 받치는 것이 없으면 놓을 수 없다
    /// - 기준은 놓는 사람의 발과 그 자리 땅 중 높은 쪽이다. 살피는 높이보다 높은 조각은 없는 것으로 본다
    /// - 옆 기단에 이을 때는 비탈에 조금 묻히더라도 높이를 맞춘다. 가장 높은 땅이 옆 기단의 윗면까지 올라오면 땅을 따른다
    /// - 땅에 닿은 기단이 여러 높이로 겹치면(쌓아 둔 곳의 옆) 기준에 가장 가까운 높이에 잇는다
    /// - 쌓기(`isStacking`)이면 바닥에 잇지 않고 겹친 바닥 가운데 가장 높은 것 위에 두께만큼 올린다. 맞닿기만 한 바닥에는 쌓지 않는다
    /// - 기단은 땅에 깔 수도, 위층으로 얹을 수도 있으면 겨눈 높이(기준 + `aimHeight`)에 가까운 쪽을 쓴다
    /// > 옆 조각에 자리와 방향을 맞추는 일은 `StructureSnapper` 가 한다
    ///
    /// ## 캐릭터 질의
    /// | 이름 | 답 |
    /// |---|---|
    /// | `GetSupportHeight` | 이 자리에서 디딜 수 있는 가장 높은 윗면 |
    /// | `ResolveCircle` | 올라설 수 없는 옆면에 막혔을 때 밀려난 자리 |
    ///
    /// - 윗면이 `발 높이 + 턱 높이` 이하이면 바닥이고, 그보다 높으면 벽이다. 조각 종류로 나누지 않는다
    /// - 문은 뚫린 곳(`OpeningWidth`)으로 지나갈 수 있다. 지붕은 막지도 받치지도 않는다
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
        public const float FOUNDATION_DEPTH = 0.1f;      // 기초가 가장 낮은 땅보다 더 내려가는 깊이 (m)
        private const float UPPER_REACH = 2.9f;          // 천장을 얹을 때 살피는 높이: 벽 한 층과 그 위의 천장까지 (m)
        private const float ON_FLOOR_REACH = 2.0f;       // 바닥 위에 세우거나 바닥에 이을 때 살피는 높이. 천장보다 낮아야 한다 (m)
        private const float ROOF_REACH = 3.5f;           // 지붕을 얹을 때 기둥과 벽을 살피는 높이 (m)
        private const float WALL_ON_WALL_REACH = 0.4f;   // 벽을 놓을 때 벽을 살피는 높이. 발밑의 벽 위에만 쌓는다 (m)
        private const float SAME_LEVEL_RANGE = 1.0f;     // 이 안의 높이 차이는 같은 층으로 본다 (m)
        private const float MIN_OVERLAP = 0.01f;         // 이보다 많이 겹쳐야 겹친 것으로 본다. 맞닿기만 한 것은 뺀다 (m)
        private const float FLOOR_JOIN_GAP = 0.02f;      // 바닥끼리는 이만큼 떨어져 있어도 이어진 것으로 본다 (m)
        private const float JOIN_CLEARANCE = 0.03f;      // 옆 기단에 맞출 때 가장 높은 땅보다 이만큼은 높아야 한다 (m)
        private const float EDGE_RANGE = 0.05f;          // 벽과 기둥의 중심이 기단의 변에서 이만큼 벗어나도 기단 위로 본다 (m)
        private const int RESOLVE_ITERATIONS = 3;        // 여러 조각에 동시에 닿을 때 밀어내기를 되풀이하는 최대 횟수

        private readonly int _zoneSize;                                 // 존 한 변 (m)
        private readonly float _cellSize;                               // 셀 한 변 (m)
        private readonly Func<float, float, float?> _heightQuery;       // 월드 (x, y) 의 지형 높이 (없으면 null)
        private readonly Dictionary<(int, int), StructureZone> _zones
            = new Dictionary<(int, int), StructureZone>();              // 조각이나 참조가 있는 존만 들어 있다
        private readonly List<StructurePiece> _near = new List<StructurePiece>(32);   // 놓을 자리 둘레의 조각 (재사용)
        private readonly List<float> _upperTops = new List<float>(16);  // 바닥을 얹을 수 있는 위층 높이 (재사용)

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
        /// 놓일 조각을 계산한다. 저장하지는 않는다 (미리보기, 또는 `Add` 로 저장).
        /// </summary>
        /// <param name="kind">종류</param>
        /// <param name="worldX">중심 X (월드)</param>
        /// <param name="worldY">중심 Y (월드)</param>
        /// <param name="yaw">수직축 회전 (라디안)</param>
        /// <param name="footZ">놓는 사람의 발 높이. 어느 층에 놓을지 정하는 데 쓴다</param>
        /// <param name="aimHeight">겨눈 높이 (발 기준, m). 바닥을 지금 층에 깔지 천장으로 얹을지 정한다. 0 이면 지금 층</param>
        /// <param name="isStacking">겹친 바닥과 같은 높이로 잇지 않고 그 위에 쌓는가 (바닥에만 쓴다)</param>
        /// <param name="piece">놓일 조각. 놓을 수 없으면 null</param>
        /// <returns>놓을 수 있으면 true. 다섯 곳 중 지형 높이가 없는 곳이 있거나, 지붕을 받칠 것이 없으면 false</returns>
        public bool TryCreate(StructureKind kind, double worldX, double worldY, float yaw, float footZ, float aimHeight, bool isStacking,
            out StructurePiece piece)
        {
            if (kind == null) throw new ArgumentNullException(nameof(kind));

            piece = null;
            if (!ProbeGround(kind, worldX, worldY, yaw, out float lowest, out float highest)) return false;

            float topZ = highest + kind.Rise;
            bool isGrounded = true;
            float referenceZ = Math.Max(footZ, highest);

            GetExtent(kind, yaw, out float extentX, out float extentY);
            CollectNear(worldX, worldY, extentX + FLOOR_JOIN_GAP, extentY + FLOOR_JOIN_GAP, _near);
            switch (kind.Shape)
            {
                case StructureShape.Floor:
                    LayFloor(kind, worldX, worldY, yaw, referenceZ, referenceZ + aimHeight, isStacking, ref topZ, ref isGrounded);
                    break;
                case StructureShape.Deck:
                    LayDeck(kind, worldX, worldY, yaw, referenceZ, isStacking, ref topZ, ref isGrounded);
                    break;
                case StructureShape.Roof:
                    if (!TryRaiseRoof(kind, worldX, worldY, yaw, referenceZ, out topZ)) return false;
                    isGrounded = false;
                    break;
                default:
                    StandWall(kind, worldX, worldY, yaw, referenceZ, ref topZ, ref isGrounded);
                    break;
            }

            float bottomZ = topZ - kind.Thickness;
            if (isGrounded) bottomZ = Math.Min(bottomZ, lowest - FOUNDATION_DEPTH);

            int zoneX = (int)Math.Floor(worldX / _zoneSize);
            int zoneY = (int)Math.Floor(worldY / _zoneSize);
            piece = new StructurePiece(kind, zoneX, zoneY,
                (float)(worldX - zoneX * (double)_zoneSize), (float)(worldY - zoneY * (double)_zoneSize), topZ, bottomZ, yaw, isGrounded);
            return true;
        }

        /// <summary>
        /// `TryCreate` 로 만든 조각을 저장한다. 중심이 들어 있는 존에 넣고, 걸친 셀마다 참조를 적는다.
        /// </summary>
        /// <param name="piece">저장할 조각</param>
        public void Add(StructurePiece piece)
        {
            if (piece == null) throw new ArgumentNullException(nameof(piece));

            GetOrCreateZone(piece.ZoneX, piece.ZoneY).AddPiece(piece);

            float worldX = piece.ZoneX * _zoneSize + piece.LocalX;
            float worldY = piece.ZoneY * _zoneSize + piece.LocalY;
            GetExtent(piece.Kind, piece.Yaw, out float extentX, out float extentY);
            AddToCells(piece, worldX - extentX, worldY - extentY, worldX + extentX, worldY + extentY);

            Count++;
        }

        /// <summary>
        /// 월드 사각형에 걸친 셀의 조각을 모은다. 같은 조각은 한 번만 넣는다.
        /// - 셀 단위로 모으므로 사각형에서 조금 벗어난 조각도 들어온다
        /// </summary>
        /// <param name="worldX">중심 X (월드)</param>
        /// <param name="worldY">중심 Y (월드)</param>
        /// <param name="extentX">가로 절반 크기 (m)</param>
        /// <param name="extentY">세로 절반 크기 (m)</param>
        /// <param name="output">채울 목록 (먼저 비운다)</param>
        public void CollectNear(double worldX, double worldY, float extentX, float extentY, List<StructurePiece> output)
        {
            output.Clear();

            int cellMinX = (int)Math.Floor((worldX - extentX) / _cellSize);
            int cellMinY = (int)Math.Floor((worldY - extentY) / _cellSize);
            int cellMaxX = (int)Math.Floor((worldX + extentX) / _cellSize);
            int cellMaxY = (int)Math.Floor((worldY + extentY) / _cellSize);

            for (int cy = cellMinY; cy <= cellMaxY; cy++)
            {
                for (int cx = cellMinX; cx <= cellMaxX; cx++)
                {
                    IReadOnlyList<StructurePiece> pieces = GetCell(cx, cy);
                    if (pieces == null) continue;

                    for (int i = 0; i < pieces.Count; i++)
                    {
                        if (!output.Contains(pieces[i])) output.Add(pieces[i]);   // 셀에는 몇 개뿐이라 선형 탐색으로 충분하다
                    }
                }
            }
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
                if (piece.TopZ > maxTopZ || piece.Kind.Shape == StructureShape.Roof) continue;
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
                        if (piece.Kind.Shape == StructureShape.Roof) continue;
                        if (piece.TopZ <= footZ + stepHeight) continue;   // 올라설 수 있다
                        if (piece.BottomZ >= footZ + height) continue;    // 머리 위에 있다

                        if (PushOutOfPiece(piece, radius, ref worldX, ref worldY)) moved = true;
                    }
                }
            }
            return moved;
        }

        /// <summary>원을 조각 밖으로 민다. 문은 뚫린 곳 양옆의 두 토막으로 나눠 본다. 겹치지 않으면 false.</summary>
        private bool PushOutOfPiece(StructurePiece piece, float radius, ref float worldX, ref float worldY)
        {
            float halfWidth = piece.Kind.Width * 0.5f;
            float halfOpening = piece.Kind.OpeningWidth * 0.5f;
            if (halfOpening <= 0.0f) return PushOutOfRect(piece, 0.0f, halfWidth, radius, ref worldX, ref worldY);

            float jambCenter = (halfWidth + halfOpening) * 0.5f;
            float jambHalf = (halfWidth - halfOpening) * 0.5f;
            bool left = PushOutOfRect(piece, -jambCenter, jambHalf, radius, ref worldX, ref worldY);
            bool right = PushOutOfRect(piece, jambCenter, jambHalf, radius, ref worldX, ref worldY);
            return left || right;
        }

        /// <summary>원을 조각의 가로 일부(중심 centerX, 절반 너비 halfX)의 사각형 밖으로 민다. 겹치지 않으면 false.</summary>
        private bool PushOutOfRect(StructurePiece piece, float centerX, float halfX, float radius, ref float worldX, ref float worldY)
        {
            const float EPSILON = 1.0e-3f;    // 이만큼 이하로 겹친 것은 닿기만 한 것으로 본다 (m)

            ToPieceSpace(piece, worldX, worldY, out float x, out float y);
            x -= centerX;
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

        /// <summary>중앙과 네 모퉁이의 지형 높이를 읽어 가장 낮은 값과 높은 값을 구한다. 높이가 없는 곳이 있으면 false.</summary>
        private bool ProbeGround(StructureKind kind, double worldX, double worldY, float yaw, out float lowest, out float highest)
        {
            lowest = float.MaxValue;
            highest = float.MinValue;

            float cos = (float)Math.Cos(yaw);
            float sin = (float)Math.Sin(yaw);

            for (int i = 0; i < 5; i++)
            {
                // 0 은 중앙, 1~4 는 네 모퉁이
                float x = i == 0 ? 0.0f : ((i & 1) == 0 ? -0.5f : 0.5f) * kind.Width;
                float y = i == 0 ? 0.0f : (i <= 2 ? -0.5f : 0.5f) * kind.Depth;

                float? height = _heightQuery((float)(worldX + x * cos - y * sin), (float)(worldY + x * sin + y * cos));
                if (!height.HasValue) return false;

                lowest = Math.Min(lowest, height.Value);
                highest = Math.Max(highest, height.Value);
            }
            return true;
        }

        /// <summary>벽과 기둥의 윗면을 정한다. 겹치는 기단이나 발밑의 벽 위에 세울 때 더 높아지면 그 높이를 쓴다.</summary>
        /// <param name="referenceZ">살피는 높이의 기준 (발과 땅 중 높은 쪽)</param>
        private void StandWall(StructureKind kind, double worldX, double worldY, float yaw, float referenceZ,
            ref float topZ, ref bool isGrounded)
        {
            for (int i = 0; i < _near.Count; i++)
            {
                StructurePiece other = _near[i];
                if (other.Kind.Shape == StructureShape.Deck || other.Kind.Shape == StructureShape.Roof) continue;

                float reach = other.Kind.Shape == StructureShape.Floor ? ON_FLOOR_REACH : WALL_ON_WALL_REACH;

                if (other.TopZ > referenceZ + reach || other.TopZ + kind.Rise <= topZ) continue;
                if (!IsOverlapping(kind, worldX, worldY, yaw, other, MIN_OVERLAP)) continue;

                topZ = other.TopZ + kind.Rise;

                // 중심이 받치는 조각 위에 있으면 기초가 필요 없다. 끝만 걸쳤으면 나머지가 뜨지 않게 땅까지 채운다
                ToPieceSpace(other, (float)worldX, (float)worldY, out float x, out float y);
                bool isCentered = Math.Abs(x) <= other.Kind.Width * 0.5f + EDGE_RANGE && Math.Abs(y) <= other.Kind.Depth * 0.5f + EDGE_RANGE;
                isGrounded = !isCentered && other.IsGrounded;
            }
        }

        /// <summary>
        /// 마루의 윗면을 정한다. 겹치는 기단 위에 올리고, 겹치거나 맞닿은 마루와는 높이를 맞춘다 (쌓기이면 그 위에 올린다).
        /// </summary>
        private void LayDeck(StructureKind kind, double worldX, double worldY, float yaw, float referenceZ, bool isStacking,
            ref float topZ, ref bool isGrounded)
        {
            for (int i = 0; i < _near.Count; i++)
            {
                StructurePiece other = _near[i];
                bool isDeck = other.Kind.Shape == StructureShape.Deck;
                if (!isDeck && other.Kind.Shape != StructureShape.Floor) continue;
                if (other.TopZ > referenceZ + ON_FLOOR_REACH) continue;
                if (!IsOverlapping(kind, worldX, worldY, yaw, other, isDeck && !isStacking ? -FLOOR_JOIN_GAP : MIN_OVERLAP)) continue;

                float candidate = isDeck && !isStacking ? other.TopZ : other.TopZ + kind.Rise;
                if (candidate <= topZ) continue;

                topZ = candidate;
                isGrounded = isDeck && other.IsGrounded;   // 기단 위의 마루는 기단이 받친다
            }
        }

        /// <summary>지붕의 윗면을 정한다. 겹치는 기둥과 벽 가운데 가장 높은 것 위에 얹는다. 받치는 것이 없으면 false.</summary>
        private bool TryRaiseRoof(StructureKind kind, double worldX, double worldY, float yaw, float referenceZ, out float topZ)
        {
            topZ = float.MinValue;

            for (int i = 0; i < _near.Count; i++)
            {
                StructurePiece other = _near[i];
                if (!other.Kind.IsCarrier || other.TopZ > referenceZ + ROOF_REACH) continue;
                if (other.TopZ + kind.Rise <= topZ) continue;
                if (!IsOverlapping(kind, worldX, worldY, yaw, other, MIN_OVERLAP)) continue;

                topZ = other.TopZ + kind.Rise;
            }
            return topZ != float.MinValue;
        }

        /// <summary>
        /// 기단의 윗면을 정한다.
        /// 1. 아래층 높이: 땅과, 겹치는 땅바닥의 높이 중 높은 것. 땅바닥이 여럿이면 이을 때는 기준에 가장 가까운 것, 쌓을 때는 가장 높은 것
        /// 2. 위층 높이: 겹치는 벽의 꼭대기와 천장 중 겨눈 높이에 가장 가까운 것 (`SAME_LEVEL_RANGE` 안에 더 높은 것이 있으면 그것)
        /// 3. 둘 중 겨눈 높이에 가까운 쪽
        /// </summary>
        /// <param name="referenceZ">살피는 높이의 기준 (발과 땅 중 높은 쪽)</param>
        /// <param name="aimZ">겨눈 높이 (월드)</param>
        /// <param name="isStacking">겹친 바닥 위에 두께만큼 올리는가</param>
        private void LayFloor(StructureKind kind, double worldX, double worldY, float yaw, float referenceZ, float aimZ, bool isStacking,
            ref float topZ, ref bool isGrounded)
        {
            _upperTops.Clear();
            float joinedTopZ = float.MinValue;                  // 잇거나 쌓을 땅바닥에 맞춘 윗면 (MinValue = 없음)
            float raise = isStacking ? kind.Thickness : 0.0f;   // 겹친 바닥의 윗면에 더하는 높이
            float floorOverlap = isStacking ? MIN_OVERLAP : -FLOOR_JOIN_GAP;

            for (int i = 0; i < _near.Count; i++)
            {
                StructurePiece other = _near[i];
                bool isFloor = other.Kind.Shape == StructureShape.Floor;
                bool isGroundFloor = isFloor && other.IsGrounded;
                if (!isFloor && !other.Kind.IsCarrier) continue;   // 마루, 담장, 지붕 위에는 얹지 않는다

                if (other.TopZ > referenceZ + (isGroundFloor && !isStacking ? ON_FLOOR_REACH : UPPER_REACH)) continue;
                if (!IsOverlapping(kind, worldX, worldY, yaw, other, isFloor ? floorOverlap : MIN_OVERLAP)) continue;

                float candidate = other.TopZ + (isFloor ? raise : kind.Thickness);
                if (!isGroundFloor)
                {
                    _upperTops.Add(candidate);
                }
                else if (isStacking ? candidate > joinedTopZ : Math.Abs(candidate - referenceZ) < Math.Abs(joinedTopZ - referenceZ))
                {
                    joinedTopZ = candidate;
                }
            }
            // 땅이 뚫고 나오지 않는 한 옆 기단에 맞춘다 (조금 묻혀도 된다). 땅이 더 높으면 땅을 따른다
            if (joinedTopZ >= topZ - kind.Rise + JOIN_CLEARANCE) topZ = joinedTopZ;

            float nearest = float.MaxValue;
            for (int i = 0; i < _upperTops.Count; i++)
            {
                if (_upperTops[i] <= topZ) continue;   // 아래층보다 낮은 것은 위층이 아니다
                if (Math.Abs(_upperTops[i] - aimZ) < Math.Abs(nearest - aimZ)) nearest = _upperTops[i];
            }
            if (nearest == float.MaxValue || Math.Abs(topZ - aimZ) <= Math.Abs(nearest - aimZ)) return;

            topZ = nearest;
            for (int i = 0; i < _upperTops.Count; i++)
            {
                if (_upperTops[i] <= nearest + SAME_LEVEL_RANGE) topZ = Math.Max(topZ, _upperTops[i]);
            }
            isGrounded = false;   // 천장이므로 방 안을 기초로 채우지 않는다
        }

        /// <summary>놓을 자리와 기존 조각의 사각형이 겹치는가 (위에서 본 회전 사각형 두 개의 분리 축 검사)</summary>
        /// <param name="minOverlap">이보다 많이 겹쳐야 true (m). 음수이면 그만큼 떨어져 있어도 true</param>
        private bool IsOverlapping(StructureKind kind, double worldX, double worldY, float yaw, StructurePiece other, float minOverlap)
        {
            float dx = (float)(other.ZoneX * (double)_zoneSize + other.LocalX - worldX);
            float dy = (float)(other.ZoneY * (double)_zoneSize + other.LocalY - worldY);

            return IsOverlappingOnAxes(kind, yaw, other.Kind, other.Yaw, dx, dy, minOverlap)
                && IsOverlappingOnAxes(other.Kind, other.Yaw, kind, yaw, dx, dy, minOverlap);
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

        /// <summary>a 의 두 축에서 두 사각형이 겹치는가. (dx, dy) 는 두 중심의 차이 (부호는 상관없다)</summary>
        private static bool IsOverlappingOnAxes(StructureKind a, float yawA, StructureKind b, float yawB, float dx, float dy, float minOverlap)
        {
            float cos = (float)Math.Cos(yawA);
            float sin = (float)Math.Sin(yawA);
            GetExtent(b, yawB - yawA, out float extentX, out float extentY);

            return Math.Abs(dx * cos + dy * sin) < a.Width * 0.5f + extentX - minOverlap
                && Math.Abs(-dx * sin + dy * cos) < a.Depth * 0.5f + extentY - minOverlap;
        }

        /// <summary>회전한 사각형을 감싸는 축 정렬 범위의 절반 크기</summary>
        private static void GetExtent(StructureKind kind, float yaw, out float extentX, out float extentY)
        {
            float cos = Math.Abs((float)Math.Cos(yaw));
            float sin = Math.Abs((float)Math.Sin(yaw));

            extentX = kind.Width * 0.5f * cos + kind.Depth * 0.5f * sin;
            extentY = kind.Width * 0.5f * sin + kind.Depth * 0.5f * cos;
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