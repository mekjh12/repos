using Structures;
using System;
using System.Collections.Generic;

namespace KoreaVillage
{
    /// <summary>
    /// # 궁의 자리 찾기 (PalaceSiteFinder)
    /// 둘레에서 땅을 가장 적게 고쳐도 되는 자리를 찾는다
    ///
    /// 1. 둘레를 `CELL` 간격의 그림으로 읽는다: 높이, 그리고 물이나 길, 집이 있는가
    /// 2. 자리와 방향을 바꿔 가며 구역마다 깎고 돋울 높이를 어림한다. 가까운 곳에 점수를 더 준다
    /// 3. 점수가 좋은 것부터 `PalaceMaker.Survey` 로 꼼꼼히 재어, 놓을 수 있는 첫 자리를 돌려준다
    ///
    /// ! 메인 스레드 전용이다
    /// </summary>
    public sealed class PalaceSiteFinder
    {
        public const float REACH = 420.0f;              // 궁의 가운데를 찾는 거리 (m)
        private const float CELL = 12.0f;               // 둘레를 읽는 간격 (m)
        private const float GRID_REACH = REACH + 156.0f;    // 그림의 절반의 크기 (m). 궁의 대각선의 절반을 더한다
        private const int ANGLES = 24;                  // 살펴보는 방향의 수
        private const float SPOT_STEP = 24.0f;          // 살펴보는 자리의 간격 (m)
        private const int MAX_SURVEYS = 60;             // 꼼꼼히 재어 보는 자리의 최대 수
        private const float KAN = KoreaPieces.KAN;      // 한 칸 (m)

        /// <summary>살펴본 자리</summary>
        private struct Spot
        {
            public double X;        // 궁문의 가운데 X (월드)
            public double Y;        // 궁문의 가운데 Y (월드)
            public float Yaw;       // 방향 (라디안)
            public float Score;     // 점수. 작을수록 좋다
        }

        private readonly StructureStore _store;                         // 구조물 저장소
        private readonly PalaceMaker _maker;                            // 꼼꼼히 재기
        private readonly Func<float, float, float?> _heightQuery;       // 월드 (x, y) 의 지형 높이 (없으면 null)
        private readonly Func<double, double, string> _blockQuery;      // 월드 (x, y) 에 놓을 수 없는 까닭. 없으면 null
        private float[] _heights;       // 칸마다의 높이. 놓을 수 없는 칸은 NaN
        private int _side;              // 그림 한 변의 칸 수
        private double _originX;        // 그림의 왼쪽 끝 (월드 X)
        private double _originY;        // 그림의 아래 끝 (월드 Y)

        /// <summary>
        /// 생성자
        /// </summary>
        public PalaceSiteFinder(StructureStore store, PalaceMaker maker, Func<float, float, float?> heightQuery, Func<double, double, string> blockQuery)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _maker = maker ?? throw new ArgumentNullException(nameof(maker));
            _heightQuery = heightQuery ?? throw new ArgumentNullException(nameof(heightQuery));
            _blockQuery = blockQuery ?? throw new ArgumentNullException(nameof(blockQuery));
        }

        /// <summary>둘레에서 놓을 수 있는 가장 좋은 자리. 없으면 null</summary>
        public PalaceSite Find(double centerX, double centerY)
        {
            List<PalaceSite> sites = FindAll(centerX, centerY, 1, null);
            return sites.Count > 0 ? sites[0] : null;
        }

        /// <summary>둘레에서 놓을 수 있는 자리를 좋은 것부터 모은다. 서로 떨어진 것만 모은다.</summary>
        /// <param name="count">모을 수의 최대</param>
        /// <param name="getPenalty">궁문의 가운데(월드)와 방향이 이러할 때 점수에 더할 값. 무한대이면 그 자리를 뺀다. 없으면 null</param>
        internal List<PalaceSite> FindAll(double centerX, double centerY, int count, Func<double, double, float, float> getPenalty)
        {
            ReadGround(centerX, centerY);

            List<Spot> spots = new List<Spot>();
            int reach = (int)(REACH / SPOT_STEP);
            for (int j = -reach; j <= reach; j++)
                for (int i = -reach; i <= reach; i++)
                {
                    float distance = (float)Math.Sqrt(i * i + j * j) * SPOT_STEP;
                    if (distance > REACH) continue;
                    for (int k = 0; k < ANGLES; k++)
                    {
                        float yaw = (float)Math.IEEERemainder(k * Math.PI * 2.0 / ANGLES, Math.PI * 2.0);
                        double x = centerX + i * SPOT_STEP, y = centerY + j * SPOT_STEP;
                        if (!TryScore(x, y, yaw, out float change)) continue;
                        Spot spot = new Spot { X = x + Math.Sin(yaw) * HALF_DEPTH, Y = y - Math.Cos(yaw) * HALF_DEPTH, Yaw = yaw, Score = change + distance * 0.004f };
                        if (getPenalty != null) spot.Score += getPenalty(spot.X, spot.Y, yaw);
                        if (!float.IsInfinity(spot.Score)) spots.Add(spot);
                    }
                }
            _heights = null;

            spots.Sort((a, b) => a.Score.CompareTo(b.Score));
            List<PalaceSite> sites = new List<PalaceSite>();
            List<Spot> found = new List<Spot>();
            for (int i = 0, surveys = 0; i < spots.Count && surveys < MAX_SURVEYS && sites.Count < count; i++)
            {
                Spot spot = spots[i];
                if (found.Exists(other => IsSimilar(spot, other))) continue;
                surveys++;
                PalaceSite site = _maker.Survey(spot.X, spot.Y, spot.Yaw);
                if (site.Problem != null) continue;
                sites.Add(site);
                found.Add(spot);
            }
            return sites;
        }

        /// <summary>자리와 방향이 거의 같은가</summary>
        private static bool IsSimilar(Spot a, Spot b)
        {
            const double GAP = 40.0;        // 떨어져 있어야 하는 거리 (m)
            return (a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y) < GAP * GAP && Math.Cos(a.Yaw - b.Yaw) > 0.9;
        }

        private const double HALF_DEPTH = PalaceMaker.COUNT_Y * KoreaPieces.KAN * 0.5;      // 궁문에서 궁의 가운데까지 (m)

        /// <summary>둘레를 그림으로 읽는다.</summary>
        private void ReadGround(double centerX, double centerY)
        {
            _side = (int)Math.Ceiling(GRID_REACH * 2.0f / CELL) + 1;
            _originX = centerX - GRID_REACH;
            _originY = centerY - GRID_REACH;
            _heights = new float[_side * _side];
            for (int j = 0; j < _side; j++)
                for (int i = 0; i < _side; i++)
                {
                    double x = _originX + i * CELL, y = _originY + j * CELL;
                    _heights[j * _side + i] = _blockQuery(x, y) != null ? float.NaN : _heightQuery((float)x, (float)y) ?? float.NaN;
                }

            foreach (StructureZone zone in _store.Zones)
            {
                double zoneX = zone.ZoneX * (double)_store.ZoneSize, zoneY = zone.ZoneY * (double)_store.ZoneSize;
                foreach (Building building in zone.Buildings) Block(zoneX + building.LocalX, zoneY + building.LocalY);
                foreach (Piece piece in zone.Pieces) if (!piece.Kind.IsRock) Block(zoneX + piece.LocalX, zoneY + piece.LocalY);
            }
        }

        private void Block(double x, double y)
        {
            int i = (int)Math.Round((x - _originX) / CELL), j = (int)Math.Round((y - _originY) / CELL);
            if (i >= 0 && j >= 0 && i < _side && j < _side) _heights[j * _side + i] = float.NaN;
        }

        /// <summary>가운데와 방향이 이러할 때 고칠 땅의 높이를 어림한다. 놓을 수 없으면 false.</summary>
        private bool TryScore(double centerX, double centerY, float yaw, out float change)
        {
            const int ROWS = 24;            // 앞뒤로 나누는 수
            const int COLUMNS = 9;          // 가로로 나누는 수
            change = 0.0f;
            double cos = Math.Cos(yaw), sin = Math.Sin(yaw), halfX = PalaceMaker.COUNT_X * KAN * 0.5;
            float front = 0.0f, previous = 0.0f;
            int first = 0;
            foreach (int last in new[] { 13, 18, 22, ROWS })        // 정전, 편전, 침전, 후원이 끝나는 줄
            {
                float lowest = float.MaxValue, highest = float.MinValue, sum = 0.0f;
                for (int j = first; j < last; j++)
                    for (int i = 0; i < COLUMNS; i++)
                    {
                        double x = (i / (COLUMNS - 1.0) * 2.0 - 1.0) * halfX, y = (j / (ROWS - 1.0) * 2.0 - 1.0) * HALF_DEPTH;
                        int column = (int)Math.Round((centerX + x * cos - y * sin - _originX) / CELL), row = (int)Math.Round((centerY + x * sin + y * cos - _originY) / CELL);
                        if (column < 0 || row < 0 || column >= _side || row >= _side) return false;
                        float height = _heights[row * _side + column];
                        if (float.IsNaN(height)) return false;
                        lowest = Math.Min(lowest, height);
                        highest = Math.Max(highest, height);
                        sum += height;
                    }
                float average = sum / ((last - first) * COLUMNS);
                if (first == 0) front = previous = average;
                else if (last < ROWS) previous += Math.Max(0.0f, Math.Min(2.4f, average - previous));
                if (last < ROWS)
                {
                    change = Math.Max(change, Math.Max(highest - previous, previous - lowest));
                    if (change > PalaceMaker.MAX_CHANGE) return false;
                }
                first = last;
            }
            return true;
        }
    }
}
