using System;

namespace Structures
{
    /// <summary>
    /// # 여울 (RiverRapids)
    /// 강의 지도에서 물이 가파르게 내려가는 곳을 찾는다. 수면의 거품, 얕은 강바닥(`RiverBed`), 강에 박힌 바위(`RockPlanner`)가 같은 값을 본다
    ///
    /// - 여울의 세기 = 수면의 비탈. `SLOPE_FROM` 에서 0, `SLOPE_TO` 에서 1 이다
    /// - 존의 가장자리는 이웃 존의 수면까지 보고 구한다 -> 맞닿은 두 존의 값이 같다
    /// > 지도의 파일에는 적지 않는다. 쓸 때마다 존 단위로 구한다 (존 하나에 0.1 ms 쯤)
    /// </summary>
    internal static class RiverRapids
    {
        private const int SIDE = RiverMap.SIDE;             // 존 한 변의 칸 수
        private const int CHANNELS = RiverMap.Zone.CHANNELS;        // 칸 하나의 float 수
        private const float SLOPE_FROM = 0.012f;            // 수면이 이보다 가파르면 여울이 시작된다 (1 m 에 내려가는 높이)
        private const float SLOPE_TO = 0.045f;              // 이보다 가파르면 온통 부서진다
        private const float STILL = 0.02f;                  // 이보다 느리면 흐르지 않는 물이다 (m/s)
        private const float FOUND = 0.5f;                   // 여울로 세는 세기 (`Describe`)
        private static readonly string[] DIRECTIONS = { "동", "북동", "북", "북서", "서", "남서", "남", "남동" };      // X 는 동쪽, Y 는 북쪽

        /// <summary>존 하나의 여울의 세기 (0 ~ 1). 칸은 `RiverMap.Zone.Data` 와 같은 차례이다</summary>
        public static float[] Make(RiverMap map, RiverMap.Zone zone)
        {
            float[] strengths = new float[SIDE * SIDE];
            RiverMap.Zone left = map.Find(zone.X - 1, zone.Y), right = map.Find(zone.X + 1, zone.Y);
            RiverMap.Zone below = map.Find(zone.X, zone.Y - 1), above = map.Find(zone.X, zone.Y + 1);
            for (int y = 0; y < SIDE; y++)
            {
                for (int x = 0; x < SIDE; x++)
                {
                    float here = Read(zone, x, y);
                    if (float.IsNaN(here)) continue;
                    int index = (y * SIDE + x) * CHANNELS;
                    if (Math.Abs(zone.Data[index + 1]) + Math.Abs(zone.Data[index + 2]) < STILL) continue;

                    float slopeX = GetSlope(x > 0 ? Read(zone, x - 1, y) : Read(left, SIDE - 2, y), here, x < SIDE - 1 ? Read(zone, x + 1, y) : Read(right, 1, y));
                    float slopeY = GetSlope(y > 0 ? Read(zone, x, y - 1) : Read(below, x, SIDE - 2), here, y < SIDE - 1 ? Read(zone, x, y + 1) : Read(above, x, 1));
                    float t = ((float)Math.Sqrt(slopeX * slopeX + slopeY * slopeY) - SLOPE_FROM) / (SLOPE_TO - SLOPE_FROM);
                    t = Math.Max(0.0f, Math.Min(1.0f, t));
                    strengths[y * SIDE + x] = t * t * (3.0f - 2.0f * t);
                }
            }
            return strengths;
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
            if (rapids == 0) return "여울이 없다";

            int turn = (int)Math.Round(Math.Atan2(foundY, foundX) / (Math.PI * 0.25));
            return $"여울은 물의 {100.0 * rapids / waters:F1}%. 가장 가까운 여울: {DIRECTIONS[(turn + 8) % 8]}쪽 {Math.Sqrt(nearest):F0} m";
        }

        private static float Read(RiverMap.Zone zone, int x, int y)
        {
            return zone == null ? float.NaN : zone.Data[(y * SIDE + x) * CHANNELS];
        }

        /// <summary>양쪽 이웃으로 잰 비탈. 한쪽이 없으면 있는 쪽만 쓴다</summary>
        private static float GetSlope(float before, float here, float after)
        {
            if (float.IsNaN(before)) return float.IsNaN(after) ? 0.0f : (after - here) / RiverMap.CELL;
            return float.IsNaN(after) ? (here - before) / RiverMap.CELL : (after - before) / (2.0f * RiverMap.CELL);
        }
    }
}
