using OpenGL;
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

namespace Terrain
{
    public class FarTerrainLoader
    {
        public static uint LoadFarTerrainNormalPNG(string filePath)
        {
            if (!File.Exists(filePath))
            {
                Console.WriteLine($"[FarTerrain] 노말맵 파일 없음: {filePath}");
                return 0;
            }

            Bitmap bitmap = (Bitmap)Bitmap.FromFile(filePath);
            int width = bitmap.Width;
            int height = bitmap.Height;

            BitmapData data = bitmap.LockBits(
                new Rectangle(0, 0, width, height),
                ImageLockMode.ReadOnly,
                System.Drawing.Imaging.PixelFormat.Format32bppArgb);

            // Rgb16f → float 배열 사용
            float[] normalData = new float[width * height * 3];

            unsafe
            {
                byte* ptr = (byte*)data.Scan0;
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        int offset = y * data.Stride + x * 4;
                        byte b = ptr[offset + 0];
                        byte g = ptr[offset + 1];
                        byte r = ptr[offset + 2];

                        // Y 플립
                        int flippedY = height - 1 - y;
                        int idx = (flippedY * width + x) * 3;

                        normalData[idx] = r / 255.0f;
                        normalData[idx + 1] = 1.0f - (g / 255.0f);
                        normalData[idx + 2] = b / 255.0f;
                    }
                }
            }

            bitmap.UnlockBits(data);
            bitmap.Dispose();

            uint texId = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2d, texId);
            Gl.TexImage2D(TextureTarget.Texture2d, 0,
                InternalFormat.Rgb16f,          // ← Rgb32f 대신 Rgb16f
                width, height, 0,
                OpenGL.PixelFormat.Rgb,
                PixelType.Float,
                normalData);

            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);

            Gl.BindTexture(TextureTarget.Texture2d, 0);

            Console.WriteLine($"[FarTerrain] 노말맵 로드 완료: {width}×{height} → texId={texId}");
            return texId;
        }

        /// <summary>
        /// overview_rgb3u8_elev.png (Mapbox terrain-rgb) → R32f GPU 텍스처
        /// height_m = -10000 + (R*65536 + G*256 + B) * 0.1
        /// → 실제 높이(m) 그대로 R32f 업로드
        /// </summary>
        public static uint LoadFarTerrainPNG(string filePath,
            out float minHeight, out float maxHeight)
        {
            minHeight = 0f;
            maxHeight = 0f;

            if (!File.Exists(filePath))
            {
                Console.WriteLine($"[FarTerrain] 파일 없음: {filePath}");
                return 0;
            }

            Bitmap bitmap = (Bitmap)Bitmap.FromFile(filePath);
            int width = bitmap.Width;
            int height = bitmap.Height;

            BitmapData data = bitmap.LockBits(
                new Rectangle(0, 0, width, height),
                ImageLockMode.ReadOnly,
                System.Drawing.Imaging.PixelFormat.Format32bppArgb);

            float[] heightData = new float[width * height];
            float localMin = float.MaxValue, localMax = float.MinValue;

            unsafe
            {
                byte* ptr = (byte*)data.Scan0;
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        int offset = y * data.Stride + x * 4;
                        byte b = ptr[offset + 0];
                        byte g = ptr[offset + 1];
                        byte r = ptr[offset + 2];

                        float h = -10000f + (r * 65536 + g * 256 + b) * 0.1f;

                        // Y 플립: PNG top→bottom → OpenGL bottom→top
                        int flippedY = height - 1 - y;
                        heightData[flippedY * width + x] = h;

                        if (h < localMin) localMin = h;
                        if (h > localMax) localMax = h;
                    }
                }
            }

            minHeight = localMin;
            maxHeight = localMax;

            bitmap.UnlockBits(data);
            bitmap.Dispose();

            // GPU 업로드 - 높이(m) 그대로
            uint texId = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2d, texId);
            Gl.TexImage2D(
                TextureTarget.Texture2d, 0,
                InternalFormat.R32f,
                width, height, 0,
                OpenGL.PixelFormat.Red,
                PixelType.Float,
                heightData);
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
            Gl.BindTexture(TextureTarget.Texture2d, 0);

            Console.WriteLine($"[FarTerrain] 로드 완료: {width}×{height} " +
                $"min={minHeight:F1}m max={maxHeight:F1}m texId={texId}");
            return texId;
        }
    }
}
