using Structures;
using System;
using System.Collections.Generic;
using Terrain.Streamer;

namespace Landscape
{
    /// <summary>
    /// # 길을 중간 거리의 그림에 적기 (RoadTileLayer)
    /// `mid_feature.pack` 을 읽은 바로 뒤에 불려, 지운 길을 빼고 새 길을 더한 거리로 고친다
    ///
    /// - 중간 거리의 땅, 마을, 논밭, 다리, 바위, 절벽이 모두 이 그림을 읽으므로 한곳만 고치면 된다
    ///
    /// ## 지우기
    /// 지운 길이 가장 가까웠던 칸만, 남은 길까지의 거리로 다시 잰다. 나머지 칸은 구운 값을 그대로 둔다
    ///
    /// ## 더하기
    /// 대로, 한길, 돌길은 큰길의 채널에, 나머지는 작은 길의 채널에 적는다. 그려지는 폭은 채널마다 하나이므로,
    /// 더 넓거나 좁은 길은 길가의 자리가 맞도록 거리를 그 차이만큼 더하거나 뺀다
    /// </summary>
    public sealed class RoadTileLayer : ITileOverlay
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const int PIXELS = FeatureSdfStreamer.TILE_PIXEL_SIZE;      // 타일 한 변의 텍셀 수
        private const float RANGE = FeatureSdfStreamer.SDF_RANGE;           // 적을 수 있는 가장 먼 거리 (m)
        private const double STEP = OriginalRoads.TILE / (double)(PIXELS - 1);      // 텍셀의 간격 (m)
        private const int MARGIN = (int)(RANGE / STEP) + 1;                 // 타일 밖의 길까지 보는 텍셀 수
        private const int SIDE = PIXELS + 2 * MARGIN;                       // 거리를 재는 네모 한 변의 텍셀 수
        private const float SAME = 1.5f;                                    // 구운 거리와 지운 길까지의 거리가 이만큼 안이면 그 길이 가장 가까웠던 것으로 본다 (m)

        // ── 구조체 ───────────────────────────────────────────────────

        /// <summary>가까운 토막의 번호를 이웃 칸에 넘겨 가며 거리를 재는 네모</summary>
        private sealed class Grid
        {
            public readonly float[] Best = new float[SIDE * SIDE];      // 칸마다 가장 짧은 거리 (m)
            private readonly int[] _near = new int[SIDE * SIDE];        // 그 토막의 번호 (-1 = 없음)
            private readonly List<RoadSegment> _segments;               // 토막
            private readonly double _originX;                           // 첫 칸의 월드 X
            private readonly double _originY;                           // 첫 칸의 월드 Y
            private readonly float _half;                               // 채널의 폭의 절반 (m)
            private readonly bool _isBiased;                            // 폭이 다른 만큼 거리를 고치는가

            public Grid(List<RoadSegment> segments, int tileX, int tileY, float half, bool isBiased)
            {
                _segments = segments;
                _originX = tileX * (double)OriginalRoads.TILE - MARGIN * STEP;
                _originY = tileY * (double)OriginalRoads.TILE - MARGIN * STEP;
                _half = half;
                _isBiased = isBiased;
                for (int i = 0; i < Best.Length; i++)
                {
                    Best[i] = RANGE;
                    _near[i] = -1;
                }
            }

            /// <summary>토막 둘레의 칸을 잰다</summary>
            public void Seed(int index)
            {
                RoadSegment segment = _segments[index];
                int x0 = Math.Max(0, (int)Math.Floor((Math.Min(segment.X0, segment.X1) - _originX) / STEP) - 1), x1 = Math.Min(SIDE - 1, (int)Math.Ceiling((Math.Max(segment.X0, segment.X1) - _originX) / STEP) + 1);
                int y0 = Math.Max(0, (int)Math.Floor((Math.Min(segment.Y0, segment.Y1) - _originY) / STEP) - 1), y1 = Math.Min(SIDE - 1, (int)Math.Ceiling((Math.Max(segment.Y0, segment.Y1) - _originY) / STEP) + 1);
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++) Try(x, y, index);
            }

            /// <summary>한 줄을 양쪽으로 훑으며, 이웃 줄(from = -1 이면 아래, 1 이면 위)과 옆 칸의 토막을 재어 본다</summary>
            public void Sweep(int y, int from)
            {
                int near = (y + from) * SIDE, row = y * SIDE;
                for (int x = 0; x < SIDE; x++)
                {
                    Try(x, y, _near[near + x]);
                    if (x < SIDE - 1) Try(x, y, _near[near + x + 1]);
                    if (x == 0) continue;
                    Try(x, y, _near[near + x - 1]);
                    Try(x, y, _near[row + x - 1]);
                }
                for (int x = SIDE - 2; x >= 0; x--) Try(x, y, _near[row + x + 1]);
            }

            private void Try(int x, int y, int index)
            {
                int at = y * SIDE + x;
                if (index < 0 || _near[at] == index) return;

                RoadSegment segment = _segments[index];
                float distance = (float)segment.GetDistance(_originX + x * STEP, _originY + y * STEP) + (_isBiased ? _half - segment.Half : 0.0f);
                if (distance >= Best[at]) return;
                Best[at] = distance;
                _near[at] = index;
            }
        }

        // ── 멤버변수 ─────────────────────────────────────────────────
        private readonly RoadStore _store;              // 새 길과 지운 자리
        private readonly OriginalRoads _original;       // 원래 길의 선

        // ── 생성자 ───────────────────────────────────────────────────
        public RoadTileLayer(RoadStore store, OriginalRoads original)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _original = original ?? throw new ArgumentNullException(nameof(original));
        }

        // ── 공개함수 ─────────────────────────────────────────────────
        public bool Touches(int tileX, int tileY)
        {
            return _store.FindTile(tileX, tileY) != null;
        }

        /// <summary>길이나 그려지는 폭이 바뀌면 달라진다</summary>
        public int GetVersion(int tileX, int tileY)
        {
            int version = _store.GetTileVersion(tileX, tileY);
            return version == 0 ? 0 : unchecked(version * 1000 + (int)(FeatureDistances.RoadHalf * 10.0f) + 1);
        }

        public void Apply(byte[] tile, int tileX, int tileY)
        {
            RoadZone zone = _store.FindTile(tileX, tileY);
            if (zone == null || tile.Length < FeatureSdfStreamer.RAW_FILE_BYTES) return;

            for (int channel = 0; channel < OriginalRoads.CHANNELS; channel++)
            {
                if (Array.Exists(zone.Erasers, eraser => eraser.Channel == channel)) Erase(tile, zone.Erasers, channel, tileX, tileY);

                List<RoadSegment> made = new List<RoadSegment>();
                foreach (RoadSegment segment in zone.Segments)
                    if (GetChannel(segment.Kind) == channel) made.Add(segment);
                if (made.Count > 0) Add(tile, made, channel, tileX, tileY);
            }
        }

        // ── 비공개함수 ───────────────────────────────────────────────

        private void Erase(byte[] tile, RoadEraser[] erasers, int channel, int tileX, int tileY)
        {
            List<RoadSegment> erased = new List<RoadSegment>(), left = new List<RoadSegment>();
            for (int y = tileY - 1; y <= tileY + 1; y++)
                for (int x = tileX - 1; x <= tileX + 1; x++)
                    foreach (RoadSegment segment in _original.GetSegments(x, y))
                        if (segment.Leg == channel && IsInside(segment, tileX, tileY)) (RoadEraser.IsErased(erasers, segment) ? erased : left).Add(segment);
            if (erased.Count == 0) return;

            float[] toErased = Measure(erased, tileX, tileY, 0.0f, false), toLeft = Measure(left, tileX, tileY, 0.0f, false);
            for (int y = 0; y < PIXELS; y++)
                for (int x = 0; x < PIXELS; x++)
                {
                    int from = (y + MARGIN) * SIDE + x + MARGIN, at = GetOffset(x, y, channel);
                    float baked = Read(tile, at);
                    if (baked < RANGE && toErased[from] <= baked + SAME && toLeft[from] > baked) Write(tile, at, toLeft[from]);
                }
        }

        private static void Add(byte[] tile, List<RoadSegment> made, int channel, int tileX, int tileY)
        {
            float[] distances = Measure(made, tileX, tileY, channel == 2 ? FeatureDistances.PathHalf : FeatureDistances.RoadHalf, true);
            for (int y = 0; y < PIXELS; y++)
                for (int x = 0; x < PIXELS; x++)
                {
                    int at = GetOffset(x, y, channel);
                    float distance = Math.Max(0.0f, distances[(y + MARGIN) * SIDE + x + MARGIN]);
                    if (distance < Read(tile, at)) Write(tile, at, distance);
                }
        }

        // ── 정적함수 ─────────────────────────────────────────────────

        /// <summary>네모의 칸마다 가장 가까운 토막까지의 거리 (m, `RANGE` 까지)</summary>
        /// <param name="half">채널의 폭의 절반</param>
        /// <param name="isBiased">토막의 폭이 채널의 폭과 다른 만큼 거리를 고치는가</param>
        private static float[] Measure(List<RoadSegment> segments, int tileX, int tileY, float half, bool isBiased)
        {
            Grid grid = new Grid(segments, tileX, tileY, half, isBiased);
            for (int i = 0; i < segments.Count; i++) grid.Seed(i);

            // 아래에서 위로, 위에서 아래로 한 번씩
            for (int y = 1; y < SIDE; y++) grid.Sweep(y, -1);
            for (int y = SIDE - 2; y >= 0; y--) grid.Sweep(y, 1);
            return grid.Best;
        }

        /// <summary>타일의 거리에 닿는 토막인가</summary>
        private static bool IsInside(RoadSegment segment, int tileX, int tileY)
        {
            double left = tileX * (double)OriginalRoads.TILE - RANGE, bottom = tileY * (double)OriginalRoads.TILE - RANGE, size = OriginalRoads.TILE + 2.0 * RANGE;
            return Math.Max(segment.X0, segment.X1) > left && Math.Min(segment.X0, segment.X1) < left + size
                && Math.Max(segment.Y0, segment.Y1) > bottom && Math.Min(segment.Y0, segment.Y1) < bottom + size;
        }

        private static int GetChannel(RoadKind kind)
        {
            return kind == RoadKind.Highway || kind == RoadKind.Stone || kind == RoadKind.Great ? 1 : 2;
        }

        private static int GetOffset(int x, int y, int channel)
        {
            return (y * PIXELS + x) * 8 + (channel + 1) * 2;
        }

        private static float Read(byte[] tile, int at)
        {
            return (tile[at] | tile[at + 1] << 8) * (RANGE / ushort.MaxValue);
        }

        private static void Write(byte[] tile, int at, float distance)
        {
            int value = Math.Max(0, Math.Min(ushort.MaxValue, (int)(distance / RANGE * ushort.MaxValue + 0.5f)));
            tile[at] = (byte)value;
            tile[at + 1] = (byte)(value >> 8);
        }
    }
}
