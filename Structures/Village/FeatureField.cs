using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;
using Terrain.Streamer;

namespace Structures
{
    /// <summary>
    /// # 물과 길까지의 거리 (FeatureDistances)
    /// 한 자리에서 잰 거리 (m). 160 m 보다 먼 것은 160 이다
    /// > 길의 폭은 지형에 그려지는 폭에 맞춘다. 길을 넓게 그리면 아래 값도 키운다
    /// </summary>
    public struct FeatureDistances
    {
        private static float _motorwayHalf = 20.0f;     // 고속도로 폭의 절반 (m)
        private static float _roadHalf = 10.0f;         // 큰길 폭의 절반 (m)
        private static float _pathHalf = 4.0f;          // 작은 길 폭의 절반 (m)

        public float Water;         // 물가까지. 물 안쪽은 음수
        public float Motorway;      // 고속도로 가운데까지
        public float Road;          // 큰길 가운데까지
        public float Path;          // 작은 길 가운데까지

        /// <summary>가장 가까운 길의 가장자리까지의 거리 (m). 길 위는 음수</summary>
        public float WayEdge => Math.Min(Motorway - _motorwayHalf, Math.Min(Road - _roadHalf, Path - _pathHalf));

        /// <summary>큰길 폭의 절반 (m)</summary>
        public static float RoadHalf => _roadHalf;

        /// <summary>작은 길 폭의 절반 (m)</summary>
        public static float PathHalf => _pathHalf;

        /// <summary>길 폭의 절반 (m)을 정한다. 지형에 그리는 폭을 바꿀 때 함께 부른다</summary>
        public static void SetHalfWidths(float motorway, float road, float path)
        {
            _motorwayHalf = motorway;
            _roadHalf = road;
            _pathHalf = path;
        }
    }

    /// <summary>
    /// # 길과 물의 거리 (FeatureField)
    /// `mid_feature.pack` 의 거리 그림(2 m 간격)을 CPU 에서 읽는다. 길과 물을 피해야 하는 것(마을, 바위, 절벽)이 쓴다
    ///
    /// ## 쓰는 순서
    /// 1. 쓸 범위를 `Prepare` 로 부탁한다. 다 읽을 때까지 매 프레임 다시 부른다 (백그라운드에서 읽는다)
    /// 2. true 가 돌아오면 `Sample` 로 읽는다
    /// 3. 다 쓰면 `Clear` 로 버린다. 타일 하나가 2 MB 이다
    ///
    /// ---
    /// > 그림이 없는 타일은 길도 물도 없는 곳으로 본다
    /// > 화면에 그리는 `FeatureSdfStreamer` 와 같은 파일을 따로 읽는다 (그쪽은 GPU 에만 둔다)
    /// ! 한 번에 한 스레드에서만 부른다
    /// </summary>
    public sealed class FeatureField
    {
        private const int PIXELS = FeatureSdfStreamer.TILE_PIXEL_SIZE;      // 타일 한 변의 텍셀 수
        private const int CHANNELS = 4;                                     // R 물, G 고속도로, B 큰길, A 작은 길
        private const float TILE_SIZE = FeatureSdfStreamer.TILE_WORLD_SIZE; // 타일 한 변의 길이 (m)
        private const float RANGE = FeatureSdfStreamer.SDF_RANGE;           // 적을 수 있는 가장 먼 거리 (m)

        private readonly TilePackReader _pack;                              // 거리 그림 (null = 파일 없음)
        private readonly Dictionary<(int, int), Task<ushort[]>> _tiles
            = new Dictionary<(int, int), Task<ushort[]>>();                 // 읽었거나 읽는 중인 타일. 결과가 null 이면 그림이 없다
        private readonly ConcurrentBag<ushort[]> _free;                     // 다시 쓸 배열 (null = 남겨 두지 않는다)

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="pack">`mid_feature.pack`. 없으면 null (길도 물도 없는 것으로 본다)</param>
        /// <param name="isReusing">버린 배열을 남겨 두었다가 다시 쓰는가. 여러 곳을 이어서 읽을 때 메모리 정리가 가벼워진다</param>
        public FeatureField(TilePackReader pack, bool isReusing = false)
        {
            _pack = pack;
            if (isReusing) _free = new ConcurrentBag<ushort[]>();
        }

        /// <summary>둘레를 읽어 둔다. 다 읽었으면 true.</summary>
        /// <param name="worldX">가운데 X (월드)</param>
        /// <param name="worldY">가운데 Y (월드)</param>
        /// <param name="radius">읽을 거리 (m)</param>
        public bool Prepare(double worldX, double worldY, float radius)
        {
            bool isReady = true;
            for (int y = ToTile(worldY - radius); y <= ToTile(worldY + radius); y++)
                for (int x = ToTile(worldX - radius); x <= ToTile(worldX + radius); x++)
                {
                    if (!_tiles.TryGetValue((x, y), out Task<ushort[]> task))
                    {
                        int tileX = x, tileY = y;       // 뒤에서 바뀌지 않게 따로 담는다
                        task = Task.Run(() => ReadTile(tileX, tileY));
                        _tiles.Add((x, y), task);
                    }
                    isReady &= task.IsCompleted;
                }
            return isReady;
        }

        /// <summary>한 자리의 거리를 읽는다. 읽어 두지 않은 곳은 길도 물도 없는 것으로 본다.</summary>
        public FeatureDistances Sample(double worldX, double worldY)
        {
            FeatureDistances result = new FeatureDistances { Water = RANGE, Motorway = RANGE, Road = RANGE, Path = RANGE };
            int tileX = ToTile(worldX), tileY = ToTile(worldY);
            if (!_tiles.TryGetValue((tileX, tileY), out Task<ushort[]> task) || !task.IsCompleted || task.Result == null) return result;

            // 코너 정렬: 타일 한 변이 텍셀 [0, PIXELS - 1] 에 대응한다 (고도와 같은 규칙)
            float x = (float)((worldX - tileX * (double)TILE_SIZE) / TILE_SIZE) * (PIXELS - 1);
            float y = (float)((worldY - tileY * (double)TILE_SIZE) / TILE_SIZE) * (PIXELS - 1);
            int ix = Math.Max(0, Math.Min(PIXELS - 2, (int)x));
            int iy = Math.Max(0, Math.Min(PIXELS - 2, (int)y));
            float s = x - ix, t = y - iy;

            ushort[] data = task.Result;
            int index = (iy * PIXELS + ix) * CHANNELS;
            result.Water = (Mix(data, index, s, t) - 0.5f) * 2.0f * RANGE;
            result.Motorway = Mix(data, index + 1, s, t) * RANGE;
            result.Road = Mix(data, index + 2, s, t) * RANGE;
            result.Path = Mix(data, index + 3, s, t) * RANGE;
            return result;
        }

        /// <summary>읽어 둔 것을 모두 버린다.</summary>
        public void Clear()
        {
            if (_free != null)
                foreach (Task<ushort[]> task in _tiles.Values)
                    if (task.IsCompleted && task.Result != null) _free.Add(task.Result);
            _tiles.Clear();
        }

        private ushort[] ReadTile(int tileX, int tileY)
        {
            byte[] bytes = null;
            try
            {
                bytes = _pack?.RentAndRead(tileX, tileY);
                if (bytes == null || _pack.TileBytes < FeatureSdfStreamer.RAW_FILE_BYTES) return null;

                if (_free == null || !_free.TryTake(out ushort[] data)) data = new ushort[PIXELS * PIXELS * CHANNELS];
                Buffer.BlockCopy(bytes, 0, data, 0, FeatureSdfStreamer.RAW_FILE_BYTES);
                return data;
            }
            catch (Exception e)
            {
                Console.WriteLine($"[FeatureField] 타일 ({tileX}, {tileY}) 읽기 실패: {e.Message}");
                return null;
            }
            finally
            {
                if (bytes != null) ArrayPool<byte>.Shared.Return(bytes);
            }
        }

        /// <summary>한 채널을 둘레 네 텍셀에서 섞어 0 ~ 1 로 돌려준다.</summary>
        private static float Mix(ushort[] data, int index, float s, float t)
        {
            const int ROW = PIXELS * CHANNELS;
            float low = data[index] * (1.0f - s) + data[index + CHANNELS] * s;
            float high = data[index + ROW] * (1.0f - s) + data[index + ROW + CHANNELS] * s;
            return (low * (1.0f - t) + high * t) / ushort.MaxValue;
        }

        private static int ToTile(double world)
        {
            return (int)Math.Floor(world / TILE_SIZE);
        }
    }
}