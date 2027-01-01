using System;
using Structures;

namespace Landscape
{
    /// <summary>
    /// # 잔물결의 무늬 (RiverRipple)
    /// 물결의 기울기와 거품의 무늬를 한 텍스처에 담는다. 가장자리가 이어져 되풀이해도 줄이 보이지 않는다
    ///
    /// | 채널 | 내용 |
    /// |---|---|
    /// | R, G | 여러 방향의 물결을 겹친 기울기 (128 = 평평함) |
    /// | B | 거품의 무늬. 거품이 그물처럼 이어지고 구멍이 뚫린다. 값이 고르게 퍼져 있어 `1 - 양` 보다 큰 곳을 남기면 꼭 그만큼 덮인다 |
    /// | A | 쓰지 않는다 (255) |
    /// </summary>
    internal static class RiverRipple
    {
        public const int SIZE = 256;                // 한 변 (픽셀)
        public const int BYTES_PER_PIXEL = 4;       // 픽셀 하나의 바이트 수
        private const int WAVE_COUNT = 48;          // 겹치는 물결의 수
        private const int MIN_FREQUENCY = 3;        // 가장 긴 물결 (한 변에 들어가는 수)
        private const int MAX_FREQUENCY = 22;       // 가장 짧은 물결 (한 변에 들어가는 수)
        private static readonly int[] HOLES = { 7, 15, 31 };                    // 거품에 뚫리는 구멍의 수 (한 변에). 큰 것부터
        private static readonly float[] HOLE_WEIGHTS = { 0.50f, 0.32f, 0.18f }; // 구멍의 크기마다의 몫

        /// <summary>픽셀마다 네 바이트: X 와 Y 쪽의 기울기, 거품의 무늬, 255</summary>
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

            byte[] foam = MakeFoam();
            byte[] pixels = new byte[SIZE * SIZE * BYTES_PER_PIXEL];
            for (int i = 0; i < slopeX.Length; i++)
            {
                pixels[i * BYTES_PER_PIXEL] = (byte)(127.5f + slopeX[i] / peak * 127.0f);
                pixels[i * BYTES_PER_PIXEL + 1] = (byte)(127.5f + slopeY[i] / peak * 127.0f);
                pixels[i * BYTES_PER_PIXEL + 2] = foam[i];
                pixels[i * BYTES_PER_PIXEL + 3] = 255;
            }
            return pixels;
        }

        /// <summary>거품의 무늬. 흩뿌린 점에서 먼 곳일수록 크다. 점의 둘레가 구멍이 되고 점과 점 사이가 그물이 된다</summary>
        private static byte[] MakeFoam()
        {
            float[] values = new float[SIZE * SIZE];
            for (int layer = 0; layer < HOLES.Length; layer++) AddHoles(values, HOLES[layer], HOLE_WEIGHTS[layer], 40 + layer);

            // 값의 순서를 값으로 쓴다. 0 ~ 255 가 같은 수만큼 나온다
            int[] order = new int[values.Length];
            for (int i = 0; i < order.Length; i++) order[i] = i;
            Array.Sort(values, order);
            byte[] foam = new byte[values.Length];
            for (int i = 0; i < order.Length; i++) foam[order[i]] = (byte)(i * 256L / order.Length);
            return foam;
        }

        /// <summary>한 변을 count 로 나눈 칸마다 점 하나를 뿌리고, 가장 가까운 점까지의 거리를 더한다.</summary>
        private static void AddHoles(float[] values, int count, float weight, int seed)
        {
            Random random = new Random(seed);
            float[] pointX = new float[count * count], pointY = new float[count * count];
            for (int i = 0; i < pointX.Length; i++)
            {
                pointX[i] = (float)random.NextDouble();
                pointY[i] = (float)random.NextDouble();
            }
            for (int y = 0; y < SIZE; y++)
            {
                for (int x = 0; x < SIZE; x++)
                {
                    float px = (x + 0.5f) * count / SIZE, py = (y + 0.5f) * count / SIZE, nearest = float.MaxValue;
                    int cellX = (int)px, cellY = (int)py;
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int cell = (cellY + dy + count) % count * count + (cellX + dx + count) % count;      // 가장자리 너머는 반대쪽 칸이다
                            float gapX = cellX + dx + pointX[cell] - px, gapY = cellY + dy + pointY[cell] - py;
                            nearest = Math.Min(nearest, gapX * gapX + gapY * gapY);
                        }
                    }
                    values[y * SIZE + x] += (float)Math.Sqrt(nearest) * weight;
                }
            }
        }
    }
}
