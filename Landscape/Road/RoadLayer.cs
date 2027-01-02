using Common;
using System;
using System.Collections.Generic;
using Terrain.Streamer;

namespace Landscape
{
    /// <summary>
    /// # 길을 가까운 땅에 적기 (RoadLayer)
    /// 원래 길에서 지운 것을 빼고 새 길을 더해, 존의 피처맵과 길 그림으로 바꾼다
    ///
    /// | | 원래 길 | 지운 길 | 새 길 |
    /// |---|---|---|---|
    /// | 옛길로 보기 (`IsOldStyle`) | 되살린 선을 좁은 흙길로 그린다 | 그리지 않는다 | 그린다 |
    /// | 그대로 보기 | 구운 그림을 그대로 둔다 | 구운 그림에서 지운다 | 그린다 |
    ///
    /// ## 길 그림 (RGBA8, 0.5 m 간격)
    /// | 채널 | 값 |
    /// |---|---|
    /// | R | 길가까지의 거리. (거리 + `EDGE_RANGE`) / (2 x `EDGE_RANGE`). 음수면 길 안 |
    /// | G | 길 가운데까지의 거리 / `CENTER_RANGE` |
    /// | B | 종류 (`RoadKind`) |
    ///
    /// - 갈림목: 두 길의 길가까지의 거리를 부드럽게 섞어, 만나는 안쪽 모퉁이를 둥글린다
    /// > `inc_road.glsl` 의 값과 같아야 한다
    /// </summary>
    public sealed class RoadLayer : IFeatureLayer
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const float EDGE_RANGE = 8.0f;          // 길가까지의 거리의 범위 (m)
        private const float CENTER_RANGE = 16.0f;       // 가운데까지의 거리의 범위 (m)
        private const float DRAW_MARGIN = 5.0f;         // 길가에서 이만큼 밖까지 그림에 적는다 (m). JOIN_MAX 보다 작으면 모퉁이에 턱이 진다
        private const float JOIN_MIN = 1.5f;            // 갈림목을 둥글리는 정도의 최소 (m)
        private const float JOIN_MAX = 5.0f;            // 갈림목을 둥글리는 정도의 최대 (m)
        private const float MARK_INSET = 0.6f;          // 풀을 없애는 칸은 길가에서 이만큼 안쪽까지 (m)
        private const float MARK_MIN = 0.55f;           // 좁은 길도 이 거리 안의 칸은 적는다 (m)
        private const float BAKED_EDGE = 2.0f;          // 구운 길을 지울 때 폭의 절반보다 더 지우는 거리 (m)
        private const int ROAD_BITS = 0x06;             // 피처맵에서 길의 종류를 적는 비트
        private static readonly float[] OLD_HALVES = { 2.5f, 2.5f, 1.7f };                                  // 갈래마다 옛길의 폭의 절반 (m)
        private static readonly RoadKind[] OLD_KINDS = { RoadKind.Highway, RoadKind.Highway, RoadKind.Village };    // 갈래마다 옛길의 종류
        private static readonly float[] BAKED_HALVES = { 20.0f, 10.3f, 6.5f };                              // 갈래마다 구운 폭의 절반 (m)

        // ── 멤버변수 ─────────────────────────────────────────────────
        private readonly RoadStore _store;              // 새 길과 지운 자리
        private readonly OriginalRoads _original;       // 원래 길의 선
        private volatile bool _isOldStyle;              // 원래 길을 옛길로 보는가
        [ThreadStatic] private static float[] _edges;   // 텍셀마다의 가장 가까운 길가까지의 거리 (스레드마다 재사용)
        [ThreadStatic] private static float[] _joined;  // 텍셀마다의 모퉁이를 둥글린 거리
        [ThreadStatic] private static float[] _own;     // 텍셀마다의 지금 그리는 길까지의 거리
        [ThreadStatic] private static float[] _ownJoin; // 그 가운데 모퉁이를 둥글리는 데 쓰는 거리 (길의 끝 바깥은 뺀다)

        // ── 속성 ─────────────────────────────────────────────────────
        /// <summary>원래 길을 옛길로 보는가. 바꾸면 올라와 있는 존이 가까운 것부터 바뀐다</summary>
        public bool IsOldStyle
        {
            get => _isOldStyle;
            set => _isOldStyle = value;
        }

        // ── 생성자 ───────────────────────────────────────────────────
        public RoadLayer(RoadStore store, OriginalRoads original)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _original = original ?? throw new ArgumentNullException(nameof(original));
        }

        // ── 공개함수 ─────────────────────────────────────────────────
        public int GetVersion(int zoneX, int zoneY)
        {
            return _store.GetVersion(zoneX, zoneY) * 2 + (_isOldStyle ? 1 : 0);
        }

        /// <summary>피처맵의 길 비트를 고친다. 넓은 길은 큰길(풀이 없다), 좁은 길은 작은 길(풀이 조금 남는다)</summary>
        public bool Mark(byte[] feature, int zoneX, int zoneY)
        {
            bool isMarked = false;
            RoadZone zone = _store.FindZone(zoneX, zoneY);
            if (_isOldStyle)
            {
                if (HasOriginal(zoneX, zoneY))
                    for (int i = 0; i < feature.Length; i++)
                    {
                        if ((feature[i] & ROAD_BITS) == 0) continue;
                        feature[i] = (byte)(feature[i] & ~ROAD_BITS);
                        isMarked = true;
                    }
            }
            else if (zone != null && zone.Erasers.Length > 0) isMarked = RemoveBaked(feature, zone, zoneX, zoneY);

            foreach (RoadSegment segment in CollectSegments(zone, zoneX, zoneY)) isMarked |= MarkSegment(feature, segment, zoneX, zoneY);
            return isMarked;
        }

        public byte[] Draw(int zoneX, int zoneY)
        {
            List<RoadSegment> segments = CollectSegments(_store.FindZone(zoneX, zoneY), zoneX, zoneY);
            if (segments.Count == 0) return null;

            const int SIZE = ZoneStreamer.ROAD_PICTURE_PIXELS;
            const double STEP = Constants.TERRAIN_ZONE_SIZE / (double)(SIZE - 1);
            double originX = zoneX * (double)Constants.TERRAIN_ZONE_SIZE, originY = zoneY * (double)Constants.TERRAIN_ZONE_SIZE;
            byte[] picture = new byte[SIZE * SIZE * 4];
            float[] edges = _edges ?? (_edges = new float[SIZE * SIZE]), joined = _joined ?? (_joined = new float[SIZE * SIZE]);
            float[] own = _own ?? (_own = new float[SIZE * SIZE]), ownJoin = _ownJoin ?? (_ownJoin = new float[SIZE * SIZE]);
            for (int i = 0; i < edges.Length; i++)
            {
                edges[i] = joined[i] = own[i] = ownJoin[i] = float.MaxValue;
                picture[i * 4] = 255;
                picture[i * 4 + 1] = 255;
                picture[i * 4 + 3] = 255;
            }

            // 길 하나씩 그린 뒤 먼저 그린 길과 섞는다. 같은 길의 토막은 잇달아 있다
            bool isDrawn = false;
            for (int first = 0; first < segments.Count;)
            {
                int end = first, left = SIZE, bottom = SIZE, right = -1, top = -1;
                for (; end < segments.Count && segments[end].Road == segments[first].Road; end++)
                {
                    RoadSegment segment = segments[end];
                    float reach = segment.Half + DRAW_MARGIN;
                    GetRange(segment, reach, originX, originY, STEP, SIZE, out int x0, out int y0, out int x1, out int y1);
                    if (x0 > x1 || y0 > y1) continue;
                    left = Math.Min(left, x0);
                    bottom = Math.Min(bottom, y0);
                    right = Math.Max(right, x1);
                    top = Math.Max(top, y1);
                    for (int y = y0; y <= y1; y++)
                        for (int x = x0; x <= x1; x++)
                        {
                            double worldX = originX + x * STEP, worldY = originY + y * STEP;
                            float distance = (float)segment.GetDistance(worldX, worldY), edge = distance - segment.Half;
                            int at = y * SIZE + x;
                            if (distance > reach) continue;
                            if (edge < ownJoin[at] && !segment.IsBeyondEnd(worldX, worldY)) ownJoin[at] = edge;
                            if (edge < own[at]) own[at] = edge;
                            if (edge >= edges[at]) continue;

                            edges[at] = edge;
                            picture[at * 4 + 1] = ToByte(distance / CENTER_RANGE);
                            picture[at * 4 + 2] = (byte)segment.Kind;
                            isDrawn = true;
                        }
                }

                float join = Math.Max(JOIN_MIN, Math.Min(JOIN_MAX, segments[first].Half * 2.0f));
                for (int y = bottom; y <= top; y++)
                    for (int x = left; x <= right; x++)
                    {
                        int at = y * SIZE + x;
                        if (own[at] == float.MaxValue) continue;

                        float mixed = Math.Min(joined[at], own[at]), gap = Math.Abs(joined[at] - ownJoin[at]);
                        if (gap < join) mixed = Math.Min(mixed, Math.Min(joined[at], ownJoin[at]) - (join - gap) * (join - gap) / (join * 4.0f));
                        joined[at] = mixed;
                        picture[at * 4] = ToByte((mixed + EDGE_RANGE) / (2.0f * EDGE_RANGE));
                        own[at] = ownJoin[at] = float.MaxValue;
                    }
                first = end;
            }
            return isDrawn ? picture : null;
        }

        /// <summary>지우지 않은 원래 길 가운데 그 자리에서 가장 가까운 것을 찾는다. 길가에서 reach 안에 없거나 아직 되살리지 않았으면 false</summary>
        /// <param name="nearX">길의 가운데 X</param>
        /// <param name="nearY">길의 가운데 Y</param>
        /// <param name="distance">길가까지의 거리 (m). 길 위는 음수</param>
        public bool FindOriginal(double x, double y, float reach, out double nearX, out double nearY, out double distance)
        {
            nearX = x;
            nearY = y;
            distance = reach;
            bool isFound = false;
            for (int tileY = OriginalRoads.ToTile(y - reach); tileY <= OriginalRoads.ToTile(y + reach); tileY++)
                for (int tileX = OriginalRoads.ToTile(x - reach); tileX <= OriginalRoads.ToTile(x + reach); tileX++)
                {
                    RoadSegment[] segments = _original.TryGetSegments(tileX, tileY);
                    if (segments == null) continue;
                    RoadZone tile = _store.FindTile(tileX, tileY);
                    foreach (RoadSegment segment in segments)
                    {
                        double gap = segment.GetDistance(x, y, out double px, out double py) - GetHalf(segment.Leg);
                        if (gap >= distance || (tile != null && RoadEraser.IsErased(tile.Erasers, segment))) continue;
                        distance = gap;
                        nearX = px;
                        nearY = py;
                        isFound = true;
                    }
                }
            return isFound;
        }

        /// <summary>네모 안을 지나는 놓은 길과, 지우지 않은 원래 길의 토막을 모은다. 원래 길은 `Road` 가 0 이다</summary>
        /// <param name="output">비우고 채운다</param>
        /// <returns>원래 길을 아직 되살리는 중이면 false. 백그라운드에서 되살리므로 다음에 다시 부른다</returns>
        public bool TryCollect(double left, double bottom, double right, double top, List<RoadSegment> output)
        {
            output.Clear();
            foreach (Road road in _store.Roads)
                foreach (RoadSegment segment in road.Segments)
                    if (IsInside(segment, left, bottom, right, top)) output.Add(segment);

            bool isReady = true;
            for (int tileY = OriginalRoads.ToTile(bottom); tileY <= OriginalRoads.ToTile(top); tileY++)
                for (int tileX = OriginalRoads.ToTile(left); tileX <= OriginalRoads.ToTile(right); tileX++)
                {
                    RoadSegment[] segments = _original.TryGetSegments(tileX, tileY);
                    if (segments == null)
                    {
                        isReady = false;
                        continue;
                    }
                    RoadZone tile = _store.FindTile(tileX, tileY);
                    foreach (RoadSegment segment in segments)
                    {
                        if (!IsInside(segment, left, bottom, right, top) || (tile != null && RoadEraser.IsErased(tile.Erasers, segment))) continue;
                        RoadSegment old = segment;
                        old.Half = GetHalf(segment.Leg);
                        old.Kind = OLD_KINDS[segment.Leg];
                        output.Add(old);
                    }
                }
            return isReady;
        }

        /// <summary>갈래의 길이 지금 그려지는 폭의 절반 (m)</summary>
        public float GetHalf(int channel)
        {
            return _isOldStyle ? OLD_HALVES[channel] : BAKED_HALVES[channel];
        }

        // ── 비공개함수 ───────────────────────────────────────────────

        /// <summary>존에 그릴 토막. 옛길로 볼 때는 지우지 않은 원래 길도 넣는다</summary>
        private List<RoadSegment> CollectSegments(RoadZone zone, int zoneX, int zoneY)
        {
            List<RoadSegment> output = new List<RoadSegment>();
            if (_isOldStyle)
                foreach (RoadSegment segment in CollectOriginal(zoneX, zoneY, OLD_HALVES[0] + DRAW_MARGIN + 1.0f))
                {
                    if (zone != null && RoadEraser.IsErased(zone.Erasers, segment)) continue;
                    RoadSegment old = segment;
                    old.Half = OLD_HALVES[segment.Leg];
                    old.Kind = OLD_KINDS[segment.Leg];
                    output.Add(old);
                }
            if (zone != null) output.AddRange(zone.Segments);
            return output;
        }

        /// <summary>존과 그 둘레 margin 안의 원래 길</summary>
        private List<RoadSegment> CollectOriginal(int zoneX, int zoneY, float margin)
        {
            const double SIZE = Constants.TERRAIN_ZONE_SIZE;
            double left = zoneX * SIZE - margin, bottom = zoneY * SIZE - margin, right = (zoneX + 1) * SIZE + margin, top = (zoneY + 1) * SIZE + margin;
            List<RoadSegment> output = new List<RoadSegment>();
            for (int tileY = OriginalRoads.ToTile(bottom); tileY <= OriginalRoads.ToTile(top); tileY++)
                for (int tileX = OriginalRoads.ToTile(left); tileX <= OriginalRoads.ToTile(right); tileX++)
                    foreach (RoadSegment segment in _original.GetSegments(tileX, tileY))
                        if (Math.Max(segment.X0, segment.X1) > left && Math.Min(segment.X0, segment.X1) < right
                            && Math.Max(segment.Y0, segment.Y1) > bottom && Math.Min(segment.Y0, segment.Y1) < top) output.Add(segment);
            return output;
        }

        /// <summary>존의 길의 선을 알 수 있는가. 거리 그림이 없는 곳은 구운 그림을 그대로 둔다</summary>
        private bool HasOriginal(int zoneX, int zoneY)
        {
            const double SIZE = Constants.TERRAIN_ZONE_SIZE;
            return _original.HasTile(OriginalRoads.ToTile((zoneX + 0.5) * SIZE), OriginalRoads.ToTile((zoneY + 0.5) * SIZE));
        }

        /// <summary>구운 그림에서 지운 길의 칸을 지운다. 남은 같은 갈래의 길이 덮는 칸은 둔다</summary>
        private bool RemoveBaked(byte[] feature, RoadZone zone, int zoneX, int zoneY)
        {
            const int SIZE = Constants.TERRAIN_ZONE_SIZE + 1;
            double originX = zoneX * (double)Constants.TERRAIN_ZONE_SIZE, originY = zoneY * (double)Constants.TERRAIN_ZONE_SIZE;
            List<RoadSegment> erased = new List<RoadSegment>(), left = new List<RoadSegment>();
            foreach (RoadSegment segment in CollectOriginal(zoneX, zoneY, BAKED_HALVES[0] + BAKED_EDGE))
                (RoadEraser.IsErased(zone.Erasers, segment) ? erased : left).Add(segment);

            bool isMarked = false;
            foreach (RoadSegment segment in erased)
            {
                float half = BAKED_HALVES[segment.Leg], reach = half + BAKED_EDGE;
                GetRange(segment, reach, originX, originY, 1.0, SIZE, out int x0, out int y0, out int x1, out int y1);
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        int at = y * SIZE + x;
                        double worldX = originX + x + 0.5, worldY = originY + y + 0.5;
                        if (3 - ((feature[at] & ROAD_BITS) >> 1) != segment.Leg || segment.GetDistance(worldX, worldY) > reach) continue;
                        if (IsCovered(left, segment.Leg, worldX, worldY, half)) continue;
                        feature[at] = (byte)(feature[at] & ~ROAD_BITS);
                        isMarked = true;
                    }
            }
            return isMarked;
        }

        // ── 정적함수 ─────────────────────────────────────────────────
        private static bool IsInside(RoadSegment segment, double left, double bottom, double right, double top)
        {
            return Math.Max(segment.X0, segment.X1) > left && Math.Min(segment.X0, segment.X1) < right
                && Math.Max(segment.Y0, segment.Y1) > bottom && Math.Min(segment.Y0, segment.Y1) < top;
        }

        private static bool IsCovered(List<RoadSegment> segments, int channel, double x, double y, double half)
        {
            foreach (RoadSegment segment in segments)
                if (segment.Leg == channel && segment.GetDistance(x, y) < half) return true;
            return false;
        }

        private static bool MarkSegment(byte[] feature, RoadSegment segment, int zoneX, int zoneY)
        {
            const int SIZE = Constants.TERRAIN_ZONE_SIZE + 1;
            double originX = zoneX * (double)Constants.TERRAIN_ZONE_SIZE, originY = zoneY * (double)Constants.TERRAIN_ZONE_SIZE;
            float reach = Math.Max(segment.Half - MARK_INSET, MARK_MIN);
            int type = segment.Kind == RoadKind.Highway || segment.Kind == RoadKind.Stone || segment.Kind == RoadKind.Great ? 2 : 1;
            bool isMarked = false;
            GetRange(segment, reach, originX, originY, 1.0, SIZE, out int x0, out int y0, out int x1, out int y1);
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    if (segment.GetDistance(originX + x + 0.5, originY + y + 0.5) > reach) continue;

                    int at = y * SIZE + x;
                    if ((feature[at] & ROAD_BITS) >> 1 >= type) continue;
                    feature[at] = (byte)((feature[at] & ~ROAD_BITS) | (type << 1));
                    isMarked = true;
                }
            return isMarked;
        }

        /// <summary>토막에서 reach 안일 수 있는 칸의 범위. 존 안으로 자른다 (닿지 않으면 x0 > x1)</summary>
        private static void GetRange(RoadSegment segment, float reach, double originX, double originY, double step, int size,
            out int x0, out int y0, out int x1, out int y1)
        {
            x0 = Math.Max(0, (int)Math.Floor((Math.Min(segment.X0, segment.X1) - reach - originX) / step));
            y0 = Math.Max(0, (int)Math.Floor((Math.Min(segment.Y0, segment.Y1) - reach - originY) / step));
            x1 = Math.Min(size - 1, (int)Math.Ceiling((Math.Max(segment.X0, segment.X1) + reach - originX) / step));
            y1 = Math.Min(size - 1, (int)Math.Ceiling((Math.Max(segment.Y0, segment.Y1) + reach - originY) / step));
        }

        private static byte ToByte(float value)
        {
            return (byte)Math.Max(0, Math.Min(255, (int)(value * 255.0f + 0.5f)));
        }
    }
}
