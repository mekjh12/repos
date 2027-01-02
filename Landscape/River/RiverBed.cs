using System;
using Terrain.Edit;
using Terrain.Streamer;
using Structures;

namespace Landscape
{
    /// <summary>
    /// # 수면에 맞춘 강바닥과 강가 (RiverBed)
    /// 구워 둔 강은 양쪽 물가의 높이가 다르다. 물을 낮은 쪽에 맞추면 높은 쪽 바닥이 드러나고, 높은 쪽에 맞추면 낮은 쪽으로 넘친다
    /// 그래서 존의 고도를 읽을 때마다 강의 지도(`RiverMap`)의 수면에 맞춰 땅을 다듬는다. 원본 파일은 고치지 않는다
    ///
    /// ## 땅의 높이
    /// | 자리 | 높이 |
    /// |---|---|
    /// | 물의 안 | 물가에서 멀어질수록 깊다 (`GetDepth`). 이미 더 깊으면 그대로 둔다 |
    /// | 여울 | `RAPID_DEPTH` 보다 깊지 않게 메운다. 물이 바닥에 걸려 부서지는 곳이고, 걸어서 건널 수 있는 곳이다 |
    /// | 물가의 바깥 | 원래 물가와 수면의 차이만큼 땅을 통째로 옮긴다. 멀어질수록 덜 옮겨 `REACH` 에서 원래 땅이 된다 |
    /// | 수면보다 낮은 바깥 | 수면보다 `LEVEE` 높은 둑을 두고, 그 뒤로 비스듬히 내려간다 |
    ///
    /// - 어느 자리든 그 자리의 지도만 보고 정한다 -> 존마다 따로 다듬어도 경계가 맞는다
    /// > 지도가 없으면 아무것도 하지 않는다. 지도를 처음 만드는 동안에는 원래 땅이 보인다
    /// </summary>
    public sealed class RiverBed : IZoneShaper
    {
        public const float REACH = 12.0f;                   // 물가의 바깥으로 땅이 바뀌는 거리 (m). 집은 물가에서 8 m 넘게 떨어져 있다

        private const int PIXELS = (RiverMap.SIDE - 1) * RiverMap.CELL + 1;     // 고도 한 변의 텍셀 수 (1 m 간격)
        private const float DEPTH = 1.6f;                   // 강바닥을 깎는 깊이의 끝 (m). 구운 강이 더 깊으면 그대로 둔다
        private const float DEPTH_RATE = 0.25f;             // 물가에서 깊어지는 빠르기 (1/m)
        private const float RAPID_DEPTH = 0.55f;            // 여울의 깊이 (m)
        private const float MAX_LOWER = 6.0f;               // 높은 물가를 낮추는 최대 높이 (m)
        private const float MAX_RAISE = 1.0f;               // 낮은 물가를 높이는 최대 높이 (m). 모자라면 둑이 막는다
        private const float LEVEE = 0.3f;                   // 둑이 수면보다 높은 정도 (m)
        private const float LEVEE_RISE = 3.0f;              // 물가에서 둑의 마루까지 (m)
        private const float LEVEE_TOP = 5.0f;               // 둑의 마루가 끝나는 거리 (m)
        private const float LEVEE_SLOPE = 0.25f;            // 둑의 뒤가 내려가는 정도 (1 m 에 이만큼)
        private const float LEVEE_FADE = 8.0f;              // 여기부터 REACH 까지 둑이 원래 땅으로 돌아간다 (m)
        private const float LIP = 0.2f;                     // 물가에 남기는 턱 (m)
        private const float LIP_SLOPE = 0.8f;               // 물가의 바로 바깥이 이보다 가파르면 깎는다 (1 m 에 이만큼)
        private const float LIP_FROM = 2.0f;                // 여기부터 깎은 것을 되돌린다 (m)
        private const float LIP_TO = 7.0f;                  // 여기부터는 깎지 않는다 (m). 절벽은 그대로 둔다

        private volatile RiverMap _map;                     // 강의 지도 (null = 아직 없음)

        /// <summary>강의 지도. 넣으면 올라와 있는 존을 새로 다듬는다. 넣은 지도는 고치지 않는다</summary>
        public RiverMap Map
        {
            get => _map;
            set => _map = value;
        }

        public int GetVersion(int zoneX, int zoneY) => _map?.Find(zoneX, zoneY) != null ? 1 : 0;

        /// <summary>그 자리가 강의 물 위인가. 지도가 없으면 false</summary>
        public bool IsWater(double worldX, double worldY)
        {
            RiverMap map = _map;
            return map != null && map.TrySample((float)worldX, (float)worldY, (PIXELS - 1), out _, out _, out float shore) && shore <= 0.0f;
        }

        public TexelRect Shape(float[] heights, int zoneX, int zoneY)
        {
            RiverMap map = _map;        // 다른 스레드에서 부른다. 도중에 바뀌지 않게 한 번만 읽는다
            RiverMap.Zone zone = map?.Find(zoneX, zoneY);
            if (zone == null || heights == null || heights.Length != PIXELS * PIXELS) return TexelRect.Empty;

            const int CHANNELS = RiverMap.Zone.CHANNELS, ROW = RiverMap.SIDE * CHANNELS;
            float[] data = zone.Data, rapids = RiverRapids.Make(map, zone);
            int left = PIXELS, bottom = PIXELS, right = -1, top = -1;
            for (int y = 0; y < PIXELS; y++)
            {
                int cellY = Math.Min(RiverMap.SIDE - 2, y / RiverMap.CELL);
                float t = y / (float)RiverMap.CELL - cellY;
                for (int x = 0; x < PIXELS; x++)
                {
                    int cellX = Math.Min(RiverMap.SIDE - 2, x / RiverMap.CELL);
                    float s = x / (float)RiverMap.CELL - cellX;
                    int a = cellY * ROW + cellX * CHANNELS;
                    float level = Mix(data, a, s, t);
                    if (float.IsNaN(level)) continue;
                    float shore = Mix(data, a + 3, s, t);
                    if (shore >= REACH) continue;

                    int i = y * PIXELS + x;
                    float height = shore <= 0.0f ? GetBed(heights[i], level, -shore, MixCell(rapids, cellY * RiverMap.SIDE + cellX, s, t)) : GetBank(heights[i], level, Mix(data, a + 4, s, t), shore);
                    if (height == heights[i]) continue;
                    heights[i] = height;
                    left = Math.Min(left, x);
                    right = Math.Max(right, x);
                    bottom = Math.Min(bottom, y);
                    top = y;
                }
            }
            return right < left ? TexelRect.Empty : new TexelRect(left, bottom, right, top);
        }

        /// <summary>물속의 땅 높이 (m)</summary>
        /// <param name="height">원래 땅</param>
        /// <param name="level">수면</param>
        /// <param name="inside">물가에서 안쪽으로 들어간 거리 (m)</param>
        /// <param name="rapid">여울의 세기 (0 ~ 1)</param>
        private static float GetBed(float height, float level, float inside, float rapid)
        {
            float depth = GetDepth(inside), bed = Math.Min(height, level - depth);
            float shallow = level - Math.Min(depth, RAPID_DEPTH);
            return rapid > 0.0f && bed < shallow ? bed + (shallow - bed) * rapid : bed;
        }

        /// <summary>물가에서 안쪽으로 이만큼 들어간 곳의 물 깊이 (m)</summary>
        private static float GetDepth(float inside)
        {
            return DEPTH * (1.0f - (float)Math.Exp(-inside * DEPTH_RATE));
        }

        /// <summary>물가 바깥의 땅 높이 (m)</summary>
        /// <param name="height">원래 땅</param>
        /// <param name="level">수면</param>
        /// <param name="bank">가까운 물가의 원래 높이</param>
        /// <param name="shore">물가까지의 거리 (m)</param>
        private static float GetBank(float height, float level, float bank, float shore)
        {
            float shift = Math.Max(-MAX_LOWER, Math.Min(MAX_RAISE, level - bank));
            float result = height + shift * (1.0f - Step(0.0f, REACH, shore));

            float highest = level + LIP + shore * LIP_SLOPE;
            if (result > highest) result += (highest - result) * (1.0f - Step(LIP_FROM, LIP_TO, shore));

            float lowest = level + LEVEE * Step(0.0f, LEVEE_RISE, shore) - Math.Max(0.0f, shore - LEVEE_TOP) * LEVEE_SLOPE;
            if (result < lowest) result += (lowest - result) * (1.0f - Step(LEVEE_FADE, REACH, shore));
            return result;
        }

        /// <summary>네 칸 사이의 값. 자리가 칸의 위이면 그 칸만 읽는다. 존의 경계에서 이웃 존과 같은 값이 나온다</summary>
        private static float Mix(float[] data, int index, float s, float t)
        {
            const int ROW = RiverMap.SIDE * RiverMap.Zone.CHANNELS;
            float low = t < 1.0f ? MixRow(data, index, s) : 0.0f, high = t > 0.0f ? MixRow(data, index + ROW, s) : 0.0f;
            return low * (1.0f - t) + high * t;
        }

        /// <summary>네 칸 사이의 여울의 세기. 존의 경계에서 이웃 존과 같은 값이 나온다</summary>
        private static float MixCell(float[] rapids, int cell, float s, float t)
        {
            float low = rapids[cell] * (1.0f - s) + rapids[cell + 1] * s, high = rapids[cell + RiverMap.SIDE] * (1.0f - s) + rapids[cell + RiverMap.SIDE + 1] * s;
            return low * (1.0f - t) + high * t;
        }

        private static float MixRow(float[] data, int index, float s)
        {
            if (s <= 0.0f) return data[index];
            if (s >= 1.0f) return data[index + RiverMap.Zone.CHANNELS];
            return data[index] * (1.0f - s) + data[index + RiverMap.Zone.CHANNELS] * s;
        }

        private static float Step(float from, float to, float value)
        {
            float t = Math.Max(0.0f, Math.Min(1.0f, (value - from) / (to - from)));
            return t * t * (3.0f - 2.0f * t);
        }
    }
}
