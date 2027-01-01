using Common;
using System;
using System.Collections.Generic;
using Terrain.Edit;
using Terrain.Streamer;

namespace KoreaVillage
{
    /// <summary>
    /// # 배미에 맞춰 땅 닦기 (FarmGround)
    /// 존 하나의 고도를 배미의 바닥에 맞추고, 땅 셰이더가 읽을 논밭 그림을 만든다. 어느 스레드에서 불러도 된다
    ///
    /// ## 땅의 높이
    /// | 자리 | 높이 |
    /// |---|---|
    /// | 배미의 안 | 제 바닥. 논은 둑에서 멀어지면 `PADDY_SINK` 만큼 더 낮다. 더 높은 이웃이 있으면 이웃의 둘레에서 `BANK_SLOPE` 로 내려온다 |
    /// | 배미의 밖 | 원래 땅. 둘레에서 `BANK_SLOPE` 보다 가파르지 않게 깎거나 돋운다 |
    /// | 논의 둘레 | 위의 높이에 둑을 더한다 |
    ///
    /// - 어느 자리든 그 자리와 배미만 보고 정한다 -> 존마다 따로 닦아도 경계가 맞는다
    /// ! 같은 원본에는 언제나 같은 결과가 나와야 한다. 화면(`ZoneStreamer`)과 마을 놓기(`PackHeightField`)가 이 함수를 함께 쓴다
    ///
    /// ## 논밭 그림 (RGBA8, 0.5 m 간격, 코너 정렬)
    /// - R : 가장 가까운 둘레까지의 거리 (0 ~ `EDGE_RANGE`)
    /// - G : 논이면 1,  B : 밭이면 1. 배미의 안이라도 윗배미에서 내려온 비탈이면 둘 다 0 이다 (풀이 덮는다)
    /// - A : 이랑의 방향 (위 5 비트), 땅빛 (아래 3 비트)
    /// </summary>
    public static class FarmGround
    {
        private const int PICTURE_PIXELS = ZoneStreamer.LAND_PICTURE_PIXELS;   // 논밭 그림 한 변의 텍셀 수
        public const float SHAPE_REACH = 5.0f;          // 배미의 밖으로 땅이 바뀌는 거리 (m)
        public const float BANK_SLOPE = 0.7f;           // 배미 사이와 둘레의 비탈 (1 m 에 이만큼 오르내린다)
        public const float EDGE_RANGE = 4.0f;           // 그림에 적는 가장 먼 거리 (m). inc_farm_ground.glsl 과 같게

        private const int HEIGHT_PIXELS = Constants.TERRAIN_ZONE_SIZE + 1;      // 고도 한 변의 텍셀 수 (1 m 간격)
        private const float BANK_ROUND = 0.45f;         // 비탈의 발치를 둥글리는 높이 (m). 고도가 1 m 간격이라 꺾인 채로 두면 톱니가 보인다
        private const float RIDGE_HEIGHT = 0.26f;       // 논둑이 배미의 높이에서 솟는 높이 (m)
        private const float RIDGE_TOP = 0.35f;          // 논둑의 마루 폭의 절반 (m)
        private const float RIDGE_REACH = 1.30f;        // 논둑이 끝나고 논바닥이 시작하는 거리 (m). 고도가 1 m 간격이라 이보다 좁으면 둑이 끊어져 보인다
        private const float PADDY_SINK = 0.24f;         // 논바닥이 배미의 높이보다 낮은 깊이 (m). 둑의 높이와 더한 것이 눈에 보이는 둑의 높이이다
        private const float PADDY_RIDGE = 0.42f;        // 풀이 덮은 논둑의 폭의 절반 (m). inc_farm_ground.glsl 의 uPaddyRidge 와 같게
        private const float FIELD_RIDGE = 0.30f;        // 풀이 덮은 밭둑의 폭의 절반 (m). inc_farm_ground.glsl 의 uFieldRidge 와 같게
        private const float BANK_COVER = 0.06f;         // 비탈이 제 바닥보다 이만큼 높은 곳부터 풀이 덮는다 (m)

        [ThreadStatic] private static float[] _low;     // 이보다 낮을 수 없는 높이 (스레드마다 하나, 재사용)
        [ThreadStatic] private static float[] _high;    // 이보다 높을 수 없는 높이. 배미의 안은 NaN
        [ThreadStatic] private static float[] _ridge;   // 둑의 높이
        [ThreadStatic] private static float[] _floors;  // 그림의 텍셀마다 제 바닥의 높이
        [ThreadStatic] private static float[] _banks;   // 그림의 텍셀마다 이웃에서 내려온 비탈의 높이

        /// <summary>존의 고도를 배미에 맞춰 닦고, 바뀐 범위를 돌려준다. 배미가 없으면 비어 있다.</summary>
        /// <param name="heights">고도 (257 x 257, 1 m 간격, 코너 정렬)</param>
        /// <param name="zoneX">존 X</param>
        /// <param name="zoneY">존 Y</param>
        /// <param name="plots">존에 닿는 배미</param>
        public static TexelRect Shape(float[] heights, int zoneX, int zoneY, FarmPlot[] plots)
        {
            const int COUNT = HEIGHT_PIXELS * HEIGHT_PIXELS;
            if (heights == null || heights.Length != COUNT) throw new ArgumentException("고도의 크기가 다릅니다", nameof(heights));

            if (_low == null)
            {
                _low = new float[COUNT];
                _high = new float[COUNT];
                _ridge = new float[COUNT];
            }
            float[] low = _low, high = _high, ridge = _ridge;
            for (int i = 0; i < COUNT; i++)
            {
                low[i] = float.MinValue;
                high[i] = float.MaxValue;
                ridge[i] = 0.0f;
            }

            int left = HEIGHT_PIXELS, bottom = HEIGHT_PIXELS, right = -1, top = -1;
            foreach (FarmPlot plot in plots)
            {
                float originX = (float)(plot.X - zoneX * (double)Constants.TERRAIN_ZONE_SIZE);
                float originY = (float)(plot.Y - zoneY * (double)Constants.TERRAIN_ZONE_SIZE);
                int x0 = Math.Max(0, (int)Math.Ceiling(originX + plot.MinX - SHAPE_REACH)), x1 = Math.Min(HEIGHT_PIXELS - 1, (int)Math.Floor(originX + plot.MaxX + SHAPE_REACH));
                int y0 = Math.Max(0, (int)Math.Ceiling(originY + plot.MinY - SHAPE_REACH)), y1 = Math.Min(HEIGHT_PIXELS - 1, (int)Math.Floor(originY + plot.MaxY + SHAPE_REACH));
                if (x0 > x1 || y0 > y1) continue;

                left = Math.Min(left, x0);
                right = Math.Max(right, x1);
                bottom = Math.Min(bottom, y0);
                top = Math.Max(top, y1);
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        float dx = x - originX, dy = y - originY;
                        float edge = plot.GetEdgeDistance(dx, dy, out bool isInside);
                        if (!isInside && edge > SHAPE_REACH) continue;

                        int i = y * HEIGHT_PIXELS + x;
                        float floor = GetFloor(plot, dx, dy, edge, isInside), drop = isInside ? 0.0f : edge * BANK_SLOPE;
                        low[i] = low[i] == float.MinValue ? floor - drop : GetRoundMax(low[i], floor - drop);
                        if (isInside) high[i] = float.NaN;
                        else if (floor + drop < high[i]) high[i] = floor + drop;       // NaN 은 그대로 남는다
                        if (plot.Kind == FarmKind.Paddy && edge < RIDGE_REACH)
                            ridge[i] = Math.Max(ridge[i], RIDGE_HEIGHT * (1.0f - GetRidgeFall(edge)));
                    }
            }
            if (right < left) return new TexelRect(0, 0, -1, -1);

            for (int y = bottom; y <= top; y++)
                for (int x = left; x <= right; x++)
                {
                    int i = y * HEIGHT_PIXELS + x;
                    if (low[i] == float.MinValue) continue;
                    float height = float.IsNaN(high[i]) ? low[i] : Math.Max(low[i], Math.Min(heights[i], high[i]));
                    heights[i] = height + ridge[i];
                }
            return new TexelRect(left, bottom, right, top);
        }

        /// <summary>배미의 바닥 높이 (m). 논은 둑의 안쪽이 낮다</summary>
        private static float GetFloor(FarmPlot plot, float dx, float dy, float edge, bool isInside)
        {
            float height = plot.GetHeight(dx, dy);
            return isInside && plot.Kind == FarmKind.Paddy ? height - PADDY_SINK * GetRidgeFall(edge) : height;
        }

        /// <summary>둑의 마루에서 논바닥까지 내려온 정도 (0 = 마루, 1 = 바닥)</summary>
        private static float GetRidgeFall(float edge)
        {
            float t = Math.Max(0.0f, Math.Min(1.0f, (edge - RIDGE_TOP) / (RIDGE_REACH - RIDGE_TOP)));
            return t * t * (3.0f - 2.0f * t);
        }

        /// <summary>둘 가운데 큰 값. 비슷하면 조금 더 커서, 만나는 곳이 둥글다.</summary>
        private static float GetRoundMax(float a, float b)
        {
            float near = Math.Max(BANK_ROUND - Math.Abs(a - b), 0.0f) / BANK_ROUND;
            return Math.Max(a, b) + near * near * BANK_ROUND * 0.25f;
        }

        /// <summary>존 하나의 논밭 그림을 만든다. 배미가 하나도 닿지 않으면 null.</summary>
        /// <param name="zoneX">존 X</param>
        /// <param name="zoneY">존 Y</param>
        /// <param name="plots">존에 닿는 배미</param>
        public static byte[] DrawPicture(int zoneX, int zoneY, FarmPlot[] plots)
        {
            const float SPACING = 0.5f;     // 텍셀 간격 (m)
            byte[] picture = null;
            float[] floors = null, banks = null;     // 제 바닥의 높이와, 이웃에서 내려온 비탈의 높이
            foreach (FarmPlot plot in plots)
            {
                float originX = (float)(plot.X - zoneX * (double)Constants.TERRAIN_ZONE_SIZE);
                float originY = (float)(plot.Y - zoneY * (double)Constants.TERRAIN_ZONE_SIZE);
                int x0 = Math.Max(0, (int)Math.Ceiling((originX + plot.MinX - EDGE_RANGE) / SPACING)), x1 = Math.Min(PICTURE_PIXELS - 1, (int)Math.Floor((originX + plot.MaxX + EDGE_RANGE) / SPACING));
                int y0 = Math.Max(0, (int)Math.Ceiling((originY + plot.MinY - EDGE_RANGE) / SPACING)), y1 = Math.Min(PICTURE_PIXELS - 1, (int)Math.Floor((originY + plot.MaxY + EDGE_RANGE) / SPACING));
                if (x0 > x1 || y0 > y1) continue;

                if (picture == null)
                {
                    picture = new byte[PICTURE_PIXELS * PICTURE_PIXELS * 4];
                    for (int i = 0; i < picture.Length; i += 4) picture[i] = 255;
                    if (_floors == null)
                    {
                        _floors = new float[PICTURE_PIXELS * PICTURE_PIXELS];
                        _banks = new float[PICTURE_PIXELS * PICTURE_PIXELS];
                    }
                    floors = _floors;
                    banks = _banks;
                    for (int i = 0; i < floors.Length; i++)
                    {
                        floors[i] = float.MaxValue;
                        banks[i] = float.MinValue;
                    }
                }
                byte look = (byte)(plot.Direction << 3 | plot.Tone);
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        float dx = x * SPACING - originX, dy = y * SPACING - originY;
                        float edge = plot.GetEdgeDistance(dx, dy, out bool isInside);
                        int texel = y * PICTURE_PIXELS + x, i = texel * 4;
                        byte distance = (byte)(Math.Min(edge / EDGE_RANGE, 1.0f) * 255.0f + 0.5f);
                        if (distance < picture[i]) picture[i] = distance;
                        if (!isInside)
                        {
                            banks[texel] = Math.Max(banks[texel], plot.GetHeight(dx, dy) - edge * BANK_SLOPE);
                            continue;
                        }

                        floors[texel] = GetFloor(plot, dx, dy, edge, true);
                        picture[i + 1] = plot.Kind == FarmKind.Paddy ? (byte)255 : (byte)0;
                        picture[i + 2] = plot.Kind == FarmKind.Dry ? (byte)255 : (byte)0;
                        picture[i + 3] = look;
                    }
            }
            if (picture == null) return null;

            for (int texel = 0; texel < floors.Length; texel++)
                if (banks[texel] > floors[texel] + BANK_COVER) picture[texel * 4 + 1] = picture[texel * 4 + 2] = 0;
            return picture;
        }

        /// <summary>
        /// 먼 땅에 칠할 성긴 그림에 논밭을 그린다. 1 m 마다 살펴, 텍셀에서 흙이 덮는 넓이의 비율을 적는다.
        /// 둑과 비탈은 뺀다. 규칙은 `DrawPicture` 와 같다
        /// </summary>
        /// <param name="left">그림의 왼쪽 끝 (월드 X)</param>
        /// <param name="bottom">그림의 아래 끝 (월드 Y)</param>
        /// <param name="plots">그림에 닿는 배미</param>
        /// <param name="page">채울 그림 (RGBA8). R = 논, G = 밭, A = 가장 넓은 배미의 땅빛 번호 (`IWorkedLand.DrawFar` 의 규칙). B 는 건드리지 않는다</param>
        /// <param name="pixels">그림 한 변의 텍셀 수</param>
        /// <param name="texel">텍셀의 크기 (m, 정수)</param>
        public static void DrawCover(double left, double bottom, IEnumerable<FarmPlot> plots, byte[] page, int pixels, int texel)
        {
            int side = pixels * texel;
            float[] floors = new float[side * side], banks = new float[side * side];
            byte[] soils = new byte[side * side];       // 0 = 흙 없음, 아니면 종류 × 8 + 땅빛
            for (int i = 0; i < floors.Length; i++)
            {
                floors[i] = float.MaxValue;
                banks[i] = float.MinValue;
            }

            foreach (FarmPlot plot in plots)
            {
                float originX = (float)(plot.X - left) - 0.5f, originY = (float)(plot.Y - bottom) - 0.5f;       // 1 m 칸의 가운데에서 잰다
                int x0 = Math.Max(0, (int)Math.Ceiling(originX + plot.MinX - EDGE_RANGE)), x1 = Math.Min(side - 1, (int)Math.Floor(originX + plot.MaxX + EDGE_RANGE));
                int y0 = Math.Max(0, (int)Math.Ceiling(originY + plot.MinY - EDGE_RANGE)), y1 = Math.Min(side - 1, (int)Math.Floor(originY + plot.MaxY + EDGE_RANGE));
                float ridge = plot.Kind == FarmKind.Paddy ? PADDY_RIDGE : FIELD_RIDGE;
                byte soil = (byte)((int)plot.Kind * 8 + plot.Tone);
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        float dx = x - originX, dy = y - originY;
                        float edge = plot.GetEdgeDistance(dx, dy, out bool isInside);
                        int i = y * side + x;
                        if (!isInside)
                        {
                            if (edge <= EDGE_RANGE) banks[i] = Math.Max(banks[i], plot.GetHeight(dx, dy) - edge * BANK_SLOPE);
                            continue;
                        }
                        floors[i] = GetFloor(plot, dx, dy, edge, true);
                        soils[i] = edge > ridge ? soil : (byte)0;
                    }
            }

            int[] counts = new int[32];     // 텍셀 하나에서 종류와 땅빛마다의 칸 수
            for (int y = 0; y < pixels; y++)
                for (int x = 0; x < pixels; x++)
                {
                    Array.Clear(counts, 0, counts.Length);
                    int paddy = 0, dry = 0, best = 0;
                    for (int j = 0; j < texel; j++)
                        for (int k = 0; k < texel; k++)
                        {
                            int i = (y * texel + j) * side + x * texel + k, soil = soils[i];
                            if (soil == 0 || banks[i] > floors[i] + BANK_COVER) continue;
                            if (soil >> 3 == (int)FarmKind.Paddy) paddy++;
                            else dry++;
                            if (++counts[soil] > counts[best]) best = soil;
                        }
                    if (best == 0) continue;

                    int index = (y * pixels + x) * 4, all = texel * texel;
                    page[index] = (byte)(paddy * 255 / all);
                    page[index + 1] = (byte)(dry * 255 / all);
                    page[index + 3] = (byte)((best & 7) * 32 + 16);
                }
        }
    }
}