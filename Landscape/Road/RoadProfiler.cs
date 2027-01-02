using Common;
using System;
using System.Buffers;
using System.Collections.Generic;
using Terrain.Streamer;

namespace Landscape
{
    /// <summary>
    /// # 길의 높이 정하기 (RoadProfiler)
    /// 길의 2 m 토막마다 원래 땅(강을 다듬은 땅)의 높이를 재고, 길이 나아가는 쪽의 기울기를 눕힌다
    ///
    /// | 종류 | 가장 큰 기울기 | 더 가파르면 |
    /// |---|---|---|
    /// | 대로, 한길 | 10% | 놓지 못한다 |
    /// | 마을 길, 돌길, 고샅 | 15% | 놓지 못한다 |
    /// | 둑길 | 없음 (땅을 따른다) | 그대로 |
    /// | 산길 | 없음 (땅을 따른다) | 돌계단 (`RoadSteps`) |
    ///
    /// - 깎고 돋우는 것은 `MAX_CUT` 까지이다
    /// - 길의 끝은 땅의 높이(다른 길에 붙으면 그 길의 높이)에 맞춘다
    /// - 강을 건너는 곳은 양쪽 물가를 곧게 잇는다 (다리 자리)
    /// ! 한 번에 한 스레드에서만 쓴다. 길 찾기(`RoadPathFinder`)는 따로 하나를 만든다
    /// </summary>
    public sealed class RoadProfiler
    {
        // ── 상수 ─────────────────────────────────────────────────────
        public const float MAX_CUT = 2.0f;                  // 깎고 돋우는 가장 큰 높이 (m)
        private const float TRAIL_CUT = 1.0f;               // 산길이 땅에서 벗어나는 가장 큰 높이 (m)
        private const int SMOOTH = 4;                       // 앞뒤로 섞는 토막 수
        private const float OVER = 0.1f;                    // 한도를 이만큼 넘으면 너무 가파른 것으로 본다 (m)
        private const float GRADE_OVER = 1.15f;             // 기울기가 한도의 이 배를 넘으면 너무 가파른 것으로 본다
        private const int GRADE_SPAN = 5;                   // 기울기를 재는 길이 (토막 수, 약 10 m)
        private const int PIXELS = Constants.TERRAIN_ZONE_SIZE + 1;     // 고도 타일 한 변의 텍셀 수
        private const int KEPT = 16;                        // 기억해 두는 고도 타일의 수

        // ── 멤버변수 ─────────────────────────────────────────────────
        private readonly TilePackReader _pack;              // 원본 고도 (null = 파일 없음)
        private readonly RiverBed _river;                   // 강
        private readonly Dictionary<(int, int), float[]> _tiles = new Dictionary<(int, int), float[]>();    // 읽은 타일 (null = 없음)
        private RiverMap _map;                              // 타일을 읽을 때의 강의 지도

        // ── 생성자 ───────────────────────────────────────────────────
        /// <param name="elevation">`near_elev.pack`. 없으면 null (길 높이를 정하지 않는다)</param>
        /// <param name="river">강</param>
        public RoadProfiler(TilePackReader elevation, RiverBed river)
        {
            _pack = elevation;
            _river = river;
        }

        // ── 공개함수 ─────────────────────────────────────────────────
        /// <summary>길에 높이를 적는다. 땅을 알 수 없으면 적지 않는다</summary>
        /// <param name="joined">길의 끝이 붙는 다른 길의 높이. 붙는 것이 없으면 null 을 돌려주는 함수</param>
        public void Apply(Road road, Func<double, double, float?> joined)
        {
            IReadOnlyList<RoadSegment> segments = road.Segments;
            int count = segments.Count + 1;
            float[] raw = new float[count], distance = new float[count];
            bool[] isWater = new bool[count];
            for (int i = 0; i < count; i++)
            {
                double x = i == 0 ? segments[0].X0 : segments[i - 1].X1, y = i == 0 ? segments[0].Y0 : segments[i - 1].Y1;
                if (i > 0) distance[i] = distance[i - 1] + (float)GetLength(segments[i - 1]);
                isWater[i] = _river != null && _river.IsWater(x, y);
                float? height = Sample(x, y);
                if (!height.HasValue) return;
                raw[i] = height.Value;
            }
            FillWater(raw, isWater, distance);

            float[] ground = (float[])raw.Clone();
            float? first = joined?.Invoke(segments[0].X0, segments[0].Y0), last = joined?.Invoke(segments[count - 2].X1, segments[count - 2].Y1);
            if (first.HasValue) raw[0] = first.Value;
            if (last.HasValue) raw[count - 1] = last.Value;

            float[] heights = Smooth(raw);
            float grade = GetGrade(road.Kind);
            if (grade > 0.0f)
            {
                Level(heights, distance, grade);
                Pin(heights, distance, raw[0], raw[count - 1], grade);
            }

            float limit = grade > 0.0f ? MAX_CUT : TRAIL_CUT;
            bool[] steep = new bool[road.PointCount - 1];
            for (int i = 0; i < count; i++)
            {
                float low = ground[i] - limit, high = ground[i] + limit;
                if (heights[i] >= low && heights[i] <= high) continue;
                if (grade > 0.0f && !isWater[i] && (heights[i] < low - OVER || heights[i] > high + OVER)) steep[segments[Math.Min(i, count - 2)].Leg] = true;
                heights[i] = Math.Max(low, Math.Min(high, heights[i]));
            }
            if (grade > 0.0f) MarkSteep(segments, heights, distance, grade, steep);
            road.SetHeights(heights, steep);
        }

        /// <summary>강을 다듬은 땅의 높이. 타일이 없으면 null</summary>
        public float? Sample(double worldX, double worldY)
        {
            if (_pack == null) return null;
            RiverMap map = _river?.Map;
            if (map != _map || _tiles.Count >= KEPT)
            {
                _tiles.Clear();
                _map = map;
            }

            const int SIZE = Constants.TERRAIN_ZONE_SIZE;
            int tileX = (int)Math.Floor(worldX / SIZE), tileY = (int)Math.Floor(worldY / SIZE);
            if (!_tiles.TryGetValue((tileX, tileY), out float[] tile)) _tiles.Add((tileX, tileY), tile = ReadTile(tileX, tileY));
            if (tile == null) return null;

            float x = (float)(worldX - tileX * (double)SIZE), y = (float)(worldY - tileY * (double)SIZE);
            int ix = Math.Max(0, Math.Min(PIXELS - 2, (int)x)), iy = Math.Max(0, Math.Min(PIXELS - 2, (int)y));
            float s = x - ix, t = y - iy;
            int at = iy * PIXELS + ix;
            float low = tile[at] * (1.0f - s) + tile[at + 1] * s, high = tile[at + PIXELS] * (1.0f - s) + tile[at + PIXELS + 1] * s;
            return low * (1.0f - t) + high * t;
        }

        // ── 비공개함수 ───────────────────────────────────────────────
        private float[] ReadTile(int tileX, int tileY)
        {
            byte[] bytes = _pack.RentAndRead(tileX, tileY, out int length);
            if (bytes == null) return null;

            float[] heights = null;
            if (length >= PIXELS * PIXELS * sizeof(float))
            {
                heights = new float[PIXELS * PIXELS];
                Buffer.BlockCopy(bytes, 0, heights, 0, heights.Length * sizeof(float));
                _river?.Shape(heights, tileX, tileY);
            }
            ArrayPool<byte>.Shared.Return(bytes);
            return heights;
        }

        // ── 정적함수 ─────────────────────────────────────────────────
        /// <summary>종류마다 가장 큰 기울기. 땅을 따르는 산길과 둑길은 0</summary>
        private static float GetGrade(RoadKind kind)
        {
            switch (kind)
            {
                case RoadKind.Great:
                case RoadKind.Highway: return 0.10f;
                case RoadKind.Alley:
                case RoadKind.Village:
                case RoadKind.Stone: return 0.15f;
                default: return 0.0f;
            }
        }

        private static double GetLength(RoadSegment segment)
        {
            return Math.Sqrt((segment.X1 - segment.X0) * (segment.X1 - segment.X0) + (segment.Y1 - segment.Y0) * (segment.Y1 - segment.Y0));
        }

        /// <summary>물 위의 높이를 양쪽 물가를 곧게 이은 값으로 바꾼다.</summary>
        private static void FillWater(float[] heights, bool[] isWater, float[] distance)
        {
            for (int i = 0; i < heights.Length; i++)
            {
                if (!isWater[i]) continue;

                int end = i;
                while (end < heights.Length && isWater[end]) end++;
                float a = i > 0 ? heights[i - 1] : end < heights.Length ? heights[end] : heights[i];
                float b = end < heights.Length ? heights[end] : a;
                float from = i > 0 ? distance[i - 1] : distance[i], to = end < heights.Length ? distance[end] : distance[heights.Length - 1];
                for (int k = i; k < end; k++) heights[k] = to > from ? a + (b - a) * (distance[k] - from) / (to - from) : a;
                i = end;
            }
        }

        /// <summary>약 10 m 를 두고 잰 기울기가 한도를 넘는 구간을 표시한다 (땅 자체가 가파라 눕힐 수 없던 곳)</summary>
        private static void MarkSteep(IReadOnlyList<RoadSegment> segments, float[] heights, float[] distance, float grade, bool[] steep)
        {
            int count = heights.Length, span = Math.Min(GRADE_SPAN, count - 1);
            for (int i = 0; i + span < count; i++)
            {
                float length = distance[i + span] - distance[i];
                if (length > 0.0f && Math.Abs(heights[i + span] - heights[i]) > length * grade * GRADE_OVER)
                    steep[segments[i + span / 2].Leg] = true;
            }
        }

        /// <summary>앞뒤 토막과 섞어 잔 굴곡을 없앤다. 끝은 그대로 둔다</summary>
        private static float[] Smooth(float[] heights)
        {
            float[] output = (float[])heights.Clone();
            for (int i = 1; i < heights.Length - 1; i++)
            {
                int reach = Math.Min(SMOOTH, Math.Min(i, heights.Length - 1 - i));
                float sum = 0.0f;
                for (int k = i - reach; k <= i + reach; k++) sum += heights[k];
                output[i] = sum / (reach * 2 + 1);
            }
            return output;
        }

        /// <summary>깎기만 한 선과 돋우기만 한 선의 가운데를 고른다. 둘 다 기울기를 지키므로 가운데도 지킨다</summary>
        private static void Level(float[] heights, float[] distance, float grade)
        {
            int count = heights.Length;
            float[] cut = (float[])heights.Clone(), fill = (float[])heights.Clone();
            for (int i = 1; i < count; i++)
            {
                float step = grade * (distance[i] - distance[i - 1]);
                cut[i] = Math.Min(cut[i], cut[i - 1] + step);
                fill[i] = Math.Max(fill[i], fill[i - 1] - step);
            }
            for (int i = count - 2; i >= 0; i--)
            {
                float step = grade * (distance[i + 1] - distance[i]);
                cut[i] = Math.Min(cut[i], cut[i + 1] + step);
                fill[i] = Math.Max(fill[i], fill[i + 1] - step);
            }
            for (int i = 0; i < count; i++) heights[i] = (cut[i] + fill[i]) * 0.5f;
        }

        /// <summary>양 끝을 주어진 높이에 맞춘다. 두 끝의 차이가 너무 크면 곧게 잇는다</summary>
        private static void Pin(float[] heights, float[] distance, float first, float last, float grade)
        {
            int count = heights.Length;
            float total = distance[count - 1];
            for (int i = 0; i < count; i++)
            {
                float s = distance[i];
                float low = Math.Max(first - grade * s, last - grade * (total - s)), high = Math.Min(first + grade * s, last + grade * (total - s));
                if (low <= high) heights[i] = Math.Max(low, Math.Min(high, heights[i]));
                else heights[i] = total > 0.0f ? first + (last - first) * s / total : first;
            }
        }
    }
}
