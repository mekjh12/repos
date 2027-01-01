using Common;
using System;
using System.Collections.Generic;
using Terrain.Streamer;
using Structures;

namespace KoreaVillage
{
    /// <summary>
    /// # 마을 자리 찾기 (VillageSiteFinder)
    /// 월드를 한 변 `CELL_SIZE` 인 칸으로 나누고, 칸마다 마을이 들어설 만한 자리를 찾는다
    ///
    /// ## 고르는 방법
    /// 1. 칸 안에서 `SPOTS` 곳을 뽑아, 거친 높이로 둘레의 높이 차이를 본다. 험한 곳은 뺀다
    /// 2. 가장 완만한 `FINALISTS` 곳만 길과 물을 본다. 길에서 가깝고 물이 멀지 않은 곳이 좋다
    /// 3. 점수가 높은 것부터 서로 떨어진 `MAX_SITES` 곳을 돌려준다. 앞의 자리에 집이 들어서지 못하면 다음 자리를 쓴다
    ///
    /// ---
    /// > 자리는 칸의 가장자리에서 `MARGIN` 넘게 떨어진다. 마을이 칸을 넘지 않으므로 이웃 칸의 마을과 겹치지 않는다
    /// > 같은 칸에서는 언제나 같은 자리가 나온다
    /// </summary>
    internal sealed class VillageSiteFinder
    {
        public const int CELL_SIZE = 2048;              // 칸 한 변 (m). 칸마다 마을이 많아야 하나이다. 줄이면 마을이 촘촘해진다

        private const float MARGIN = 320.0f;            // 자리와 칸 가장자리의 거리 (m). 가장 큰 마을의 반지름과 집터 하나보다 커야 한다
        private const int SPOTS = 48;                   // 칸마다 뽑아 보는 곳의 수
        private const int FINALISTS = 12;               // 길과 물까지 살펴보는 곳의 수
        private const int MAX_SITES = 3;                // 칸마다 돌려주는 자리의 최대 수
        private const float SITE_GAP = 200.0f;          // 돌려주는 자리 사이의 거리 (m)
        private const float RELIEF_REACH = 120.0f;      // 높이 차이를 살피는 거리 (m)
        private const float MAX_RELIEF = 60.0f;         // 그 안의 높이 차이의 최대 (m)
        private const float MIN_WAY = 8.0f;             // 가운데와 길 가장자리의 거리의 최소 (m)
        private const float NEAR_WAY = 80.0f;           // 이 안에 길이 있으면 좋은 자리이다 (m)
        private const float MIN_WATER = 30.0f;          // 가운데와 물가의 거리의 최소 (m)
        private const float NEAR_WATER = 150.0f;        // 이 안에 물이 있으면 좋은 자리이다 (m)

        /// <summary>살펴본 곳 하나</summary>
        private struct Spot
        {
            public double X;        // 월드 X
            public double Y;        // 월드 Y
            public double Score;    // 점수 (클수록 좋다)
        }

        private readonly PackVillageGround _ground;     // 땅
        private readonly List<Spot> _spots = new List<Spot>();      // 살펴본 곳 (재사용)

        /// <summary>
        /// 생성자
        /// </summary>
        public VillageSiteFinder(PackVillageGround ground)
        {
            _ground = ground ?? throw new ArgumentNullException(nameof(ground));
        }

        /// <summary>좋은 자리부터 output 에 담는다. 없으면 비어 있다.</summary>
        /// <param name="cellX">칸 X</param>
        /// <param name="cellY">칸 Y</param>
        /// <param name="output">채울 목록 (먼저 비운다)</param>
        public void Find(int cellX, int cellY, List<(double x, double y)> output)
        {
            output.Clear();
            _spots.Clear();
            Random random = new Random(GetSeed(cellX, cellY));
            for (int i = 0; i < SPOTS; i++)
            {
                double x = cellX * (double)CELL_SIZE + MARGIN + random.NextDouble() * (CELL_SIZE - 2.0f * MARGIN);
                double y = cellY * (double)CELL_SIZE + MARGIN + random.NextDouble() * (CELL_SIZE - 2.0f * MARGIN);
                if (!HasGroundAround(x, y) || !TryGetRelief(x, y, out float relief) || relief > MAX_RELIEF) continue;

                _spots.Add(new Spot { X = x, Y = y, Score = random.NextDouble() - relief * 0.08 });
            }
            _spots.Sort((a, b) => b.Score.CompareTo(a.Score));
            if (_spots.Count > FINALISTS) _spots.RemoveRange(FINALISTS, _spots.Count - FINALISTS);

            for (int i = _spots.Count - 1; i >= 0; i--)
            {
                Spot spot = _spots[i];
                _ground.Prepare(spot.X, spot.Y, 1.0f);
                float way = _ground.GetWayDistance(spot.X, spot.Y), water = _ground.GetWaterDistance(spot.X, spot.Y);
                if (way < MIN_WAY || water < MIN_WATER)
                {
                    _spots.RemoveAt(i);
                    continue;
                }
                if (way < NEAR_WAY) spot.Score += 3.0;
                if (water < NEAR_WATER) spot.Score += 1.5;
                _spots[i] = spot;
            }
            _spots.Sort((a, b) => b.Score.CompareTo(a.Score));

            for (int i = 0; i < _spots.Count && output.Count < MAX_SITES; i++)
            {
                Spot spot = _spots[i];
                if (!output.Exists(site => GetDistanceSquared(site.x, site.y, spot.X, spot.Y) < SITE_GAP * (double)SITE_GAP)) output.Add((spot.X, spot.Y));
            }
        }

        /// <summary>정밀한 높이가 있는 칸을 가까운 것부터 모은다.</summary>
        /// <param name="nearElevation">`near_elev.pack`</param>
        /// <param name="worldX">가까움을 재는 자리 X (월드)</param>
        /// <param name="worldY">가까움을 재는 자리 Y (월드)</param>
        public static List<(int x, int y)> CollectCells(TilePackReader nearElevation, double worldX, double worldY)
        {
            const double ZONES_PER_CELL = CELL_SIZE / Constants.TERRAIN_ZONE_SIZE;
            HashSet<(int x, int y)> cells = new HashSet<(int x, int y)>();
            foreach ((int zoneX, int zoneY) in nearElevation.GetAllTileKeys())
                cells.Add(((int)Math.Floor(zoneX / ZONES_PER_CELL), (int)Math.Floor(zoneY / ZONES_PER_CELL)));

            List<(int x, int y)> sorted = new List<(int x, int y)>(cells);
            sorted.Sort((a, b) => GetCellDistance(a, worldX, worldY).CompareTo(GetCellDistance(b, worldX, worldY)));
            return sorted;
        }

        /// <summary>칸의 난수 씨앗. 칸마다 다르고 언제나 같다</summary>
        public static int GetSeed(int cellX, int cellY)
        {
            unchecked
            {
                uint hash = (uint)cellX * 73856093u ^ (uint)cellY * 19349663u;
                hash = (hash ^ (hash >> 15)) * 2246822519u;
                return (int)((hash ^ (hash >> 13)) & 0x7FFFFFFF);
            }
        }

        /// <summary>마을이 들어설 범위에 정밀한 높이가 모두 있는가</summary>
        private bool HasGroundAround(double x, double y)
        {
            const double STEP = Constants.TERRAIN_ZONE_SIZE;
            for (int j = -1; j <= 1; j++)
                for (int i = -1; i <= 1; i++)
                    if (!_ground.HasGround(x + i * STEP, y + j * STEP)) return false;
            return true;
        }

        /// <summary>둘레 `RELIEF_REACH` 안의 가장 높은 곳과 가장 낮은 곳의 차이</summary>
        private bool TryGetRelief(double x, double y, out float relief)
        {
            const int STEPS = 3;        // 가운데에서 한쪽으로 살피는 간격의 수
            float lowest = float.MaxValue, highest = float.MinValue;
            relief = 0.0f;
            for (int j = -STEPS; j <= STEPS; j++)
                for (int i = -STEPS; i <= STEPS; i++)
                {
                    float? height = _ground.SampleCoarseHeight(x + i * RELIEF_REACH / STEPS, y + j * RELIEF_REACH / STEPS);
                    if (!height.HasValue) return false;

                    lowest = Math.Min(lowest, height.Value);
                    highest = Math.Max(highest, height.Value);
                }
            relief = highest - lowest;
            return true;
        }

        private static double GetCellDistance((int x, int y) cell, double worldX, double worldY)
        {
            return GetDistanceSquared((cell.x + 0.5) * CELL_SIZE, (cell.y + 0.5) * CELL_SIZE, worldX, worldY);
        }

        private static double GetDistanceSquared(double ax, double ay, double bx, double by)
        {
            return (ax - bx) * (ax - bx) + (ay - by) * (ay - by);
        }
    }
}