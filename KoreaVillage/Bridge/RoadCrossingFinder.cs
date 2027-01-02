using System;
using System.Collections.Generic;
using Structures;

namespace KoreaVillage
{
    /// <summary>길이 강을 건너는 곳 하나</summary>
    public struct RoadCrossing
    {
        public double X0;           // 이쪽 물가의 길 가운데 X (월드)
        public double Y0;           // 이쪽 물가의 길 가운데 Y (월드)
        public double X1;           // 저쪽 물가의 길 가운데 X (월드)
        public double Y1;           // 저쪽 물가의 길 가운데 Y (월드)
        public float Length;        // 두 물가 사이의 거리 (m)
        public bool IsMainRoad;     // 큰길이나 고속도로인가. 아니면 작은 길이다
    }

    /// <summary>
    /// # 길이 강을 건너는 곳 찾기 (RoadCrossingFinder)
    /// 길과 물까지의 거리(`FeatureDistances`)만 보고, 길이 한쪽 물가에서 다른 쪽 물가로 이어지는 곳을 찾는다
    ///
    /// ## 순서
    /// 1. 2 m 칸마다 길의 가운데(`LINE`)인 칸을 물속과 물가(`SHORE`)로 나누어 적는다
    /// 2. 물속의 칸을 이어진 것끼리 묶는다. 강을 건너는 길 한 줄이 묶음 하나가 된다
    /// 3. 묶음에 바로 붙은 물가의 칸을 다시 묶는다. 이것이 길이 물에 들어가고 나오는 자리이다
    /// 4. 두 자리를 곧게 이은 줄이 물을 가로지르고 길을 따라가면 건너는 곳이다
    ///
    /// - 물가를 따라가는 길은 건너는 곳이 아니다. 굽이에서 물에 스쳐도, 이은 줄이 물가와 나란하므로 걸러진다
    /// - 섬을 지나는 길은 섬의 이쪽과 저쪽을 따로 센다
    /// </summary>
    public sealed class RoadCrossingFinder
    {
        public const float MARGIN = 210.0f;             // 살피는 네모의 밖으로 더 보는 거리 (m). `MAX_LENGTH` 의 절반보다 커야 한다

        private const float CELL = 2.0f;                // 칸의 크기 (m)
        private const float LINE = 3.0f;                // 길의 가운데에서 이만큼까지 길로 본다 (m)
        private const float SHORE = 3.0f;               // 물가에서 이만큼 밖까지 본다 (m)
        private const float MIN_LENGTH = 3.0f;          // 가장 짧은 건너는 곳 (m)
        private const float MAX_LENGTH = 400.0f;        // 가장 긴 건너는 곳 (m). 다리를 놓기에 너무 넓은 곳에는 나루터를 놓는다
        private const float WET_SHARE = 0.85f;          // 이은 줄이 물 위에 있어야 하는 비율
        private const float LANDING_REACH = 6.5f;       // 물가의 자리 하나로 보는 크기 (m)
        private const float MEAN_STRAY = 2.0f;          // 벗어난 거리의 평균은 이만큼까지 (m). 여기에 길이의 `MEAN_STRAY_SHARE` 를 더한다
        private const float MEAN_STRAY_SHARE = 0.05f;   // 긴 줄에 더 봐주는 비율
        private const float STRAY_COST = 4.0f;          // 이을 자리가 여럿일 때, 길에서 1 m 벗어난 것을 이만큼 더 긴 것으로 친다 (m)
        private const float SAME_GAP = 12.0f;           // 가운데가 이보다 가까운 두 곳은 하나로 본다 (m)
        private const float ENTER_SLOPE = 0.3f;         // 물가에서 1 m 나아갈 때 물에 이만큼은 가까워져야 한다. 물가와 나란하면 0, 곧장 들어가면 1
        private const float ENTER_REACH = 1.5f;         // 그것을 재는 앞뒤의 거리 (m)
        private const float MIDDLE_SHARE = 0.2f;        // 이은 줄은 물가에서 길이의 이만큼은 멀어져야 한다. 곧장 건너면 0.5, 굽이를 스치면 0 에 가깝다
        private const float STRAY = 14.0f;              // 이은 줄이 길에서 벗어나도 되는 거리 (m). 굽은 길은 곧은 다리로 건널 수 없다

        private const byte WET = 1;                     // 칸의 값: 물속의 길
        private const byte DRY = 2;                     // 칸의 값: 물가의 길
        private const byte TOUCHING = 3;                // 칸의 값: 지금 보는 묶음에 붙은 물가의 길
        private const byte DONE = 4;                    // 칸의 값: 이미 묶은 물속의 길

        /// <summary>길이 물에 들어가는 자리</summary>
        private struct Landing
        {
            public double X;        // 가운데 X (월드)
            public double Y;        // 가운데 Y (월드)
        }

        /// <summary>곧게 건널 수 있는 두 자리</summary>
        private struct Link
        {
            public int From;                // `_landings` 의 번호
            public int To;                  // `_landings` 의 번호
            public float Cost;              // 작은 것부터 잇는다 (m)
            public RoadCrossing Crossing;   // 이은 결과
        }

        private readonly Func<double, double, FeatureDistances> _sample;        // 그 자리의 길과 물까지의 거리
        private readonly List<int> _group = new List<int>();        // 이어진 칸 (재사용)
        private readonly List<int> _shore = new List<int>();        // 묶음에 붙은 물가의 칸 (재사용)
        private readonly List<int> _landing = new List<int>();      // 그 가운데 이어진 칸 (재사용)
        private readonly List<Landing> _landings = new List<Landing>();     // 묶음 하나의 물가 (재사용)
        private readonly List<Link> _links = new List<Link>();              // 묶음 하나에서 이을 수 있는 짝 (재사용)
        private readonly HashSet<int> _isUsed = new HashSet<int>();         // 이미 이은 자리 (재사용)
        private readonly List<(double x, double y)> _middles = new List<(double x, double y)>();     // 이은 곳의 가운데 (재사용)

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="sample">월드 (x, y) 에서 길과 물까지의 거리</param>
        public RoadCrossingFinder(Func<double, double, FeatureDistances> sample)
        {
            _sample = sample ?? throw new ArgumentNullException(nameof(sample));
        }

        /// <summary>네모 안에 가운데가 있는 건너는 곳을 모두 찾는다. 작은 길이 앞, 같으면 짧은 것이 앞이다.</summary>
        /// <param name="left">네모의 왼쪽 (월드 X)</param>
        /// <param name="bottom">네모의 아래 (월드 Y)</param>
        /// <param name="size">네모 한 변의 길이 (m)</param>
        /// <param name="output">채울 목록 (먼저 비운다)</param>
        public void Find(double left, double bottom, float size, List<RoadCrossing> output)
        {
            output.Clear();
            int side = (int)Math.Ceiling((size + 2.0f * MARGIN) / CELL) + 1;
            double originX = left - MARGIN, originY = bottom - MARGIN;
            byte[] cells = new byte[side * side];       // `WET` 와 그 아래의 값. 0 = 길이나 물가가 아님
            for (int y = 1; y < side - 1; y++)
                for (int x = 1; x < side - 1; x++)
                {
                    FeatureDistances at = _sample(originX + x * CELL, originY + y * CELL);
                    if (at.Water < SHORE && GetWay(at) < LINE) cells[y * side + x] = at.Water < 0.0f ? WET : DRY;
                }

            for (int i = 0; i < cells.Length; i++)
            {
                if (cells[i] != WET) continue;
                Spread(cells, side, i, DONE, _group);
                CollectLandings(cells, side, originX, originY);
                Connect(left, bottom, size, output);
            }
            output.Sort((a, b) => a.IsMainRoad != b.IsMainRoad ? (a.IsMainRoad ? 1 : -1) : a.Length.CompareTo(b.Length));
        }

        /// <summary>묶음 하나에서 물가의 자리를 모은다 (`_landings`).</summary>
        private void CollectLandings(byte[] cells, int side, double originX, double originY)
        {
            _landings.Clear();
            _shore.Clear();
            for (int i = 0; i < _group.Count; i++)
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int next = _group[i] + dy * side + dx;
                        if (cells[next] != DRY) continue;
                        cells[next] = TOUCHING;
                        _shore.Add(next);
                    }

            for (int i = 0; i < _shore.Count; i++)
            {
                if (cells[_shore[i]] != TOUCHING) continue;

                Spread(cells, side, _shore[i], DRY, _landing);      // 되돌려 둔다. 좁은 섬의 물가는 두 묶음에 함께 붙는다
                while (_landing.Count > 0) TakeLanding(side, originX, originY);
            }
        }

        /// <summary>
        /// 이어진 물가의 칸에서 `LANDING_REACH` 안의 것을 덜어 자리 하나로 삼는다
        /// - 보통은 한 번에 모두 덜린다. 강가의 길과 만나는 다리목에서는 물가의 칸이 강을 따라 길게 이어지므로 나누어야 한다
        /// </summary>
        private void TakeLanding(int side, double originX, double originY)
        {
            int firstX = _landing[0] % side, firstY = _landing[0] / side, count = 0, left = 0;
            double x = 0.0, y = 0.0;
            for (int k = 0; k < _landing.Count; k++)
            {
                int cellX = _landing[k] % side, cellY = _landing[k] / side;
                int dx = cellX - firstX, dy = cellY - firstY;
                if ((dx * dx + dy * dy) * CELL * CELL > LANDING_REACH * LANDING_REACH)
                {
                    _landing[left++] = _landing[k];
                    continue;
                }
                x += cellX;
                y += cellY;
                count++;
            }
            _landing.RemoveRange(left, _landing.Count - left);
            _landings.Add(new Landing { X = originX + x / count * CELL, Y = originY + y / count * CELL });
        }

        /// <summary>곧게 건널 수 있는 두 자리 가운데 가깝고 길에서 덜 벗어나는 짝부터 잇는다. 이은 자리는 다시 쓰지 않는다.</summary>
        private void Connect(double left, double bottom, float size, List<RoadCrossing> output)
        {
            _links.Clear();
            for (int a = 0; a < _landings.Count; a++)
                for (int b = a + 1; b < _landings.Count; b++)
                {
                    Landing from = _landings[a], to = _landings[b];
                    double dx = to.X - from.X, dy = to.Y - from.Y;
                    float length = (float)Math.Sqrt(dx * dx + dy * dy);
                    if (length < MIN_LENGTH || length > MAX_LENGTH || !IsCrossing(from, to, length, out bool isMain, out float stray)) continue;

                    _links.Add(new Link
                    {
                        From = a,
                        To = b,
                        Cost = length + stray * STRAY_COST,
                        Crossing = new RoadCrossing { X0 = from.X, Y0 = from.Y, X1 = to.X, Y1 = to.Y, Length = length, IsMainRoad = isMain }
                    });
                }
            _links.Sort((x, y) => x.Cost.CompareTo(y.Cost));

            _isUsed.Clear();
            _middles.Clear();
            foreach (Link link in _links)
            {
                double middleX = (link.Crossing.X0 + link.Crossing.X1) * 0.5, middleY = (link.Crossing.Y0 + link.Crossing.Y1) * 0.5;
                if (_isUsed.Contains(link.From) || _isUsed.Contains(link.To) || IsKnown(middleX, middleY)) continue;

                _isUsed.Add(link.From);
                _isUsed.Add(link.To);
                _middles.Add((middleX, middleY));
                if (middleX >= left && middleY >= bottom && middleX < left + size && middleY < bottom + size) output.Add(link.Crossing);     // 옆 네모의 것은 옆에서 센다
            }
        }

        /// <summary>이 묶음에서 가까이에 이미 이은 곳이 있는가</summary>
        private bool IsKnown(double x, double y)
        {
            foreach ((double x, double y) middle in _middles)
                if ((middle.x - x) * (middle.x - x) + (middle.y - y) * (middle.y - y) < SAME_GAP * SAME_GAP) return true;
            return false;
        }

        /// <summary>두 자리를 이은 줄이 물을 가로지르고 길을 따라가는가</summary>
        /// <param name="isMain">큰길이나 고속도로인가</param>
        /// <param name="stray">길에서 벗어난 거리의 평균 (m)</param>
        private bool IsCrossing(Landing from, Landing to, float length, out bool isMain, out float stray)
        {
            int steps = Math.Max(4, (int)(length / CELL)), wet = 0, main = 0;
            float deepest = 0.0f;       // 물가에서 가장 먼 거리
            double stepX = (to.X - from.X) / length * ENTER_REACH, stepY = (to.Y - from.Y) / length * ENTER_REACH;
            isMain = false;
            stray = 0.0f;
            if (_sample(from.X - stepX, from.Y - stepY).Water - _sample(from.X + stepX, from.Y + stepY).Water < ENTER_SLOPE * 2.0f * ENTER_REACH) return false;
            if (_sample(to.X + stepX, to.Y + stepY).Water - _sample(to.X - stepX, to.Y - stepY).Water < ENTER_SLOPE * 2.0f * ENTER_REACH) return false;
            for (int i = 1; i < steps; i++)
            {
                double t = i / (double)steps;
                FeatureDistances at = _sample(from.X + (to.X - from.X) * t, from.Y + (to.Y - from.Y) * t);
                float way = GetWay(at);
                if (way > STRAY) return false;
                stray += way / (steps - 1);
                if (at.Water < 0.5f) wet++;
                deepest = Math.Max(deepest, -at.Water);
                if (Math.Min(at.Motorway, at.Road) <= at.Path) main++;
            }
            isMain = main * 2 > steps - 1;
            return wet >= (steps - 1) * WET_SHARE && deepest + CELL * 0.5f >= length * MIDDLE_SHARE && stray <= MEAN_STRAY + length * MEAN_STRAY_SHARE;
        }

        /// <summary>한 칸에서 값이 같은 이어진 칸(여덟 방향)을 모두 모으고, 그 칸의 값을 바꾼다.</summary>
        /// <param name="value">바꿀 값. 처음 칸의 값과 달라야 한다</param>
        private static void Spread(byte[] cells, int side, int start, byte value, List<int> output)
        {
            byte old = cells[start];
            output.Clear();
            output.Add(start);
            cells[start] = value;
            for (int i = 0; i < output.Count; i++)
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int next = output[i] + dy * side + dx;      // 맨 가장자리의 칸은 늘 0 이라 밖으로 나가지 않는다
                        if (cells[next] != old) continue;
                        cells[next] = value;
                        output.Add(next);
                    }
        }

        /// <summary>가장 가까운 길의 가운데까지의 거리 (m)</summary>
        private static float GetWay(FeatureDistances at) => Math.Min(at.Path, Math.Min(at.Road, at.Motorway));
    }
}
