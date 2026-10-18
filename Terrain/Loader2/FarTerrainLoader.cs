using OpenGL;
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

namespace Terrain
{
    public class FarTerrainLoader
    {
        /// <summary>
        /// 4096×4096 RGBA8 RAW 파일 → GPU RGBA8 텍스처 (SDF 피처맵)
        ///
        /// 채널 구성:
        ///   R = waterway 중심선거리  인코딩: byte = clamp(d / SDF_RANGE, 0,1) * 255
        ///   G = motorway 중심선거리  인코딩: 동일
        ///   B = primary  중심선거리  인코딩: 동일
        ///   A = water    부호거리    인코딩: byte = clamp(0.5 + d/(2*SDF_RANGE), 0,1) * 255
        ///                            128=경계, 0=SDF_RANGE 안쪽, 255=SDF_RANGE 바깥
        ///
        /// 필터: LINEAR (SDF는 보간이 핵심, Nearest 사용 금지)
        /// sRGB: 사용 안 함 (거리값을 감마 변환하면 왜곡됨)
        /// </summary>
        public static uint LoadSdfMapRAW(string filePath)
        {
            const int WIDTH = 4096;
            const int HEIGHT = 4096;
            const int CHANNELS = 4;
            const int EXPECTED = WIDTH * HEIGHT * CHANNELS;

            if (!File.Exists(filePath))
            {
                Console.WriteLine($"[FarTerrain] SDF 파일 없음: {filePath}");
                return 0;
            }

            byte[] data = File.ReadAllBytes(filePath);
            if (data.Length != EXPECTED)
            {
                Console.WriteLine($"[FarTerrain] SDF 크기 불일치: {data.Length} bytes (예상 {EXPECTED})");
                return 0;
            }

            // 데이터 샘플 출력 (로드 직후)
            int nonZero = 0;
            for (int i = 0; i < data.Length; i++)
                if (data[i] != 255) nonZero++;
            Console.WriteLine($"[SDF] 255가 아닌 바이트 수: {nonZero} / {data.Length}");

            // 중앙 픽셀 RGBA 확인
            int cx = (WIDTH / 2) * CHANNELS + (HEIGHT / 2) * WIDTH * CHANNELS;
            Console.WriteLine($"[SDF] 중앙픽셀 RGBA: {data[cx]} {data[cx + 1]} {data[cx + 2]} {data[cx + 3]}");

            uint texId = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2d, texId);

            Gl.TexImage2D(
                TextureTarget.Texture2d, 0,
                InternalFormat.Rgba8,           // 비-sRGB RGBA8
                WIDTH, HEIGHT, 0,
                OpenGL.PixelFormat.Rgba,
                PixelType.UnsignedByte,
                data);

            // SDF 는 반드시 LINEAR — Nearest 이면 경계 계단이 다시 생김
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureMinFilter, (int)TextureMinFilter.LinearMipmapLinear);
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);

            // 밉맵: 원거리에서 거리값이 평균되며 가는 선이 서서히 흐려짐 (자연스러운 LOD)
            Gl.GenerateMipmap(TextureTarget.Texture2d);

            Gl.BindTexture(TextureTarget.Texture2d, 0);

            Console.WriteLine($"[FarTerrain] SDF맵 로드 완료: {WIDTH}×{HEIGHT} RGBA8 → texId={texId}");
            return texId;
        }

        /// <summary>
        /// 기존 R8 비트마스크 피처맵 로더 (하위 호환용)
        /// SDF로 전환 후에는 LoadSdfMapRAW 를 사용할 것
        /// </summary>
        public static uint LoadFeatureMapRAW(string filePath)
        {
            const int WIDTH = 4096;
            const int HEIGHT = 4096;
            const int EXPECTED = WIDTH * HEIGHT;

            if (!File.Exists(filePath))
            {
                Console.WriteLine($"[FarTerrain] 피처맵 파일 없음: {filePath}");
                return 0;
            }

            byte[] data = File.ReadAllBytes(filePath);
            if (data.Length != EXPECTED)
            {
                Console.WriteLine($"[FarTerrain] 피처맵 크기 불일치: {data.Length} bytes (예상 {EXPECTED})");
                return 0;
            }

            uint texId = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2d, texId);

            Gl.TexImage2D(
                TextureTarget.Texture2d, 0,
                InternalFormat.R8,
                WIDTH, HEIGHT, 0,
                OpenGL.PixelFormat.Red,
                PixelType.UnsignedByte,
                data);

            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Nearest);
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Nearest);
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);

            Gl.BindTexture(TextureTarget.Texture2d, 0);

            Console.WriteLine($"[FarTerrain] 피처맵 로드 완료: {WIDTH}×{HEIGHT} R8 → texId={texId}");
            return texId;
        }

        /// <summary>
        /// 원거리 노말맵 PNG 로더
        /// </summary>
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

            BitmapData bmpData = bitmap.LockBits(
                new Rectangle(0, 0, width, height),
                ImageLockMode.ReadOnly,
                System.Drawing.Imaging.PixelFormat.Format32bppArgb);

            float[] normalData = new float[width * height * 3];

            unsafe
            {
                byte* ptr = (byte*)bmpData.Scan0;
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        int offset = y * bmpData.Stride + x * 4;
                        byte b = ptr[offset + 0];
                        byte g = ptr[offset + 1];
                        byte r = ptr[offset + 2];

                        int flippedY = height - 1 - y;
                        int idx = (flippedY * width + x) * 3;

                        normalData[idx] = r / 255.0f;
                        normalData[idx + 1] = 1.0f - (g / 255.0f);
                        normalData[idx + 2] = b / 255.0f;
                    }
                }
            }

            bitmap.UnlockBits(bmpData);
            bitmap.Dispose();

            uint texId = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2d, texId);
            Gl.TexImage2D(TextureTarget.Texture2d, 0,
                InternalFormat.Rgb16f,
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

            Console.WriteLine($"[FarTerrain] 노말맵 로드 완료: {width}×{height} Rgb16f → texId={texId}");
            return texId;
        }

        /// <summary>
        /// 원거리 높이맵 PNG (Mapbox terrain-rgb) → R32f GPU 텍스처
        /// height_m = -10000 + (R*65536 + G*256 + B) * 0.1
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

            BitmapData bmpData = bitmap.LockBits(
                new Rectangle(0, 0, width, height),
                ImageLockMode.ReadOnly,
                System.Drawing.Imaging.PixelFormat.Format32bppArgb);

            float[] heightData = new float[width * height];
            float localMin = float.MaxValue, localMax = float.MinValue;

            unsafe
            {
                byte* ptr = (byte*)bmpData.Scan0;
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        int offset = y * bmpData.Stride + x * 4;
                        byte b = ptr[offset + 0];
                        byte g = ptr[offset + 1];
                        byte r = ptr[offset + 2];

                        float h = -10000f + (r * 65536 + g * 256 + b) * 0.1f;

                        int flippedY = height - 1 - y;
                        heightData[flippedY * width + x] = h;

                        if (h < localMin) localMin = h;
                        if (h > localMax) localMax = h;
                    }
                }
            }

            minHeight = localMin;
            maxHeight = localMax;

            bitmap.UnlockBits(bmpData);
            bitmap.Dispose();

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

            Console.WriteLine($"[FarTerrain] 높이맵 로드 완료: {width}×{height} " +
                $"min={minHeight:F1}m max={maxHeight:F1}m → texId={texId}");
            return texId;
        }
    }
}