using System;
using Structures;

namespace Landscape
{
    /// <summary>
    /// # 여울 (RiverRapids)
    /// 강의 지도에서 물이 가파르게 내려가는 곳을 찾는다. 수면의 거품, 얕은 강바닥(`RiverBed`), 강에 박힌 바위(`RockPlanner`)가 같은 값을 본다
    ///
    /// - 여울의 세기 = 흐름을 따라 잰 수면의 비탈. 앞뒤로 `REACH` 칸을 보아, 구운 높이의 잔 층은 여울로 치지 않는다
    /// - 기준은 강마다 다르다. 그 지형의 물에서 **가장 가파른 `SHARE` 만** 여울이다. 온 강이 가파른 산골에서도 여울은 드문드문 있다
    /// - 존의 가장자리는 이웃 존의 수면까지 보고 구한다 -> 맞닿은 두 존의 값이 같다
    /// > 지도의 파일에는 적지 않는다. 쓸 때마다 존 단위로 구한다 (존 하나에 0.1 ms 쯤). 기준은 지도마다 한 번 구한다 (`RiverMap.RapidSlope`)
    /// </summary>
    internal static class RiverRapids
    {
        private const int SIDE = RiverMap.SIDE;             // 존 한 변의 칸 수
        private const int CHANNELS = RiverMap.Zone.CHANNELS;        // 칸 하나의 float 수
        private const int REACH = 3;                        // 비탈을 재는 거리 (칸, 앞뒤로)
        private const float SHARE = 0.05f;                  // 여울이 차지하는 몫. 물의 넓이에 대한 비율
        private const float MIN_SLOPE = 0.012f;             // 여울이 되려면 적어도 이만큼은 가팔라야 한다 (1 m 에 내려가는 높이)
        private const float START = 0.65f;                  // 기준의 이 배부터 물결이 부서지기 시작한다
        private const float FULL = 1.35f;                   // 기준의 이 배에서 온통 부서진다
        private const float STILL = 0.02f;                  // 이보다 느리면 흐르지 않는 물이다 (m/s)
        private const float FOUND = 0.5f;                   // 여울로 세는 세기 (`Describe`). 기준의 비탈에서 이 값이 된다
        private const int BINS = 1000;                      // 비탈을 세는 칸의 수 (한 칸 0.05%)
        private const float BIN_SIZE = 0.0005f;             // 비탈을 세는 칸의 크기
        private static readonly string[] DIRECTIONS = { "동", "북동", "북", "북서", "서", "남서", "남", "남동" };      // X 는 동쪽, Y 는 북쪽

        /// <summary>존 하나의 여울의 세기 (0 ~ 1). 칸은 `RiverMap.Zone.Data` 와 같은 차례이다</summary>
        public static float[] Make(RiverMap map, RiverMap.Zone zone)
        {
            float from = map.RapidSlope * START, to = map.RapidSlope * FULL;
            float[] strengths = new float[SIDE * SIDE];
            RiverMap.Zone[] around = GetAround(map, zone);
            for (int y = 0; y < SIDE; y++)
            {
                for (int x = 0; x < SIDE; x++)
                {
                    float t = (GetSlope(around, x, y) - from) / (to - from);
                    if (!(t > 0.0f)) continue;
                    t = Math.Min(1.0f, t);
                    strengths[y * SIDE + x] = t * t * (3.0f - 2.0f * t);
                }
            }
            return strengths;
        }

        /// <summary>여울의 기준이 되는 비탈. 흐르는 물의 `SHARE` 가 이보다 가파르다</summary>
        public static float FindSlope(RiverMap map)
        {
            long[] counts = CountSlopes(map, out long total);
            return Math.Max(MIN_SLOPE, GetSlopeAt(counts, total, SHARE));
        }

        /// <summary>강에서 여울이 차지하는 몫과 가장 가까운 여울을 적은 글 (콘솔에 보여 준다)</summary>
        /// <param name="worldX">재는 자리 (월드 X)</param>
        /// <param name="worldY">재는 자리 (월드 Y)</param>
        public static string Describe(RiverMap map, float worldX, float worldY)
        {
            const int ZONE = (SIDE - 1) * RiverMap.CELL;
            long waters = 0, rapids = 0;
            double nearest = double.MaxValue, foundX = 0.0, foundY = 0.0;
            foreach (RiverMap.Zone zone in map.Zones)
            {
                float[] strengths = Make(map, zone);
                for (int y = 0; y < SIDE - 1; y++)
                {
                    for (int x = 0; x < SIDE - 1; x++)
                    {
                        int cell = y * SIDE + x;
                        if (float.IsNaN(zone.Data[cell * CHANNELS]) || zone.Data[cell * CHANNELS + 3] >= 0.0f) continue;
                        waters++;
                        if (strengths[cell] < FOUND) continue;

                        rapids++;
                        double dx = zone.X * (double)ZONE + x * RiverMap.CELL - worldX, dy = zone.Y * (double)ZONE + y * RiverMap.CELL - worldY;
                        if (dx * dx + dy * dy >= nearest) continue;
                        nearest = dx * dx + dy * dy;
                        foundX = dx;
                        foundY = dy;
                    }
                }
            }
            long[] counts = CountSlopes(map, out long total);
            string slopes = $"물의 비탈: 가운데 {100.0f * GetSlopeAt(counts, total, 0.5f):F2}%, 위쪽 10% {100.0f * GetSlopeAt(counts, total, 0.1f):F2}%, 여울의 기준 {100.0f * map.RapidSlope:F2}%";
            if (rapids == 0) return "여울이 없다. " + slopes;

            int turn = (int)Math.Round(Math.Atan2(foundY, foundX) / (Math.PI * 0.25));
            return $"여울은 물의 {100.0 * rapids / waters:F1}%. 가장 가까운 여울: {DIRECTIONS[(turn + 8) % 8]}쪽 {Math.Sqrt(nearest):F0} m. {slopes}";
        }

        /// <summary>물의 칸을 비탈에 따라 센다. 칸은 하나씩 걸러 본다</summary>
        private static long[] CountSlopes(RiverMap map, out long total)
        {
            long[] counts = new long[BINS];
            total = 0;
            foreach (RiverMap.Zone zone in map.Zones)
            {
                RiverMap.Zone[] around = GetAround(map, zone);
                for (int y = 0; y < SIDE - 1; y += 2)
                {
                    for (int x = 0; x < SIDE - 1; x += 2)
                    {
                        if (!(zone.Data[(y * SIDE + x) * CHANNELS + 3] < 0.0f)) continue;
                        float slope = GetSlope(around, x, y);
                        if (float.IsNaN(slope)) continue;
                        counts[Math.Max(0, Math.Min(BINS - 1, (int)(slope / BIN_SIZE)))]++;
                        total++;
                    }
                }
            }
            return counts;
        }

        /// <summary>물의 share 만큼이 이보다 가파르다</summary>
        private static float GetSlopeAt(long[] counts, long total, float share)
        {
            long left = (long)(total * share);
            for (int i = BINS - 1; i >= 0; i--)
            {
                left -= counts[i];
                if (left < 0) return (i + 0.5f) * BIN_SIZE;
            }
            return 0.0f;
        }

        /// <summary>존과 둘레의 여덟 존. 가운데가 4 번이다. 없는 존은 null</summary>
        private static RiverMap.Zone[] GetAround(RiverMap map, RiverMap.Zone zone)
        {
            RiverMap.Zone[] around = new RiverMap.Zone[9];
            for (int i = 0; i < 9; i++) around[i] = i == 4 ? zone : map.Find(zone.X + i % 3 - 1, zone.Y + i / 3 - 1);
            return around;
        }

        /// <summary>흐름을 따라 1 m 갈 때 수면이 내려가는 높이. 흐르지 않는 물은 0, 물이 아니면 NaN</summary>
        private static float GetSlope(RiverMap.Zone[] around, int x, int y)
        {
            RiverMap.Zone zone = around[4];
            int index = (y * SIDE + x) * CHANNELS;
            if (float.IsNaN(zone.Data[index])) return float.NaN;

            float flowX = zone.Data[index + 1], flowY = zone.Data[index + 2], speed = (float)Math.Sqrt(flowX * flowX + flowY * flowY);
            if (speed < STILL) return 0.0f;
            return -(GetSlope(around, x, y, 1, 0) * flowX + GetSlope(around, x, y, 0, 1) * flowY) / speed;
        }

        /// <summary>한 방향의 비탈. 앞뒤로 물이 이어진 데까지만 본다</summary>
        private static float GetSlope(RiverMap.Zone[] around, int x, int y, int stepX, int stepY)
        {
            float before = Read(around, x, y), after = before;
            int steps = 0;
            for (int side = -1; side <= 1; side += 2)
            {
                for (int i = 1; i <= REACH; i++)
                {
                    float level = Read(around, x + stepX * side * i, y + stepY * side * i);
                    if (float.IsNaN(level)) break;
                    if (side < 0) before = level;
                    else after = level;
                    steps++;
                }
            }
            return steps == 0 ? 0.0f : (after - before) / (steps * RiverMap.CELL);
        }

        /// <summary>칸의 수면. 존을 벗어나면 이웃 존에서 읽는다</summary>
        private static float Read(RiverMap.Zone[] around, int x, int y)
        {
            int zone = 4;
            if (x < 0) { zone--; x += SIDE - 1; }
            else if (x >= SIDE) { zone++; x -= SIDE - 1; }
            if (y < 0) { zone -= 3; y += SIDE - 1; }
            else if (y >= SIDE) { zone += 3; y -= SIDE - 1; }
            return around[zone] == null ? float.NaN : around[zone].Data[(y * SIDE + x) * CHANNELS];
        }
    }
}
