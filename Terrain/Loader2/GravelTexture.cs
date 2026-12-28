using Common.Abstractions;
using OpenGL;
using System;

namespace Terrain.Loader2
{
    /// <summary>
    /// # 자갈의 무늬 (GravelTexture)
    /// 물가의 자갈밭을 코드로 만든다. 둥근 돌을 큰 것부터 겹쳐 쌓는다. 가장자리가 이어져 되풀이해도 줄이 보이지 않는다
    ///
    /// | 채널 | 내용 |
    /// |---|---|
    /// | R, G | 겉면의 기울기 x `SLOPE_RANGE` 의 역수 (128 = 평평함). 법선에 그대로 더한다 |
    /// | B | 밝기 (128 = 평균). 돌마다 다르고, 돌 사이는 어둡다. 평균이 1 이라 멀어지면 고른 색이 된다 |
    /// | A | 높이 (0 = 돌 사이, 255 = 가장 높은 돌). 자갈밭의 가장자리에서 큰 돌만 모래 위로 나오게 한다 |
    ///
    /// > 크기와 색은 `inc_shore.glsl` 이 정한다
    /// </summary>
    public static class GravelTexture
    {
        public const int SIZE = 512;                        // 한 변 (픽셀)
        public const int BYTES_PER_PIXEL = 4;               // 픽셀 하나의 바이트 수
        private const float SLOPE_RANGE = 1.5f;             // 바이트 하나에 담는 가장 가파른 기울기. inc_shore.glsl 의 GRAVEL_SLOPE 와 같게
        private const float GAP_TONE = 0.42f;               // 돌 사이의 밝기 (돌의 평균 = 1)

        private static readonly int[] COUNTS = { 210, 900, 3200 };              // 돌의 수. 큰 것부터
        private static readonly float[] SMALLEST = { 14.0f, 7.0f, 3.5f };       // 가장 작은 반지름 (픽셀)
        private static readonly float[] LARGEST = { 25.0f, 14.0f, 7.0f };       // 가장 큰 반지름 (픽셀)

        /// <summary>텍스처를 만들어 올린다 (GL 컨텍스트 필요)</summary>
        public static Texture Create()
        {
            uint handle = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2d, handle);
            Gl.TexImage2D(TextureTarget.Texture2d, 0, InternalFormat.Rgba8, SIZE, SIZE, 0, PixelFormat.Rgba, PixelType.UnsignedByte, Make());
            Gl.GenerateMipmap(TextureTarget.Texture2d);
            Gl.TexParameteri(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter, TextureMinFilter.LinearMipmapLinear);
            Gl.TexParameteri(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter, TextureMagFilter.Linear);
            Gl.TexParameteri(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, Gl.REPEAT);
            Gl.TexParameteri(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, Gl.REPEAT);
            Gl.BindTexture(TextureTarget.Texture2d, 0);
            return new Texture(handle, SIZE, SIZE);
        }

        /// <summary>픽셀마다 네 바이트: X 와 Y 쪽의 기울기, 밝기, 높이</summary>
        public static byte[] Make()
        {
            float[] heights = new float[SIZE * SIZE], tones = new float[SIZE * SIZE];
            for (int i = 0; i < tones.Length; i++) tones[i] = GAP_TONE;

            Random random = new Random(23);
            for (int layer = 0; layer < COUNTS.Length; layer++)
                for (int i = 0; i < COUNTS[layer]; i++) AddStone(heights, tones, random, SMALLEST[layer], LARGEST[layer]);

            float highest = 0.0f;
            double sum = 0.0;
            for (int i = 0; i < heights.Length; i++)
            {
                highest = Math.Max(highest, heights[i]);
                sum += tones[i];
            }

            float even = (float)(tones.Length / sum);       // 밝기의 평균을 1 로 맞춘다
            byte[] pixels = new byte[SIZE * SIZE * BYTES_PER_PIXEL];
            for (int y = 0; y < SIZE; y++)
            {
                for (int x = 0; x < SIZE; x++)
                {
                    int i = y * SIZE + x;
                    float slopeX = (heights[y * SIZE + (x + 1) % SIZE] - heights[y * SIZE + (x + SIZE - 1) % SIZE]) * 0.5f;
                    float slopeY = (heights[(y + 1) % SIZE * SIZE + x] - heights[(y + SIZE - 1) % SIZE * SIZE + x]) * 0.5f;
                    pixels[i * BYTES_PER_PIXEL] = ToByte(0.5f - slopeX / SLOPE_RANGE * 0.5f);
                    pixels[i * BYTES_PER_PIXEL + 1] = ToByte(0.5f - slopeY / SLOPE_RANGE * 0.5f);
                    pixels[i * BYTES_PER_PIXEL + 2] = ToByte(tones[i] * even * 0.5f);
                    pixels[i * BYTES_PER_PIXEL + 3] = ToByte(heights[i] / highest);
                }
            }
            return pixels;
        }

        /// <summary>둥근 돌 하나를 놓는다. 이미 더 높은 것이 있는 자리는 그 밑에 깔린다.</summary>
        private static void AddStone(float[] heights, float[] tones, Random random, float smallest, float largest)
        {
            float centerX = (float)random.NextDouble() * SIZE, centerY = (float)random.NextDouble() * SIZE;
            float radius = smallest + (largest - smallest) * (float)Math.Pow(random.NextDouble(), 1.6);
            float narrow = radius * (0.62f + 0.33f * (float)random.NextDouble());       // 짧은 쪽의 반지름
            float rise = narrow * (0.42f + 0.30f * (float)random.NextDouble());         // 돌의 두께
            float tone = 0.72f + 0.56f * (float)random.NextDouble();
            if (random.Next(14) == 0) tone = 1.38f;         // 흰 차돌
            double yaw = random.NextDouble() * Math.PI;
            float c = (float)Math.Cos(yaw), s = (float)Math.Sin(yaw), round = 2.0f + 0.8f * (float)random.NextDouble();     // 클수록 모가 진다

            int reach = (int)radius + 1;
            for (int dy = -reach; dy <= reach; dy++)
            {
                for (int dx = -reach; dx <= reach; dx++)
                {
                    float px = (int)centerX + dx + 0.5f - centerX, py = (int)centerY + dy + 0.5f - centerY;
                    double u = Math.Abs(c * px + s * py) / radius, v = Math.Abs(c * py - s * px) / narrow;
                    double away = Math.Pow(u, round) + Math.Pow(v, round);
                    if (away >= 1.0) continue;

                    float dome = (float)Math.Sqrt(1.0 - away);
                    float height = rise * (0.25f + 0.75f * dome);
                    int i = Wrap((int)centerY + dy) * SIZE + Wrap((int)centerX + dx);
                    if (height <= heights[i]) continue;
                    heights[i] = height;
                    tones[i] = tone * (0.62f + 0.38f * Math.Min(1.0f, dome * 1.6f));    // 땅에 닿는 둘레는 어둡다
                }
            }
        }

        private static int Wrap(int i) => (i % SIZE + SIZE) % SIZE;

        private static byte ToByte(float value) => (byte)(Math.Max(0.0f, Math.Min(1.0f, value)) * 255.0f + 0.5f);
    }
}
