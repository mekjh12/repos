using OpenGL;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using Structures;

namespace Landscape
{
    /// <summary>
    /// # 강의 지도 (RiverMap)
    /// 강마다 수면의 높이와 물이 흐르는 쪽을 4 m 간격으로 갖는다. `RiverMapMaker` 가 만들고 파일로 남긴다
    ///
    /// - 물이 있는 존만 갖는다. 존 하나는 65 x 65 칸이고, 가장자리의 칸은 이웃 존과 같은 값이다
    /// - 물가의 바깥 `RiverMapMaker.BANK_REACH` 까지 값을 이어 적는다. 수면과 땅이 만나는 자리가 물가가 된다
    ///
    /// > 다시 만들 수 있으므로 `Cache` 에 둔다. 지워도 된다
    /// </summary>
    public sealed class RiverMap
    {
        public const int CELL = 4;                          // 칸의 간격 (m)
        public const int SIDE = 65;                         // 존 한 변의 칸 수
        private const uint MAGIC = 0x5652495A;              // 파일의 첫머리 ("ZIRV")
        private const int VERSION = 2;                      // 파일 형식이나 만드는 방법을 바꾸면 올린다. 옛 파일은 다시 만든다
        private const int FLOATS = SIDE * SIDE * Zone.CHANNELS;     // 존 하나의 float 수

        /// <summary>존 하나의 강</summary>
        public sealed class Zone
        {
            public const int CHANNELS = 5;                  // 칸 하나의 float 수

            public readonly int X;                          // 존 X
            public readonly int Y;                          // 존 Y
            public readonly float[] Data;                   // 칸마다 수면의 높이 (m, NaN = 물 없음), 흐름 X, Y (m/s), 물가까지의 거리 (m, 물 안쪽은 음수), 가까운 물가의 원래 높이 (m)

            public Zone(int x, int y, float[] data)
            {
                X = x;
                Y = y;
                Data = data;
            }
        }

        private readonly Dictionary<(int, int), Zone> _zones = new Dictionary<(int, int), Zone>();      // 물이 있는 존
        private readonly Lazy<float> _rapidSlope;                   // 여울의 기준. 처음 읽을 때 한 번 구한다 (여러 스레드에서 읽는다)

        /// <summary>물이 있는 존</summary>
        public IReadOnlyCollection<Zone> Zones => _zones.Values;

        /// <summary>여울의 기준이 되는 수면의 비탈 (1 m 에 내려가는 높이). 존을 다 담은 뒤에 읽는다</summary>
        internal float RapidSlope => _rapidSlope.Value;

        /// <summary>
        /// 생성자. 존이 없는 빈 지도이다
        /// </summary>
        public RiverMap()
        {
            _rapidSlope = new Lazy<float>(() => RiverRapids.FindSlope(this));
        }

        /// <summary>존 하나의 강. 물이 없으면 null.</summary>
        public Zone Find(int zoneX, int zoneY) => _zones.TryGetValue((zoneX, zoneY), out Zone zone) ? zone : null;

        /// <summary>그 자리의 물을 읽는다. 강이 아니면 false. 물가의 바깥 `RiverMapMaker.BANK_REACH` 까지는 true 이다.</summary>
        /// <param name="worldX">월드 X</param>
        /// <param name="worldY">월드 Y</param>
        /// <param name="zoneSize">존 한 변의 길이 (m)</param>
        /// <param name="level">수면의 높이 (m)</param>
        /// <param name="flow">흐름 (m/s)</param>
        /// <param name="shore">물가까지의 거리 (m, 물 안쪽은 음수)</param>
        public bool TrySample(float worldX, float worldY, int zoneSize, out float level, out Vertex2f flow, out float shore)
        {
            level = shore = 0.0f;
            flow = new Vertex2f();
            Zone zone = Find((int)Math.Floor(worldX / zoneSize), (int)Math.Floor(worldY / zoneSize));
            if (zone == null) return false;

            float x = (worldX - zone.X * (float)zoneSize) / CELL, y = (worldY - zone.Y * (float)zoneSize) / CELL;
            int cellX = Math.Min(SIDE - 2, (int)x), cellY = Math.Min(SIDE - 2, (int)y);
            float s = x - cellX, t = y - cellY;
            int index = (cellY * SIDE + cellX) * Zone.CHANNELS;
            level = Mix(zone.Data, index, s, t);
            if (float.IsNaN(level)) return false;

            flow = new Vertex2f(Mix(zone.Data, index + 1, s, t), Mix(zone.Data, index + 2, s, t));
            shore = Mix(zone.Data, index + 3, s, t);
            return true;
        }

        /// <summary>그 자리의 수면 높이 (m). 강이 아니면 null. 땅이 수면보다 높은 물가에서도 값이 있다.</summary>
        /// <param name="worldX">월드 X</param>
        /// <param name="worldY">월드 Y</param>
        /// <param name="zoneSize">존 한 변의 길이 (m)</param>
        public float? GetLevel(float worldX, float worldY, int zoneSize)
        {
            return TrySample(worldX, worldY, zoneSize, out float level, out _, out _) ? level : (float?)null;
        }

        /// <summary>파일로 남긴다. 임시 파일에 쓴 뒤 바꾸므로 쓰다 멈춰도 깨진 파일이 남지 않는다.</summary>
        /// <param name="path">파일 경로</param>
        /// <param name="signature">만든 자료의 표시 (`RiverMapMaker.GetSignature`)</param>
        public void Save(string path, long signature)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + ".tmp";
            using (FileStream file = File.Create(temporary))
            using (BinaryWriter head = new BinaryWriter(file))
            {
                head.Write(MAGIC);
                head.Write(VERSION);
                head.Write(signature);
                head.Write(_zones.Count);
                head.Flush();
                using (DeflateStream deflate = new DeflateStream(file, CompressionLevel.Fastest, true))
                using (BinaryWriter writer = new BinaryWriter(deflate))
                {
                    byte[] bytes = new byte[FLOATS * sizeof(float)];
                    foreach (Zone zone in _zones.Values)
                    {
                        writer.Write(zone.X);
                        writer.Write(zone.Y);
                        System.Buffer.BlockCopy(zone.Data, 0, bytes, 0, bytes.Length);
                        writer.Write(bytes);
                    }
                }
            }
            if (File.Exists(path)) File.Delete(path);
            File.Move(temporary, path);
        }

        internal void Add(Zone zone) => _zones[(zone.X, zone.Y)] = zone;

        /// <summary>파일을 읽는다. 없거나, 형식이 다르거나, 다른 자료로 만든 것이면 null.</summary>
        public static RiverMap Load(string path, long signature)
        {
            if (!File.Exists(path)) return null;
            try
            {
                using (FileStream file = File.OpenRead(path))
                using (BinaryReader head = new BinaryReader(file))
                {
                    if (head.ReadUInt32() != MAGIC || head.ReadInt32() != VERSION || head.ReadInt64() != signature) return null;

                    int count = head.ReadInt32();
                    RiverMap map = new RiverMap();
                    using (DeflateStream deflate = new DeflateStream(file, CompressionMode.Decompress))
                    using (BinaryReader reader = new BinaryReader(deflate))
                    {
                        for (int i = 0; i < count; i++)
                        {
                            int x = reader.ReadInt32(), y = reader.ReadInt32();
                            byte[] bytes = reader.ReadBytes(FLOATS * sizeof(float));
                            if (bytes.Length != FLOATS * sizeof(float)) return null;

                            float[] data = new float[FLOATS];
                            System.Buffer.BlockCopy(bytes, 0, data, 0, bytes.Length);
                            map.Add(new Zone(x, y, data));
                        }
                    }
                    return map;
                }
            }
            catch (Exception e) when (e is IOException || e is InvalidDataException)
            {
                Console.WriteLine($"[River] 강의 지도를 읽지 못해 다시 만든다: {e.Message}");
                return null;
            }
        }

        /// <summary>네 칸 사이의 값</summary>
        private static float Mix(float[] data, int index, float s, float t)
        {
            const int ROW = SIDE * Zone.CHANNELS;
            return (data[index] * (1.0f - s) + data[index + Zone.CHANNELS] * s) * (1.0f - t) + (data[index + ROW] * (1.0f - s) + data[index + ROW + Zone.CHANNELS] * s) * t;
        }
    }
}
