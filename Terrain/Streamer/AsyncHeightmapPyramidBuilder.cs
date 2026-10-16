using OpenGL;
using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using Terrain.Loader2;
using ZetaExt;

namespace Terrain.Streamer
{
    public partial class AsyncHeightmapPyramidBuilder : IDisposable
    {
        // ────────────────────────────────────────────────────────────────────
        //  상수
        // ────────────────────────────────────────────────────────────────────

        private const int TILE_RADIUS = 3;
        private const int WINDOW_SIZE = TILE_RADIUS * 2 + 1;
        private const int TILE_COUNT = WINDOW_SIZE * WINDOW_SIZE;
        private const int LEVEL3_SIZE = 17;
        private const int LAYER_FLOATS = LEVEL3_SIZE * LEVEL3_SIZE * 2;

        // ────────────────────────────────────────────────────────────────────
        //  커맨드 구조체
        // ────────────────────────────────────────────────────────────────────

        private readonly struct BuildCommand
        {
            public readonly int CenterTileX;
            public readonly int CenterTileY;

            public BuildCommand(int x, int y)
            {
                CenterTileX = x;
                CenterTileY = y;
            }
        }

        // ────────────────────────────────────────────────────────────────────
        //  필드
        // ────────────────────────────────────────────────────────────────────

        private uint _ssboId = 0;

        private readonly int _srcSize;
        private readonly int[] _levelSizes;
        private readonly IHeightmapLoader _loader;
        private readonly float _tileWorldSize;   // 타일 1개의 월드 크기

        private volatile bool _readyToUpload = false;
        private float[] _pendingData = null;

        // int.MinValue 초기화 → 첫 Update에서 반드시 빌드 트리거
        private int _prevCenterTileX = int.MinValue;
        private int _prevCenterTileY = int.MinValue;

        private readonly Dictionary<(int, int), float[]> _level3Cache = new Dictionary<(int, int), float[]>();
        private readonly Dictionary<(int, int), float[]> _resultsBuffer = new Dictionary<(int, int), float[]>();
        private readonly float[] _ssboBuffer = new float[TILE_COUNT * LAYER_FLOATS];

        private readonly ConcurrentQueue<BuildCommand> _queue = new ConcurrentQueue<BuildCommand>();
        private readonly SemaphoreSlim _signal = new SemaphoreSlim(0);
        private readonly Thread _workerThread;
        private volatile bool _disposed = false;

        // ────────────────────────────────────────────────────────────────────
        //  프로퍼티
        // ────────────────────────────────────────────────────────────────────

        public bool IsGpuReady { get; private set; }
        public uint SsboId => _ssboId;
        public int SourceSize => _srcSize;
        public int LevelCount => _levelSizes.Length;

        // ────────────────────────────────────────────────────────────────────
        //  생성자
        // ────────────────────────────────────────────────────────────────────

        /// <param name="sourceSize">타일 하나의 높이맵 해상도 (예: 129)</param>
        /// <param name="tileWorldSize">타일 하나의 월드 좌표 크기 (예: 1024f)</param>
        /// <param name="loader">높이맵 데이터 공급자</param>
        public AsyncHeightmapPyramidBuilder(int sourceSize, float tileWorldSize, IHeightmapLoader loader)
        {
            _srcSize = sourceSize;
            _tileWorldSize = tileWorldSize;
            _levelSizes = BuildLevelSizes(sourceSize);
            _loader = loader;

            _workerThread = new Thread(WorkerLoop)
            {
                IsBackground = true,
                Name = "HeightmapPyramidBuilder"
            };
            _workerThread.Start();
        }

        // ────────────────────────────────────────────────────────────────────
        //  공개 메서드
        // ────────────────────────────────────────────────────────────────────

        /// <summary>
        /// 매 프레임 호출.
        /// worldX/Y로 센터 타일을 계산하고, 타일이 바뀌면 자동으로 빌드를 트리거합니다.
        /// 빌드 완료 시 GPU 업로드까지 처리합니다.
        /// </summary>
        public void Update(float worldX, float worldY)
        {
            int centerTileX = (int)Math.Floor(worldX / _tileWorldSize);
            int centerTileY = (int)Math.Floor(worldY / _tileWorldSize);

            if (centerTileX != _prevCenterTileX || centerTileY != _prevCenterTileY)
            {
                _prevCenterTileX = centerTileX;
                _prevCenterTileY = centerTileY;
                TriggerBuild(centerTileX, centerTileY);
            }

            if (!_readyToUpload) return;

            _readyToUpload = false;
            UploadToGPU(_pendingData);
            _pendingData = null;
        }

        public void Reset()
        {
            while (_queue.TryDequeue(out BuildCommand _)) { }
            _prevCenterTileX = int.MinValue;
            _prevCenterTileY = int.MinValue;
            _readyToUpload = false;
            _pendingData = null;
            IsGpuReady = false;
        }

        /// <summary>셀(cx, cy) 네 꼭짓점의 minH/maxH를 CPU 캐시에서 조회합니다.</summary>
        public (float minH, float maxH) GetCellMinMax(int tileX, int tileY, int cx, int cy)
        {
            if (!_level3Cache.TryGetValue((tileX, tileY), out float[] level3))
                return (0f, 0f);

            float minH = float.MaxValue;
            float maxH = float.MinValue;

            int[] cornerX = { cx, cx + 1, cx, cx + 1 };
            int[] cornerY = { cy, cy, cy + 1, cy + 1 };

            for (int i = 0; i < 4; i++)
            {
                int idx = (cornerY[i] * LEVEL3_SIZE + cornerX[i]) * 2;
                minH = Math.Min(minH, level3[idx]);
                maxH = Math.Max(maxH, level3[idx + 1]);
            }

            return (minH, maxH);
        }

        // ────────────────────────────────────────────────────────────────────
        //  Dispose
        // ────────────────────────────────────────────────────────────────────

        public void Dispose()
        {
            _disposed = true;
            _signal.Release();
            _workerThread.Join(500);

            if (_ssboId != 0)
            {
                Gl.DeleteBuffers(_ssboId);
                _ssboId = 0;
            }

            _signal.Dispose();
        }

        // ────────────────────────────────────────────────────────────────────
        //  비공개 — 빌드 트리거 (메인스레드)
        // ────────────────────────────────────────────────────────────────────

        private void TriggerBuild(int centerTileX, int centerTileY)
        {
            while (_queue.TryDequeue(out BuildCommand _)) { }

            _readyToUpload = false;
            _pendingData = null;
            IsGpuReady = false;

            _queue.Enqueue(new BuildCommand(centerTileX, centerTileY));
            _signal.Release();
        }

        // ────────────────────────────────────────────────────────────────────
        //  워커 루프
        // ────────────────────────────────────────────────────────────────────

        private void WorkerLoop()
        {
            while (!_disposed)
            {
                _signal.Wait();

                if (_disposed) return;

                if (!_queue.TryDequeue(out BuildCommand cmd)) continue;

                RunBuild(cmd);
            }
        }

        private void RunBuild(BuildCommand cmd)
        {
            int minTileX = cmd.CenterTileX - TILE_RADIUS;
            int minTileY = cmd.CenterTileY - TILE_RADIUS;

            _resultsBuffer.Clear();

            for (int dy = -TILE_RADIUS; dy <= TILE_RADIUS; dy++)
                for (int dx = -TILE_RADIUS; dx <= TILE_RADIUS; dx++)
                {
                    if (!_queue.IsEmpty) return;

                    int tx = cmd.CenterTileX + dx;
                    int ty = cmd.CenterTileY + dy;

                    float[] cpuData = _loader.GetCpuData(tx, ty);
                    if (cpuData == null) continue;

                    _resultsBuffer[(tx, ty)] = BuildPyramid(cpuData, _levelSizes);
                }

            if (!_queue.IsEmpty) return;

            Array.Clear(_ssboBuffer, 0, _ssboBuffer.Length);

            foreach (var kv in _resultsBuffer)
            {
                int layerIndex = (kv.Key.Item2 - minTileY) * WINDOW_SIZE
                               + (kv.Key.Item1 - minTileX);

                if ((uint)layerIndex >= TILE_COUNT) continue;

                Array.Copy(kv.Value, 0, _ssboBuffer, layerIndex * LAYER_FLOATS, LAYER_FLOATS);
            }

            _level3Cache.Clear();
            foreach (var kv in _resultsBuffer)
                _level3Cache[kv.Key] = kv.Value;

            _pendingData = _ssboBuffer;
            _readyToUpload = true;
        }

        // ────────────────────────────────────────────────────────────────────
        //  비공개 — GPU 업로드
        // ────────────────────────────────────────────────────────────────────

        private void UploadToGPU(float[] ssboData)
        {
            if (_ssboId == 0)
            {
                _ssboId = (uint)Gl.GenBuffer();
                Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _ssboId);
                Gl.BufferData(BufferTarget.ShaderStorageBuffer,
                    (uint)(ssboData.Length * sizeof(float)),
                    IntPtr.Zero,
                    BufferUsage.DynamicDraw);
                Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
            }

            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _ssboId);
            var handle = GCHandle.Alloc(ssboData, GCHandleType.Pinned);
            try
            {
                Gl.BufferSubData(BufferTarget.ShaderStorageBuffer,
                    IntPtr.Zero,
                    (uint)(ssboData.Length * sizeof(float)),
                    handle.AddrOfPinnedObject());
            }
            finally
            {
                handle.Free();
                Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
            }

            IsGpuReady = true;
        }

        // ────────────────────────────────────────────────────────────────────
        //  비공개 — 피라미드 빌드
        // ────────────────────────────────────────────────────────────────────

        private static float[] BuildPyramid(float[] src, int[] levelSizes)
        {
            float[] cur = ArrayPool<float>.Shared.Rent(levelSizes[1] * levelSizes[1] * 2);
            DownsampleFromRaw(src, levelSizes[0], levelSizes[1], cur);

            for (int lvl = 1; lvl < levelSizes.Length - 1; lvl++)
            {
                int nextSize = levelSizes[lvl + 1];
                float[] next = ArrayPool<float>.Shared.Rent(nextSize * nextSize * 2);

                DownsampleFromRG(cur, levelSizes[lvl], nextSize, next);

                ArrayPool<float>.Shared.Return(cur);
                cur = next;
            }

            int finalCount = LEVEL3_SIZE * LEVEL3_SIZE * 2;
            float[] result = new float[finalCount];
            Array.Copy(cur, result, finalCount);
            ArrayPool<float>.Shared.Return(cur);

            return result;
        }

        private static void DownsampleFromRaw(float[] src, int srcSize, int dstSize, float[] dst)
        {
            for (int dy = 0; dy < dstSize; dy++)
                for (int dx = 0; dx < dstSize; dx++)
                {
                    int cx = dx * 2, cy = dy * 2;
                    float minH = float.MaxValue, maxH = float.MinValue;

                    for (int ky = -1; ky <= 1; ky++)
                        for (int kx = -1; kx <= 1; kx++)
                        {
                            int sx = MathF.Clamp(cx + kx, 0, srcSize - 1);
                            int sy = MathF.Clamp(cy + ky, 0, srcSize - 1);
                            float h = src[sy * srcSize + sx];
                            minH = Math.Min(minH, h);
                            maxH = Math.Max(maxH, h);
                        }

                    int idx = (dy * dstSize + dx) * 2;
                    dst[idx] = minH;
                    dst[idx + 1] = maxH;
                }
        }

        private static void DownsampleFromRG(float[] src, int srcSize, int dstSize, float[] dst)
        {
            for (int dy = 0; dy < dstSize; dy++)
                for (int dx = 0; dx < dstSize; dx++)
                {
                    int cx = dx * 2, cy = dy * 2;
                    float minH = float.MaxValue, maxH = float.MinValue;

                    for (int ky = -1; ky <= 1; ky++)
                        for (int kx = -1; kx <= 1; kx++)
                        {
                            int sx = MathF.Clamp(cx + kx, 0, srcSize - 1);
                            int sy = MathF.Clamp(cy + ky, 0, srcSize - 1);
                            int srcIdx = (sy * srcSize + sx) * 2;
                            minH = Math.Min(minH, src[srcIdx]);
                            maxH = Math.Max(maxH, src[srcIdx + 1]);
                        }

                    int idx = (dy * dstSize + dx) * 2;
                    dst[idx] = minH;
                    dst[idx + 1] = maxH;
                }
        }

        private static int[] BuildLevelSizes(int sourceSize)
        {
            if (sourceSize < LEVEL3_SIZE)
                throw new ArgumentException(
                    $"sourceSize({sourceSize})는 최소 {LEVEL3_SIZE} 이상이어야 합니다.");

            var sizes = new List<int> { sourceSize };
            int cur = sourceSize;

            while (cur > LEVEL3_SIZE)
            {
                cur = (cur - 1) / 2 + 1;
                sizes.Add(cur);
            }

            if (cur != LEVEL3_SIZE)
                throw new ArgumentException(
                    $"sourceSize({sourceSize})는 다운샘플 후 {LEVEL3_SIZE}에 도달할 수 없습니다.");

            return sizes.ToArray();
        }
    }
}