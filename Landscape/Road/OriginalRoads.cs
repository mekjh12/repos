using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;
using Terrain.Streamer;

namespace Landscape
{
    /// <summary>
    /// # 원래 길 (OriginalRoads)
    /// 구운 거리 그림(`mid_feature.pack`)에서 되살린 길의 선. 지우거나 놓은 것은 들어 있지 않다
    ///
    /// | 갈래 (`Channel`) | 길 | 그림의 채널 |
    /// |---|---|---|
    /// | 0 | 고속도로 | G |
    /// | 1 | 큰길 | B |
    /// | 2 | 작은 길 | A |
    ///
    /// > 타일(1,024 m)마다 처음 쓸 때 한 번 되살려 기억해 둔다
    /// ! 여러 스레드에서 함께 불러도 된다
    /// </summary>
    public sealed class OriginalRoads
    {
        // ── 상수 ─────────────────────────────────────────────────────
        public const int CHANNELS = 3;                                          // 길의 갈래의 수
        public const int TILE = FeatureSdfStreamer.TILE_WORLD_SIZE;             // 타일 한 변의 길이 (m)
        private const int CELLS = FeatureSdfStreamer.TILE_PIXEL_SIZE - 1;       // 타일 한 변의 칸 수. 맞닿은 타일은 끝 텍셀을 함께 쓴다
        private const int MARGIN = 20;                                          // 타일의 선을 되살릴 때 이웃을 더 보는 칸 수
        private const int RAW_KEPT = 9;                                         // 읽은 그림을 기억해 두는 타일의 수 (하나가 2 MB)
        private const double STEP = TILE / (double)CELLS;                       // 칸의 간격 (m)

        // ── 멤버변수 ─────────────────────────────────────────────────
        private readonly TilePackReader _pack;                                  // 거리 그림 (null = 파일 없음)
        private readonly ConcurrentDictionary<(int, int), Lazy<Task<RoadSegment[]>>> _tiles
            = new ConcurrentDictionary<(int, int), Lazy<Task<RoadSegment[]>>>();        // 타일 → 길의 토막
        private readonly Dictionary<(int, int), byte[]> _raws = new Dictionary<(int, int), byte[]>();   // 읽은 그림 (null = 그림 없음)
        private readonly Queue<(int, int)> _rawOrder = new Queue<(int, int)>(); // 읽은 차례
        private readonly object _rawLock = new object();                        // 위의 둘을 지킨다

        // ── 생성자 ───────────────────────────────────────────────────
        /// <param name="pack">`mid_feature.pack`. 없으면 null</param>
        public OriginalRoads(TilePackReader pack)
        {
            _pack = pack != null && pack.TileBytes >= FeatureSdfStreamer.RAW_FILE_BYTES ? pack : null;
        }

        // ── 공개함수 ─────────────────────────────────────────────────
        /// <summary>타일의 길의 토막. 없으면 비어 있다. 처음이면 되살릴 때까지 기다린다 (백그라운드에서 부른다)</summary>
        /// <returns>`Leg` = 갈래, `Half` = 0</returns>
        public RoadSegment[] GetSegments(int tileX, int tileY)
        {
            return Find(tileX, tileY).Result;
        }

        /// <summary>타일의 길의 토막. 아직 되살리지 않았으면 백그라운드에서 시작하고 null</summary>
        public RoadSegment[] TryGetSegments(int tileX, int tileY)
        {
            Task<RoadSegment[]> task = Find(tileX, tileY);
            return task.Status == TaskStatus.RanToCompletion ? task.Result : null;
        }

        /// <summary>그 자리에 거리 그림이 있는가. 없으면 길의 선을 알 수 없다</summary>
        public bool HasTile(int tileX, int tileY)
        {
            return _pack != null && _pack.GetTileSize(tileX, tileY) > 0;
        }

        /// <summary>네모 안의 길을 갈림목에서 갈림목까지의 선으로 되살린다 (백그라운드에서 부른다)</summary>
        /// <param name="left">네모의 왼쪽 (월드 X). 칸에 맞춰 조금 옮겨진다</param>
        /// <param name="bottom">네모의 아래 (월드 Y)</param>
        /// <param name="size">네모 한 변의 길이 (m)</param>
        /// <param name="channel">갈래</param>
        public List<RoadPoint[]> Trace(double left, double bottom, double size, int channel)
        {
            int cellX = (int)Math.Floor(left / STEP), cellY = (int)Math.Floor(bottom / STEP), side = (int)Math.Ceiling(size / STEP) + 1;
            return RoadVectorizer.Trace(ReadDistances(cellX, cellY, side, channel), side, cellX * STEP, cellY * STEP, STEP);
        }

        /// <summary>월드 좌표가 든 타일</summary>
        public static int ToTile(double world)
        {
            return (int)Math.Floor(world / TILE);
        }

        // ── 비공개함수 ───────────────────────────────────────────────
        private Task<RoadSegment[]> Find(int tileX, int tileY)
        {
            return _tiles.GetOrAdd((tileX, tileY), key => new Lazy<Task<RoadSegment[]>>(() => Task.Run(() => Make(key.Item1, key.Item2)))).Value;
        }

        /// <summary>타일의 길을 되살린다. 이웃까지 넓혀 보고, 가운데가 타일 안인 토막만 남긴다. 그래서 맞닿은 타일의 길이 겹치거나 비지 않는다</summary>
        private RoadSegment[] Make(int tileX, int tileY)
        {
            List<RoadSegment> segments = new List<RoadSegment>();
            double left = tileX * (double)TILE, bottom = tileY * (double)TILE;
            try
            {
                for (int channel = 0; channel < CHANNELS && _pack != null; channel++)
                    foreach (RoadPoint[] line in Trace(left - MARGIN * STEP, bottom - MARGIN * STEP, TILE + 2.0 * MARGIN * STEP, channel))
                        for (int i = 1; i < line.Length; i++)
                        {
                            double x = (line[i - 1].X + line[i].X) * 0.5, y = (line[i - 1].Y + line[i].Y) * 0.5;
                            if (x < left || y < bottom || x >= left + TILE || y >= bottom + TILE) continue;
                            segments.Add(new RoadSegment { X0 = line[i - 1].X, Y0 = line[i - 1].Y, X1 = line[i].X, Y1 = line[i].Y, Leg = channel });
                        }
            }
            catch (Exception e)
            {
                Console.WriteLine($"[OriginalRoads] 타일 ({tileX}, {tileY}) 의 길을 되살리지 못함: {e.Message}");
            }
            return segments.ToArray();
        }

        /// <summary>월드의 칸 (cellX, cellY) 부터 side x side 칸의 거리 (m). 그림이 없는 곳은 가장 먼 거리이다</summary>
        private float[] ReadDistances(int cellX, int cellY, int side, int channel)
        {
            float[] distances = new float[side * side];
            for (int i = 0; i < distances.Length; i++) distances[i] = FeatureSdfStreamer.SDF_RANGE;

            for (int tileY = FloorDivide(cellY, CELLS); tileY <= FloorDivide(cellY + side - 1, CELLS); tileY++)
                for (int tileX = FloorDivide(cellX, CELLS); tileX <= FloorDivide(cellX + side - 1, CELLS); tileX++)
                {
                    byte[] raw = ReadRaw(tileX, tileY);
                    if (raw == null) continue;

                    int baseX = tileX * CELLS - cellX, baseY = tileY * CELLS - cellY;       // 타일의 첫 칸이 네모의 몇 번째인가
                    for (int y = Math.Max(0, baseY); y < Math.Min(side, baseY + CELLS); y++)
                        for (int x = Math.Max(0, baseX); x < Math.Min(side, baseX + CELLS); x++)
                        {
                            int at = ((y - baseY) * (CELLS + 1) + x - baseX) * 8 + (channel + 1) * 2;
                            distances[y * side + x] = (raw[at] | raw[at + 1] << 8) * (FeatureSdfStreamer.SDF_RANGE / ushort.MaxValue);
                        }
                }
            return distances;
        }

        private byte[] ReadRaw(int tileX, int tileY)
        {
            lock (_rawLock)
            {
                if (_raws.TryGetValue((tileX, tileY), out byte[] raw)) return raw;

                byte[] bytes = _pack?.RentAndReadRaw(tileX, tileY, out _);
                if (bytes != null)
                {
                    raw = new byte[FeatureSdfStreamer.RAW_FILE_BYTES];
                    Buffer.BlockCopy(bytes, 0, raw, 0, raw.Length);
                    ArrayPool<byte>.Shared.Return(bytes);
                }
                if (_rawOrder.Count >= RAW_KEPT) _raws.Remove(_rawOrder.Dequeue());
                _rawOrder.Enqueue((tileX, tileY));
                _raws.Add((tileX, tileY), raw);
                return raw;
            }
        }

        // ── 정적함수 ─────────────────────────────────────────────────
        private static int FloorDivide(int value, int size)
        {
            return value >= 0 ? value / size : (value + 1) / size - 1;
        }
    }
}
