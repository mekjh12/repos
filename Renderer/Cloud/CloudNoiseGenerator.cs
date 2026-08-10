using OpenGL;
using Renderer;
using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using ZetaExt;

namespace Renderer
{
    /// <summary>
    /// 논문 "Real-Time Volumetric Cloudscapes" 4.3.1
    /// 
    /// [캐시 전략]
    ///   TGA 파일이 있으면 즉시 로드 (수 ms)
    ///   없으면 CPU 베이킹 후 TGA 저장 (최초 1회)
    /// 
    /// [파일]
    ///   cloud_noise_low.tga   128 x 16384 RGBA  (128³)
    ///   cloud_noise_high.tga   32 x  1024 RGBA  ( 32³)
    /// </summary>
    public class CloudNoiseGenerator : IDisposable
    {
        public const int LOW_FREQ_SIZE = 128;
        public const int HIGH_FREQ_SIZE = 32;

        public uint LowFreqTextureId { get; private set; }
        public uint HighFreqTextureId { get; private set; }

        private bool _disposed = false;

        // ============================================================
        //  PUBLIC API
        // ============================================================
        public void BakeAndUpload(string cacheDir, int seed = 42)
        {
            Console.WriteLine("\r\n-------------------[ 노이즈 텍스처 ]------------------------\r\n");
            Directory.CreateDirectory(cacheDir);

            byte[] lowData = LoadOrBakeLow(cacheDir, seed);
            byte[] highData = LoadOrBakeHigh(cacheDir, seed);

            LowFreqTextureId = UploadTexture3D(lowData, LOW_FREQ_SIZE,
                                                 PixelFormat.Rgba, InternalFormat.Rgba8);
            HighFreqTextureId = UploadTexture3D(highData, HIGH_FREQ_SIZE,
                                                 PixelFormat.Rgba, InternalFormat.Rgba8);

            Console.WriteLine($"[CloudNoise] Low={LowFreqTextureId}  High={HighFreqTextureId}");
        }

        // ============================================================
        //  LOAD OR BAKE
        // ============================================================
        private static byte[] LoadOrBakeLow(string cacheDir, int seed)
        {
            if (CloudNoiseTgaIO.IsValidLow(cacheDir))
            {
                Console.WriteLine("[CloudNoise] 저주파 TGA 캐시 로드");
                return CloudNoiseTgaIO.LoadLow(cacheDir);
            }

            Console.WriteLine("[CloudNoise] 저주파 베이킹 시작...");
            var sw = Stopwatch.StartNew();
            var data = BakeLowFreq(new PerlinWorleyNoise(seed), LOW_FREQ_SIZE);
            sw.Stop();
            Console.WriteLine($"[CloudNoise] 저주파 베이킹 완료: {sw.ElapsedMilliseconds}ms");

            CloudNoiseTgaIO.SaveLow(cacheDir, data);
            return data;
        }

        private static byte[] LoadOrBakeHigh(string cacheDir, int seed)
        {
            if (CloudNoiseTgaIO.IsValidHigh(cacheDir))
            {
                Console.WriteLine("[CloudNoise] 고주파 TGA 캐시 로드");
                return CloudNoiseTgaIO.LoadHigh(cacheDir);
            }

            Console.WriteLine("[CloudNoise] 고주파 베이킹 시작...");
            var sw = Stopwatch.StartNew();
            var data = BakeHighFreq(new PerlinWorleyNoise(seed), HIGH_FREQ_SIZE);
            sw.Stop();
            Console.WriteLine($"[CloudNoise] 고주파 베이킹 완료: {sw.ElapsedMilliseconds}ms");

            CloudNoiseTgaIO.SaveHigh(cacheDir, data);
            return data;
        }

        // ============================================================
        //  BAKE LOW-FREQUENCY  (128³ RGBA)
        // ============================================================
        private static byte[] BakeLowFreq(PerlinWorleyNoise noise, int size)
        {
            byte[] data = new byte[size * size * size * 4];

            Parallel.For(0, size, z =>
            {
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        float u = x / (float)size;
                        float v = y / (float)size;
                        float w = z / (float)size;

                        float r = noise.PerlinWorley(u * 4, v * 4, w * 4,
                                                      worleyOctaves: 3, worleyFreqScale: 2f,
                                                      worleyCellCount: 4);
                        float g = noise.WorleyFbm(u * 4, v * 4, w * 4,
                                                   octaves: 3, freqScale: 2f, cellCount: 4);
                        float b = noise.WorleyFbm(u * 8, v * 8, w * 8,
                                                   octaves: 3, freqScale: 2f, cellCount: 8);
                        float a = noise.WorleyFbm(u * 16, v * 16, w * 16,
                                                   octaves: 3, freqScale: 2f, cellCount: 16);

                        int idx = (z * size * size + y * size + x) * 4;
                        data[idx + 0] = FloatToByte(r);
                        data[idx + 1] = FloatToByte(g);
                        data[idx + 2] = FloatToByte(b);
                        data[idx + 3] = FloatToByte(a);
                    }
            });

            return data;
        }

        // ============================================================
        //  BAKE HIGH-FREQUENCY  (32³ RGBA, A=미사용)
        // ============================================================
        private static byte[] BakeHighFreq(PerlinWorleyNoise noise, int size)
        {
            byte[] data = new byte[size * size * size * 4];

            Parallel.For(0, size, z =>
            {
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        float u = x / (float)size;
                        float v = y / (float)size;
                        float w = z / (float)size;

                        float r = noise.WorleyFbm(u * 8, v * 8, w * 8,
                                                   octaves: 3, freqScale: 2f, cellCount: 8);
                        float g = noise.WorleyFbm(u * 16, v * 16, w * 16,
                                                   octaves: 3, freqScale: 2f, cellCount: 16);
                        float b = noise.WorleyFbm(u * 32, v * 32, w * 32,
                                                   octaves: 3, freqScale: 2f, cellCount: 32);

                        int idx = (z * size * size + y * size + x) * 4;
                        data[idx + 0] = FloatToByte(r);
                        data[idx + 1] = FloatToByte(g);
                        data[idx + 2] = FloatToByte(b);
                        data[idx + 3] = 255;
                    }
            });

            return data;
        }

        // ============================================================
        //  GPU UPLOAD
        // ============================================================
        private static unsafe uint UploadTexture3D(byte[] data, int size,
                                                    PixelFormat format,
                                                    InternalFormat internalFormat)
        {
            uint texId = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture3d, texId);

            Gl.TexParameter(TextureTarget.Texture3d,
                TextureParameterName.TextureWrapS, (int)TextureWrapMode.Repeat);
            Gl.TexParameter(TextureTarget.Texture3d,
                TextureParameterName.TextureWrapT, (int)TextureWrapMode.Repeat);
            Gl.TexParameter(TextureTarget.Texture3d,
                TextureParameterName.TextureWrapR, (int)TextureWrapMode.Repeat);
            Gl.TexParameter(TextureTarget.Texture3d,
                TextureParameterName.TextureMinFilter, (int)TextureMinFilter.LinearMipmapLinear);
            Gl.TexParameter(TextureTarget.Texture3d,
                TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);

            fixed (byte* ptr = data)
            {
                Gl.TexImage3D(TextureTarget.Texture3d,
                    0, internalFormat,
                    size, size, size, 0,
                    format, PixelType.UnsignedByte,
                    new IntPtr(ptr));
            }

            Gl.GenerateMipmap(TextureTarget.Texture3d);
            Gl.BindTexture(TextureTarget.Texture3d, 0);

            Console.WriteLine($"[CloudNoise] 3D Tex {texId}: {size}³  {data.Length / 1024} KB");
            return texId;
        }

        // ============================================================
        //  HELPERS
        // ============================================================
        private static byte FloatToByte(float v)
            => (byte)(MathF.Clamp(v, 0f, 1f) * 255f);

        // ============================================================
        //  IDisposable
        // ============================================================
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (LowFreqTextureId != 0) Gl.DeleteTextures(LowFreqTextureId);
            if (HighFreqTextureId != 0) Gl.DeleteTextures(HighFreqTextureId);
        }
    }
}