using System;
using System.Collections.Generic;

namespace Structures
{
    /// <summary>
    /// # 바위의 자리 (RockPlanner)
    /// 땅의 생김새를 보고 존 하나에 저절로 나는 바위를 정한다. 같은 땅이면 언제나 같은 바위가 나온다
    ///
    /// ## 자리마다 나는 것
    /// | 자리 | 알아보는 법 | 바위 |
    /// |---|---|---|
    /// | 절벽 밑 | 위쪽으로 `CLIFF_REACH` 안에 가파른 벽이 있다 | 모난 바위, 큰 바위, 돌무더기. 가장 많다 |
    /// | 산등성이 | 둘레보다 솟아 있다 | 너럭바위, 선바위, 큰 바위 |
    /// | 비탈 | 기울기. 가파를수록 많다 | 둥근 바위, 모난 바위, 넓적 바위 |
    /// | 물가 | 물에서 `SHORE_REACH` 안 | 작고 둥근 바위 |
    /// | 여울 | 강의 물속이고 수면이 가파르다 (`Rapids`) | 둥근 바위. 꼭대기가 물 위로 나온다. 잔잔한 물의 가장자리에도 드물게 난다 |
    /// | 들 | 나머지 | 드문드문 둥근 바위 |
    ///
    /// ## 순서
    /// 1. 땅을 큰 칸과 작은 칸으로 나눈다. 큰 칸에는 큰 것, 작은 칸에는 작은 것이 많아야 하나씩 난다
    /// 2. 칸의 난수가 그 자리의 확률보다 작으면 난다. 확률은 넓은 얼룩(`PATCH_SIZE`)에 따라서도 달라져 바위가 몰려난다
    /// 3. 길, 막힌 자리(집, 마당, 논밭, 나무)이면 뺀다
    ///
    /// ---
    /// > 바위의 번호는 칸의 자리에서 나온다. 땅이 조금 바뀌어도 번호는 그대로이므로, 지운 바위를 번호로 기억한다
    /// </summary>
    internal sealed class RockPlanner
    {
        private const float BIG_CELL = 256.0f / 18.0f;      // 큰 칸의 한 변 (m). 존 한 변을 나누어떨어지게 한다
        private const float SMALL_CELL = 256.0f / 64.0f;    // 작은 칸의 한 변 (m)
        private const float SLOPE_REACH = 2.0f;             // 기울기를 재는 거리 (m)
        private const float CLIFF_REACH = 14.0f;            // 위쪽의 절벽을 찾는 거리 (m)
        private const float CLIFF_SLOPE = 1.25f;            // 이보다 가파르면 절벽으로 본다 (1 m 에 이만큼 오른다)
        private const float RIDGE_REACH = 10.0f;            // 둘레보다 솟았는지 견주는 거리 (m)
        private const float SHORE_REACH = 7.0f;             // 물가로 보는 거리 (m)
        private const float PATCH_SIZE = 64.0f;             // 바위가 몰리는 얼룩의 크기 (m)
        private const float WATER_GAP = 0.4f;               // 물에서 띄우는 거리 (m)
        private const float RIVER_EDGE = 0.6f;              // 물가에서 이만큼 안쪽부터 강의 바위로 본다 (m)
        private const float RIVER_CALM = 9.0f;              // 잔잔한 물에서는 물가에서 이만큼 안쪽까지만 난다 (m)
        private const float BANK_REACH = 6.0f;              // 여울의 옆으로 보는 거리. 물가에서 바깥으로 (m)
        private const float BANK_CHANCE = 0.30f;            // 여울의 옆에 작은 바위가 더 날 확률
        private const float WAY_GAP = 1.2f;                 // 길에서 띄우는 거리 (m)
        private const int SEED = 5381;                      // 난수의 씨앗. 바꾸면 온 세계의 바위가 바뀌고 지운 바위의 기억도 어긋난다

        /// <summary>자리의 생김새</summary>
        private struct Spot
        {
            public float Slope;         // 기울기 (1 m 에 오르는 높이)
            public float Cliff;         // 위쪽에 절벽이 있는 정도 (0 ~ 1)
            public float Ridge;         // 둘레보다 솟은 정도 (0 ~ 1)
            public float Shore;         // 물가에 가까운 정도 (0 ~ 1)
        }

        /// <summary>종류와 뽑힐 몫</summary>
        private struct Share
        {
            public PieceKind Kind;      // 종류
            public float Weight;        // 몫
            public float MinScale;      // 가장 작은 크기 (배)
            public float MaxScale;      // 가장 큰 크기 (배)

            public Share(PieceKind kind, float weight, float minScale, float maxScale)
            {
                Kind = kind;
                Weight = weight;
                MinScale = minScale;
                MaxScale = maxScale;
            }
        }

        private static readonly Share[] BIG_CLIFF =         // 절벽 밑의 큰 것
        {
            new Share(RockKinds.EdgedRock, 0.40f, 0.9f, 2.2f),
            new Share(RockKinds.GreatRock, 0.28f, 0.7f, 1.9f),
            new Share(RockKinds.Rubble, 0.32f, 1.0f, 2.0f)
        };
        private static readonly Share[] BIG_RIDGE =         // 산등성이의 큰 것
        {
            new Share(RockKinds.WideRock, 0.38f, 0.6f, 1.4f),
            new Share(RockKinds.StandingRock, 0.16f, 0.6f, 1.4f),
            new Share(RockKinds.GreatRock, 0.24f, 0.6f, 1.3f),
            new Share(RockKinds.FlatRock, 0.22f, 0.7f, 1.6f)
        };
        private static readonly Share[] BIG_HILL =          // 비탈의 큰 것
        {
            new Share(RockKinds.RoundRock, 0.36f, 0.8f, 1.9f),
            new Share(RockKinds.EdgedRock, 0.24f, 0.7f, 1.6f),
            new Share(RockKinds.FlatRock, 0.20f, 0.7f, 1.4f),
            new Share(RockKinds.WideRock, 0.10f, 0.6f, 1.1f),
            new Share(RockKinds.GreatRock, 0.10f, 0.5f, 1.1f)
        };
        private static readonly Share[] BIG_FIELD =         // 들의 큰 것
        {
            new Share(RockKinds.RoundRock, 0.7f, 0.6f, 1.3f),
            new Share(RockKinds.FlatRock, 0.3f, 0.5f, 0.9f)
        };
        private static readonly Share[] SMALL_CLIFF =       // 절벽 밑의 작은 것
        {
            new Share(RockKinds.EdgedRock, 0.45f, 0.4f, 0.8f),
            new Share(RockKinds.Rubble, 0.55f, 0.5f, 1.3f)
        };
        private static readonly Share[] SMALL_HILL =        // 비탈과 물가, 들의 작은 것
        {
            new Share(RockKinds.RoundRock, 0.55f, 0.4f, 0.8f),
            new Share(RockKinds.EdgedRock, 0.25f, 0.4f, 0.65f),
            new Share(RockKinds.FlatRock, 0.20f, 0.4f, 0.55f)
        };
        private static readonly Share[] BIG_RIVER =         // 여울의 큰 것
        {
            new Share(RockKinds.RoundRock, 0.55f, 1.0f, 2.1f),
            new Share(RockKinds.FlatRock, 0.25f, 0.8f, 1.5f),
            new Share(RockKinds.EdgedRock, 0.20f, 0.8f, 1.5f)
        };
        private static readonly Share[] SMALL_RIVER =       // 여울의 작은 것
        {
            new Share(RockKinds.RoundRock, 0.75f, 0.5f, 1.1f),
            new Share(RockKinds.EdgedRock, 0.25f, 0.4f, 0.8f)
        };

        private readonly Func<float, float, float?> _height;                // 땅의 높이. 없으면 null
        private readonly Func<double, double, float> _waterDistance;        // 물가까지의 거리 (m)
        private readonly Func<double, double, float> _wayDistance;          // 길의 가장자리까지의 거리 (m)
        private readonly Func<float, float, float, bool> _isBlocked;        // (x, y, 반지름) 에 다른 것이 있는가

        /// <summary>바위의 양 (배). 테마가 정한다</summary>
        public float Density { get; set; } = 1.0f;

        /// <summary>월드 (x, y) 의 강의 수면 높이. 강이 아니면 null. 이것이 없으면 강에는 놓지 않는다</summary>
        public Func<float, float, float?> WaterLevel { get; set; }

        /// <summary>월드 (x, y) 의 여울의 세기 (0 ~ 1)</summary>
        public Func<float, float, float> Rapids { get; set; }

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="height">월드 (x, y) 의 땅 높이. 없으면 null</param>
        /// <param name="waterDistance">물가까지의 거리 (m). 물 안쪽은 음수</param>
        /// <param name="wayDistance">길의 가장자리까지의 거리 (m). 길 위는 음수</param>
        /// <param name="isBlocked">월드 (x, y) 둘레의 반지름 안에 집, 마당, 논밭, 나무가 있는가</param>
        public RockPlanner(Func<float, float, float?> height, Func<double, double, float> waterDistance, Func<double, double, float> wayDistance,
            Func<float, float, float, bool> isBlocked)
        {
            _height = height ?? throw new ArgumentNullException(nameof(height));
            _waterDistance = waterDistance ?? throw new ArgumentNullException(nameof(waterDistance));
            _wayDistance = wayDistance ?? throw new ArgumentNullException(nameof(wayDistance));
            _isBlocked = isBlocked ?? throw new ArgumentNullException(nameof(isBlocked));
        }

        /// <summary>존의 바위를 정한다.</summary>
        /// <param name="removed">지운 바위의 번호</param>
        public StructureZone Plan(int zoneX, int zoneY, int zoneSize, ICollection<uint> removed)
        {
            StructureZone zone = new StructureZone(zoneX, zoneY, zoneSize);
            PlanCells(zone, zoneSize, BIG_CELL, true, removed);
            PlanCells(zone, zoneSize, SMALL_CELL, false, removed);
            return zone;
        }

        /// <summary>
        /// 바위가 박힐 높이와 기울기를 구한다. 바위는 땅의 기울기를 조금 따라가고(`GetFollow`), 돌무더기는 그대로 따라간다. 가파른 곳에서는 위쪽 땅에 다 묻히지 않게 올리고, 아래쪽이 뜨지 않게 내린다.
        /// </summary>
        /// <param name="height">월드 (x, y) 의 땅 높이. 없으면 null</param>
        /// <param name="topZ">꼭대기의 높이 (월드)</param>
        /// <param name="tiltX">월드 X 로 1 m 갈 때 오르는 높이 (`Piece.TiltX`)</param>
        /// <param name="tiltY">월드 Y 로 1 m 갈 때 오르는 높이</param>
        /// <returns>높이가 없거나, 너무 가팔라 놓을 수 없으면 false</returns>
        public static bool TryFindTop(PieceKind kind, int scalePercent, double worldX, double worldY, float yaw, Func<float, float, float?> height,
            out float topZ, out float tiltX, out float tiltY)
        {
            const int PROBES = 9;               // 땅을 재는 곳의 수 (가운데와 둘레 여덟)
            const float MAX_TILT = 0.8f;        // 가장 많이 기우는 정도 (1 m 에 오르는 높이)
            const float EDGE = 0.85f;           // 땅을 재는 둘레 (바위의 절반 크기에 대한 비율)
            const float MAX_BURIED = 0.45f;     // 위쪽 땅에 묻혀도 되는 높이 (바위의 높이에 대한 비율)
            const float MIN_SHOWN = 0.25f;      // 위쪽 땅보다 적어도 이만큼은 나와야 한다 (바위의 높이에 대한 비율)
            const float SINK = 0.04f;           // 조금 박히게 내리는 깊이 (바위의 높이에 대한 비율)
            float scale = scalePercent * 0.01f, rise = kind.Rise * scale, thickness = kind.Thickness * scale;
            double cos = Math.Cos(yaw), sin = Math.Sin(yaw);
            topZ = tiltX = tiltY = 0.0f;
            double[] offsetX = new double[PROBES], offsetY = new double[PROBES];
            float[] grounds = new float[PROBES];
            double xx = 0.0, xy = 0.0, yy = 0.0, xh = 0.0, yh = 0.0;
            for (int i = 0; i < PROBES; i++)
            {
                double x = i == 0 ? 0.0 : Math.Cos(i * Math.PI * 0.25) * kind.Width * 0.5 * scale * EDGE;
                double y = i == 0 ? 0.0 : Math.Sin(i * Math.PI * 0.25) * kind.Depth * 0.5 * scale * EDGE;
                offsetX[i] = x * cos - y * sin;
                offsetY[i] = x * sin + y * cos;
                float? ground = height((float)(worldX + offsetX[i]), (float)(worldY + offsetY[i]));
                if (!ground.HasValue) return false;
                grounds[i] = ground.Value;
                xx += offsetX[i] * offsetX[i];
                xy += offsetX[i] * offsetY[i];
                yy += offsetY[i] * offsetY[i];
                xh += offsetX[i] * (ground.Value - grounds[0]);
                yh += offsetY[i] * (ground.Value - grounds[0]);
            }

            // 잰 땅에 가장 가까운 평면의 기울기
            double determinant = xx * yy - xy * xy;
            double slopeX = (xh * yy - yh * xy) / determinant, slopeY = (yh * xx - xh * xy) / determinant;
            double follow = Math.Min(GetFollow(kind), MAX_TILT / Math.Max(1.0e-6, Math.Sqrt(slopeX * slopeX + slopeY * slopeY)));
            tiltX = (float)Math.Round(slopeX * follow, 2);      // 파일에 적는 눈금
            tiltY = (float)Math.Round(slopeY * follow, 2);

            float lowest = float.MaxValue, highest = float.MinValue, sum = 0.0f;
            for (int i = 0; i < PROBES; i++)
            {
                float ground = grounds[i] - (float)(tiltX * offsetX[i] + tiltY * offsetY[i]);
                lowest = Math.Min(lowest, ground);
                highest = Math.Max(highest, ground);
                sum += ground;
            }
            topZ = Math.Max(sum / PROBES, highest - MAX_BURIED * rise) + rise * (1.0f - SINK);
            topZ = Math.Min(topZ, lowest - 0.05f + thickness);
            return topZ >= highest + MIN_SHOWN * rise;
        }

        /// <summary>격자 자리의 난수 (0 이상 1 미만)</summary>
        public static float Hash(int x, int y, int z, int seed)
        {
            unchecked
            {
                uint h = (uint)x * 0x8DA6B343u ^ (uint)y * 0xD8163841u ^ (uint)z * 0xCB1AB31Fu ^ (uint)seed * 0x9E3779B1u;
                h ^= h >> 15;
                h *= 0x85EBCA77u;
                h ^= h >> 13;
                h *= 0xC2B2AE3Du;
                h ^= h >> 16;
                return (h & 0xFFFFFF) / 16777216.0f;
            }
        }

        /// <summary>존을 칸으로 나누고 칸마다 많아야 하나씩 놓는다.</summary>
        private void PlanCells(StructureZone zone, int zoneSize, float cellSize, bool isBig, ICollection<uint> removed)
        {
            int side = (int)Math.Round(zoneSize / cellSize);
            int layer = isBig ? 0 : 1;
            for (int cy = 0; cy < side; cy++)
            {
                for (int cx = 0; cx < side; cx++)
                {
                    int gridX = zone.ZoneX * side + cx, gridY = zone.ZoneY * side + cy;      // 온 세계에서 하나뿐인 칸 번호
                    float localX = (cx + 0.1f + 0.8f * Hash(gridX, gridY, layer, SEED)) * cellSize;
                    float localY = (cy + 0.1f + 0.8f * Hash(gridX, gridY, layer + 2, SEED)) * cellSize;
                    float x = zone.ZoneX * zoneSize + localX, y = zone.ZoneY * zoneSize + localY;
                    float water = _waterDistance(x, y), rapid = 0.0f;
                    bool isInRiver = water < -RIVER_EDGE && WaterLevel != null && Rapids != null;
                    Spot spot = new Spot();
                    if (isInRiver) rapid = Rapids(x, y);
                    else if (!TryLook(x, y, out spot)) continue;

                    float patch = GetPatch(x, y);
                    float chance = isInRiver ? GetRiverChance(rapid, -water, patch, isBig) * Density
                        : GetChance(spot, isBig) * (patch + (1.0f - patch) * 0.6f * spot.Cliff) * Density;     // 절벽 밑은 덜 끊어진다
                    if (!isInRiver && !isBig && water < BANK_REACH && Rapids != null) chance += BANK_CHANCE * Rapids(x, y) * Density;       // 여울의 옆은 강가도 굵은 돌밭이다
                    if (Hash(gridX, gridY, layer + 4, SEED) >= chance) continue;

                    uint id = (uint)(1 + cy * side + cx + layer * 0x10000);
                    if (removed.Contains(id)) continue;

                    Share share = Pick(isInRiver ? isBig ? BIG_RIVER : SMALL_RIVER : GetShares(spot, isBig), Hash(gridX, gridY, layer + 6, SEED));
                    float size = Hash(gridX, gridY, layer + 8, SEED);
                    int scale = (int)Math.Round(100.0f * (share.MinScale + (share.MaxScale - share.MinScale) * size * size));      // 작은 것이 많다
                    scale = Math.Max(PieceKind.ROCK_SCALE_MIN, Math.Min(PieceKind.ROCK_SCALE_MAX, scale));

                    float radius = share.Kind.Radius * scale * 0.01f * 0.8f;
                    if ((!isInRiver && water < radius + WATER_GAP) || _wayDistance(x, y) < radius + WAY_GAP) continue;
                    if (_isBlocked(x, y, radius)) continue;

                    float yaw = Hash(gridX, gridY, layer + 10, SEED) * (float)(Math.PI * 2.0);
                    if (!TryFindTop(share.Kind, scale, x, y, yaw, _height, out float topZ, out float tiltX, out float tiltY)) continue;
                    if (isInRiver && !TryShow(share.Kind, scale, x, y, Hash(gridX, gridY, layer + 12, SEED), ref topZ)) continue;
                    zone.Add(new Piece(share.Kind, zone.ZoneX, zone.ZoneY, localX, localY, topZ, topZ - share.Kind.Thickness * scale * 0.01f, yaw, true,
                        scale, tiltX, tiltY)
                    {
                        Id = id,
                        IsWild = true
                    });
                }
            }
        }

        /// <summary>강의 바위를 물 위로 나오게 올린다. 밑동이 강바닥에 박혀 있는 만큼만 올린다. 그래도 물 위로 나오지 못하면 false.</summary>
        private bool TryShow(PieceKind kind, int scalePercent, float x, float y, float dice, ref float topZ)
        {
            const float ROOT = 0.12f;       // 강바닥에 박혀 있어야 하는 깊이 (m)
            float? level = WaterLevel(x, y), bed = _height(x, y);
            if (!level.HasValue || !bed.HasValue) return false;

            float scale = scalePercent * 0.01f;
            float highest = bed.Value - ROOT + kind.Thickness * scale;
            topZ = Math.Max(topZ, Math.Min(highest, level.Value + kind.Rise * scale * (0.12f + 0.55f * dice)));
            return topZ > level.Value + kind.Rise * scale * 0.10f;
        }

        /// <summary>자리의 생김새를 살핀다. 높이가 없으면 false.</summary>
        private bool TryLook(float x, float y, out Spot spot)
        {
            spot = new Spot();
            float? here = _height(x, y), east = _height(x + SLOPE_REACH, y), west = _height(x - SLOPE_REACH, y);
            float? north = _height(x, y + SLOPE_REACH), south = _height(x, y - SLOPE_REACH);
            if (!here.HasValue || !east.HasValue || !west.HasValue || !north.HasValue || !south.HasValue) return false;

            float dx = (east.Value - west.Value) / (2.0f * SLOPE_REACH), dy = (north.Value - south.Value) / (2.0f * SLOPE_REACH);
            spot.Slope = (float)Math.Sqrt(dx * dx + dy * dy);
            float ring = 0.0f, last = here.Value, steepest = 0.0f;
            if (spot.Slope > 0.08f)
            {
                // 위쪽으로 가며 가장 가파른 토막을 찾는다. 가까울수록 세다
                const int STEPS = 4;
                float stepX = dx / spot.Slope * CLIFF_REACH / STEPS, stepY = dy / spot.Slope * CLIFF_REACH / STEPS;
                for (int i = 1; i <= STEPS; i++)
                {
                    float next = _height(x + stepX * i, y + stepY * i) ?? last;
                    steepest = Math.Max(steepest, (next - last) / (CLIFF_REACH / STEPS) * (1.0f - 0.08f * (i - 1)));
                    last = next;
                }
            }
            spot.Cliff = Ramp(CLIFF_SLOPE * 0.75f, CLIFF_SLOPE * 1.15f, steepest);

            for (int i = 0; i < 4; i++)
                ring += _height(x + ((i & 1) == 0 ? RIDGE_REACH : -RIDGE_REACH), y + ((i & 2) == 0 ? RIDGE_REACH : -RIDGE_REACH)) ?? here.Value;
            spot.Ridge = Ramp(1.2f, 4.0f, here.Value - ring * 0.25f);
            spot.Shore = 1.0f - Ramp(SHORE_REACH * 0.5f, SHORE_REACH, _waterDistance(x, y));
            return true;
        }

        /// <summary>이 칸에 바위가 날 확률</summary>
        private static float GetChance(Spot spot, bool isBig)
        {
            if (spot.Slope > CLIFF_SLOPE) return 0.0f;      // 벽에는 붙지 않는다
            float hill = Ramp(0.15f, 0.9f, spot.Slope);
            return isBig
                ? 0.012f + 0.16f * hill + 1.10f * spot.Cliff + 0.20f * spot.Ridge
                : 0.004f + 0.045f * hill + 0.70f * spot.Cliff + 0.03f * spot.Ridge + 0.10f * spot.Shore;
        }

        /// <summary>강의 이 칸에 바위가 날 확률</summary>
        /// <param name="rapid">여울의 세기 (0 ~ 1)</param>
        /// <param name="inside">물가에서 안쪽으로 들어간 거리 (m)</param>
        /// <param name="patch">넓은 얼룩 (`GetPatch`)</param>
        private static float GetRiverChance(float rapid, float inside, float patch, bool isBig)
        {
            float calm = inside < RIVER_CALM ? (isBig ? 0.02f : 0.012f) * patch : 0.0f;
            return calm + (isBig ? 0.90f : 0.40f) * rapid * (0.60f + 0.40f * Math.Min(1.0f, patch));
        }

        /// <summary>그 자리에 나는 종류들. 가장 두드러진 생김새를 따른다</summary>
        private static Share[] GetShares(Spot spot, bool isBig)
        {
            if (spot.Cliff > 0.35f) return isBig ? BIG_CLIFF : SMALL_CLIFF;
            if (!isBig) return SMALL_HILL;
            if (spot.Ridge > 0.4f) return BIG_RIDGE;
            return spot.Slope > 0.2f ? BIG_HILL : BIG_FIELD;
        }

        /// <summary>넓은 얼룩. 바위가 많은 곳과 없는 곳을 만든다 (0.1 ~ 2.2)</summary>
        private static float GetPatch(float x, float y)
        {
            float gx = x / PATCH_SIZE, gy = y / PATCH_SIZE;
            int ix = (int)Math.Floor(gx), iy = (int)Math.Floor(gy);
            float s = Ramp(0.0f, 1.0f, gx - ix), t = Ramp(0.0f, 1.0f, gy - iy);
            float low = Hash(ix, iy, 100, SEED) * (1.0f - s) + Hash(ix + 1, iy, 100, SEED) * s;
            float high = Hash(ix, iy + 1, 100, SEED) * (1.0f - s) + Hash(ix + 1, iy + 1, 100, SEED) * s;
            float value = low * (1.0f - t) + high * t;
            return 0.1f + 2.1f * Ramp(0.2f, 0.85f, value);
        }

        /// <summary>바위가 땅의 기울기를 따라가는 정도 (0 = 언제나 곧게, 1 = 땅과 나란히)</summary>
        private static double GetFollow(PieceKind kind)
        {
            if (kind == RockKinds.Rubble) return 1.0;
            if (kind == RockKinds.StandingRock) return 0.15;
            return kind == RockKinds.FlatRock || kind == RockKinds.WideRock ? 0.65 : 0.45;
        }

        private static Share Pick(Share[] shares, float dice)
        {
            for (int i = 0; i < shares.Length - 1; i++)
            {
                if (dice < shares[i].Weight) return shares[i];
                dice -= shares[i].Weight;
            }
            return shares[shares.Length - 1];
        }

        /// <summary>from 에서 0, to 에서 1 이 되게 부드럽게 잇는다.</summary>
        private static float Ramp(float from, float to, float value)
        {
            float t = Math.Max(0.0f, Math.Min(1.0f, (value - from) / (to - from)));
            return t * t * (3.0f - 2.0f * t);
        }
    }
}
