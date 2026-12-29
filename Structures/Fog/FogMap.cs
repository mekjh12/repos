using System;
using Terrain.Streamer;

namespace Structures
{
    /// <summary>
    /// # 안개의 바닥 지도 (FogMap)
    /// 캐릭터 둘레 약 16 km 의 땅에서 안개가 고이는 곳을 32 m 간격으로 구한다. 셰이더가 텍스처로 읽는다
    ///
    /// | 값 | 내용 |
    /// |---|---|
    /// | 바닥 | 들판에서는 땅의 높이, 강에서는 수면. 비탈에서는 둘레의 낮은 땅이라 산에는 안개가 끼지 않는다 |
    /// | 땅 | 안개가 고이는 정도. 골짜기와 들판은 1, 높은 곳의 평평한 땅은 0 |
    /// | 강 | 강에 가까운 정도 |
    ///
    /// - 땅은 `mid_elev_low.pack` (32 m 간격)에서, 강은 `RiverMap` 에서 읽는다
    /// > 백그라운드에서 만든다. 파일만 읽는다
    /// </summary>
    public sealed class FogMap
    {
        public const int SIDE = 512;                    // 한 변의 칸 수
        public const int CELL = 32;                     // 칸의 간격 (m)
        public const int CHANNELS = 4;                  // 칸 하나의 값의 수 (바닥, 땅, 강, 남김)
        private const int TILE_PIXELS = 33;             // 고도 타일 한 변의 텍셀 수
        private const int TILE_CELLS = TILE_PIXELS - 1; // 고도 타일 한 변의 칸 수
        private const int FLOOR_REACH = 3;              // 낮은 땅을 찾는 거리 (칸)
        private const float FLAT_RISE = 4.0f;           // 둘레의 낮은 땅에서 이만큼까지는 들판이다. 땅의 높이를 바닥으로 한다 (m)
        private const float SLOPE_RISE = 16.0f;         // 이보다 높으면 비탈이다. 둘레의 낮은 땅을 바닥으로 한다 (m)
        private const int REGION_REACH = 40;            // 이 둘레에서 가장 낮은 곳과 견주어 높은 땅인지 본다 (칸)
        private const float VALLEY_RISE = 25.0f;        // 가장 낮은 곳에서 이만큼까지는 안개가 다 고인다 (m)
        private const float HIGH_RISE = 75.0f;          // 이보다 높으면 고이지 않는다 (m)
        private const int WET_CELLS = 24;               // 칸 하나(4 m 칸 64개)에 물이 이만큼이면 강으로 본다
        private const int EDGE = 24;                    // 지도의 가장자리에서 안개를 줄이는 폭 (칸)

        /// <summary>왼쪽 아래 칸의 월드 X (m)</summary>
        public int OriginX { get; }

        /// <summary>왼쪽 아래 칸의 월드 Y (m)</summary>
        public int OriginY { get; }

        /// <summary>칸마다 값 넷</summary>
        public float[] Data { get; }

        private FogMap(int originX, int originY, float[] data)
        {
            OriginX = originX;
            OriginY = originY;
            Data = data;
        }

        /// <summary>
        /// 지도를 만든다.
        /// </summary>
        /// <param name="elevation">`mid_elev_low.pack`</param>
        /// <param name="river">강의 지도. 아직 없으면 null</param>
        /// <param name="centerTileX">가운데의 고도 타일 X</param>
        /// <param name="centerTileY">가운데의 고도 타일 Y</param>
        public static FogMap Make(TilePackReader elevation, RiverMap river, int centerTileX, int centerTileY)
        {
            if (elevation == null) throw new ArgumentNullException(nameof(elevation));

            int tiles = SIDE / TILE_CELLS;
            int originX = (centerTileX - tiles / 2) * TILE_CELLS, originY = (centerTileY - tiles / 2) * TILE_CELLS;       // 칸으로 센 자리
            float[] ground = ReadGround(elevation, originX / TILE_CELLS, originY / TILE_CELLS, tiles);
            float[] wet = ReadWater(river, originX, originY, ground);

            // 들판은 땅을 따라가고 비탈은 둘레의 낮은 땅을 따라간다. 땅이 없는 곳은 가까운 땅의 값을 받는다
            float[] floor = Spread(ground, FLOOR_REACH, false);
            float[] region = Spread(floor, REGION_REACH, false);
            float[] surface = Spread(floor, FLOOR_REACH, true);     // 좁은 언덕만 깎인 땅
            for (int i = 0; i < floor.Length; i++) floor[i] += (surface[i] - floor[i]) * (1.0f - SmoothStep(FLAT_RISE, SLOPE_RISE, surface[i] - floor[i]));
            Fill(floor, region);
            Blur(floor, FLOOR_REACH);
            Fill(region, region);
            Blur(region, REGION_REACH / 2);
            Blur(wet, 1);
            Blur(wet, 1);

            float[] data = new float[SIDE * SIDE * CHANNELS];
            for (int y = 0; y < SIDE; y++)
            {
                for (int x = 0; x < SIDE; x++)
                {
                    int i = y * SIDE + x;
                    int border = Math.Min(Math.Min(x, y), Math.Min(SIDE - 1 - x, SIDE - 1 - y));
                    float edge = float.IsNaN(ground[i]) ? 0.0f : SmoothStep(0.0f, EDGE, border);
                    data[i * CHANNELS] = floor[i];
                    data[i * CHANNELS + 1] = edge * (1.0f - SmoothStep(VALLEY_RISE, HIGH_RISE, floor[i] - region[i]));
                    data[i * CHANNELS + 2] = edge * Math.Min(1.0f, wet[i] * 1.4f);
                }
            }
            return new FogMap(originX * CELL, originY * CELL, data);
        }

        /// <summary>땅의 높이를 읽는다. 타일이 없는 곳은 NaN</summary>
        private static float[] ReadGround(TilePackReader elevation, int tileX, int tileY, int tiles)
        {
            float[] ground = new float[SIDE * SIDE];
            for (int i = 0; i < ground.Length; i++) ground[i] = float.NaN;

            float[] heights = new float[TILE_PIXELS * TILE_PIXELS];
            byte[] bytes = new byte[Math.Max(elevation.TileBytes, heights.Length * sizeof(float))];
            for (int ty = 0; ty < tiles; ty++)
            {
                for (int tx = 0; tx < tiles; tx++)
                {
                    if (!elevation.HasTile(tileX + tx, tileY + ty) || !elevation.TryRead(tileX + tx, tileY + ty, bytes)) continue;

                    Buffer.BlockCopy(bytes, 0, heights, 0, heights.Length * sizeof(float));
                    for (int y = 0; y < TILE_CELLS; y++)
                        Array.Copy(heights, y * TILE_PIXELS, ground, (ty * TILE_CELLS + y) * SIDE + tx * TILE_CELLS, TILE_CELLS);
                }
            }
            return ground;
        }

        /// <summary>강인 칸을 적고, 그 칸의 땅을 수면의 높이로 바꾼다.</summary>
        private static float[] ReadWater(RiverMap river, int originX, int originY, float[] ground)
        {
            float[] wet = new float[SIDE * SIDE];
            if (river == null) return wet;

            const int STEP = CELL / RiverMap.CELL;                  // 칸 하나에 들어가는 강의 칸 수 (한 변)
            const int ZONE_CELLS = (RiverMap.SIDE - 1) / STEP;      // 존 한 변의 칸 수
            foreach (RiverMap.Zone zone in river.Zones)
            {
                int left = zone.X * ZONE_CELLS - originX, bottom = zone.Y * ZONE_CELLS - originY;
                if (left < 0 || bottom < 0 || left + ZONE_CELLS > SIDE || bottom + ZONE_CELLS > SIDE) continue;

                for (int y = 0; y < ZONE_CELLS; y++)
                {
                    for (int x = 0; x < ZONE_CELLS; x++)
                    {
                        int count = 0;
                        float level = 0.0f;
                        for (int v = 0; v < STEP; v++)
                        {
                            for (int u = 0; u < STEP; u++)
                            {
                                int index = ((y * STEP + v) * RiverMap.SIDE + x * STEP + u) * RiverMap.Zone.CHANNELS;
                                if (float.IsNaN(zone.Data[index]) || zone.Data[index + 3] >= 0.0f) continue;
                                level += zone.Data[index];
                                count++;
                            }
                        }
                        if (count == 0) continue;

                        int cell = (bottom + y) * SIDE + left + x;
                        wet[cell] = Math.Min(1.0f, count / (float)WET_CELLS);
                        if (count * 2 >= WET_CELLS) ground[cell] = level / count;       // 강바닥이 아니라 수면에서 잰다
                    }
                }
            }
            return wet;
        }

        /// <summary>reach 칸 안에서 가장 낮은 값, isHighest 이면 가장 높은 값. NaN 은 건너뛴다</summary>
        private static float[] Spread(float[] source, int reach, bool isHighest)
        {
            float[] rows = new float[source.Length], result = new float[source.Length];
            for (int y = 0; y < SIDE; y++) Slide(source, y * SIDE, 1, rows, reach, isHighest);
            for (int x = 0; x < SIDE; x++) Slide(rows, x, SIDE, result, reach, isHighest);
            return result;
        }

        /// <summary>한 줄에서 앞뒤로 reach 칸 안의 가장 낮은(또는 높은) 값을 구한다. 폭과 상관없이 한 칸에 드는 일이 같다</summary>
        private static void Slide(float[] source, int start, int stride, float[] result, int reach, bool isHighest)
        {
            int[] queue = new int[SIDE];        // 답의 후보. 앞의 것이 가장 낮다 (또는 높다)
            float sign = isHighest ? -1.0f : 1.0f;
            int head = 0, tail = 0;
            for (int i = 0; i < SIDE + reach; i++)
            {
                if (i < SIDE)
                {
                    float value = source[start + i * stride];
                    if (!float.IsNaN(value))
                    {
                        while (tail > head && source[start + queue[tail - 1] * stride] * sign >= value * sign) tail--;
                        queue[tail++] = i;
                    }
                }
                int target = i - reach;
                if (target < 0) continue;

                while (head < tail && queue[head] < target - reach) head++;
                result[start + target * stride] = head < tail ? source[start + queue[head] * stride] : float.NaN;
            }
        }

        /// <summary>비어 있는 칸을 다른 값으로 채운다. 거기도 비어 있으면 지도에서 가장 낮은 값으로 채운다</summary>
        private static void Fill(float[] values, float[] others)
        {
            float lowest = float.MaxValue;
            for (int i = 0; i < others.Length; i++) if (!float.IsNaN(others[i])) lowest = Math.Min(lowest, others[i]);
            if (lowest == float.MaxValue) lowest = 0.0f;
            for (int i = 0; i < values.Length; i++) if (float.IsNaN(values[i])) values[i] = float.IsNaN(others[i]) ? lowest : others[i];
        }

        /// <summary>앞뒤로 reach 칸의 평균으로 고른다. 두 번 하여 모난 곳을 없앤다</summary>
        private static void Blur(float[] values, int reach)
        {
            float[] line = new float[SIDE];
            for (int pass = 0; pass < 2; pass++)
            {
                for (int y = 0; y < SIDE; y++) BlurLine(values, y * SIDE, 1, line, reach);
                for (int x = 0; x < SIDE; x++) BlurLine(values, x, SIDE, line, reach);
            }
        }

        private static void BlurLine(float[] values, int start, int stride, float[] line, int reach)
        {
            double sum = 0.0;
            for (int i = -reach; i <= reach; i++) sum += values[start + Clamp(i) * stride];
            for (int i = 0; i < SIDE; i++)
            {
                line[i] = (float)(sum / (reach * 2 + 1));
                sum += values[start + Clamp(i + reach + 1) * stride] - values[start + Clamp(i - reach) * stride];
            }
            for (int i = 0; i < SIDE; i++) values[start + i * stride] = line[i];
        }

        private static int Clamp(int i) => Math.Max(0, Math.Min(SIDE - 1, i));

        private static float SmoothStep(float from, float to, float value)
        {
            float t = Math.Max(0.0f, Math.Min(1.0f, (value - from) / (to - from)));
            return t * t * (3.0f - 2.0f * t);
        }
    }
}
