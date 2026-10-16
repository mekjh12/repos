using System;
using System.Drawing;
using System.Drawing.Imaging;

namespace Terrain.Streamer
{
    public partial class AsyncHeightmapPyramidBuilder
    {
        private const int VIZ_PADDING = 1;
        private const int VIZ_SCALE = 10;

        public void SaveVisualizationPng(string outputPath)
        {
            if (_level3Cache.Count == 0)
            {
                Console.WriteLine("[AsyncPyramidBuilder] 시각화 실패: 데이터 없음");
                return;
            }   

            int minTileX = _prevCenterTileX - TILE_RADIUS;
            int minTileY = _prevCenterTileY - TILE_RADIUS;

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

                Console.WriteLine($"[AsyncPyramidBuilder] 시각화 범위: min={globalMin:F1}m ~ max={globalMax:F1}m");
                Console.WriteLine($"  입력 해상도: {_srcSize}×{_srcSize}, 레벨 수: {_levelSizes.Length}");
                Console.WriteLine("  왼쪽(파랑)=minH, 오른쪽(빨강)=maxH");
                bmp.Save(outputPath, ImageFormat.Png);
                Console.WriteLine($"[AsyncPyramidBuilder] PNG 저장: {outputPath}  ({totalW}×{totalH})");
            }
        }

        public void SaveTilePng(int tileX, int tileY, string outputPath)
        {
            if (!_level3Cache.TryGetValue((tileX, tileY), out float[] lv3))
            {
                Console.WriteLine($"[AsyncPyramidBuilder] 타일({tileX},{tileY}) 데이터 없음");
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
                Console.WriteLine($"[AsyncPyramidBuilder] 타일({tileX},{tileY}) PNG 저장: {outputPath}");
                Console.WriteLine($"  범위: {tileMin:F1}m ~ {tileMax:F1}m");
            }
        }

        public void PrintCellMinMax(int tileX, int tileY, int cx, int cy)
        {
            var (minH, maxH) = GetCellMinMax(tileX, tileY, cx, cy);
            Console.WriteLine($"[AsyncPyramidBuilder] 타일({tileX},{tileY}) 셀({cx},{cy}): min={minH:F2}m, max={maxH:F2}m");
        }

        public void PrintUploadSummary(int ssboByteSize)
        {
            Console.WriteLine(
                $"[AsyncPyramidBuilder] SSBO 업로드 완료: " +
                $"{ssboByteSize / 1024}KB, 타일 {_level3Cache.Count}개, " +
                $"입력 해상도 {_srcSize}×{_srcSize} ({_levelSizes.Length}레벨)");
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
                for (int px2 = x; px2 < x + w && px2 < bmp.Width; px2++)
                    bmp.SetPixel(px2, py, color);
        }
    }
}