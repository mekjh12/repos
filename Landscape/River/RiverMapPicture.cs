using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using Structures;

namespace Landscape
{
    /// <summary>
    /// # 강의 지도 그림 (RiverMapPicture)
    /// 강을 위에서 본 그림 한 장으로 남긴다. 물이 맞게 흐르는지 게임에 들어가지 않고 살피기 위한 것이다
    ///
    /// - 색 = 수면의 높이 (파랑이 낮고 빨강이 높다), 흰 화살표 = 흐르는 쪽. 위가 북쪽이다
    /// - 한 픽셀이 4 m 이다
    /// </summary>
    public static class RiverMapPicture
    {
        private const int ARROW_GAP = 24;           // 화살표 사이의 칸 수
        private const float ARROW_LENGTH = 14.0f;   // 화살표의 길이 (픽셀)
        private const int LEGEND_HEIGHT = 40;       // 아래쪽 설명의 높이 (픽셀)

        /// <summary>그림을 저장한다. 물이 없으면 아무것도 하지 않는다.</summary>
        public static void Save(RiverMap map, string path)
        {
            if (map.Zones.Count == 0) return;

            // 높은 못 하나 때문에 강의 색이 모두 같아지지 않게, 양 끝의 5% 를 뺀 범위에 색을 입힌다
            List<float> levels = new List<float>();
            foreach (RiverMap.Zone zone in map.Zones)
                for (int i = 0; i < zone.Data.Length; i += RiverMap.Zone.CHANNELS)
                    if (!float.IsNaN(zone.Data[i])) levels.Add(zone.Data[i]);
            levels.Sort();
            float lowest = levels[(int)(levels.Count * 0.05f)], highest = levels[(int)(levels.Count * 0.95f)];

            int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue, nodes = RiverMap.SIDE - 1;
            foreach (RiverMap.Zone zone in map.Zones)
            {
                minX = Math.Min(minX, zone.X);
                minY = Math.Min(minY, zone.Y);
                maxX = Math.Max(maxX, zone.X);
                maxY = Math.Max(maxY, zone.Y);
            }

            int width = (maxX - minX + 1) * nodes, height = (maxY - minY + 1) * nodes;
            int[] pixels = new int[width * height];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = unchecked((int)0xFF1A2026);
            List<(float, float, float, float)> arrows = new List<(float, float, float, float)>();
            foreach (RiverMap.Zone zone in map.Zones)
            {
                for (int y = 0; y < nodes; y++)
                {
                    for (int x = 0; x < nodes; x++)
                    {
                        int index = (y * RiverMap.SIDE + x) * RiverMap.Zone.CHANNELS;
                        float level = zone.Data[index], shore = zone.Data[index + 3];
                        if (float.IsNaN(level) || shore > 2.0f) continue;

                        int column = (zone.X - minX) * nodes + x, row = height - 1 - ((zone.Y - minY) * nodes + y);
                        pixels[row * width + column] = GetColor((level - lowest) / Math.Max(0.5f, highest - lowest));
                        if (column % ARROW_GAP == 0 && row % ARROW_GAP == 0) arrows.Add((column, row, zone.Data[index + 1], zone.Data[index + 2]));
                    }
                }
            }

            using (Bitmap bitmap = new Bitmap(width, height + LEGEND_HEIGHT, PixelFormat.Format32bppArgb))
            {
                BitmapData data = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                System.Runtime.InteropServices.Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
                bitmap.UnlockBits(data);
                using (Graphics graphics = Graphics.FromImage(bitmap))
                using (Pen pen = new Pen(Color.White, 1.6f))
                using (Brush background = new SolidBrush(Color.FromArgb(0x1A, 0x20, 0x26)))
                using (Font font = new Font(FontFamily.GenericSansSerif, 14.0f, GraphicsUnit.Pixel))
                {
                    graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    foreach ((float x, float y, float flowX, float flowY) in arrows)
                    {
                        float speed = (float)Math.Sqrt(flowX * flowX + flowY * flowY);
                        if (speed < 0.05f) continue;
                        float towardX = flowX / speed, towardY = -flowY / speed, half = ARROW_LENGTH * 0.5f;
                        float headX = x + towardX * half, headY = y + towardY * half;
                        graphics.DrawLine(pen, x - towardX * half, y - towardY * half, headX, headY);
                        graphics.DrawLine(pen, headX, headY, headX - (towardX + towardY * 0.6f) * 5.0f, headY - (towardY - towardX * 0.6f) * 5.0f);
                        graphics.DrawLine(pen, headX, headY, headX - (towardX - towardY * 0.6f) * 5.0f, headY - (towardY + towardX * 0.6f) * 5.0f);
                    }
                    graphics.FillRectangle(background, 0, height, width, LEGEND_HEIGHT);
                    for (int x = 0; x < 200; x++)
                        using (Pen color = new Pen(Color.FromArgb(GetColor(x / 199.0f)))) graphics.DrawLine(color, 10 + x, height + 12, 10 + x, height + 28);
                    graphics.DrawString($"{lowest:F1} m  ->  {highest:F1} m", font, Brushes.White, 220.0f, height + 11.0f);
                }
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                bitmap.Save(path, ImageFormat.Png);
            }
        }

        /// <summary>파랑, 청록, 초록, 노랑, 빨강의 순서</summary>
        private static int GetColor(float t)
        {
            float hue = 4.0f * (1.0f - Math.Max(0.0f, Math.Min(1.0f, t)));
            float red = Math.Max(0.0f, Math.Min(1.0f, 2.0f - hue)), blue = Math.Max(0.0f, Math.Min(1.0f, hue - 2.0f));
            float green = Math.Max(0.0f, Math.Min(1.0f, hue < 2.0f ? hue : 4.0f - hue + 0.3f));
            return Color.FromArgb((int)(red * 235.0f), (int)(green * 200.0f), (int)(blue * 235.0f)).ToArgb();
        }
    }
}
