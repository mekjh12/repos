using System;
using Structures;

namespace Landscape
{
    /// <summary>
    /// # 안개의 무늬 (FogNoise)
    /// 크기가 다른 얼룩을 겹친 무늬 둘. 가장자리가 이어져 되풀이해도 줄이 보이지 않는다
    /// </summary>
    internal static class FogNoise
    {
        public const int SIZE = 256;                // 한 변 (픽셀). inc_fog.glsl 의 FOG_TEXELS 와 같아야 한다
        public const int CHANNELS = 2;              // 픽셀 하나의 값의 수
        private const int CELLS = 4;                // 가장 큰 얼룩의 수 (한 변에)
        private const int OCTAVES = 5;              // 겹치는 얼룩의 수
        private const float FALLOFF = 0.62f;        // 얼룩이 절반으로 작아질 때마다 줄어드는 몫

        /// <summary>픽셀마다 무늬 둘 (0 ~ 65535, 가장 옅은 곳이 0)</summary>
        public static ushort[] Make()
        {
            ushort[] pixels = new ushort[SIZE * SIZE * CHANNELS];
            for (int channel = 0; channel < CHANNELS; channel++)
            {
                float[] sum = MakeField(new Random(23 + channel));
                float min = float.MaxValue, max = float.MinValue;
                for (int i = 0; i < sum.Length; i++)
                {
                    min = Math.Min(min, sum[i]);
                    max = Math.Max(max, sum[i]);
                }
                for (int i = 0; i < sum.Length; i++) pixels[i * CHANNELS + channel] = (ushort)((sum[i] - min) / (max - min) * 65535.0f);
            }
            return pixels;
        }

        private static float[] MakeField(Random random)
        {
            float[] sum = new float[SIZE * SIZE];
            float weight = 1.0f;
            for (int octave = 0; octave < OCTAVES; octave++)
            {
                int cells = CELLS << octave;
                float[] lattice = new float[cells * cells];
                for (int i = 0; i < lattice.Length; i++) lattice[i] = (float)random.NextDouble();

                for (int y = 0; y < SIZE; y++)
                    for (int x = 0; x < SIZE; x++)
                        sum[y * SIZE + x] += weight * Sample(lattice, cells, x * cells / (float)SIZE, y * cells / (float)SIZE);
                weight *= FALLOFF;
            }
            return sum;
        }

        /// <summary>격자의 값을 부드럽게 섞는다. 가장자리에서는 반대쪽 값으로 이어진다.</summary>
        private static float Sample(float[] lattice, int cells, float x, float y)
        {
            int x0 = (int)x, y0 = (int)y;
            float u = x - x0, v = y - y0;
            u = u * u * (3.0f - 2.0f * u);
            v = v * v * (3.0f - 2.0f * v);

            int x1 = (x0 + 1) % cells, y1 = (y0 + 1) % cells;
            float low = lattice[y0 * cells + x0] * (1.0f - u) + lattice[y0 * cells + x1] * u;
            float high = lattice[y1 * cells + x0] * (1.0f - u) + lattice[y1 * cells + x1] * u;
            return low * (1.0f - v) + high * v;
        }
    }
}
