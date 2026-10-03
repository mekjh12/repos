using OpenGL;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using Terrain.Loader;
using ZetaExt;

namespace Terrain.Loader2
{
    /// <summary>
    /// 임의 해상도 높이맵으로 Min/Max 피라미드를 생성하고
    /// 17×17 결과를 SSBO로 GPU에 업로드합니다.
    ///
    /// 시작 해상도는 생성자에서 지정합니다. 단, 반복 다운샘플(÷2+엣지)로
    /// 정확히 17에 도달할 수 있는 값이어야 합니다.
    /// 유효한 대표값: 17, 33, 65, 129, 257, 513 …
    ///
    /// 레벨0: srcSize×srcSize    (원본, 단일 float)
    /// 레벨k: RG float (R=min, G=max), 이전 크기를 (n-1)/2+1 로 축소
    /// 최종 : 17×17 RG float ← 16×16 셀 꼭짓점
    ///
    /// SSBO 레이아웃:
    ///   [layerIndex * 17*17*2 + (cy*17+cx)*2 + 0] = minH
    ///   [layerIndex * 17*17*2 + (cy*17+cx)*2 + 1] = maxH
    ///   layerIndex = (tileY - minTileY) * WINDOW_SIZE + (tileX - minTileX)
    /// </summary>
    public class HeightmapPyramidBuilder2 : IDisposable
    {
        // ────────────────────────────────────────────────────────────────────
        //  상수
        // ────────────────────────────────────────────────────────────────────

        private const int TILE_RADIUS = 3;
        private const int WINDOW_SIZE = TILE_RADIUS * 2 + 1;           // 7
        private const int TILE_COUNT = WINDOW_SIZE * WINDOW_SIZE;     // 49
        private const int BUILD_PER_FRAME = WINDOW_SIZE;                 // 7
        private const int LEVEL3_SIZE = 17;
        private const int LAYER_FLOATS = LEVEL3_SIZE * LEVEL3_SIZE * 2; // 578

        // 시각화용
        private const int VIZ_PADDING = 1;
        private const int VIZ_SCALE = 10;

        // ────────────────────────────────────────────────────────────────────
        //  필드
        // ────────────────────────────────────────────────────────────────────

        private uint _ssboId = 0;

        private readonly int _srcSize;       // 입력 높이맵 한 변의 해상도 (예: 129)
        private readonly int[] _levelSizes;    // 각 레벨의 크기 배열 ([129, 65, 33, 17] 등)

        private readonly Queue<(int tileX, int tileY)> _buildQueue;
        private readonly Dictionary<(int, int), float[]> _level3Cache;

        private int _completedCount = 0;
        private bool _gpuReady = false;
        private int _centerTileX = 0;
        private int _centerTileY = 0;

        // ────────────────────────────────────────────────────────────────────
        //  프로퍼티
        // ────────────────────────────────────────────────────────────────────

        public bool IsGpuReady => _gpuReady;

        /// <summary>렌더러에서 바인딩 시 사용: Gl.BindBufferBase(ShaderStorageBuffer, binding, SsboId)</summary>
        public uint SsboId => _ssboId;

        /// <summary>현재 설정된 입력 해상도 (읽기 전용)</summary>
        public int SourceSize => _srcSize;

        /// <summary>다운샘플 레벨 수 (입력 포함, 예: 129→65→33→17 이면 4)</summary>
        public int LevelCount => _levelSizes.Length;

        // ────────────────────────────────────────────────────────────────────
        //  생성자
        // ────────────────────────────────────────────────────────────────────

        /// <summary>
        /// <paramref name="sourceSize"/>: 입력 높이맵의 한 변 해상도.
        /// 반복 다운샘플(÷2 + 엣지 공유)로 정확히 17에 도달할 수 있어야 합니다.
        /// 유효값 예시: 17, 33, 65, 129, 257, 513
        /// </summary>
        /// <exception cref="ArgumentException">17에 도달할 수 없는 해상도를 지정했을 때</exception>
        public HeightmapPyramidBuilder2(int sourceSize = 129)
        {
            _srcSize = sourceSize;
            _levelSizes = BuildLevelSizes(sourceSize);   // 유효성 검사 포함

            _buildQueue = new Queue<(int, int)>();
            _level3Cache = new Dictionary<(int, int), float[]>();
        }

        // ────────────────────────────────────────────────────────────────────
        //  공개 메서드
        // ────────────────────────────────────────────────────────────────────

        /// <summary>
        /// 49개 타일 좌표를 빌드 큐에 넣습니다.
        /// LowStreamer.IsAllTilesReady == true 시점에 호출하세요.
        /// </summary>
        public void EnqueueAll(int centerTileX, int centerTileY)
        {
            _centerTileX = centerTileX;
            _centerTileY = centerTileY;
            ResetState();

            for (int dy = -TILE_RADIUS; dy <= TILE_RADIUS; dy++)
                for (int dx = -TILE_RADIUS; dx <= TILE_RADIUS; dx++)
                    _buildQueue.Enqueue((centerTileX + dx, centerTileY + dy));
        }

        /// <summary>빌드 큐·카운터를 리셋합니다. 타일 이동 시 호출하세요.</summary>
        public void Reset() => ResetState();

        /// <summary>
        /// 매 프레임 호출 — 프레임당 7개씩 피라미드 빌드, 49개 완료 시 GPU 업로드.
        /// </summary>
        public void Update(IHeightmapLoader lowLoader)
        {
            if (_buildQueue.Count == 0) return;

            int count = Math.Min(BUILD_PER_FRAME, _buildQueue.Count);
            for (int i = 0; i < count; i++)
            {
                var (tx, ty) = _buildQueue.Dequeue();
                float[] cpuData = lowLoader.GetCpuData(tx, ty);  // srcSize × srcSize

                if (cpuData == null)
                {
                    if (lowLoader.IsTileMissing(tx, ty))
                        _completedCount++;                   // 파일 없음 → 완료 처리 (레이어 비워둠)
                    else
                        _buildQueue.Enqueue((tx, ty));       // 아직 로딩 중 → 다음 프레임 재시도
                    continue;
                }

                _level3Cache[(tx, ty)] = BuildPyramid(cpuData);
                _completedCount++;
            }

            if (_completedCount >= TILE_COUNT)
            {
                //SaveVisualizationPng(@"C:\Users\mekjh\OneDrive\바탕 화면\pyramid_all.png");
                //SaveTilePng(_centerTileX, _centerTileY, @"C:\Users\mekjh\OneDrive\바탕 화면\pyramid_x_y.png");
                UploadToGPU();
            }
        }

        /// <summary>셀(cx, cy)의 minH/maxH를 CPU 캐시에서 조회합니다. (GPU 업로드 전 디버깅용)</summary>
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
        //  시각화
        // ────────────────────────────────────────────────────────────────────

        /// <summary>
        /// 7×7 타일 배치의 17×17 피라미드를 PNG로 시각화합니다.
        /// 왼쪽: minH 맵(파랑), 오른쪽: maxH 맵(빨강).
        /// </summary>
        public void SaveVisualizationPng(string outputPath)
        {
            if (_level3Cache.Count == 0)
            {
                Console.WriteLine("[PyramidBuilder] 시각화 실패: 데이터 없음");
                return;
            }

            int minTileX = _centerTileX - TILE_RADIUS;
            int minTileY = _centerTileY - TILE_RADIUS;

            int cellPx = LEVEL3_SIZE;
            int gridPx = WINDOW_SIZE * cellPx + (WINDOW_SIZE + 1) * VIZ_PADDING;
            int totalW = gridPx * 2 + VIZ_PADDING;
            int totalH = gridPx;

            (float globalMin, float globalMax) = ComputeGlobalRange();
            float range = Math.Max(globalMax - globalMin, 1f);

            using (var bmp = new Bitmap(totalW, totalH))
            {
                using (var g = Graphics.FromImage(bmp))
                    g.Clear(Color.FromArgb(40, 40, 40));

                for (int ty = 0; ty < WINDOW_SIZE; ty++)
                    for (int tx = 0; tx < WINDOW_SIZE; tx++)
                    {
                        var key = (minTileX + tx, minTileY + ty);
                        int baseX = VIZ_PADDING + tx * (cellPx + VIZ_PADDING);
                        int baseY = VIZ_PADDING + ty * (cellPx + VIZ_PADDING);

                        if (!_level3Cache.TryGetValue(key, out float[] lv3))
                        {
                            FillRect(bmp, baseX, baseY, cellPx, cellPx, Color.DarkRed);
                            FillRect(bmp, baseX + gridPx + VIZ_PADDING, baseY, cellPx, cellPx, Color.DarkRed);
                            continue;
                        }

                        for (int cy = 0; cy < LEVEL3_SIZE; cy++)
                            for (int cx = 0; cx < LEVEL3_SIZE; cx++)
                            {
                                int idx = (cy * LEVEL3_SIZE + cx) * 2;
                                byte minByte = NormToByte(lv3[idx], globalMin, range);
                                byte maxByte = NormToByte(lv3[idx + 1], globalMin, range);

                                bmp.SetPixel(baseX + cx, baseY + cy,
                                    Color.FromArgb(0, minByte, (byte)(255 - minByte)));
                                bmp.SetPixel(baseX + gridPx + VIZ_PADDING + cx, baseY + cy,
                                    Color.FromArgb(maxByte, (byte)(255 - maxByte), 0));
                            }
                    }

                Console.WriteLine($"[PyramidBuilder] 시각화 범위: min={globalMin:F1}m ~ max={globalMax:F1}m");
                Console.WriteLine($"  입력 해상도: {_srcSize}×{_srcSize}, 레벨 수: {_levelSizes.Length}");
                Console.WriteLine("  왼쪽(파랑)=minH, 오른쪽(빨강)=maxH");

                bmp.Save(outputPath, ImageFormat.Png);
                Console.WriteLine($"[PyramidBuilder] PNG 저장: {outputPath}  ({totalW}×{totalH})");
            }
        }

        /// <summary>단일 타일의 17×17 min/max를 10배 확대 PNG로 저장합니다. (디버깅용)</summary>
        public void SaveTilePng(int tileX, int tileY, string outputPath)
        {
            if (!_level3Cache.TryGetValue((tileX, tileY), out float[] lv3))
            {
                Console.WriteLine($"[PyramidBuilder] 타일({tileX},{tileY}) 데이터 없음");
                return;
            }

            float tileMin = float.MaxValue;
            float tileMax = float.MinValue;
            for (int i = 0; i < lv3.Length; i += 2)
            {
                tileMin = Math.Min(tileMin, lv3[i]);
                tileMax = Math.Max(tileMax, lv3[i + 1]);
            }
            float range = Math.Max(tileMax - tileMin, 1f);

            int px = LEVEL3_SIZE * VIZ_SCALE;
            int totalW = px * 2 + 2;

            using (var bmp = new Bitmap(totalW, px))
            {
                for (int cy = 0; cy < LEVEL3_SIZE; cy++)
                    for (int cx = 0; cx < LEVEL3_SIZE; cx++)
                    {
                        int idx = (cy * LEVEL3_SIZE + cx) * 2;
                        byte minByte = NormToByte(lv3[idx], tileMin, range);
                        byte maxByte = NormToByte(lv3[idx + 1], tileMin, range);

                        var minColor = Color.FromArgb(0, minByte, (byte)(255 - minByte));
                        var maxColor = Color.FromArgb(maxByte, (byte)(255 - maxByte), 0);

                        for (int sy = 0; sy < VIZ_SCALE; sy++)
                            for (int sx = 0; sx < VIZ_SCALE; sx++)
                            {
                                bmp.SetPixel(cx * VIZ_SCALE + sx, cy * VIZ_SCALE + sy, minColor);
                                bmp.SetPixel(px + 2 + cx * VIZ_SCALE + sx, cy * VIZ_SCALE + sy, maxColor);
                            }
                    }

                bmp.Save(outputPath, ImageFormat.Png);
                Console.WriteLine($"[PyramidBuilder] 타일({tileX},{tileY}) PNG 저장: {outputPath}");
                Console.WriteLine($"  범위: {tileMin:F1}m ~ {tileMax:F1}m");
            }
        }

        // ────────────────────────────────────────────────────────────────────
        //  Dispose
        // ────────────────────────────────────────────────────────────────────

        public void Dispose()
        {
            if (_ssboId != 0)
            {
                Gl.DeleteBuffers(_ssboId);
                _ssboId = 0;
            }
        }

        // ────────────────────────────────────────────────────────────────────
        //  비공개 — 레벨 크기 계산
        // ────────────────────────────────────────────────────────────────────

        /// <summary>
        /// <paramref name="sourceSize"/>에서 시작하여 17에 도달하는
        /// 각 레벨의 크기 배열을 계산합니다.
        /// 다운샘플 공식: next = (cur - 1) / 2 + 1  (엣지를 공유하며 절반으로 축소)
        /// </summary>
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
                    $"sourceSize({sourceSize})는 다운샘플 후 {LEVEL3_SIZE}에 도달할 수 없습니다. " +
                    $"유효값 예시: 17, 33, 65, 129, 257, 513");

            return sizes.ToArray();
        }

        // ────────────────────────────────────────────────────────────────────
        //  비공개 — 피라미드 빌드
        // ────────────────────────────────────────────────────────────────────

        /// <summary>
        /// 레벨 크기 배열을 따라 원본 float[]를 단계적으로 다운샘플하여
        /// 최종 17×17 RG float[]를 반환합니다.
        /// </summary>
        private float[] BuildPyramid(float[] src)
        {
            // 레벨0 → 레벨1: 단일 채널 → RG
            float[] current = DownsampleFromRaw(src, _levelSizes[0], _levelSizes[1]);

            // 레벨1 → 레벨N: RG → RG 반복
            for (int lvl = 1; lvl < _levelSizes.Length - 1; lvl++)
                current = DownsampleFromRG(current, _levelSizes[lvl], _levelSizes[lvl + 1]);

            return current;  // 17×17 RG float[]
        }

        /// <summary>패스0: 원본 단일 float[] → RG float[] (3×3 이웃, stride=2, 엣지 공유)</summary>
        private static float[] DownsampleFromRaw(float[] src, int srcSize, int dstSize)
        {
            float[] dst = new float[dstSize * dstSize * 2];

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

            return dst;
        }

        /// <summary>패스1~N: RG float[] → RG float[] (3×3 이웃, stride=2, 엣지 공유)</summary>
        private static float[] DownsampleFromRG(float[] src, int srcSize, int dstSize)
        {
            float[] dst = new float[dstSize * dstSize * 2];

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

            return dst;
        }

        // ────────────────────────────────────────────────────────────────────
        //  비공개 — GPU 업로드
        // ────────────────────────────────────────────────────────────────────

        private void UploadToGPU()
        {
            int minTileX = _centerTileX - TILE_RADIUS;
            int minTileY = _centerTileY - TILE_RADIUS;

            float[] ssboData = new float[TILE_COUNT * LAYER_FLOATS];

            foreach (var kv in _level3Cache)
            {
                int layerIndex = (kv.Key.Item2 - minTileY) * WINDOW_SIZE
                               + (kv.Key.Item1 - minTileX);

                if ((uint)layerIndex >= TILE_COUNT) continue;

                Array.Copy(kv.Value, 0, ssboData, layerIndex * LAYER_FLOATS, LAYER_FLOATS);
            }

            // SSBO 최초 생성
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

            // 업로드 (~110 KB, 타일 이동 시 1회)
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

            _gpuReady = true;

            Console.WriteLine(
                $"[PyramidBuilder] SSBO 업로드 완료: " +
                $"{ssboData.Length * sizeof(float) / 1024}KB, 타일 {_level3Cache.Count}개, " +
                $"입력 해상도 {_srcSize}×{_srcSize} ({_levelSizes.Length}레벨)");
        }

        // ────────────────────────────────────────────────────────────────────
        //  비공개 헬퍼
        // ────────────────────────────────────────────────────────────────────

        private void ResetState()
        {
            _buildQueue.Clear();
            _level3Cache.Clear();
            _completedCount = 0;
            _gpuReady = false;
        }

        private (float min, float max) ComputeGlobalRange()
        {
            float min = float.MaxValue, max = float.MinValue;
            foreach (var kv in _level3Cache)
            {
                float[] lv3 = kv.Value;
                for (int i = 0; i < lv3.Length; i += 2)
                {
                    min = Math.Min(min, lv3[i]);
                    max = Math.Max(max, lv3[i + 1]);
                }
            }
            return (min, max);
        }

        private static byte NormToByte(float value, float min, float range)
            => (byte)((value - min) / range * 255f);

        private static void FillRect(Bitmap bmp, int x, int y, int w, int h, Color color)
        {
            for (int py = y; py < y + h && py < bmp.Height; py++)
                for (int px = x; px < x + w && px < bmp.Width; px++)
                    bmp.SetPixel(px, py, color);
        }
    }
}