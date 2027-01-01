using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Structures;

namespace Landscape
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
    /// ## 꼭짓점 (`Vertex`, 20 바이트)
    /// 존 원점 기준 자리, 법선, 그늘진 정도 (1 = 트인 곳), 땅에서의 높이 (m), 기둥의 밝기 (배). 자리 말고는 한 바이트씩에 담는다
    /// 인덱스는 타일과 LOD 마다 0 부터 세어 두 바이트에 담는다
    ///
    /// ---
    /// > 땅속에 묻힌 면은 빼고, 옆 타일과는 같은 꼭짓점을 쓰므로 틈이 없다. LOD 가 다른 타일 사이의 틈은 뒤의 땅이 막는다
    /// > 만들 때 쓰는 큰 배열은 `Workspace` 에 두고 돌려 쓴다. 존마다 새로 받으면 메모리를 치우느라 화면이 멈칫한다
    /// ! `Workspace` 하나는 한 스레드에서만 쓴다
    /// </summary>
    internal static class CliffMesher
    {
        public const int LOD_COUNT = 3;                         // 자세한 정도의 수
        public const int TILE_SIZE = 64;                        // 타일 한 변 (m)
        public static readonly float[] CELLS = { 0.64f, 1.28f, 2.56f }; // LOD 마다의 칸의 크기 (m). 타일 한 변을 나누어떨어지게 한다

        private const float BURIED = 0.8f;                      // 땅에서 이보다 깊은 면은 뺀다 (m)
        private const int MAX_VERTICES = 65535;                 // 타일 하나, LOD 하나의 최대 꼭짓점 수. 인덱스가 두 바이트이다

        /// <summary>꼭짓점 하나. `Cliff.vert` 의 입력과 순서가 같다</summary>
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct Vertex
        {
            public const int SIZE = 20;                         // 크기 (바이트)

            public float X, Y, Z;                               // 존 원점 기준 자리 (높이는 월드)
            public sbyte NormalX, NormalY, NormalZ, NormalPad;  // 바깥쪽 (-127 ~ 127)
            public byte Open;                                   // 트인 정도 (255 = 트인 곳)
            public byte Height;                                 // 땅에서의 높이 (-0.5 ~ 2.05 m 를 0 ~ 255 로)
            public byte Tone;                                   // 기둥의 밝기 (0 ~ 2 배를 0 ~ 255 로)
            public byte Pad;                                    // 쓰지 않는다
        }

        /// <summary>타일 하나</summary>
        public sealed class Tile
        {
            public float MinX = float.MaxValue, MinY = float.MaxValue, MinZ = float.MaxValue;       // 감싸는 상자의 작은 쪽 (존 원점 기준)
            public float MaxX = float.MinValue, MaxY = float.MinValue, MaxZ = float.MinValue;       // 감싸는 상자의 큰 쪽
            public readonly int[] First = new int[LOD_COUNT];       // LOD 마다 첫 인덱스의 자리
            public readonly int[] Count = new int[LOD_COUNT];       // LOD 마다 인덱스의 수
            public readonly int[] FirstVertex = new int[LOD_COUNT]; // LOD 마다 첫 꼭짓점의 자리. 인덱스에 더한다
            public readonly int[] VertexCount = new int[LOD_COUNT]; // LOD 마다 꼭짓점의 수

            /// <summary>다른 상자까지 감싸게 넓힌다.</summary>
            public void Include(Tile other)
            {
                MinX = Math.Min(MinX, other.MinX);
                MinY = Math.Min(MinY, other.MinY);
                MinZ = Math.Min(MinZ, other.MinZ);
                MaxX = Math.Max(MaxX, other.MaxX);
                MaxY = Math.Max(MaxY, other.MaxY);
                MaxZ = Math.Max(MaxZ, other.MaxZ);
            }
        }

        /// <summary>존 하나의 메시. 배열은 돌려 쓰므로 실제 길이는 `VertexCount`, `IndexCount` 이다</summary>
        public sealed class Result
        {
            public Vertex[] Vertices = new Vertex[1 << 16];     // 꼭짓점
            public ushort[] Indices = new ushort[1 << 18];      // 삼각형
            public int VertexCount;                             // 꼭짓점 수
            public int IndexCount;                              // 인덱스 수
            public List<Tile> Tiles;                            // 면이 있는 타일
        }

        /// <summary>만들 때 쓰는 큰 배열. 모자라면 늘리고, 줄이지 않는다</summary>
        public sealed class Workspace
        {
            internal CliffShape.Column[] Columns = new CliffShape.Column[0];    // 자리마다의 기둥
            internal float[] Field = new float[0];              // 모서리마다의 깊이
            internal int[] VertexOf = new int[0];               // 칸마다의 꼭짓점 번호
            internal bool[] IsBuried = new bool[0];             // 꼭짓점이 땅속인가
            internal bool[] IsBorder = new bool[0];             // 꼭짓점이 타일의 가장자리에 있는가
            internal int[] Parent = new int[0];                 // 이어진 조각을 묶는 데 쓴다
            internal int[] Triangles = new int[0];              // 지금 만드는 삼각형. 꼭짓점의 번호는 타일 안에서 센다
            internal int TriangleCount;                         // Triangles 에 든 수

            internal static void Reserve<T>(ref T[] array, int length)
            {
                if (array.Length < length) Array.Resize(ref array, length + length / 4);
            }
        }

        /// <summary>존 하나의 절벽을 메시로 만든다. 절벽이 없으면 빈 결과이다.</summary>
        /// <param name="shape">존과 그 둘레를 읽은 절벽</param>
        /// <param name="zoneX">존 X</param>
        /// <param name="zoneY">존 Y</param>
        /// <param name="zoneSize">존 한 변 (m)</param>
        /// <param name="finest">만들 가장 자세한 LOD. 먼 존은 거친 것만 만든다. 만들지 않은 LOD 의 `Count` 는 0 이다</param>
        /// <param name="work">큰 배열</param>
        /// <param name="result">담을 곳. 앞의 것은 지운다</param>
        public static void Build(CliffShape shape, int zoneX, int zoneY, int zoneSize, int finest, Workspace work, Result result)
        {
            result.VertexCount = result.IndexCount = 0;
            result.Tiles = new List<Tile>();
            if (!shape.HasCliff) return;

            for (int ty = 0; ty < zoneSize / TILE_SIZE; ty++)
            {
                for (int tx = 0; tx < zoneSize / TILE_SIZE; tx++)
                {
                    if (!HasCliff(shape, zoneX * zoneSize + tx * TILE_SIZE, zoneY * zoneSize + ty * TILE_SIZE)) continue;

                    Tile tile = new Tile();
                    bool isEmpty = true;
                    for (int lod = finest; lod < LOD_COUNT; lod++)
                    {
                        tile.First[lod] = result.IndexCount;
                        tile.FirstVertex[lod] = result.VertexCount;
                        AddTile(result, tile, shape, zoneX * zoneSize, zoneY * zoneSize, tx * TILE_SIZE, ty * TILE_SIZE, CELLS[lod], work);
                        tile.Count[lod] = result.IndexCount - tile.First[lod];
                        tile.VertexCount[lod] = result.VertexCount - tile.FirstVertex[lod];
                        isEmpty &= tile.Count[lod] == 0;
                    }
                    if (!isEmpty) result.Tiles.Add(tile);
                }
            }
        }

        private static bool HasCliff(CliffShape shape, float worldX, float worldY)
        {
            for (int y = 0; y <= TILE_SIZE; y += 4)
                for (int x = 0; x <= TILE_SIZE; x += 4)
                    if (shape.IsNearCliff(worldX + x, worldY + y)) return true;
            return false;
        }

        /// <summary>타일 하나를 한 가지 크기의 칸으로 만든다.</summary>
        private static void AddTile(Result result, Tile tile, CliffShape shape, int originX, int originY, int tileX, int tileY, float cell, Workspace work)
        {
            // 칸 [-1, n) 의 꼭짓점과, 법선을 구할 모서리 [-2, n + 1] 이 필요하다. 배열의 0 은 -2 이다
            int n = (int)Math.Round(TILE_SIZE / cell), side = n + 4, layer = side * side;
            Workspace.Reserve(ref work.Columns, layer);
            CliffShape.Column[] columns = work.Columns;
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
            Workspace.Reserve(ref work.Field, layer * levels);
            float[] field = work.Field;
            for (int i = 0; i < layer * levels; i++) field[i] = CliffShape.OUTSIDE;
            for (int k = 0; k < layer; k++)
            {
                if (!shape.TryGetRange(ref columns[k], out float low, out float high)) continue;
                int from = Math.Max(0, (int)Math.Floor(low / cell) - firstZ), to = Math.Min(levels - 1, (int)Math.Ceiling(high / cell) - firstZ);
                for (int z = 0; z < from; z++) field[z * layer + k] = 4.0f;      // 더 깊은 곳은 땅속이다
                for (int z = from; z <= to; z++) field[z * layer + k] = shape.GetDepth(ref columns[k], (z + firstZ) * cell);
            }

            // 칸마다 꼭짓점
            Workspace.Reserve(ref work.VertexOf, layer * levels);
            int[] vertexOf = work.VertexOf;
            int firstVertex = result.VertexCount;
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
                        float ground = shape.GetGround(originX + localX, originY + localY), tone = columns[y * side + x].Tone;
                        int number = result.VertexCount - firstVertex;
                        vertexOf[i] = number;
                        Workspace.Reserve(ref work.IsBuried, number + 1);
                        Workspace.Reserve(ref work.IsBorder, number + 1);
                        work.IsBuried[number] = worldZ < ground - BURIED;
                        work.IsBorder[number] = x <= 2 || y <= 2 || x >= n || y >= n;

                        Workspace.Reserve(ref result.Vertices, result.VertexCount + 1);
                        result.Vertices[result.VertexCount++] = new Vertex
                        {
                            X = localX,
                            Y = localY,
                            Z = worldZ,
                            NormalX = (sbyte)Math.Round(gx * 127.0f),
                            NormalY = (sbyte)Math.Round(gy * 127.0f),
                            NormalZ = (sbyte)Math.Round(gz * 127.0f),
                            Open = ToByte(GetOpenness(field, x + px, y + py, z + pz, gx, gy, gz, side, layer, levels, cell)),
                            Height = ToByte((worldZ - ground + 0.5f) / 2.55f),
                            Tone = ToByte((tone > 0.0f ? tone : 1.0f) * 0.5f)
                        };
                    }
                }
            }

            // 안팎이 바뀌는 변마다 사각형. 변이 시작하는 모서리가 타일 안에 있는 것만 맡는다
            work.TriangleCount = 0;
            for (int z = 2; z < levels - 2; z++)
            {
                for (int y = 2; y < n + 2; y++)
                {
                    for (int x = 2; x < n + 2; x++)
                    {
                        int i = z * layer + y * side + x;
                        bool isInside = field[i] > 0.0f;
                        if (isInside != field[i + 1] > 0.0f) AddQuad(work, i, side, layer, isInside);
                        if (isInside != field[i + side] > 0.0f) AddQuad(work, i, layer, 1, isInside);
                        if (isInside != field[i + layer] > 0.0f) AddQuad(work, i, 1, side, isInside);
                    }
                }
            }
            Pack(result, tile, work, firstVertex);
        }

        /// <summary>
        /// 떠 있는 조각과 쓰지 않는 꼭짓점을 빼고 결과에 담는다.
        /// 떠 있는 조각은 땅에 닿지 않은 것이다. 타일의 가장자리에 닿은 것은 옆 타일로 이어질 수 있으므로 남긴다
        /// </summary>
        private static void Pack(Result result, Tile tile, Workspace work, int firstVertex)
        {
            int count = result.VertexCount - firstVertex;
            Workspace.Reserve(ref work.Parent, count);
            int[] parent = work.Parent, triangles = work.Triangles;
            for (int i = 0; i < count; i++) parent[i] = i;
            for (int i = 0; i < work.TriangleCount; i += 3)
            {
                int a = FindRoot(parent, triangles[i]);
                parent[FindRoot(parent, triangles[i + 1])] = a;
                parent[FindRoot(parent, triangles[i + 2])] = a;
            }

            // 땅에 닿은 묶음의 대표에 표시한다. 대표의 IsBuried 를 함께 쓴다
            bool[] isKept = work.IsBuried;
            for (int i = 0; i < count; i++)
                if (isKept[i] || work.IsBorder[i]) isKept[FindRoot(parent, i)] = true;

            int next = 0;
            for (int i = 0; i < work.TriangleCount; i += 3)
            {
                if (!isKept[FindRoot(parent, triangles[i])]) continue;
                for (int k = 0; k < 3; k++) triangles[next++] = triangles[i + k];
            }

            // 쓰는 꼭짓점만 앞으로 당긴다. parent 를 새 번호를 적는 데 다시 쓴다
            for (int i = 0; i < count; i++) parent[i] = -1;
            for (int i = 0; i < next; i++) parent[triangles[i]] = 0;
            int used = 0;
            for (int i = 0; i < count; i++)
            {
                if (parent[i] < 0) continue;
                Vertex vertex = result.Vertices[firstVertex + i];
                result.Vertices[firstVertex + used] = vertex;
                parent[i] = used++;
                tile.MinX = Math.Min(tile.MinX, vertex.X);
                tile.MinY = Math.Min(tile.MinY, vertex.Y);
                tile.MinZ = Math.Min(tile.MinZ, vertex.Z);
                tile.MaxX = Math.Max(tile.MaxX, vertex.X);
                tile.MaxY = Math.Max(tile.MaxY, vertex.Y);
                tile.MaxZ = Math.Max(tile.MaxZ, vertex.Z);
            }
            if (used > MAX_VERTICES)        // 인덱스에 담지 못한다. 이 LOD 는 없는 것으로 하고 더 거친 것을 그린다
            {
                result.VertexCount = firstVertex;
                return;
            }

            result.VertexCount = firstVertex + used;
            Workspace.Reserve(ref result.Indices, result.IndexCount + next);
            for (int i = 0; i < next; i++) result.Indices[result.IndexCount++] = (ushort)parent[triangles[i]];
        }

        /// <summary>이어진 묶음의 대표를 찾는다.</summary>
        private static int FindRoot(int[] parent, int i)
        {
            while (parent[i] != i) i = parent[i] = parent[parent[i]];
            return i;
        }

        private static byte ToByte(float value) => (byte)(Math.Max(0.0f, Math.Min(1.0f, value)) * 255.0f + 0.5f);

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
        private static void AddQuad(Workspace work, int i, int stepU, int stepV, bool isInside)
        {
            int[] vertexOf = work.VertexOf;
            bool[] isBuried = work.IsBuried;
            int a = vertexOf[i - stepU - stepV], b = vertexOf[i - stepV], c = vertexOf[i], d = vertexOf[i - stepU];
            if (a < 0 || b < 0 || c < 0 || d < 0) return;
            if (isBuried[a] && isBuried[b] && isBuried[c] && isBuried[d]) return;

            // 바깥에서 볼 때 반시계 방향으로 감는다
            Workspace.Reserve(ref work.Triangles, work.TriangleCount + 6);
            int[] triangles = work.Triangles;
            int next = work.TriangleCount;
            triangles[next++] = a;
            triangles[next++] = isInside ? b : d;
            triangles[next++] = c;
            triangles[next++] = a;
            triangles[next++] = c;
            triangles[next++] = isInside ? d : b;
            work.TriangleCount = next;
        }
    }
}
