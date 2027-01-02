using System;
using System.Collections.Generic;

namespace KoreaVillage
{
    /// <summary>
    /// # 먼 곳에서 도성의 자리 찾기 (CityFarFinder)
    /// 둘레에 자리가 없을 때, 어디로 가면 되는지 알려 준다. 여기서 찾은 곳은 어림이고, 그곳에 가서 `CityMaker` 가 꼼꼼히 본다
    ///
    /// 1. 거친 높이(32 m 간격)로 `REACH` 안을 훑는다. 궁의 터가 고르고 그 앞이 완만한 곳에 점수를 준다
    /// 2. 점수가 좋은 것부터 물과 정밀한 높이를 본다. 괜찮은 첫 자리가 답이다
    /// </summary>
    internal sealed class CityFarFinder
    {
        public const float REACH = 6000.0f;         // 찾는 거리 (m)
        private const float NEAR = 400.0f;          // 이보다 가까운 곳은 이미 보았다 (m)
        private const float STEP = 96.0f;           // 살펴보는 자리의 간격 (m)
        private const int ANGLES = 12;              // 살펴보는 방향의 수
        private const int MAX_CHECKS = 120;         // 물과 정밀한 높이까지 보는 자리의 수
        private const float SPOT_GAP = 250.0f;      // 그 자리들 사이의 거리 (m)
        private const float MAX_RELIEF = 9.0f;      // 궁의 한 구역의 높이 차이의 최대 (m)

        /// <summary>살펴본 자리. 궁문의 가운데이다</summary>
        private struct Spot
        {
            public double X;        // 월드 X
            public double Y;        // 월드 Y
            public double Yaw;      // 방향 (라디안)
            public float Score;     // 점수. 작을수록 좋다
        }

        private readonly Func<double, double, float?> _coarse;      // 거친 높이. 없으면 null
        private readonly IVillageGround _ground;                    // 정밀한 높이와 물
        private readonly Action _clear;                             // 읽은 그림 버리기

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="coarse">월드 (x, y) 의 거친 높이</param>
        /// <param name="ground">정밀한 높이, 길, 물. `Prepare` 가 다 읽을 때까지 기다리는 것이어야 한다</param>
        /// <param name="clear">읽은 그림 버리기. 자리 몇 곳마다 부른다</param>
        public CityFarFinder(Func<double, double, float?> coarse, IVillageGround ground, Action clear)
        {
            _coarse = coarse;
            _ground = ground;
            _clear = clear;
        }

        /// <summary>좋은 자리의 궁문의 가운데를 찾는다. 없으면 false.</summary>
        /// <param name="isStopping">그만둘 것인가. 사이사이에 묻는다</param>
        public bool TryFind(double centerX, double centerY, Func<bool> isStopping, out double foundX, out double foundY)
        {
            foundX = foundY = 0.0;
            List<Spot> spots = new List<Spot>();
            int reach = (int)(REACH / STEP);
            for (int j = -reach; j <= reach; j++)
            {
                if (isStopping()) return false;
                for (int i = -reach; i <= reach; i++)
                {
                    double x = centerX + i * STEP, y = centerY + j * STEP, distance = Math.Sqrt(i * i + j * j) * STEP;
                    if (distance > REACH || distance < NEAR || !_coarse(x, y).HasValue) continue;

                    Spot best = new Spot { Score = float.MaxValue };
                    for (int k = 0; k < ANGLES; k++)
                    {
                        double yaw = k * Math.PI * 2.0 / ANGLES;
                        if (!TryScore(_coarse, x, y, yaw, 4, 3, out float score)) continue;
                        score += (float)(distance * 0.0012 + 1.0 - Math.Cos(yaw));
                        if (score < best.Score) best = new Spot { X = x, Y = y, Yaw = yaw, Score = score };
                    }
                    if (best.Score < float.MaxValue) spots.Add(best);
                }
            }
            spots.Sort((a, b) => a.Score.CompareTo(b.Score));

            List<Spot> seen = new List<Spot>();
            foreach (Spot spot in spots)
            {
                if (isStopping() || seen.Count >= MAX_CHECKS) break;
                if (seen.Exists(other => (other.X - spot.X) * (other.X - spot.X) + (other.Y - spot.Y) * (other.Y - spot.Y) < SPOT_GAP * SPOT_GAP)) continue;
                seen.Add(spot);
                bool isGood = IsDry(spot) && TryScore((x, y) => _ground.SampleHeight((float)x, (float)y), spot.X, spot.Y, spot.Yaw, 10, 8, out _);
                _clear();
                if (!isGood) continue;
                foundX = spot.X;
                foundY = spot.Y;
                return true;
            }
            return false;
        }

        /// <summary>궁의 세 구역이 고른지, 그 앞이 완만한지 본다. 궁을 놓을 수 없으면 false.</summary>
        /// <param name="columns">구역의 가로에서 재는 간격의 수</param>
        /// <param name="rows">구역의 앞뒤에서 재는 간격의 수</param>
        private static bool TryScore(Func<double, double, float?> height, double x, double y, double yaw, int columns, int rows, out float score)
        {
            score = 0.0f;
            double cos = Math.Cos(yaw), sin = Math.Sin(yaw), half = CityPlan.PALACE_HALF + 3.0;
            float[] ends = { -10.0f, 147.0f, 204.0f, 255.0f };      // 정전, 편전, 침전의 구역이 나뉘는 곳 (궁문에서, m)
            float previous = float.NaN;
            for (int k = 0; k < 3; k++)
            {
                float lowest = float.MaxValue, highest = float.MinValue, sum = 0.0f;
                for (int j = 0; j <= rows; j++)
                    for (int i = 0; i <= columns; i++)
                    {
                        double u = (i * 2.0 / columns - 1.0) * half, v = ends[k] + (ends[k + 1] - ends[k]) * j / rows;
                        float? z = height(x + u * cos - v * sin, y + u * sin + v * cos);
                        if (!z.HasValue) return false;
                        lowest = Math.Min(lowest, z.Value);
                        highest = Math.Max(highest, z.Value);
                        sum += z.Value;
                    }
                float average = sum / ((columns + 1) * (rows + 1));
                if (highest - lowest > MAX_RELIEF || average - previous < -3.0f || average - previous > 5.5f) return false;     // 뒤의 구역은 2.4 m 까지 높일 수 있다
                score += (highest - lowest) * 0.4f;
                previous = average;
            }

            // 앞마을과 양옆
            const double REACH_U = 100.0;       // 마을의 가로의 절반 (m)
            const double CELL = 40.0;           // 비탈을 재는 간격 (m)
            int steep = 0, seen = 0;
            for (double v = -140.0; v < 240.0; v += CELL)
                for (double u = -REACH_U; u < REACH_U; u += CELL)
                {
                    float? a = height(x + u * cos - v * sin, y + u * sin + v * cos), b = height(x + (u + CELL) * cos - v * sin, y + (u + CELL) * sin + v * cos),
                        c = height(x + u * cos - (v + CELL) * sin, y + u * sin + (v + CELL) * cos);
                    if (!a.HasValue || !b.HasValue || !c.HasValue) return false;
                    float dx = (b.Value - a.Value) / (float)CELL, dy = (c.Value - a.Value) / (float)CELL, slope = dx * dx + dy * dy;
                    if (slope > 0.2f * 0.2f) steep++;
                    if (slope > 0.6f * 0.6f) steep += 2;
                    seen++;
                }
            score += steep * 12.0f / seen;
            return steep < seen * 0.6f;
        }

        /// <summary>궁의 터와 성벽이 지날 둘레에 물이 없는가. 궁의 터에는 길도 없어야 한다</summary>
        private bool IsDry(Spot spot)
        {
            const int RING = 32;        // 둘레에서 보는 자리의 수
            CitySize size = CitySize.All[CitySize.All.Count - 1];
            double cos = Math.Cos(spot.Yaw), sin = Math.Sin(spot.Yaw), middle = (CityPlan.REAR - size.Front) * 0.5, half = (CityPlan.REAR + size.Front) * 0.5;
            _ground.Prepare(spot.X - middle * sin, spot.Y + middle * cos, (float)half + 20.0f);
            for (double v = -10.0; v < CityPlan.PALACE_DEPTH + 10.0; v += 15.0)
                for (double u = -60.0; u <= 60.0; u += 15.0)
                {
                    double x = spot.X + u * cos - v * sin, y = spot.Y + u * sin + v * cos;
                    if (_ground.GetWaterDistance(x, y) < 10.0f || _ground.GetWayDistance(x, y) < 3.0f) return false;
                }
            int wet = 0;
            for (int i = 0; i < RING; i++)
            {
                double angle = i * Math.PI * 2.0 / RING, u = Math.Cos(angle) * size.HalfWidth, v = middle + Math.Sin(angle) * half;
                if (_ground.GetWaterDistance(spot.X + u * cos - v * sin, spot.Y + u * sin + v * cos) < 12.0f) wet++;
            }
            return wet <= 2;
        }
    }
}
