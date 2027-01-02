using Common;
using System;
using Terrain.Edit;
using Terrain.Streamer;

namespace Landscape
{
    /// <summary>
    /// # 길에 맞춰 땅 다듬기 (RoadShaper)
    /// 놓은 길의 폭 안에서 옆 기울기를 눕히고, 길 높이(`RoadProfiler`)에 맞춰 깎고 돋운다. 원본 파일은 고치지 않는다
    ///
    /// | 자리 | 높이 |
    /// |---|---|
    /// | 길바닥 (`core` 안) | 길 높이 |
    /// | 그 바깥 | 길 높이에서 비탈 `BATTER` 안으로 원래 땅을 자른다 |
    /// | `BANK_REACH` 의 끝 1 m | 원래 땅으로 돌아간다 |
    ///
    /// - 두 길이 만나는 곳은 가까운 길을 더 많이 따르도록 높이를 섞는다. 사이에 턱이 지지 않는다
    /// - 원래 길(지도의 길)은 다듬지 않는다. 강의 물 위도 다듬지 않는다
    /// > 여러 스레드에서 함께 부른다. 그 자리에 닿는 길만 보고 정하므로 존의 경계가 맞는다
    /// </summary>
    public sealed class RoadShaper : IZoneShaper
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const int PIXELS = Constants.TERRAIN_ZONE_SIZE + 1;     // 고도 한 변의 텍셀 수
        private const float CORE_MIN = 0.75f;               // 좁은 길도 이만큼은 눕힌다 (폭의 절반, m)
        private const float SHOULDER = 0.5f;                // 길가 밖으로 더 눕히는 거리 (m)
        private const float BATTER = 0.75f;                 // 깎고 돋운 옆의 비탈 (1 m 에 이만큼)
        private const float BANK_REACH = 5.0f;              // 길바닥 밖으로 땅이 바뀌는 거리 (m). RoadStore.ZONE_MARGIN 안이어야 한다
        private const float WEIGHT_NEAR = 0.5f;             // 높이를 섞을 때 길 가운데에서도 더하는 거리 (m)

        // ── 멤버변수 ─────────────────────────────────────────────────
        private readonly RoadStore _store;                  // 놓은 길
        private readonly RiverBed _river;                   // 강
        [ThreadStatic] private static float[] _edges;       // 텍셀마다의 길바닥 끝까지의 거리 (스레드마다 재사용)
        [ThreadStatic] private static float[] _targets;     // 텍셀마다의 길 높이 (무게를 곱해 더한 것)
        [ThreadStatic] private static float[] _weights;     // 텍셀마다의 무게의 합
        [ThreadStatic] private static float[] _own;         // 텍셀마다의 지금 보는 길까지의 거리
        [ThreadStatic] private static float[] _ownTargets;  // 그 길의 높이

        // ── 생성자 ───────────────────────────────────────────────────
        public RoadShaper(RoadStore store, RiverBed river)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _river = river;
        }

        // ── 공개함수 ─────────────────────────────────────────────────
        public int GetVersion(int zoneX, int zoneY)
        {
            return _store.GetVersion(zoneX, zoneY);
        }

        public TexelRect Shape(float[] heights, int zoneX, int zoneY)
        {
            RoadZone zone = _store.FindZone(zoneX, zoneY);
            if (zone == null || zone.Segments.Length == 0 || heights == null || heights.Length != PIXELS * PIXELS) return TexelRect.Empty;

            double originX = zoneX * (double)Constants.TERRAIN_ZONE_SIZE, originY = zoneY * (double)Constants.TERRAIN_ZONE_SIZE;
            float[] edges = _edges ?? (_edges = new float[PIXELS * PIXELS]), targets = _targets ?? (_targets = new float[PIXELS * PIXELS]);
            float[] weights = _weights ?? (_weights = new float[PIXELS * PIXELS]), own = _own ?? (_own = new float[PIXELS * PIXELS]);
            float[] ownTargets = _ownTargets ?? (_ownTargets = new float[PIXELS * PIXELS]);
            for (int i = 0; i < edges.Length; i++)
            {
                edges[i] = own[i] = float.MaxValue;
                targets[i] = weights[i] = 0.0f;
            }

            RoadSegment[] segments = zone.Segments;     // 같은 길의 토막은 잇달아 있다
            for (int first = 0; first < segments.Length;)
            {
                int end = first, x2 = PIXELS, y2 = PIXELS, x3 = -1, y3 = -1;
                float core = Math.Max(segments[first].Half, CORE_MIN) + SHOULDER, reach = core + BANK_REACH;
                for (; end < segments.Length && segments[end].Road == segments[first].Road; end++)
                {
                    RoadSegment segment = segments[end];
                    if (float.IsNaN(segment.Z0) || float.IsNaN(segment.Z1)) continue;

                    int x0 = Math.Max(0, (int)Math.Floor(Math.Min(segment.X0, segment.X1) - reach - originX));
                    int y0 = Math.Max(0, (int)Math.Floor(Math.Min(segment.Y0, segment.Y1) - reach - originY));
                    int x1 = Math.Min(PIXELS - 1, (int)Math.Ceiling(Math.Max(segment.X0, segment.X1) + reach - originX));
                    int y1 = Math.Min(PIXELS - 1, (int)Math.Ceiling(Math.Max(segment.Y0, segment.Y1) + reach - originY));
                    if (x0 > x1 || y0 > y1) continue;
                    x2 = Math.Min(x2, x0);
                    y2 = Math.Min(y2, y0);
                    x3 = Math.Max(x3, x1);
                    y3 = Math.Max(y3, y1);
                    double dx = segment.X1 - segment.X0, dy = segment.Y1 - segment.Y0, length = dx * dx + dy * dy;
                    for (int y = y0; y <= y1; y++)
                        for (int x = x0; x <= x1; x++)
                        {
                            double distance = segment.GetDistance(originX + x, originY + y, out double nearX, out double nearY);
                            float edge = (float)distance - core;
                            int at = y * PIXELS + x;
                            if (edge >= BANK_REACH || edge >= own[at]) continue;

                            double t = length > 0.0 ? ((nearX - segment.X0) * dx + (nearY - segment.Y0) * dy) / length : 0.0;
                            own[at] = edge;
                            ownTargets[at] = segment.Z0 + (segment.Z1 - segment.Z0) * (float)t;
                        }
                }

                for (int y = y2; y <= y3; y++)
                    for (int x = x2; x <= x3; x++)
                    {
                        int at = y * PIXELS + x;
                        if (own[at] == float.MaxValue) continue;

                        // 길 가운데에 가까울수록 크고, 닿는 끝에서 0 이 된다
                        float away = own[at] + core + WEIGHT_NEAR, fade = Math.Min(1.0f, (BANK_REACH - own[at]) / BANK_REACH);
                        float weight = fade * fade / (away * away * away * away);
                        targets[at] += ownTargets[at] * weight;
                        weights[at] += weight;
                        edges[at] = Math.Min(edges[at], own[at]);
                        own[at] = float.MaxValue;
                    }
                first = end;
            }

            int left = PIXELS, bottom = PIXELS, right = -1, top = -1;
            for (int y = 0; y < PIXELS; y++)
                for (int x = 0; x < PIXELS; x++)
                {
                    int at = y * PIXELS + x;
                    float edge = edges[at];
                    if (edge >= BANK_REACH || weights[at] <= 0.0f) continue;
                    if (_river != null && _river.IsWater(originX + x, originY + y)) continue;

                    float height = heights[at], target = targets[at] / weights[at], made = target;
                    if (edge > 0.0f)
                    {
                        made = Math.Max(target - edge * BATTER, Math.Min(target + edge * BATTER, height));
                        float fade = Math.Max(0.0f, edge - (BANK_REACH - 1.0f));
                        made += (height - made) * fade;
                    }
                    if (made == height) continue;
                    heights[at] = made;
                    left = Math.Min(left, x);
                    right = Math.Max(right, x);
                    bottom = Math.Min(bottom, y);
                    top = y;
                }
            return right < left ? TexelRect.Empty : new TexelRect(left, bottom, right, top);
        }
    }
}
