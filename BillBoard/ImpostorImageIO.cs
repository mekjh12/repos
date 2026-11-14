using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace BillBoard
{
    /// <summary>
    /// RGBA 바이트 (GL 순서: 아래 행부터) ↔ PNG.
    /// PNG 는 보통 그림 순서 (위 행부터) 이므로 저장·불러올 때 위아래를 뒤집는다.
    /// </summary>
    public static class ImpostorImageIO
    {
        /// <summary>그대로 저장 (캐시용). 알파 0 픽셀의 rgb 도 보존된다.</summary>
        public static void SavePng(byte[] rgba, int width, int height, string path)
        {
            using (Bitmap bmp = ToBitmap(rgba, width, height, forceOpaque: false))
                bmp.Save(path, ImageFormat.Png);
        }

        /// <summary>
        /// 확인용 저장: 알파를 무시하고 불투명하게, 칸 테두리를 그린다.
        /// frameSize ≤ 0 이면 테두리 없음.
        /// </summary>
        public static void SaveDebugPng(byte[] rgba, int width, int height, string path, int frameSize, Color gridColor)
        {
            using (Bitmap bmp = ToBitmap(rgba, width, height, forceOpaque: true))
            {
                if (frameSize > 0)
                {
                    using (Graphics g = Graphics.FromImage(bmp))
                    using (var pen = new Pen(gridColor, 1f))
                    {
                        for (int x = 0; x <= width; x += frameSize) g.DrawLine(pen, Math.Min(x, width - 1), 0, Math.Min(x, width - 1), height - 1);
                        for (int y = 0; y <= height; y += frameSize) g.DrawLine(pen, 0, Math.Min(y, height - 1), width - 1, Math.Min(y, height - 1));
                    }
                }
                bmp.Save(path, ImageFormat.Png);
            }
        }

        /// <summary>PNG → RGBA 바이트 (GL 순서).</summary>
        public static byte[] LoadPng(string path, out int width, out int height)
        {
            using (var bmp = new Bitmap(path))
            {
                width = bmp.Width;
                height = bmp.Height;
                var rect = new Rectangle(0, 0, width, height);
                BitmapData bd = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                var rgba = new byte[width * height * 4];
                var row = new byte[width * 4];
                try
                {
                    for (int y = 0; y < height; y++)
                    {
                        Marshal.Copy(bd.Scan0 + y * bd.Stride, row, 0, row.Length);
                        int dst = (height - 1 - y) * width * 4;          // 위아래 뒤집기
                        for (int x = 0; x < width; x++)
                        {
                            int s = x * 4, d = dst + x * 4;
                            rgba[d] = row[s + 2];       // R ← BGRA 의 R
                            rgba[d + 1] = row[s + 1];   // G
                            rgba[d + 2] = row[s];       // B
                            rgba[d + 3] = row[s + 3];   // A
                        }
                    }
                }
                finally { bmp.UnlockBits(bd); }
                return rgba;
            }
        }

        private static Bitmap ToBitmap(byte[] rgba, int width, int height, bool forceOpaque)
        {
            var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            BitmapData bd = bmp.LockBits(new Rectangle(0, 0, width, height),
                ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            var row = new byte[width * 4];
            try
            {
                for (int y = 0; y < height; y++)
                {
                    int src = (height - 1 - y) * width * 4;              // 위아래 뒤집기
                    for (int x = 0; x < width; x++)
                    {
                        int s = src + x * 4, d = x * 4;
                        row[d] = rgba[s + 2];       // B
                        row[d + 1] = rgba[s + 1];   // G
                        row[d + 2] = rgba[s];       // R
                        row[d + 3] = forceOpaque ? (byte)255 : rgba[s + 3];
                    }
                    Marshal.Copy(row, 0, bd.Scan0 + y * bd.Stride, row.Length);
                }
            }
            finally { bmp.UnlockBits(bd); }
            return bmp;
        }
    }
}
