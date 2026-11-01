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
        /// 8192×8192 RGBA8 RAW 파일 → GPU RGBA8 텍스처 (SDF 피처맵)
        ///
        /// 채널 구성 (셰이더 기준):
        ///   R = waterway  부호 거리 (signed)   인코딩: byte = clamp(0.5 + d/(2*SDF_RANGE), 0,1)*255
        ///                                        128=경계, 0=SDF_RANGE 안쪽, 255=바깥
        ///   G = motorway  중심선 거리 (unsigned) 인코딩: byte = clamp(d/SDF_RANGE, 0,1)*255
        ///   B = primary   중심선 거리 (unsigned) 인코딩: 동일
        ///   A = lowroad   중심선 거리 (unsigned) 인코딩: 동일
        ///
        /// 필터: LINEAR_MIPMAP_LINEAR + 이방성 (SDF는 보간이 핵심, Nearest 사용 금지)
        /// sRGB: 사용 안 함 (거리값을 감마 변환하면 왜곡됨)
        /// </summary>
        public static uint LoadSdfMapRAW(string filePath)
        {
            const int WIDTH = 8192;
            const int HEIGHT = 8192;
            const int CHANNELS = 4;
            const int EXPECTED = WIDTH * HEIGHT * CHANNELS; // 268,435,456 (256 MB)

            byte[] data = File.ReadAllBytes(filePath);
            if (data.Length != EXPECTED)
            {
                Console.WriteLine($"[SDF] 크기 불일치: {data.Length} (예상 {EXPECTED})");
                return 0;
            }

            // ── 채널별 진단 ──────────────────────────────
            int[] chHit = new int[4];
            int[] chZero = new int[4];
            for (int i = 0; i < WIDTH * HEIGHT; i++)
                for (int ch = 0; ch < 4; ch++)
                {
                    byte v = data[i * 4 + ch];
                    if (v < 255) chHit[ch]++;
                    if (v == 0) chZero[ch]++;
                }
            string[] chName = { "R(waterway-signed)", "G(motorway)", "B(primary)", "A(lowroad)" };
            for (int ch = 0; ch < 4; ch++)
                Console.WriteLine($"[SDF] {chName[ch]}: 검출={chHit[ch]:N0}  완전0={chZero[ch]:N0}");

            // ── 중앙픽셀 진단 ─────────────────────────────
            int cx = ((HEIGHT / 2) * WIDTH + (WIDTH / 2)) * CHANNELS;
            Console.WriteLine($"[SDF] 중앙픽셀 RGBA: {data[cx]} {data[cx + 1]} {data[cx + 2]} {data[cx + 3]}");

            // ── GPU 업로드 ────────────────────────────────
            uint texId = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2d, texId);
            Gl.TexImage2D(
                TextureTarget.Texture2d, 0,
                InternalFormat.Rgba8,
                WIDTH, HEIGHT, 0,
                OpenGL.PixelFormat.Rgba,
                PixelType.UnsignedByte,
                data);

            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureMinFilter, (int)TextureMinFilter.LinearMipmapLinear);
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);

            Gl.GenerateMipmap(TextureTarget.Texture2d);

            // ── 이방성 필터링 ─────────────────────────────
            // GenerateMipmap 이후에 설정해야 안전하다.
            // GL_TEXTURE_MAX_ANISOTROPY     = 0x84FE
            // GL_MAX_TEXTURE_MAX_ANISOTROPY = 0x84FF
            try
            {
                const int GL_TEXTURE_MAX_ANISOTROPY = 0x84FE;
                const int GL_MAX_TEXTURE_MAX_ANISOTROPY = 0x84FF;

                float[] anisoArr = new float[1];
                Gl.Get((GetPName)GL_MAX_TEXTURE_MAX_ANISOTROPY, anisoArr);
                float aniso = Math.Min(anisoArr[0], 16.0f);
                if (aniso >= 2.0f)
                {
                    Gl.TexParameter(TextureTarget.Texture2d,
                        (TextureParameterName)GL_TEXTURE_MAX_ANISOTROPY, aniso);
                    Console.WriteLine($"[SDF] 이방성 필터링: {aniso}x");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SDF] 이방성 필터링 설정 실패 (무시): {ex.Message}");
            }
            Gl.BindTexture(TextureTarget.Texture2d, 0);

            data = null;  // 256 MB 즉시 해제

            Console.WriteLine($"[SDF] 로드 완료: {WIDTH}×{HEIGHT} RGBA8 → texId={texId}");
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
        public static uint LoadFarTerrainHeightPNG(string filePath,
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