using System;
using System.Collections.Generic;

namespace Structures
{
    /// <summary>
    /// # 절벽 메시 만들기 (CliffMesher)
    /// `CliffShape` 의 겉면을 따라 메시를 만든다. 존 하나를 타일로 나누고, 타일마다 자세한 정도(LOD)를 셋 만든다
    ///
    /// ## 만드는 법 (surface nets)
    /// 1. 공간을 정육면체 칸으로 나누고 모서리마다 깊이를 구한다
    /// 2. 안팎이 바뀌는 칸마다 꼭짓점 하나를, 겉면이 지나는 곳의 한가운데에 놓는다
    /// 3. 안팎이 바뀌는 변마다 그 변을 둘러싼 네 칸의 꼭짓점을 사각형으로 잇는다
    ///
    /// 지형처럼 위에서 내려다본 격자가 아니라서, 선 벽도 눕힌 땅과 같은 크기로 나뉘고 처마처럼 튀어나온 모양도 된다
    ///
    /// ## 꼭짓점 (float 9개)
    /// 존 원점 기준 자리 3, 법선 3, 그늘진 정도 1 (1 = 트인 곳), 땅에서의 높이 1 (m), 기둥의 밝기 1 (배)
    ///
    /// ---
    /// > 땅속에 묻힌 면은 빼고, 옆 타일과는 같은 꼭짓점을 쓰므로 틈이 없다. LOD 가 다른 타일 사이의 틈은 뒤의 땅이 막는다
    /// > 상태가 없어 어느 스레드에서나 부를 수 있다
    /// </summary>
    internal static class CliffMesher
    {
        public const int FLOATS_PER_VERTEX = 9;                 // 꼭짓점 하나의 float 수
        public const int LOD_COUNT = 3;                         // 자세한 정도의 수
        public const int TILE_SIZE = 64;                        // 타일 한 변 (m)
        public static readonly float[] CELLS = { 0.64f, 1.28f, 2.56f }; // LOD 마다의 칸의 크기 (m). 타일 한 변을 나누어떨어지게 한다

        private const float BURIED = 0.8f;                      // 땅에서 이보다 깊은 면은 뺀다 (m)

        /// <summary>타일 하나</summary>
        public sealed class Tile
        {
            public float MinX, MinY, MinZ;                      // 감싸는 상자의 작은 쪽 (존 원점 기준)
            public float MaxX, MaxY, MaxZ;                      // 감싸는 상자의 큰 쪽
            public readonly int[] First = new int[LOD_COUNT];   // LOD 마다 첫 인덱스의 자리
            public readonly int[] Count = new int[LOD_COUNT];   // LOD 마다 인덱스의 수
        }

        /// <summary>존 하나의 메시</summary>
        public sealed class Result
        {
            public readonly List<float> Vertices = new List<float>();   // 꼭짓점
            public readonly List<uint> Indices = new List<uint>();      // 삼각형
            public readonly List<Tile> Tiles = new List<Tile>();        // 면이 있는 타일
        }

        /// <summary>존 하나의 절벽을 메시로 만든다. 절벽이 없으면 빈 결과이다.</summary>
        /// <param name="shape">존과 그 둘레를 읽은 절벽</param>
        /// <param name="zoneX">존 X</param>
        /// <param name="zoneY">존 Y</param>
        /// <param name="zoneSize">존 한 변 (m)</param>
        public static Result Build(CliffShape shape, int zoneX, int zoneY, int zoneSize)
        {
            Result result = new Result();
            if (!shape.HasCliff) return result;

            for (int ty = 0; ty < zoneSize / TILE_SIZE; ty++)
            {
                for (int tx = 0; tx < zoneSize / TILE_SIZE; tx++)
                {
                    if (!HasCliff(shape, zoneX * zoneSize + tx * TILE_SIZE, zoneY * zoneSize + ty * TILE_SIZE)) continue;

                    Tile tile = new Tile
                    {
                        MinX = float.MaxValue,
                        MinY = float.MaxValue,
                        MinZ = float.MaxValue,
                        MaxX = float.MinValue,
                        MaxY = float.MinValue,
                        MaxZ = float.MinValue
                    };
                    for (int lod = 0; lod < LOD_COUNT; lod++)
                    {
                        tile.First[lod] = result.Indices.Count;
                        AddTile(result, tile, shape, zoneX * zoneSize, zoneY * zoneSize, tx * TILE_SIZE, ty * TILE_SIZE, CELLS[lod]);
                        tile.Count[lod] = result.Indices.Count - tile.First[lod];
                    }
                    if (tile.Count[0] > 0) result.Tiles.Add(tile);
                }
            }
            return result;
        }

        private static bool HasCliff(CliffShape shape, float worldX, float worldY)
        {
            for (int y = 0; y <= TILE_SIZE; y += 4)
                for (int x = 0; x <= TILE_SIZE; x += 4)
                    if (shape.IsNearCliff(worldX + x, worldY + y)) return true;
            return false;
        }

        /// <summary>타일 하나를 한 가지 크기의 칸으로 만든다.</summary>
        private static void AddTile(Result result, Tile tile, CliffShape shape, int originX, int originY, int tileX, int tileY, float cell)
        {
            // 칸 [-1, n) 의 꼭짓점과, 법선을 구할 모서리 [-2, n + 1] 이 필요하다. 배열의 0 은 -2 이다
            int n = (int)Math.Round(TILE_SIZE / cell), side = n + 4;
            CliffShape.Column[] columns = new CliffShape.Column[side * side];
            float bottom = float.MaxValue, top = float.MinValue;
            for (int y = 0; y < side; y++)
            {
                for (int x = 0; x < side; x++)
                {
                    CliffShape.Column column = shape.FindColumn(originX + tileX + (x - 2) * cell, originY + tileY + (y - 2) * cell);
                    columns[y * side + x] = column;
                    if (!shape.TryGetRange(ref column, out float low, out float high)) continue;
                    bottom = Math.Min(bottom, low);
                    top = Math.Max(top, high);
                }
            }
            if (bottom > top) return;

            int firstZ = (int)Math.Floor(bottom / cell) - 2, levels = (int)Math.Ceiling(top / cell) + 3 - firstZ;
            float[] field = new float[side * side * levels];
            for (int i = 0; i < field.Length; i++) field[i] = CliffShape.OUTSIDE;
            for (int k = 0; k < columns.Length; k++)
            {
                if (!shape.TryGetRange(ref columns[k], out float low, out float high)) continue;
                int from = Math.Max(0, (int)Math.Floor(low / cell) - firstZ), to = Math.Min(levels - 1, (int)Math.Ceiling(high / cell) - firstZ);
                for (int z = 0; z < from; z++) field[z * side * side + k] = 4.0f;      // 더 깊은 곳은 땅속이다
                for (int z = from; z <= to; z++) field[z * side * side + k] = shape.GetDepth(ref columns[k], (z + firstZ) * cell);
            }

            // 칸마다 꼭짓점
            int layer = side * side, firstVertex = result.Vertices.Count / FLOATS_PER_VERTEX;
            int[] vertexOf = new int[layer * levels];
            List<bool> isBuried = new List<bool>(), isBorder = new List<bool>();
            for (int z = 1; z < levels - 2; z++)
            {
                for (int y = 1; y <= n + 1; y++)
                {
                    for (int x = 1; x <= n + 1; x++)
                    {
                        int i = z * layer + y * side + x;
                        vertexOf[i] = -1;
                        if (!TryPlace(field, i, side, layer, out float px, out float py, out float pz)) continue;

                        float gx = Gradient(field, i, 1, side, layer, px, py, pz), gy = Gradient(field, i, side, side, layer, px, py, pz), gz = Gradient(field, i, layer, side, layer, px, py, pz);
                        float length = (float)Math.Sqrt(gx * gx + gy * gy + gz * gz);
                        if (length < 1.0e-6f) { gz = -1.0f; length = 1.0f; }
                        gx /= -length;      // 깊이가 얕아지는 쪽이 바깥이다
                        gy /= -length;
                        gz /= -length;

                        float localX = tileX + (x - 2 + px) * cell, localY = tileY + (y - 2 + py) * cell, worldZ = (z + firstZ + pz) * cell;
                        float ground = shape.GetGround(originX + localX, originY + localY);
                        isBuried.Add(worldZ < ground - BURIED);
                        isBorder.Add(x <= 2 || y <= 2 || x >= n || y >= n);
                        vertexOf[i] = result.Vertices.Count / FLOATS_PER_VERTEX;
                        result.Vertices.Add(localX);
                        result.Vertices.Add(localY);
                        result.Vertices.Add(worldZ);
                        result.Vertices.Add(gx);
                        result.Vertices.Add(gy);
                        result.Vertices.Add(gz);
                        result.Vertices.Add(GetOpenness(field, x + px, y + py, z + pz, gx, gy, gz, side, layer, levels, cell));
                        result.Vertices.Add(Math.Max(-9.0f, Math.Min(60.0f, worldZ - ground)));
                        result.Vertices.Add(columns[y * side + x].Tone > 0.0f ? columns[y * side + x].Tone : 1.0f);

                        tile.MinX = Math.Min(tile.MinX, localX);
                        tile.MinY = Math.Min(tile.MinY, localY);
                        tile.MinZ = Math.Min(tile.MinZ, worldZ);
                        tile.MaxX = Math.Max(tile.MaxX, localX);
                        tile.MaxY = Math.Max(tile.MaxY, localY);
                        tile.MaxZ = Math.Max(tile.MaxZ, worldZ);
                    }
                }
            }

            // 안팎이 바뀌는 변마다 사각형. 변이 시작하는 모서리가 타일 안에 있는 것만 맡는다
            int firstIndex = result.Indices.Count;
            for (int z = 2; z < levels - 2; z++)
            {
                for (int y = 2; y < n + 2; y++)
                {
                    for (int x = 2; x < n + 2; x++)
                    {
                        int i = z * layer + y * side + x;
                        bool isInside = field[i] > 0.0f;
                        if (isInside != field[i + 1] > 0.0f) AddQuad(result, vertexOf, isBuried, firstVertex, i, side, layer, isInside);
                        if (isInside != field[i + side] > 0.0f) AddQuad(result, vertexOf, isBuried, firstVertex, i, layer, 1, isInside);
                        if (isInside != field[i + layer] > 0.0f) AddQuad(result, vertexOf, isBuried, firstVertex, i, 1, side, isInside);
                    }
                }
            }
            RemoveFloating(result, isBuried, isBorder, firstVertex, firstIndex);
        }

        /// <summary>땅에 닿지 않고 떠 있는 조각을 뺀다. 타일의 가장자리에 닿은 것은 옆 타일로 이어질 수 있으므로 남긴다</summary>
        private static void RemoveFloating(Result result, List<bool> isBuried, List<bool> isBorder, int firstVertex, int firstIndex)
        {
            int[] parent = new int[isBuried.Count];
            for (int i = 0; i < parent.Length; i++) parent[i] = i;
            for (int i = firstIndex; i < result.Indices.Count; i += 3)
            {
                int a = FindRoot(parent, (int)result.Indices[i] - firstVertex);
                parent[FindRoot(parent, (int)result.Indices[i + 1] - firstVertex)] = a;
                parent[FindRoot(parent, (int)result.Indices[i + 2] - firstVertex)] = a;
            }

            bool[] isKept = new bool[parent.Length];
            for (int i = 0; i < parent.Length; i++)
                if (isBuried[i] || isBorder[i]) isKept[FindRoot(parent, i)] = true;

            int next = firstIndex;
            for (int i = firstIndex; i < result.Indices.Count; i += 3)
            {
                if (!isKept[FindRoot(parent, (int)result.Indices[i] - firstVertex)]) continue;
                for (int k = 0; k < 3; k++) result.Indices[next++] = result.Indices[i + k];
            }
            result.Indices.RemoveRange(next, result.Indices.Count - next);
        }

        /// <summary>이어진 묶음의 대표를 찾는다.</summary>
        private static int FindRoot(int[] parent, int i)
        {
            while (parent[i] != i) i = parent[i] = parent[parent[i]];
            return i;
        }

        /// <summary>칸 안에서 겉면이 지나는 곳의 한가운데. 지나지 않으면 false.</summary>
        private static bool TryPlace(float[] field, int i, int side, int layer, out float px, out float py, out float pz)
        {
            px = py = pz = 0.0f;
            int mask = 0;
            for (int k = 0; k < 8; k++)
                if (field[i + (k & 1) + ((k >> 1) & 1) * side + (k >> 2) * layer] > 0.0f) mask |= 1 << k;
            if (mask == 0 || mask == 255) return false;

            int count = 0;
            for (int a = 0; a < 8; a++)
            {
                for (int axis = 0; axis < 3; axis++)
                {
                    int b = a | (1 << axis);
                    if (b == a || ((mask >> a) & 1) == ((mask >> b) & 1)) continue;
                    float from = field[i + (a & 1) + ((a >> 1) & 1) * side + (a >> 2) * layer], to = field[i + (b & 1) + ((b >> 1) & 1) * side + (b >> 2) * layer];
                    float t = from / (from - to);
                    px += (a & 1) + (axis == 0 ? t : 0.0f);
                    py += ((a >> 1) & 1) + (axis == 1 ? t : 0.0f);
                    pz += (a >> 2) + (axis == 2 ? t : 0.0f);
                    count++;
                }
            }
            px /= count;
            py /= count;
            pz /= count;
            return true;
        }

        /// <summary>꼭짓점 자리에서 step 방향으로 깊이가 바뀌는 정도. 칸 앞뒤까지 보아 매끄럽게 한다</summary>
        private static float Gradient(float[] field, int i, int step, int side, int layer, float px, float py, float pz)
        {
            float sum = 0.0f;
            for (int k = 0; k < 8; k++)
            {
                float weight = ((k & 1) != 0 ? px : 1.0f - px) * ((k & 2) != 0 ? py : 1.0f - py) * ((k & 4) != 0 ? pz : 1.0f - pz);
                int corner = i + (k & 1) + ((k >> 1) & 1) * side + (k >> 2) * layer;
                sum += weight * (field[corner + step] - field[corner - step]);
            }
            return sum;
        }

        /// <summary>바깥쪽으로 조금씩 나아가며 둘레의 바위에 얼마나 가려졌는지 본다 (1 = 트인 곳, 0 = 깊은 틈)</summary>
        private static float GetOpenness(float[] field, float x, float y, float z, float nx, float ny, float nz, int side, int layer, int levels, float cell)
        {
            const int STEPS = 3;
            float blocked = 0.0f;
            for (int k = 1; k <= STEPS; k++)
            {
                float reach = 0.9f * k;      // m
                int sx = (int)Math.Round(x + nx * reach / cell), sy = (int)Math.Round(y + ny * reach / cell), sz = (int)Math.Round(z + nz * reach / cell);
                if (sx < 0 || sy < 0 || sz < 0 || sx >= side || sy >= side || sz >= levels) break;
                float free = -field[sz * layer + sy * side + sx];        // 겉면까지 남은 거리. 트인 곳이면 reach 와 같다
                blocked += Math.Max(0.0f, Math.Min(1.0f, (reach - free) / reach)) / k;
            }
            return Math.Max(0.0f, 1.0f - blocked / 1.83f * Math.Min(1.0f, 1.0f / cell));       // 칸이 크면 어림이 거칠므로 덜 어둡게 한다
        }

        /// <summary>변 하나를 둘러싼 네 칸을 잇는다. 넷 모두 땅속이면 뺀다</summary>
        private static void AddQuad(Result result, int[] vertexOf, List<bool> isBuried, int firstVertex, int i, int stepU, int stepV, bool isInside)
        {
            int a = vertexOf[i - stepU - stepV], b = vertexOf[i - stepV], c = vertexOf[i], d = vertexOf[i - stepU];
            if (a < 0 || b < 0 || c < 0 || d < 0) return;
            if (isBuried[a - firstVertex] && isBuried[b - firstVertex] && isBuried[c - firstVertex] && isBuried[d - firstVertex]) return;

            // 바깥에서 볼 때 반시계 방향으로 감는다
            result.Indices.Add((uint)a);
            result.Indices.Add((uint)(isInside ? b : d));
            result.Indices.Add((uint)c);
            result.Indices.Add((uint)a);
            result.Indices.Add((uint)c);
            result.Indices.Add((uint)(isInside ? d : b));
        }
    }
}
