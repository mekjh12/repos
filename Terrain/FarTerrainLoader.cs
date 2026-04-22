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
                        // Bgra 순서
                        byte b = ptr[offset + 0];
                        byte g = ptr[offset + 1];
                        byte r = ptr[offset + 2];

                        int idx = (y * width + x) * 3;
                        // 수정 (기존 타일과 동일 — 0~1만 정규화, 언패킹은 셰이더에서)
                        normalData[idx] = r / 255.0f;
                        normalData[idx + 1] = g / 255.0f;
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
        /// far_terrain.png (R+G 16비트 인코딩) → R32f GPU 텍스처
        /// </summary>
        public static uint LoadFarTerrainPNG(string filePath)
        {
            if (!File.Exists(filePath))
            {
                Console.WriteLine($"[FarTerrain] 파일 없음: {filePath}");
                return 0;
            }

            Bitmap bitmap = (Bitmap)Bitmap.FromFile(filePath);
            int width = bitmap.Width;   // 256
            int height = bitmap.Height;  // 256

            BitmapData data = bitmap.LockBits(
                new Rectangle(0, 0, width, height),
                ImageLockMode.ReadOnly,
                System.Drawing.Imaging.PixelFormat.Format32bppArgb);

            float[] heightData = new float[width * height];

            unsafe
            {
                byte* ptr = (byte*)data.Scan0;
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        int offset = y * data.Stride + x * 4;
                        // Bgra 순서
                        byte g = ptr[offset + 1]; // G: 하위 8비트
                        byte r = ptr[offset + 2]; // R: 상위 8비트

                        ushort val16 = (ushort)((r << 8) | g);
                        heightData[y * width + x] = val16 / 65535.0f;
                    }
                }
            }

            bitmap.UnlockBits(data);
            bitmap.Dispose();

            // GPU 업로드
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

            Console.WriteLine($"[FarTerrain] 로드 완료: {width}×{height} → texId={texId}");
            return texId;
        }
    }
}
