using Common;
using System;
using Terrain.Streamer;

namespace Landscape
{
    /// <summary>
    /// # 길을 땅에 적기 (RoadLayer)
    /// 놓은 길을 존의 피처맵과 길 그림으로 바꾼다
    ///
    /// ## 길 그림 (RGBA8, 0.5 m 간격)
    /// | 채널 | 값 |
    /// |---|---|
    /// | R | 길가까지의 거리. (거리 + `EDGE_RANGE`) / (2 x `EDGE_RANGE`). 음수면 길 안 |
    /// | G | 길 가운데까지의 거리 / `CENTER_RANGE` |
    /// | B | 종류 (`RoadKind`) |
    ///
    /// > 길가까지의 거리는 가장 작은 것을 적으므로, 갈림목에서 길이 매끈하게 합쳐진다. `inc_road.glsl` 의 값과 같아야 한다
    /// </summary>
    public sealed class RoadLayer : IFeatureLayer
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const float EDGE_RANGE = 8.0f;          // 길가까지의 거리의 범위 (m)
        private const float CENTER_RANGE = 16.0f;       // 가운데까지의 거리의 범위 (m)
        private const float DRAW_MARGIN = 2.0f;         // 길가에서 이만큼 밖까지 그림에 적는다 (m)
        private const float MARK_INSET = 0.6f;          // 풀을 없애는 칸은 길가에서 이만큼 안쪽까지 (m)
        private const float MARK_MIN = 0.55f;           // 좁은 길도 이 거리 안의 칸은 적는다 (m)

        // ── 멤버변수 ─────────────────────────────────────────────────
        private readonly RoadStore _store;                                                          // 놓은 길
        private readonly float[] _edges = new float[ZoneStreamer.ROAD_PICTURE_PIXELS * ZoneStreamer.ROAD_PICTURE_PIXELS];   // 텍셀마다의 길가까지의 거리 (재사용)

        // ── 생성자 ───────────────────────────────────────────────────
        public RoadLayer(RoadStore store)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
        }

        // ── 공개함수 ─────────────────────────────────────────────────
        public int GetVersion(int zoneX, int zoneY)
        {
            return _store.GetVersion(zoneX, zoneY);
        }

        /// <summary>길 위의 칸에 길 비트를 적는다. 넓은 길은 큰길(풀이 없다), 좁은 길은 작은 길(풀이 조금 남는다)</summary>
        public bool Mark(byte[] feature, int zoneX, int zoneY)
        {
            RoadZone zone = _store.FindZone(zoneX, zoneY);
            if (zone == null) return false;

            const int SIZE = Constants.TERRAIN_ZONE_SIZE + 1;
            double originX = zoneX * (double)Constants.TERRAIN_ZONE_SIZE, originY = zoneY * (double)Constants.TERRAIN_ZONE_SIZE;
            bool isMarked = false;
            foreach (RoadSegment segment in zone.Segments)
            {
                float reach = Math.Max(segment.Half - MARK_INSET, MARK_MIN);
                int type = segment.Kind == RoadKind.Highway || segment.Kind == RoadKind.Stone ? 2 : 1;
                GetRange(segment, reach, originX, originY, 1.0, SIZE, out int x0, out int y0, out int x1, out int y1);
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        if (segment.GetDistance(originX + x + 0.5, originY + y + 0.5) > reach) continue;

                        int at = y * SIZE + x;
                        int road = (feature[at] >> 1) & 3;
                        if (road >= type) continue;
                        feature[at] = (byte)((feature[at] & ~0x06) | (type << 1));
                        isMarked = true;
                    }
            }
            return isMarked;
        }

        public byte[] Draw(int zoneX, int zoneY)
        {
            RoadZone zone = _store.FindZone(zoneX, zoneY);
            if (zone == null) return null;

            const int SIZE = ZoneStreamer.ROAD_PICTURE_PIXELS;
            const double STEP = Constants.TERRAIN_ZONE_SIZE / (double)(SIZE - 1);
            double originX = zoneX * (double)Constants.TERRAIN_ZONE_SIZE, originY = zoneY * (double)Constants.TERRAIN_ZONE_SIZE;
            byte[] picture = new byte[SIZE * SIZE * 4];
            for (int i = 0; i < _edges.Length; i++)
            {
                _edges[i] = float.MaxValue;
                picture[i * 4] = 255;
                picture[i * 4 + 1] = 255;
                picture[i * 4 + 3] = 255;
            }

            bool isDrawn = false;
            foreach (RoadSegment segment in zone.Segments)
            {
                float reach = segment.Half + DRAW_MARGIN;
                GetRange(segment, reach, originX, originY, STEP, SIZE, out int x0, out int y0, out int x1, out int y1);
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        float distance = (float)segment.GetDistance(originX + x * STEP, originY + y * STEP);
                        int at = y * SIZE + x;
                        float edge = distance - segment.Half;
                        if (distance > reach || edge >= _edges[at]) continue;

                        _edges[at] = edge;
                        picture[at * 4] = ToByte((edge + EDGE_RANGE) / (2.0f * EDGE_RANGE));
                        picture[at * 4 + 1] = ToByte(distance / CENTER_RANGE);
                        picture[at * 4 + 2] = (byte)segment.Kind;
                        isDrawn = true;
                    }
            }
            return isDrawn ? picture : null;
        }

        // ── 정적함수 ─────────────────────────────────────────────────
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
