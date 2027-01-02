using Common.Abstractions;
using System;
using System.Collections.Generic;
using Structures;

namespace KoreaVillage
{
    /// <summary>
    /// # 손으로 놓는 배미 (FarmPlotMaker)
    /// 겨눈 자리의 네모를 논이나 밭 하나로 만든다. 마을의 논밭은 `FarmPlanner` 가 만든다
    ///
    /// - 네모가 이웃한 배미, 집, 길, 물에 걸리면 **걸린 곳을 빼고 남은 모양**으로 만든다 -> 이웃한 배미에 바짝 붙여 이어 갈 수 있다
    /// - 걸린 곳이 없으면 모서리만 둥근 네모이다
    /// - 바닥의 높이는 깎는 흙과 돋우는 흙이 같아지는 곳이다. 밭은 비탈을 따라 기운다
    /// > 메인 스레드에서 부른다. 다 쓰면 `Release` 로 길과 물의 그림을 버린다
    /// </summary>
    public sealed class FarmPlotMaker
    {
        private const int SIDE = 56;                    // 살펴보는 바둑판 한 변의 칸 수. 칸 하나가 1 m 이다
        private const float MAX_DIAGONAL = 50.0f;       // 네모의 대각선의 최대 (m). 바둑판 안에 들어가야 한다
        private const float WAY_GAP = 1.5f;             // 길 가장자리와의 거리 (m)
        private const float WATER_GAP = 2.0f;           // 물가와의 거리 (m)
        private const float STRUCTURE_GAP = 2.5f;       // 집과 담에서 비우는 거리 (m). 둘레의 비탈이 기단을 덮지 않게 한다
        private const float FARM_GAP = 0.7f;            // 이웃한 배미의 둘레에서 비우는 거리 (m). 이 틈이 둑이 된다
        private const float MIN_AREA = 40.0f;           // 배미의 최소 넓이 (m²)
        private const float MAX_CUT = 2.0f;             // 깎거나 돋우는 높이의 최대 (m)
        private const float CORNER = 1.6f;              // 네모의 모서리를 둥글리는 거리 (m)

        private readonly IVillageGround _ground;        // 땅
        private readonly IGroundCover _cover;           // 구조물이 덮은 자리
        private readonly FarmStore _farms;              // 월드의 논밭
        private readonly float[] _heights = new float[SIDE * SIDE];     // 칸의 높이
        private readonly int[] _labels = new int[SIDE * SIDE];          // 1 = 배미가 될 칸
        private readonly bool[] _isFree = new bool[SIDE * SIDE];        // 비어 있는 칸
        private readonly List<GroundRect> _bases = new List<GroundRect>();  // 구조물이 덮은 자리 (재사용)
        private readonly List<float> _points = new List<float>();       // 둘레의 점 (월드에서 첫 칸의 왼쪽 아래까지의 거리를 뺀 값)

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="ground">땅. 마을 만들기와 따로 만든 것을 넘긴다 (`Release` 가 서로의 그림을 버리지 않게)</param>
        /// <param name="cover">구조물이 덮은 자리</param>
        /// <param name="farms">월드의 논밭</param>
        public FarmPlotMaker(IVillageGround ground, IGroundCover cover, FarmStore farms)
        {
            _ground = ground ?? throw new ArgumentNullException(nameof(ground));
            _cover = cover ?? throw new ArgumentNullException(nameof(cover));
            _farms = farms ?? throw new ArgumentNullException(nameof(farms));
        }

        /// <summary>배미 하나를 만든다. 만들 수 없으면 false 이고 problem 에 까닭을 담는다. 논밭에 더하지는 않는다.</summary>
        /// <param name="kind">논인가 밭인가</param>
        /// <param name="worldX">가운데 X (월드)</param>
        /// <param name="worldY">가운데 Y (월드)</param>
        /// <param name="yaw">긴 변의 방향 (라디안)</param>
        /// <param name="length">긴 변 (m)</param>
        /// <param name="width">짧은 변 (m)</param>
        /// <param name="plot">만든 배미</param>
        /// <param name="problem">만들 수 없는 까닭</param>
        public bool TryCreate(FarmKind kind, double worldX, double worldY, float yaw, float length, float width, out FarmPlot plot, out string problem)
        {
            if (length * length + width * width > MAX_DIAGONAL * MAX_DIAGONAL) throw new ArgumentOutOfRangeException(nameof(length));

            plot = null;
            if (!_ground.Prepare(worldX, worldY, SIDE))
            {
                problem = "길과 물을 읽는 중";
                return false;
            }

            double originX = Math.Floor(worldX) - SIDE / 2, originY = Math.Floor(worldY) - SIDE / 2;
            float cos = (float)Math.Cos(yaw), sin = (float)Math.Sin(yaw);
            problem = MarkCells(originX, originY, worldX, worldY, cos, sin, length * 0.5f, width * 0.5f, out bool isBlocked);
            if (problem != null) return false;

            List<int> cells = isBlocked ? KeepLargest() : CollectCells();
            if (cells.Count < MIN_AREA)
            {
                problem = "빈 땅이 좁음 (집, 길, 물, 다른 논밭에 걸림)";
                return false;
            }
            if (!isBlocked) AddRectangle((float)(worldX - originX), (float)(worldY - originY), cos, sin, length * 0.5f, width * 0.5f);
            else if (!new FarmOutline(_labels, SIDE).TryTrace(1, cells, _points))
            {
                problem = "가운데에 비울 자리가 있음";
                return false;
            }
            return TryBuild(kind, originX, originY, yaw, cells, out plot, out problem);
        }

        /// <summary>읽어 둔 길과 물의 그림을 버린다. 도구를 내려놓을 때 부른다.</summary>
        public void Release()
        {
            _ground.Release();
        }

        /// <summary>네모 안의 칸을 살펴본다. 지형이 없으면 까닭을 돌려준다.</summary>
        /// <param name="isBlocked">네모 안에 쓸 수 없는 칸이 있는가</param>
        private string MarkCells(double originX, double originY, double worldX, double worldY, float cos, float sin, float halfX, float halfY, out bool isBlocked)
        {
            isBlocked = false;
            _bases.Clear();
            _cover.CollectBases((float)worldX, (float)worldY, SIDE * 0.5f, _bases);
            for (int i = 0; i < _bases.Count; i++)
            {
                GroundRect rect = _bases[i];
                rect.HalfX += STRUCTURE_GAP;
                rect.HalfY += STRUCTURE_GAP;
                _bases[i] = rect;
            }

            for (int i = 0; i < _isFree.Length; i++)
            {
                _isFree[i] = false;
                _labels[i] = 0;
                double x = originX + i % SIDE + 0.5, y = originY + i / SIDE + 0.5;
                float dx = (float)(x - worldX), dy = (float)(y - worldY);
                if (Math.Abs(dx * cos + dy * sin) > halfX || Math.Abs(-dx * sin + dy * cos) > halfY) continue;

                float? height = _ground.SampleHeight((float)x, (float)y);
                if (!height.HasValue) return "지형 높이가 없음";
                _heights[i] = height.Value;
                _isFree[i] = IsCellFree(x, y);
                isBlocked |= !_isFree[i];
            }
            return null;
        }

        private bool IsCellFree(double x, double y)
        {
            if (_ground.GetWayDistance(x, y) < WAY_GAP || _ground.GetWaterDistance(x, y) < WATER_GAP || !_ground.IsOpen(x, y)) return false;
            for (int i = 0; i < _bases.Count; i++) if (_bases[i].Contains((float)x, (float)y)) return false;

            return _farms.FindPlot(x, y, FARM_GAP) == null;
        }

        /// <summary>좁은 틈을 없애고 가장 큰 덩어리만 남긴다.</summary>
        private List<int> KeepLargest()
        {
            // 3 x 3 칸이 모두 빈 곳만 쓴다
            bool[] isWide = new bool[_isFree.Length];
            for (int y = 1; y < SIDE - 1; y++)
                for (int x = 1; x < SIDE - 1; x++)
                {
                    bool isAll = true;
                    for (int k = 0; k < 9 && isAll; k++) isAll = _isFree[(y + k / 3 - 1) * SIDE + x + k % 3 - 1];
                    for (int k = 0; k < 9 && isAll; k++) isWide[(y + k / 3 - 1) * SIDE + x + k % 3 - 1] = true;
                }

            List<int> largest = new List<int>();
            Stack<int> stack = new Stack<int>();
            for (int first = 0; first < isWide.Length; first++)
            {
                if (!isWide[first]) continue;

                List<int> group = new List<int>();
                isWide[first] = false;
                stack.Push(first);
                while (stack.Count > 0)
                {
                    int i = stack.Pop();
                    group.Add(i);
                    // 네모가 바둑판의 끝에 닿지 않으므로 끝을 살피지 않아도 된다
                    for (int d = 0; d < 4; d++)
                    {
                        int next = i + (d == 0 ? 1 : d == 1 ? -1 : d == 2 ? SIDE : -SIDE);
                        if (next < 0 || next >= isWide.Length || !isWide[next]) continue;
                        isWide[next] = false;
                        stack.Push(next);
                    }
                }
                if (group.Count > largest.Count) largest = group;
            }
            for (int i = 0; i < largest.Count; i++) _labels[largest[i]] = 1;
            return largest;
        }

        private List<int> CollectCells()
        {
            List<int> cells = new List<int>();
            for (int i = 0; i < _isFree.Length; i++) if (_isFree[i]) cells.Add(i);
            return cells;
        }

        /// <summary>모서리가 둥근 네모의 점을 시계 반대 방향으로 담는다.</summary>
        private void AddRectangle(float centerX, float centerY, float cos, float sin, float halfX, float halfY)
        {
            _points.Clear();
            for (int corner = 0; corner < 4; corner++)
            {
                // (1, -1) -> (1, 1) -> (-1, 1) -> (-1, -1)
                float signX = corner < 2 ? 1.0f : -1.0f, signY = corner == 1 || corner == 2 ? 1.0f : -1.0f;
                for (int k = 0; k < 3; k++)
                {
                    double angle = (corner - 1 + k * 0.5) * Math.PI * 0.5;
                    float u = signX * (halfX - CORNER) + (float)Math.Cos(angle) * CORNER, v = signY * (halfY - CORNER) + (float)Math.Sin(angle) * CORNER;
                    _points.Add(centerX + u * cos - v * sin);
                    _points.Add(centerY + u * sin + v * cos);
                }
            }
        }

        /// <summary>바닥의 높이를 정하고 배미를 만든다.</summary>
        private bool TryBuild(FarmKind kind, double originX, double originY, float yaw, List<int> cells, out FarmPlot plot, out string problem)
        {
            plot = null;
            double meanX = 0.0, meanY = 0.0, meanZ = 0.0;
            for (int k = 0; k < cells.Count; k++)
            {
                meanX += (cells[k] % SIDE + 0.5) / cells.Count;
                meanY += (cells[k] / SIDE + 0.5) / cells.Count;
                meanZ += _heights[cells[k]] / (double)cells.Count;
            }

            double xx = 0.0, xy = 0.0, yy = 0.0, xz = 0.0, yz = 0.0;
            for (int k = 0; k < cells.Count; k++)
            {
                double dx = cells[k] % SIDE + 0.5 - meanX, dy = cells[k] / SIDE + 0.5 - meanY, dz = _heights[cells[k]] - meanZ;
                xx += dx * dx;
                xy += dx * dy;
                yy += dy * dy;
                xz += dx * dz;
                yz += dy * dz;
            }
            double determinant = xx * yy - xy * xy, slopeX = 0.0, slopeY = 0.0;
            if (kind == FarmKind.Dry && determinant > 1.0e-6)
            {
                slopeX = (xz * yy - yz * xy) / determinant;
                slopeY = (yz * xx - xz * xy) / determinant;
            }

            double change = 0.0;
            for (int k = 0; k < cells.Count; k++)
                change = Math.Max(change, Math.Abs(_heights[cells[k]] - meanZ - slopeX * (cells[k] % SIDE + 0.5 - meanX) - slopeY * (cells[k] / SIDE + 0.5 - meanY)));
            if (change > MAX_CUT)
            {
                problem = $"비탈이 심함. {change:F1} m 를 고쳐야 함 (최대 {MAX_CUT:F0} m)";
                return false;
            }

            double centerX = Math.Round(originX + meanX, 2), centerY = Math.Round(originY + meanY, 2);
            short[] points = new short[_points.Count];
            for (int k = 0; k < points.Length; k++)
                points[k] = (short)Math.Round(((k & 1) == 0 ? originX + _points[k] - centerX : originY + _points[k] - centerY) * FarmPlot.POINT_SCALE);

            int direction = (int)Math.Round(yaw / Math.PI * FarmPlot.DIRECTION_COUNT) % FarmPlot.DIRECTION_COUNT;
            if (direction < 0) direction += FarmPlot.DIRECTION_COUNT;
            byte tone = (byte)(((long)(centerX * 7.0) + (long)(centerY * 13.0)) & (FarmPlot.TONE_COUNT - 1));
            plot = new FarmPlot(kind, centerX, centerY, (float)meanZ, (float)slopeX, (float)slopeY, (byte)direction, tone, points);
            problem = null;
            return true;
        }
    }
}