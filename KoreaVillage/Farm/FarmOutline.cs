using System;
using System.Collections.Generic;
using Structures;

namespace KoreaVillage
{
    /// <summary>
    /// # 배미의 둘레 (FarmOutline)
    /// 칸마다 배미 번호를 적은 바둑판에서 배미의 둘레를 뽑는다. 이웃한 배미는 같은 점을 쓴다
    ///
    /// ## 차례
    /// 1. 번호가 다른 칸 사이의 변을 잇는다. 바둑판의 꼭짓점이 점이 된다
    /// 2. 점을 이웃한 점의 가운데로 조금씩 끌어 계단을 없앤다
    /// 3. 거의 곧은 곳의 점을 뺀다
    /// 4. 배미마다 둘레를 따라 돌며 남은 점을 모은다
    ///
    /// > 점을 옮기고 빼는 일을 배미마다 하지 않고 한 번만 하므로, 둑이 어긋나지 않는다
    /// </summary>
    internal sealed class FarmOutline
    {
        private const int SMOOTH_STEPS = 4;             // 점을 끌어당기는 횟수
        private const float SMOOTH_PULL = 0.5f;         // 한 번에 끌려가는 비율
        private const int THIN_STEPS = 4;               // 점을 빼는 횟수
        private const float THIN_ERROR = 0.09f;         // 빼도 되는 점과 곧은 선의 거리 (칸)
        private const float MAX_EDGE = 5.0f;            // 변의 최대 길이 (칸)
        private static readonly int[] STEP_X = { 1, 0, -1, 0 };     // 방향 (오른쪽, 위, 왼쪽, 아래) 마다의 x
        private static readonly int[] STEP_Y = { 0, 1, 0, -1 };     // 방향마다의 y

        private readonly int _side;                     // 바둑판 한 변의 칸 수
        private readonly int _row;                      // 한 줄의 꼭짓점 수
        private readonly int[] _labels;                 // 칸마다의 배미 번호 (0 = 없음)
        private readonly float[] _x;                    // 꼭짓점의 자리 (칸)
        private readonly float[] _y;                    // 꼭짓점의 자리 (칸)
        private readonly int[] _links;                  // 꼭짓점마다 이어진 꼭짓점 넷 (방향마다 하나, -1 = 없음)

        /// <summary>
        /// 생성자. 둘레를 모두 잇고 다듬는다.
        /// </summary>
        /// <param name="labels">칸마다의 배미 번호 (0 = 없음)</param>
        /// <param name="side">바둑판 한 변의 칸 수</param>
        public FarmOutline(int[] labels, int side)
        {
            _labels = labels ?? throw new ArgumentNullException(nameof(labels));
            _side = side;
            _row = side + 1;
            _x = new float[_row * _row];
            _y = new float[_row * _row];
            _links = new int[_row * _row * 4];

            List<int> used = new List<int>();           // 둘레에 있는 꼭짓점
            for (int y = 0; y < _row; y++)
                for (int x = 0; x < _row; x++)
                {
                    int v = y * _row + x;
                    _x[v] = x;
                    _y[v] = y;
                    bool isUsed = false;
                    for (int d = 0; d < 4; d++)
                    {
                        bool isEdge = GetLeft(x, y, d) != GetRight(x, y, d);
                        _links[v * 4 + d] = isEdge ? v + STEP_X[d] + STEP_Y[d] * _row : -1;
                        isUsed |= isEdge;
                    }
                    if (isUsed) used.Add(v);
                }
            Smooth(used);
            Thin(used);
        }

        /// <summary>배미 하나의 둘레 (칸 단위의 x, y, 시계 반대 방향)를 output 에 담는다. 가운데가 뚫린 배미면 false.</summary>
        /// <param name="label">배미 번호</param>
        /// <param name="cells">그 배미의 칸 (`y * 한 변 + x`)</param>
        /// <param name="output">채울 목록 (먼저 비운다)</param>
        public bool TryTrace(int label, List<int> cells, List<float> output)
        {
            output.Clear();
            int edges = 0;                              // 배미를 왼쪽에 둔 변의 수
            int start = -1;                             // 아래가 배미가 아닌 칸. 그 칸의 아래 변에서 시작한다
            for (int i = 0; i < cells.Count; i++)
            {
                int cx = cells[i] % _side, cy = cells[i] / _side;
                if (GetLabel(cx, cy - 1) != label)
                {
                    edges++;
                    start = cells[i];
                }
                if (GetLabel(cx, cy + 1) != label) edges++;
                if (GetLabel(cx - 1, cy) != label) edges++;
                if (GetLabel(cx + 1, cy) != label) edges++;
            }
            if (start < 0) return false;

            int x = start % _side, y = start / _side, direction = 0, first = y * _row + x, steps = 0;
            do
            {
                int v = y * _row + x;
                if (_links[v * 4] != -2)                // 빼지 않은 점
                {
                    output.Add(_x[v]);
                    output.Add(_y[v]);
                }
                x += STEP_X[direction];
                y += STEP_Y[direction];
                steps++;

                // 왼쪽으로 먼저 돌아 같은 칸에 붙어 간다
                int next = -1;
                for (int turn = 1; turn >= -1 && next < 0; turn--)
                {
                    int d = (direction + turn + 4) & 3;
                    if (GetLeft(x, y, d) == label && GetRight(x, y, d) != label) next = d;
                }
                if (next < 0) return false;
                direction = next;
            }
            while ((y * _row + x != first || direction != 0) && steps <= edges);
            return steps == edges && output.Count >= 6;
        }

        /// <summary>점을 이웃한 점의 가운데 쪽으로 끌어당긴다.</summary>
        private void Smooth(List<int> used)
        {
            float[] nextX = new float[used.Count], nextY = new float[used.Count];
            for (int step = 0; step < SMOOTH_STEPS; step++)
            {
                for (int i = 0; i < used.Count; i++)
                {
                    int v = used[i], count = 0;
                    float x = 0.0f, y = 0.0f;
                    for (int d = 0; d < 4; d++)
                    {
                        int link = _links[v * 4 + d];
                        if (link < 0) continue;
                        x += _x[link];
                        y += _y[link];
                        count++;
                    }
                    nextX[i] = _x[v] + (x / count - _x[v]) * SMOOTH_PULL;
                    nextY[i] = _y[v] + (y / count - _y[v]) * SMOOTH_PULL;
                }
                for (int i = 0; i < used.Count; i++)
                {
                    _x[used[i]] = nextX[i];
                    _y[used[i]] = nextY[i];
                }
            }
        }

        /// <summary>거의 곧은 곳의 점을 뺀다. 뺀 점은 첫 이음을 -2 로 적는다.</summary>
        private void Thin(List<int> used)
        {
            bool[] isHeld = new bool[_row * _row];      // 이번 차례에는 빼지 않을 점. 나란한 점을 한꺼번에 빼면 모양이 무너진다
            for (int step = 0; step < THIN_STEPS; step++)
            {
                Array.Clear(isHeld, 0, isHeld.Length);
                for (int i = 0; i < used.Count; i++)
                {
                    int v = used[i];
                    if (isHeld[v] || _links[v * 4] == -2 || !TryGetTwoLinks(v, out int a, out int b) || a == b || IsLinked(a, b)) continue;

                    float ex = _x[b] - _x[a], ey = _y[b] - _y[a];
                    float length = (float)Math.Sqrt(ex * ex + ey * ey);
                    if (length > MAX_EDGE || length < 1.0e-3f) continue;
                    if (Math.Abs((_x[v] - _x[a]) * ey - (_y[v] - _y[a]) * ex) / length > THIN_ERROR) continue;

                    ReplaceLink(a, v, b);
                    ReplaceLink(b, v, a);
                    _links[v * 4] = -2;
                    isHeld[a] = isHeld[b] = true;
                }
            }
        }

        private bool TryGetTwoLinks(int v, out int a, out int b)
        {
            a = b = -1;
            int count = 0;
            for (int d = 0; d < 4; d++)
            {
                int link = _links[v * 4 + d];
                if (link < 0) continue;
                if (count == 0) a = link;
                else b = link;
                count++;
            }
            return count == 2;
        }

        private bool IsLinked(int a, int b)
        {
            for (int d = 0; d < 4; d++) if (_links[a * 4 + d] == b) return true;
            return false;
        }

        private void ReplaceLink(int v, int from, int to)
        {
            for (int d = 0; d < 4; d++)
                if (_links[v * 4 + d] == from)
                {
                    _links[v * 4 + d] = to;
                    return;
                }
        }

        /// <summary>꼭짓점 (x, y) 에서 그 방향으로 갈 때 왼쪽에 있는 칸의 번호</summary>
        private int GetLeft(int x, int y, int direction)
        {
            return GetLabel(direction == 0 || direction == 3 ? x : x - 1, direction == 0 || direction == 1 ? y : y - 1);
        }

        /// <summary>꼭짓점 (x, y) 에서 그 방향으로 갈 때 오른쪽에 있는 칸의 번호</summary>
        private int GetRight(int x, int y, int direction)
        {
            return GetLabel(direction == 0 || direction == 1 ? x : x - 1, direction == 1 || direction == 2 ? y : y - 1);
        }

        private int GetLabel(int x, int y)
        {
            return x < 0 || y < 0 || x >= _side || y >= _side ? 0 : _labels[y * _side + x];
        }
    }
}