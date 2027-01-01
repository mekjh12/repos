using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using Structures;

namespace Landscape
{
    /// <summary>
    /// # 만들어 둔 절벽 (CliffCache)
    /// 절벽 메시를 존마다 파일 하나로 남겨, 다음에는 만들지 않고 읽는다. 지워도 된다. 다시 만들 뿐이다
    ///
    /// ## 다시 만드는 때
    /// 파일마다 무엇으로 만들었는지를 표시(해시)로 적어 둔다. 읽을 때 지금의 것과 다르면 버리고 다시 만든다
    ///
    /// | 표시 | 든 것 | 보는 때 |
    /// |---|---|---|
    /// | `common` | 모양의 식, 테마의 값, 지형 파일 | 언제나 |
    /// | `own` | 존 안의 땅, 손으로 세운 절벽 | 언제나 |
    /// | `all` | 이웃까지의 땅, 집, 논밭 | 이웃까지 올라온 가까운 존만 |
    ///
    /// ## 파일
    /// 머리글과 타일의 목록 뒤에 거친 LOD 부터 하나씩 따로 압축해 둔다 -> 먼 존은 거친 것만 읽는다
    ///
    /// ! 모양의 식이나 `CliffMesher.Vertex` 를 바꾸면 `VERSION` 을 올린다. 올리지 않으면 옛 모양이 나온다
    /// ! 한 스레드에서만 부른다
    /// </summary>
    internal sealed class CliffCache
    {
        private const int MAGIC = 0x46494C43;               // 파일의 첫머리 ("CLIF")
        private const int VERSION = 1;                      // 모양의 식과 파일 형식의 번호

        private readonly string _folder;                    // 지형마다의 폴더
        private readonly long _common;                      // 모든 존이 함께 쓰는 표시
        private byte[] _raw = new byte[0];                  // 압축을 푼 자료 (재사용)
        private byte[] _planes = new byte[0];               // 바이트의 자리마다 모은 자료 (재사용)
        private bool _isBroken;                             // 쓰지 못하는 폴더인가. 한 번만 알리고 그만 쓴다

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="folder">담을 폴더. 없으면 만든다</param>
        /// <param name="signature">모든 존이 함께 쓰는 것(테마의 값, 지형 파일)의 표시. 바뀌면 모두 다시 만든다</param>
        public CliffCache(string folder, long signature)
        {
            _folder = folder ?? throw new ArgumentNullException(nameof(folder));
            _common = unchecked(signature * 31 + VERSION);
        }

        /// <summary>존 하나를 읽는다. 없거나, 지금의 땅과 다르거나, 원하는 LOD 가 없으면 false.</summary>
        /// <param name="own">존 안의 것의 표시</param>
        /// <param name="all">이웃까지의 표시. 0 이면 보지 않는다</param>
        /// <param name="finest">읽을 가장 자세한 LOD</param>
        /// <param name="result">담을 곳. 앞의 것은 지운다</param>
        /// <param name="hasCliff">절벽이 있는 존인가</param>
        public bool TryLoad(int zoneX, int zoneY, long own, long all, int finest, CliffMesher.Result result, out bool hasCliff)
        {
            hasCliff = false;
            result.VertexCount = result.IndexCount = 0;
            result.Tiles = new List<CliffMesher.Tile>();
            string path = GetPath(zoneX, zoneY);
            if (!File.Exists(path)) return false;

            try
            {
                using (BinaryReader reader = new BinaryReader(File.OpenRead(path)))
                {
                    if (reader.ReadInt32() != MAGIC || reader.ReadInt64() != _common || reader.ReadInt64() != own) return false;
                    long savedAll = reader.ReadInt64();
                    if ((all != 0 && savedAll != all) || reader.ReadByte() > finest) return false;

                    hasCliff = reader.ReadBoolean();
                    int count = reader.ReadInt32();
                    for (int i = 0; i < count; i++) result.Tiles.Add(ReadTile(reader));
                    for (int lod = CliffMesher.LOD_COUNT - 1; lod >= finest; lod--) ReadLod(reader, result, lod);
                    for (int lod = 0; lod < finest; lod++)
                        foreach (CliffMesher.Tile tile in result.Tiles) tile.Count[lod] = tile.VertexCount[lod] = 0;      // 읽지 않은 것은 없는 것으로 한다
                    return true;
                }
            }
            catch (Exception ex)        // 깨진 파일에서는 무엇이든 날 수 있다. 다시 만들면 된다
            {
                Console.WriteLine($"[Cliff] {Path.GetFileName(path)} 를 읽지 못해 다시 만듦: {ex.Message}");
                hasCliff = false;
                return false;
            }
        }

        /// <summary>존 하나를 남긴다. 쓰지 못하면 알리고 넘어간다.</summary>
        /// <param name="all">이웃까지의 표시. 이웃을 모르고 만들었으면 0</param>
        /// <param name="finest">만든 가장 자세한 LOD</param>
        public void Save(int zoneX, int zoneY, long own, long all, int finest, bool hasCliff, CliffMesher.Result result)
        {
            if (_isBroken) return;

            string path = GetPath(zoneX, zoneY), temporary = path + ".tmp";
            try
            {
                Directory.CreateDirectory(_folder);
                using (BinaryWriter writer = new BinaryWriter(File.Create(temporary)))
                {
                    writer.Write(MAGIC);
                    writer.Write(_common);
                    writer.Write(own);
                    writer.Write(all);
                    writer.Write((byte)finest);
                    writer.Write(hasCliff);
                    writer.Write(result.Tiles.Count);
                    foreach (CliffMesher.Tile tile in result.Tiles) WriteTile(writer, tile);
                    for (int lod = CliffMesher.LOD_COUNT - 1; lod >= finest; lod--) WriteLod(writer, result, lod);
                }
                if (File.Exists(path)) File.Delete(path);
                File.Move(temporary, path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                _isBroken = true;
                Console.WriteLine($"[Cliff] 만든 절벽을 남기지 못함. 켤 때마다 다시 만든다: {ex.Message}");
            }
        }

        /// <summary>값을 표시에 더한다 (FNV-1a).</summary>
        public static long Mix(long hash, int value) => unchecked((hash ^ value) * 1099511628211L);

        /// <summary>실수를 1 mm 까지 표시에 더한다.</summary>
        public static long Mix(long hash, double value) => Mix(hash, unchecked((int)(long)Math.Round(value * 1000.0)));

        /// <summary>땅의 네모 한 조각을 표시에 더한다.</summary>
        /// <param name="data">side × side 칸</param>
        /// <param name="from">네모의 첫 칸 (가로, 세로가 같다)</param>
        /// <param name="count">네모 한 변의 칸 수</param>
        public static long Mix(long hash, float[] data, int side, int from, int count)
        {
            for (int y = from; y < from + count; y++)
                for (int x = from; x < from + count; x++) hash = Mix(hash, data[y * side + x]);
            return hash;
        }

        private string GetPath(int zoneX, int zoneY) => Path.Combine(_folder, $"{zoneX}_{zoneY}.cliff");

        private static CliffMesher.Tile ReadTile(BinaryReader reader)
        {
            CliffMesher.Tile tile = new CliffMesher.Tile
            {
                MinX = reader.ReadSingle(),
                MinY = reader.ReadSingle(),
                MinZ = reader.ReadSingle(),
                MaxX = reader.ReadSingle(),
                MaxY = reader.ReadSingle(),
                MaxZ = reader.ReadSingle()
            };
            for (int lod = 0; lod < CliffMesher.LOD_COUNT; lod++)
            {
                tile.VertexCount[lod] = reader.ReadInt32();
                tile.Count[lod] = reader.ReadInt32();
            }
            return tile;
        }

        private static void WriteTile(BinaryWriter writer, CliffMesher.Tile tile)
        {
            writer.Write(tile.MinX);
            writer.Write(tile.MinY);
            writer.Write(tile.MinZ);
            writer.Write(tile.MaxX);
            writer.Write(tile.MaxY);
            writer.Write(tile.MaxZ);
            for (int lod = 0; lod < CliffMesher.LOD_COUNT; lod++)
            {
                writer.Write(tile.VertexCount[lod]);
                writer.Write(tile.Count[lod]);
            }
        }

        /// <summary>LOD 하나의 꼭짓점과 인덱스를 결과의 뒤에 붙인다.</summary>
        private void ReadLod(BinaryReader reader, CliffMesher.Result result, int lod)
        {
            int vertices = 0, indices = 0;
            foreach (CliffMesher.Tile tile in result.Tiles)
            {
                tile.FirstVertex[lod] = result.VertexCount + vertices;
                tile.First[lod] = result.IndexCount + indices;
                vertices += tile.VertexCount[lod];
                indices += tile.Count[lod];
            }

            int size = vertices * CliffMesher.Vertex.SIZE + indices * sizeof(ushort);
            CliffMesher.Workspace.Reserve(ref _raw, size);
            CliffMesher.Workspace.Reserve(ref _planes, size);
            byte[] packed = reader.ReadBytes(reader.ReadInt32());
            using (DeflateStream stream = new DeflateStream(new MemoryStream(packed), CompressionMode.Decompress))
            {
                for (int next = 0; next < size;)
                {
                    int read = stream.Read(_planes, next, size - next);
                    if (read == 0) throw new InvalidDataException("파일이 짧다");
                    next += read;
                }
            }

            CliffMesher.Workspace.Reserve(ref result.Vertices, result.VertexCount + vertices);
            CliffMesher.Workspace.Reserve(ref result.Indices, result.IndexCount + indices);
            Join(_planes, 0, _raw, vertices, CliffMesher.Vertex.SIZE);
            Copy(result.Vertices, result.VertexCount, _raw, vertices * CliffMesher.Vertex.SIZE, false);
            Join(_planes, vertices * CliffMesher.Vertex.SIZE, _raw, indices, sizeof(ushort));
            Buffer.BlockCopy(_raw, 0, result.Indices, result.IndexCount * sizeof(ushort), indices * sizeof(ushort));
            result.VertexCount += vertices;
            result.IndexCount += indices;
        }

        /// <summary>LOD 하나를 모든 타일에서 모아 압축해 쓴다.</summary>
        private void WriteLod(BinaryWriter writer, CliffMesher.Result result, int lod)
        {
            const int SIZE = CliffMesher.Vertex.SIZE;
            int vertices = 0, indices = 0;
            foreach (CliffMesher.Tile tile in result.Tiles)
            {
                vertices += tile.VertexCount[lod];
                indices += tile.Count[lod];
            }

            int size = vertices * SIZE + indices * sizeof(ushort), next = 0;
            CliffMesher.Workspace.Reserve(ref _raw, Math.Max(size, result.VertexCount * SIZE));
            CliffMesher.Workspace.Reserve(ref _planes, size);
            Copy(result.Vertices, 0, _raw, result.VertexCount * SIZE, true);
            foreach (CliffMesher.Tile tile in result.Tiles)     // 앞으로만 당기므로 겹쳐도 된다
            {
                Buffer.BlockCopy(_raw, tile.FirstVertex[lod] * SIZE, _raw, next, tile.VertexCount[lod] * SIZE);
                next += tile.VertexCount[lod] * SIZE;
            }
            Split(_raw, _planes, 0, vertices, SIZE);
            next = 0;
            foreach (CliffMesher.Tile tile in result.Tiles)
            {
                Buffer.BlockCopy(result.Indices, tile.First[lod] * sizeof(ushort), _raw, next, tile.Count[lod] * sizeof(ushort));
                next += tile.Count[lod] * sizeof(ushort);
            }
            Split(_raw, _planes, vertices * SIZE, indices, sizeof(ushort));

            using (MemoryStream packed = new MemoryStream())
            {
                using (DeflateStream stream = new DeflateStream(packed, CompressionLevel.Fastest, true)) stream.Write(_planes, 0, size);
                writer.Write((int)packed.Length);
                writer.Write(packed.GetBuffer(), 0, (int)packed.Length);
            }
        }

        /// <summary>바이트의 자리마다 모으고 앞의 것과의 차이로 바꾼다. 비슷한 값이 모여 더 작게 압축된다</summary>
        private static void Split(byte[] source, byte[] target, int targetFrom, int count, int size)
        {
            for (int plane = 0; plane < size; plane++)
            {
                byte last = 0;
                int to = targetFrom + plane * count;
                for (int i = 0, from = plane; i < count; i++, from += size)
                {
                    target[to + i] = unchecked((byte)(source[from] - last));
                    last = source[from];
                }
            }
        }

        /// <summary>`Split` 을 되돌린다.</summary>
        private static void Join(byte[] source, int sourceFrom, byte[] target, int count, int size)
        {
            for (int plane = 0; plane < size; plane++)
            {
                byte last = 0;
                int from = sourceFrom + plane * count;
                for (int i = 0, to = plane; i < count; i++, to += size) target[to] = last = unchecked((byte)(last + source[from + i]));
            }
        }

        /// <summary>꼭짓점과 바이트 사이를 베낀다.</summary>
        /// <param name="isToBytes">꼭짓점에서 바이트로 베끼는가</param>
        private static void Copy(CliffMesher.Vertex[] vertices, int first, byte[] bytes, int length, bool isToBytes)
        {
            if (length == 0) return;
            GCHandle handle = GCHandle.Alloc(vertices, GCHandleType.Pinned);
            try
            {
                IntPtr address = IntPtr.Add(handle.AddrOfPinnedObject(), first * CliffMesher.Vertex.SIZE);
                if (isToBytes) Marshal.Copy(address, bytes, 0, length);
                else Marshal.Copy(bytes, 0, address, length);
            }
            finally { handle.Free(); }
        }
    }
}
