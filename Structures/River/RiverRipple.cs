using System;

namespace Structures
{
    /// <summary>
    /// # 잔물결의 무늬 (RiverRipple)
    /// 여러 방향의 물결을 겹쳐 만든 기울기 그림이다. 가장자리가 이어져 되풀이해도 줄이 보이지 않는다
    /// </summary>
    internal static class RiverRipple
    {
        public const int SIZE = 256;                // 한 변 (픽셀)
        private const int WAVE_COUNT = 48;          // 겹치는 물결의 수
        private const int MIN_FREQUENCY = 3;        // 가장 긴 물결 (한 변에 들어가는 수)
        private const int MAX_FREQUENCY = 22;       // 가장 짧은 물결 (한 변에 들어가는 수)

        /// <summary>픽셀마다 두 바이트: X 와 Y 쪽의 기울기 (128 = 평평함)</summary>
        public static byte[] Make()
        {
            float[] slopeX = new float[SIZE * SIZE], slopeY = new float[SIZE * SIZE];
            Random random = new Random(11);
            for (int wave = 0; wave < WAVE_COUNT; wave++)
            {
                // 한 변에 정수 번 들어가는 물결만 써야 가장자리가 이어진다
                double angle = random.NextDouble() * Math.PI * 2.0;
                double frequency = MIN_FREQUENCY * Math.Pow(MAX_FREQUENCY / (double)MIN_FREQUENCY, random.NextDouble());
                int kx = (int)Math.Round(Math.Cos(angle) * frequency), ky = (int)Math.Round(Math.Sin(angle) * frequency);
                double length = Math.Sqrt(kx * kx + ky * ky), phase = random.NextDouble() * Math.PI * 2.0;
                if (length < 1.0) continue;

                float weight = (float)Math.Pow(length, -0.55);
                for (int y = 0; y < SIZE; y++)
                {
                    for (int x = 0; x < SIZE; x++)
                    {
                        float slope = (float)Math.Cos((kx * x + ky * y) * Math.PI * 2.0 / SIZE + phase) * weight;
                        slopeX[y * SIZE + x] += slope * (float)(kx / length);
                        slopeY[y * SIZE + x] += slope * (float)(ky / length);
                    }
                }
            }

            float peak = 0.0f;
            for (int i = 0; i < slopeX.Length; i++) peak = Math.Max(peak, Math.Max(Math.Abs(slopeX[i]), Math.Abs(slopeY[i])));

            byte[] pixels = new byte[SIZE * SIZE * 2];
            for (int i = 0; i < slopeX.Length; i++)
            {
                pixels[i * 2] = (byte)(127.5f + slopeX[i] / peak * 127.0f);
                pixels[i * 2 + 1] = (byte)(127.5f + slopeY[i] / peak * 127.0f);
            }
            return pixels;
        }
    }
}
