using OpenGL;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using ZetaExt;

namespace Terrain.Loader
{
    /// <summary>
    /// 저해상도 높이맵(129×129)으로 Min/Max 피라미드를 생성하고
    /// 17×17 결과를 SSBO로 GPU에 업로드합니다.
    ///
    /// 레벨0: 129×129 (원본, 단일 float)
    /// 레벨1:  65×65  (RG float, R=min G=max)
    /// 레벨2:  33×33  (RG float)
    /// 레벨3:  17×17  (RG float) ← 16×16 셀 꼭짓점
    ///
    /// SSBO 레이아웃:
    ///   [layerIndex * 17*17*2 + (cy*17+cx)*2 + 0] = minH
    ///   [layerIndex * 17*17*2 + (cy*17+cx)*2 + 1] = maxH
    ///   layerIndex = (tileY - minTileY) * 7 + (tileX - minTileX)
    /// </summary>
    public class HeightmapPyramidBuilder : IDisposable
    {
        // ────────────────────────────────────────────────
        // 상수
        // ────────────────────────────────────────────────
        private const int TILE_COUNT = 49;       // 7×7
        private const int BUILD_PER_FRAME = 7;        // 프레임당 처리 수
        private const int LEVEL3_SIZE = 17;       // 최종 피라미드 크기
        private const int LAYER_FLOATS = LEVEL3_SIZE * LEVEL3_SIZE * 2; // 578

        // ────────────────────────────────────────────────
        // 멤버 변수
        // ────────────────────────────────────────────────
        private uint _ssboId = 0;                                       // SSBO ID
        
        private readonly Queue<(int tileX, int tileY)> _buildQueue;     // 빌드 큐
        
        private readonly Dictionary<(int, int), float[]> _level3Cache;  // 타일별 레벨3 결과 (RG float[])

        // 상태
        private int _completedCount = 0;
        private bool _gpuReady = false;
        private int _centerTileX = 0;
        private int _centerTileY = 0;

        // ────────────────────────────────────────────────
        // 속성
        // ────────────────────────────────────────────────
        public bool IsGpuReady => _gpuReady;

        /// <summary>
        /// 렌더러에서 SSBO 바인딩 시 사용, Gl.BindBufferBase(ShaderStorageBuffer, 0, builder.SsboId)
        /// </summary>
        public uint SsboId => _ssboId;

        // ───────────────────────────────────────────────
        // 생성자
        // ───────────────────────────────────────────────

        public HeightmapPyramidBuilder()
        {
            _buildQueue = new Queue<(int, int)>();
            _level3Cache = new Dictionary<(int, int), float[]>();
        }

        // ────────────────────────────────────────────────
        // 공개 인터페이스
        // ────────────────────────────────────────────────

        /// <summary>
        /// 49개 타일 좌표를 큐에 넣습니다.
        /// LowStreamer.IsAllTilesReady == true 시점에 호출하세요.
        /// </summary>
        public void EnqueueAll(int centerTileX, int centerTileY)
        {
            _centerTileX = centerTileX;
            _centerTileY = centerTileY;

            _buildQueue.Clear();
            _level3Cache.Clear();
            _completedCount = 0;
            _gpuReady = false;

            //Console.WriteLine($"centerTile {centerTileX},{centerTileY}");
            for (int dy = -3; dy <= 3; dy++)
            {
                for (int dx = -3; dx <= 3; dx++)
                {
                   // Console.WriteLine($"_buildQueue Enqueue {centerTileX + dx}x{centerTileY + dy}");
                    _buildQueue.Enqueue((centerTileX + dx, centerTileY + dy));
                }
            }
        }

        /// <summary>
        /// 빌드 큐/카운터를 리셋합니다.
        /// 타일 이동 시 호출하세요.
        /// </summary>
        public void Reset()
        {
            _buildQueue.Clear();
            _level3Cache.Clear();
            _completedCount = 0;
            _gpuReady = false;
        }

        /// <summary>
        /// 매 프레임 호출 — 7개씩 피라미드 빌드, 49개 완료 시 GPU 업로드
        /// </summary>
        public void Update(AsyncHeightmapLoader lowLoader)
        {
            // 큐가 비어있으면 아무것도 안 함
            if (_buildQueue.Count == 0) return;

            // 프레임당 최대 7개 처리
            int count = Math.Min(BUILD_PER_FRAME, _buildQueue.Count);
            for (int i = 0; i < count; i++)
            {
                var (tx, ty) = _buildQueue.Dequeue();

                // LowStreamer에서 129×129 float[] 참조 조회
                float[] cpuData = lowLoader.GetCpuData(tx, ty); // 129×129

                // 아직 로딩 안 됐으면 다시 큐에 넣기
                if (cpuData == null)
                {
                    if (lowLoader.IsTileMissing(tx, ty))
                        _completedCount++;              // 파일 없음 → 완료로 간주 (레이어는 비워둠)
                    else
                        _buildQueue.Enqueue((tx, ty));  // 아직 로딩 중 → 다음 프레임 재시도
                    continue;
                }

                // CPU에서 피라미드 빌드
                float[] level3 = BuildPyramid(cpuData);
                _level3Cache[(tx, ty)] = level3;
                _completedCount++;
            }

            // 49개 완료 시 GPU 업로드
            if (_completedCount >= TILE_COUNT) UploadToGPU();
        }

        /// <summary>
        /// 셀(cx, cy)의 minH/maxH를 CPU에서 조회합니다.
        /// GPU 업로드 전 디버깅용
        /// </summary>
        public (float minH, float maxH) GetCellMinMax(int tileX, int tileY, int cx, int cy)
        {
            if (!_level3Cache.TryGetValue((tileX, tileY), out float[] level3))
                return (0f, 0f);

            float minH = float.MaxValue;
            float maxH = -float.MaxValue;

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

        // ────────────────────────────────────────────────
        // CPU 피라미드 빌드
        // ────────────────────────────────────────────────

        private float[] BuildPyramid(float[] src129)
        {
            float[] lv1 = DownsampleFromRaw(src129, 129, 65); // 129→65
            float[] lv2 = DownsampleFromRG(lv1, 65, 33); //  65→33
            float[] lv3 = DownsampleFromRG(lv2, 33, 17); //  33→17
            return lv3;
        }

        /// <summary>
        /// 패스0: 원본 단일 float[] → RG float[] (min/max)
        /// 3×3 이웃, stride=2, 엣지 공유
        /// </summary>
        private static float[] DownsampleFromRaw(float[] src, int srcSize, int dstSize)
        {
            float[] dst = new float[dstSize * dstSize * 2];

            for (int dy = 0; dy < dstSize; dy++)
            {
                for (int dx = 0; dx < dstSize; dx++)
                {
                    int cx = dx * 2;
                    int cy = dy * 2;

                    float minH = float.MaxValue;
                    float maxH = -float.MaxValue;

                    for (int ky = -1; ky <= 1; ky++)
                    {
                        for (int kx = -1; kx <= 1; kx++)
                        {
                            int sx = MathF.Clamp(cx + kx, 0, srcSize - 1);
                            int sy = MathF.Clamp(cy + ky, 0, srcSize - 1);
                            float h = src[sy * srcSize + sx];
                            minH = Math.Min(minH, h);
                            maxH = Math.Max(maxH, h);
                        }
                    }

                    int idx = (dy * dstSize + dx) * 2;
                    dst[idx] = minH;
                    dst[idx + 1] = maxH;
                }
            }

            return dst;
        }

        /// <summary>
        /// 패스1/2: RG float[] (min/max) → RG float[] (min/max)
        /// 3×3 이웃, stride=2, 엣지 공유
        /// </summary>
        private static float[] DownsampleFromRG(float[] src, int srcSize, int dstSize)
        {
            float[] dst = new float[dstSize * dstSize * 2];

            for (int dy = 0; dy < dstSize; dy++)
            {
                for (int dx = 0; dx < dstSize; dx++)
                {
                    int cx = dx * 2;
                    int cy = dy * 2;

                    float minH = float.MaxValue;
                    float maxH = -float.MaxValue;

                    for (int ky = -1; ky <= 1; ky++)
                    {
                        for (int kx = -1; kx <= 1; kx++)
                        {
                            int sx = MathF.Clamp(cx + kx, 0, srcSize - 1);
                            int sy = MathF.Clamp(cy + ky, 0, srcSize - 1);
                            int srcIdx = (sy * srcSize + sx) * 2;
                            minH = Math.Min(minH, src[srcIdx]);
                            maxH = Math.Max(maxH, src[srcIdx + 1]);
                        }
                    }

                    int idx = (dy * dstSize + dx) * 2;
                    dst[idx] = minH;
                    dst[idx + 1] = maxH;
                }
            }

            return dst;
        }

        // ────────────────────────────────────────────────
        // GPU 업로드
        // ────────────────────────────────────────────────

        private void UploadToGPU()
        {
            int minTileX = _centerTileX - 3;
            int minTileY = _centerTileY - 3;

            // 49개 레이어를 단일 배열로 합치기
            float[] ssboData = new float[TILE_COUNT * LAYER_FLOATS];

            foreach (var kv in _level3Cache)
            {
                int layerIndex = (kv.Key.Item2 - minTileY) * 7
                               + (kv.Key.Item1 - minTileX);

                if (layerIndex < 0 || layerIndex >= TILE_COUNT) continue;

                Array.Copy(kv.Value, 0,
                           ssboData, layerIndex * LAYER_FLOATS,
                           LAYER_FLOATS);
            }

            // SSBO 최초 생성
            if (_ssboId == 0)
            {
                uint id = (uint)Gl.GenBuffer();
                _ssboId = id;
                Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _ssboId);
                Gl.BufferData(BufferTarget.ShaderStorageBuffer,
                    (uint)(ssboData.Length * sizeof(float)),
                    IntPtr.Zero,
                    BufferUsage.DynamicDraw);
                Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
            }

            // 업로드 (~110KB, 타일 이동 시 1회)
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
            }
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);

            _gpuReady = true;

            Console.WriteLine($"[PyramidBuilder] SSBO 업로드 완료: {ssboData.Length * sizeof(float) / 1024}KB, " +
                              $"타일 {_level3Cache.Count}개");
        }

        // ────────────────────────────────────────────────
        // 시각화
        // ────────────────────────────────────────────────

        /// <summary>
        /// SSBO 데이터를 PNG로 시각화합니다.
        /// 7×7 타일 배치, 타일당 17×17 셀
        /// 왼쪽: minH 맵, 오른쪽: maxH 맵
        /// </summary>
        public void SaveVisualizationPng(string outputPath)
        {
            if (_level3Cache.Count == 0)
            {
                Console.WriteLine("[PyramidBuilder] 시각화 실패: 데이터 없음");
                return;
            }

            int minTileX = _centerTileX - 3;
            int minTileY = _centerTileY - 3;

            // 전체 이미지: 7×17 픽셀 × 2(min/max 나란히) + 경계선
            const int PADDING = 1;  // 타일 사이 경계선
            const int GRID = 7;
            int cellPx = LEVEL3_SIZE; // 17px per tile
            int gridPx = GRID * cellPx + (GRID + 1) * PADDING; // 타일 7개 + 경계
            int totalW = gridPx * 2 + PADDING; // min | max 나란히
            int totalH = gridPx;

            // 전체 min/max 범위 계산 (정규화용)
            float globalMin = float.MaxValue;
            float globalMax = -float.MaxValue;
            foreach (var kv in _level3Cache)
            {
                float[] lv3 = kv.Value;
                for (int i = 0; i < lv3.Length; i += 2)
                {
                    globalMin = Math.Min(globalMin, lv3[i]);
                    globalMax = Math.Max(globalMax, lv3[i + 1]);
                }
            }
            float range = Math.Max(globalMax - globalMin, 1f);

            using (Bitmap bmp = new Bitmap(totalW, totalH))
            {
                // 배경: 어두운 회색
                using (Graphics g = Graphics.FromImage(bmp))
                    g.Clear(Color.FromArgb(40, 40, 40));

                for (int ty = 0; ty < GRID; ty++)
                {
                    for (int tx = 0; tx < GRID; tx++)
                    {
                        var key = (minTileX + tx, minTileY + ty);

                        // 타일 픽셀 오프셋 (경계 포함)
                        int baseX = PADDING + tx * (cellPx + PADDING);
                        int baseY = PADDING + ty * (cellPx + PADDING);

                        if (!_level3Cache.TryGetValue(key, out float[] lv3))
                        {
                            // 로딩 안 된 타일: 빨간색
                            DrawRect(bmp, baseX, baseY, cellPx, cellPx, Color.DarkRed);
                            DrawRect(bmp, baseX + gridPx + PADDING, baseY, cellPx, cellPx, Color.DarkRed);
                            continue;
                        }

                        // 17×17 픽셀 그리기
                        for (int cy = 0; cy < LEVEL3_SIZE; cy++)
                        {
                            for (int cx = 0; cx < LEVEL3_SIZE; cx++)
                            {
                                int idx = (cy * LEVEL3_SIZE + cx) * 2;
                                float minH = lv3[idx];
                                float maxH = lv3[idx + 1];

                                // 0~255 정규화
                                byte minByte = (byte)((minH - globalMin) / range * 255f);
                                byte maxByte = (byte)((maxH - globalMin) / range * 255f);

                                // 왼쪽: minH (파란빛 그라데이션)
                                bmp.SetPixel(baseX + cx, baseY + cy,
                                    Color.FromArgb(0, minByte, 255 - minByte));

                                // 오른쪽: maxH (붉은빛 그라데이션)
                                bmp.SetPixel(baseX + gridPx + PADDING + cx, baseY + cy,
                                    Color.FromArgb(maxByte, 255 - maxByte, 0));
                            }
                        }
                    }
                }

                // 범례 출력 (콘솔)
                Console.WriteLine($"[PyramidBuilder] 시각화 범위: min={globalMin:F1}m ~ max={globalMax:F1}m");
                Console.WriteLine($"  왼쪽(파랑)=minH, 오른쪽(빨강)=maxH");

                bmp.Save(outputPath, ImageFormat.Png);
                Console.WriteLine($"[PyramidBuilder] PNG 저장: {outputPath}  ({totalW}×{totalH})");
            }
        }

        /// <summary>
        /// 단일 타일의 17×17 min/max를 PNG로 저장합니다. (디버깅용)
        /// </summary>
        public void SaveTilePng(int tileX, int tileY, string outputPath)
        {
            if (!_level3Cache.TryGetValue((tileX, tileY), out float[] lv3))
            {
                Console.WriteLine($"[PyramidBuilder] 타일({tileX},{tileY}) 데이터 없음");
                return;
            }

            // min/max 범위
            float tileMin = float.MaxValue;
            float tileMax = -float.MaxValue;
            for (int i = 0; i < lv3.Length; i += 2)
            {
                tileMin = Math.Min(tileMin, lv3[i]);
                tileMax = Math.Max(tileMax, lv3[i + 1]);
            }
            float range = Math.Max(tileMax - tileMin, 1f);

            // 확대: 17×17 → 170×170 (10배)
            const int SCALE = 10;
            int px = LEVEL3_SIZE * SCALE;
            int totalW = px * 2 + 2; // min | max

            using (Bitmap bmp = new Bitmap(totalW, px))
            {
                for (int cy = 0; cy < LEVEL3_SIZE; cy++)
                {
                    for (int cx = 0; cx < LEVEL3_SIZE; cx++)
                    {
                        int idx = (cy * LEVEL3_SIZE + cx) * 2;
                        float minH = lv3[idx];
                        float maxH = lv3[idx + 1];

                        byte minByte = (byte)((minH - tileMin) / range * 255f);
                        byte maxByte = (byte)((maxH - tileMin) / range * 255f);

                        Color minColor = Color.FromArgb(0, minByte, 255 - minByte);
                        Color maxColor = Color.FromArgb(maxByte, 255 - maxByte, 0);

                        // SCALE배 확대
                        for (int sy = 0; sy < SCALE; sy++)
                        {
                            for (int sx = 0; sx < SCALE; sx++)
                            {
                                bmp.SetPixel(cx * SCALE + sx, cy * SCALE + sy, minColor);
                                bmp.SetPixel(px + 2 + cx * SCALE + sx, cy * SCALE + sy, maxColor);
                            }
                        }
                    }
                }

                bmp.Save(outputPath, ImageFormat.Png);
                Console.WriteLine($"[PyramidBuilder] 타일({tileX},{tileY}) PNG 저장: {outputPath}");
                Console.WriteLine($"  범위: {tileMin:F1}m ~ {tileMax:F1}m");
            }
        }

        // 헬퍼: 사각형 채우기
        private static void DrawRect(Bitmap bmp, int x, int y, int w, int h, Color color)
        {
            for (int py = y; py < y + h && py < bmp.Height; py++)
                for (int px = x; px < x + w && px < bmp.Width; px++)
                    bmp.SetPixel(px, py, color);
        }

        // ────────────────────────────────────────────────
        // 정리
        // ────────────────────────────────────────────────

        public void Dispose()
        {
            if (_ssboId != 0)
            {
                Gl.DeleteBuffers(_ssboId);
                _ssboId = 0;
            }
        }
    }
}