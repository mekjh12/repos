using Common.Abstractions;
using Landscape;
using Structures;
using System;
using System.Collections.Generic;
using Terrain.Streamer;

namespace KoreaVillage
{
    /// <summary>
    /// # 길가에 저절로 서는 것 (RoadsideField)
    /// 길을 보고 장승과 서낭당, 돌담을 세운다. 바위처럼 저장하지 않고 길에서 다시 구한다 (`RockField`)
    ///
    /// | 자리 | 세우는 것 |
    /// |---|---|
    /// | 큰길의 갈림목 | 이정표 장승. 길 사이가 가장 넓은 모퉁이에서 갈림목을 본다 |
    /// | 고갯마루 | 돌탑, 서낭대, 서낭당. 길의 한쪽에 나란히 선다 |
    /// | 고샅의 양옆 | 돌담. 다른 길과 만나는 곳, 대문 앞, 집과 담이 있는 곳은 비운다 |
    ///
    /// - 길을 지우면 사라진다. 하나만 지우면 그 번호를 적어 두어 다시 서지 않는다
    /// - 도성의 길(`RoadOrigin.City`)에는 세우지 않는다
    /// ! 메인 스레드 전용이다
    /// </summary>
    public sealed class RoadsideField
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const uint ID_BASE = 0x50000000;        // 바위, 돌계단의 번호와 겹치지 않게 하는 값
        private const float ROAD_GAP = 0.9f;            // 길가에서 띄우는 거리 (m)
        private const float POST_REACH = 14.0f;         // 이정표 장승이 갈림목에서 떨어질 수 있는 거리 (m)
        private const float GUARDIAN_GAP = 14.0f;       // 마을의 장승이 이 안에 있으면 이정표를 세우지 않는다 (m)
        private const float MAX_DROP = 0.7f;            // 놓을 자리의 땅 높이 차이의 최대 (m)
        private const float BUILDING_GAP = 1.5f;        // 집에서 띄우는 거리 (m)
        private const float PIECE_GAP = 0.3f;           // 담과 살림에서 띄우는 거리 (m)
        private const float TREE_GAP = 0.3f;            // 나무에서 띄우는 거리 (m)
        private const float WALL_GAP = 0.35f;           // 고샅의 길가에서 돌담의 가운데까지 (m)
        private const float WALL_STEP = 2.36f;          // 돌담을 놓는 간격 (m). 폭보다 조금 짧아 꺾인 곳에도 틈이 없다
        private const float WALL_ROAD_GAP = 0.6f;       // 돌담이 다른 길가에서 떨어지는 거리 (m)
        private const float WALL_OPENING = 3.5f;        // 대문의 둘레에 비우는 거리 (m)
        private const float WALL_DROP = 1.2f;           // 돌담 한 칸의 두 끝의 높이 차이의 최대 (m)

        // ── 멤버변수 ─────────────────────────────────────────────────
        private readonly StructureStore _store;                         // 구조물 저장소
        private readonly TerrainStreamingManager2 _terrain;             // 지형
        private readonly RoadStore _roads;                              // 놓은 길
        private readonly RoadLayer _layer;                              // 놓은 길과 원래 길을 함께 모으는 것
        private readonly IReservedLand _farms;                          // 논밭
        private readonly Func<double, double, bool> _isOpen;            // 물과 성벽에서 떨어진 땅인가
        private readonly List<RoadSegment> _segments = new List<RoadSegment>();         // 지금 보는 존 둘레의 길
        private readonly List<RoadSegment> _country = new List<RoadSegment>();          // 그 가운데 도성의 길이 아닌 것 (재사용)
        private readonly List<RoadJunction> _junctions = new List<RoadJunction>();      // 갈림목 (재사용)
        private readonly List<RoadPass> _passes = new List<RoadPass>();                 // 고갯마루 (재사용)
        private readonly List<Piece> _pieces = new List<Piece>();       // 둘레의 조각 (재사용)
        private readonly List<Building> _buildings = new List<Building>();      // 둘레의 건물 (재사용)
        private (int x, int y)? _prepared;                              // `_segments` 를 모아 둔 존 (null = 없음)
        private StructureZone _zone;                                    // 지금 까는 존
        private int _zoneSize;                                          // 존 한 변의 길이 (m)
        private ICollection<uint> _removed;                             // 지금 까는 존에서 지운 번호

        // ── 속성 ─────────────────────────────────────────────────────
        /// <summary>세우는가. 바꾸면 올라와 있는 존이 가까운 것부터 바뀐다</summary>
        public bool IsEnabled { get; set; } = true;

        // ── 생성자 ───────────────────────────────────────────────────
        /// <param name="isOpen">세워도 되는 땅인가 (물과 성벽)</param>
        public RoadsideField(StructureStore store, TerrainStreamingManager2 terrain, RoadStore roads, RoadLayer layer, IReservedLand farms, Func<double, double, bool> isOpen)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _terrain = terrain ?? throw new ArgumentNullException(nameof(terrain));
            _roads = roads ?? throw new ArgumentNullException(nameof(roads));
            _layer = layer ?? throw new ArgumentNullException(nameof(layer));
            _farms = farms ?? throw new ArgumentNullException(nameof(farms));
            _isOpen = isOpen ?? throw new ArgumentNullException(nameof(isOpen));
        }

        // ── 공개함수 ─────────────────────────────────────────────────
        /// <summary>모든 존이 바뀌는 설정이 달라지면 바뀌는 값 (`RockField.ExtraVersion`)</summary>
        public int GetVersion()
        {
            return (IsEnabled ? 1 : 0) + (_layer.IsOldStyle ? 2 : 0);
        }

        /// <summary>존 둘레의 길을 모은다. 원래 길을 아직 되살리는 중이면 false (`RockField.IsExtraReady`)</summary>
        public bool Prepare(int zoneX, int zoneY)
        {
            if (!IsEnabled) return true;

            double size = _store.ZoneSize, left = zoneX * size, bottom = zoneY * size;
            _prepared = null;
            if (!_layer.TryCollect(left - RoadSpotFinder.REACH, bottom - RoadSpotFinder.REACH, left + size + RoadSpotFinder.REACH, bottom + size + RoadSpotFinder.REACH, _segments)) return false;
            _prepared = (zoneX, zoneY);
            return true;
        }

        /// <summary>존에 길가의 것을 더한다. 가운데가 존 안인 것만 넣는다 (`RockField.Extra`)</summary>
        /// <param name="removed">지운 것의 번호</param>
        public void Add(StructureZone zone, int zoneSize, ICollection<uint> removed)
        {
            if (!IsEnabled || !_prepared.HasValue || _prepared.Value != (zone.ZoneX, zone.ZoneY) || _segments.Count == 0) return;

            _zone = zone;
            _zoneSize = zoneSize;
            _removed = removed;
            CollectCountry(_segments, _country);
            RoadSpotFinder.FindJunctions(_country, _junctions);
            foreach (RoadJunction junction in _junctions)
                if (IsInZone(junction.X, junction.Y, POST_REACH + 2.0f)) AddMilePost(junction);

            RoadSpotFinder.FindPasses(_country, (x, y) => _terrain.SampleTileHeight(x, y), _passes);
            foreach (RoadPass pass in _passes)
                if (IsInZone(pass.X, pass.Y, 14.0f)) AddShrine(pass);

            foreach (Road road in _roads.Roads)
                if (road.Kind == RoadKind.Alley && road.Origin != RoadOrigin.City && IsRoadInZone(road)) AddWalls(road);
            _zone = null;
            _prepared = null;
        }

        /// <summary>둘레의 큰길 갈림목을 모은다. 원래 길을 아직 되살리는 중이면 false</summary>
        /// <param name="output">비우고 채운다</param>
        public bool TryFindJunctions(double worldX, double worldY, double reach, List<RoadJunction> output)
        {
            output.Clear();
            _prepared = null;
            if (!_layer.TryCollect(worldX - reach, worldY - reach, worldX + reach, worldY + reach, _segments)) return false;
            CollectCountry(_segments, _country);
            RoadSpotFinder.FindJunctions(_country, output);
            return true;
        }

        // ── 비공개함수 ───────────────────────────────────────────────

        /// <summary>도성의 길을 뺀다.</summary>
        private void CollectCountry(List<RoadSegment> segments, List<RoadSegment> output)
        {
            HashSet<int> cities = new HashSet<int>();
            foreach (Road road in _roads.Roads)
                if (road.Origin == RoadOrigin.City) cities.Add(road.Number);
            output.Clear();
            foreach (RoadSegment segment in segments)
                if (!cities.Contains(segment.Road)) output.Add(segment);
        }

        /// <summary>갈림목의 모퉁이에 이정표 장승을 세운다. 넓은 모퉁이부터 해 보고, 길가에 가장 가까운 자리에 놓는다</summary>
        private void AddMilePost(RoadJunction junction)
        {
            const float STRIDE = 0.5f;
            PieceKind kind = KoreaPieces.MilePost;
            _store.CollectNear(junction.X, junction.Y, GUARDIAN_GAP, GUARDIAN_GAP, _pieces);
            if (_pieces.Exists(piece => piece.Kind == KoreaPieces.Guardians || piece.Kind == kind)) return;

            List<(double width, double middle)> corners = new List<(double width, double middle)>();
            for (int i = 0; i < junction.Angles.Length; i++)
            {
                double from = junction.Angles[i], to = i + 1 < junction.Angles.Length ? junction.Angles[i + 1] : junction.Angles[0] + Math.PI * 2.0;
                corners.Add((to - from, (from + to) * 0.5));
            }
            corners.Sort((a, b) => b.width.CompareTo(a.width));
            foreach ((double width, double middle) in corners)
            {
                double dirX = Math.Cos(middle), dirY = Math.Sin(middle);
                for (float away = 2.0f; away <= POST_REACH; away += STRIDE)
                {
                    double x = junction.X + dirX * away, y = junction.Y + dirY * away;
                    if (RoadSpotFinder.GetEdge(_segments, x, y) < ROAD_GAP + kind.Width * 0.5f || IsBlocked(x, y, kind.Width * 0.5f)) continue;

                    Add(kind, x, y, GetYaw(-dirX, -dirY));
                    return;
                }
            }
        }

        /// <summary>고갯마루의 길가에 돌탑, 서낭대, 서낭당을 나란히 세운다. 돌탑을 놓을 수 있는 쪽을 고른다</summary>
        private void AddShrine(RoadPass pass)
        {
            const float SPACING = 3.4f;     // 나란히 선 것 사이의 거리 (m)
            PieceKind tower = KoreaPieces.StoneTower, flag = KoreaPieces.SpiritFlag, shrine = KoreaPieces.SpiritShrine;
            for (int side = -1; side <= 1; side += 2)
            {
                double outX = -pass.DirY * side, outY = pass.DirX * side;
                float yaw = GetYaw(-outX, -outY);
                if (!TryStand(tower, pass, outX, outY, 0.0f, yaw)) continue;

                TryStand(flag, pass, outX, outY, SPACING * 0.55f, yaw);
                if (!TryStand(shrine, pass, outX, outY, SPACING * 1.15f, yaw)) TryStand(shrine, pass, outX, outY, -SPACING, yaw);
                return;
            }
        }

        /// <summary>고갯마루에서 길을 따라 along 만큼 간 곳의 길가에 세운다. 자리가 나쁘면 조금 더 물러난다</summary>
        private bool TryStand(PieceKind kind, RoadPass pass, double outX, double outY, float along, float yaw)
        {
            float half = Math.Max(kind.Width, kind.Depth) * 0.5f;
            for (float back = 0.0f; back <= 3.0f; back += 1.0f)
            {
                float away = pass.Half + ROAD_GAP + half + back;
                double x = pass.X + pass.DirX * along + outX * away, y = pass.Y + pass.DirY * along + outY * away;
                if (RoadSpotFinder.GetEdge(_segments, x, y) < ROAD_GAP * 0.6f + half || IsBlocked(x, y, half)) continue;

                Add(kind, x, y, yaw);
                return true;
            }
            return false;
        }

        /// <summary>고샅의 양옆에 돌담을 두른다.</summary>
        private void AddWalls(Road road)
        {
            float offset = road.Width * 0.5f + WALL_GAP;
            for (int side = -1; side <= 1; side += 2)
            {
                List<RoadPoint> line = MakeSideLine(road, offset * side);
                RoadPoint from = line[0];
                for (int i = 1; i < line.Count; i++)
                {
                    // 앞의 담에서 WALL_STEP 만큼 떨어진 자리를 선에서 찾는다
                    while (GetGap(from, line[i]) >= WALL_STEP)
                    {
                        RoadPoint a = line[i - 1], b = line[i];
                        double low = 0.0, high = 1.0;
                        for (int k = 0; k < 16; k++)
                        {
                            double middle = (low + high) * 0.5;
                            if (GetGap(from, Mix(a, b, middle)) < WALL_STEP) low = middle;
                            else high = middle;
                        }
                        RoadPoint to = Mix(a, b, high);
                        AddWall(road, from, to);
                        from = to;
                    }
                }
            }
        }

        private void AddWall(Road road, RoadPoint from, RoadPoint to)
        {
            PieceKind kind = KoreaPieces.FieldWall;
            double x = (from.X + to.X) * 0.5, y = (from.Y + to.Y) * 0.5;
            if (!IsInZone(x, y, 0.0f)) return;

            foreach (RoadPoint point in new[] { from, to, new RoadPoint(x, y) })
            {
                if (RoadSpotFinder.GetEdge(_segments, point.X, point.Y, road.Number) < WALL_ROAD_GAP || RoadSpotFinder.GetEdge(road.Segments, point.X, point.Y) < WALL_GAP * 0.5f) return;
                if (!_isOpen(point.X, point.Y) || _farms.IsReserved(point.X, point.Y, kind.Depth * 0.5f)) return;
                if (_terrain.NearTreeStreamer != null && _terrain.NearTreeStreamer.HasTreeNear((float)point.X, (float)point.Y, kind.Depth * 0.5f + TREE_GAP)) return;
            }
            float? a = _terrain.SampleZoneHeight((float)from.X, (float)from.Y), b = _terrain.SampleZoneHeight((float)to.X, (float)to.Y);
            if (!a.HasValue || !b.HasValue || Math.Abs(a.Value - b.Value) > WALL_DROP) return;

            float yaw = (float)Math.Atan2(to.Y - from.Y, to.X - from.X);
            Footprint area = new Footprint(x, y, kind.Width, kind.Depth, yaw);
            if (IsOccupied(area, kind.Width * 0.5f)) return;
            _store.CollectNear(x, y, WALL_OPENING, WALL_OPENING, _pieces);
            if (_pieces.Exists(piece => piece.Kind.OpeningWidth > 0.0f && piece.Kind.Role == PieceRole.Wall)) return;

            float top = Math.Max((a.Value + b.Value) * 0.5f + kind.Rise, Math.Max(a.Value, b.Value) + kind.Rise * 0.75f);
            Put(kind, x, y, top, Math.Min(a.Value, b.Value) - PiecePlacer.FOUNDATION_DEPTH, yaw);
        }

        /// <summary>땅에 맞춰 하나를 세운다. 이 존의 것이 아니면 놓지 않는다</summary>
        private void Add(PieceKind kind, double x, double y, float yaw)
        {
            if (!IsInZone(x, y, 0.0f) || !TryGetGround(x, y, kind.Radius * 0.8f, out float lowest, out float highest)) return;
            Put(kind, x, y, highest + kind.Rise, lowest - PiecePlacer.FOUNDATION_DEPTH, yaw);
        }

        private void Put(PieceKind kind, double x, double y, float top, float bottom, float yaw)
        {
            float localX = (float)(x - _zone.ZoneX * (double)_zoneSize), localY = (float)(y - _zone.ZoneY * (double)_zoneSize);
            uint id = ID_BASE + (uint)(localX * 4.0f) + ((uint)(localY * 4.0f) << 11);
            if (_removed.Contains(id)) return;
            _zone.Add(new Piece(kind, _zone.ZoneX, _zone.ZoneY, localX, localY, top, Math.Min(bottom, top - kind.Thickness), yaw, true) { Id = id, IsWild = true });
        }

        /// <summary>물, 성벽, 논밭, 집, 놓은 조각, 나무가 있거나 땅이 고르지 않은가</summary>
        private bool IsBlocked(double x, double y, float radius)
        {
            if (!_isOpen(x, y) || _farms.IsReserved(x, y, radius)) return true;
            if (IsOccupied(new Footprint(x, y, radius * 2.0f, radius * 2.0f, 0.0f), radius)) return true;
            if (_terrain.NearTreeStreamer != null && _terrain.NearTreeStreamer.HasTreeNear((float)x, (float)y, radius + TREE_GAP)) return true;
            return !TryGetGround(x, y, radius, out float lowest, out float highest) || highest - lowest > MAX_DROP;
        }

        private bool IsOccupied(Footprint area, float radius)
        {
            _store.CollectBuildingsNear(area.X, area.Y, radius + BUILDING_GAP, radius + BUILDING_GAP, _buildings);
            foreach (Building building in _buildings)
                if (area.IsOverlapping(Footprint.Of(building, _store.ZoneSize), -BUILDING_GAP)) return true;
            _store.CollectNear(area.X, area.Y, radius + PIECE_GAP, radius + PIECE_GAP, _pieces);
            foreach (Piece piece in _pieces)
                if (area.IsOverlapping(Footprint.Of(piece, _store.ZoneSize), -PIECE_GAP)) return true;
            return false;
        }

        /// <summary>가운데와 둘레 네 곳의 정밀한 땅 높이. 한 곳이라도 모르면 false</summary>
        private bool TryGetGround(double x, double y, float radius, out float lowest, out float highest)
        {
            lowest = float.MaxValue;
            highest = float.MinValue;
            for (int i = 0; i < 5; i++)
            {
                float dx = i == 1 ? radius : i == 2 ? -radius : 0.0f, dy = i == 3 ? radius : i == 4 ? -radius : 0.0f;
                float? height = _terrain.SampleZoneHeight((float)x + dx, (float)y + dy);
                if (!height.HasValue) return false;
                lowest = Math.Min(lowest, height.Value);
                highest = Math.Max(highest, height.Value);
            }
            return true;
        }

        private bool IsInZone(double x, double y, float margin)
        {
            double left = _zone.ZoneX * (double)_zoneSize, bottom = _zone.ZoneY * (double)_zoneSize;
            return x >= left - margin && y >= bottom - margin && x < left + _zoneSize + margin && y < bottom + _zoneSize + margin;
        }

        private bool IsRoadInZone(Road road)
        {
            foreach (RoadSegment segment in road.Segments)
                if (IsInZone(segment.X0, segment.Y0, 4.0f)) return true;
            return false;
        }

        // ── 정적함수 ─────────────────────────────────────────────────
        /// <summary>길의 가운데 선을 왼쪽으로 offset 만큼 옮긴 선</summary>
        private static List<RoadPoint> MakeSideLine(Road road, float offset)
        {
            IReadOnlyList<RoadSegment> segments = road.Segments;
            List<RoadPoint> line = new List<RoadPoint>(segments.Count + 1);
            for (int i = 0; i <= segments.Count; i++)
            {
                RoadSegment before = segments[Math.Max(0, i - 1)], after = segments[Math.Min(segments.Count - 1, i)];
                double dx = after.X1 - before.X0, dy = after.Y1 - before.Y0, length = Math.Sqrt(dx * dx + dy * dy);
                double x = i < segments.Count ? after.X0 : before.X1, y = i < segments.Count ? after.Y0 : before.Y1;
                if (length < 1.0e-6) continue;
                line.Add(new RoadPoint(x - dy / length * offset, y + dx / length * offset));
            }
            return line;
        }

        /// <summary>부재의 앞(-y)을 (dirX, dirY) 로 돌리는 방향</summary>
        private static float GetYaw(double dirX, double dirY)
        {
            return (float)Math.Atan2(dirX, -dirY);
        }

        private static RoadPoint Mix(RoadPoint a, RoadPoint b, double t)
        {
            return new RoadPoint(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
        }

        private static double GetGap(RoadPoint a, RoadPoint b)
        {
            return Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
        }
    }
}
