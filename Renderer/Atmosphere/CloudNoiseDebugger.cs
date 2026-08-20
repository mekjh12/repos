using System;

namespace Renderer
{
    /// <summary>
    /// 구름 노이즈 디버그 유틸.
    /// TGA 파일은 cacheDir에 저장되므로 Photoshop / IrfanView / XnView 등으로 바로 확인 가능.
    /// 
    /// [TGA 구조]
    ///   cloud_noise_low.tga   : 128 x 16384 RGBA  (Z 슬라이스를 세로로 쌓음)
    ///   cloud_noise_high.tga  :  32 x  1024 RGBA
    /// 
    /// [채널]
    ///   Low  R = Perlin-Worley  G = Worley f0  B = Worley f1  A = Worley f2
    ///   High R = Worley f0      G = Worley f1  B = Worley f2  A = unused
    /// </summary>
    public static class CloudNoiseDebugger
    {
        /// <summary>
        /// 노이즈 통계를 콘솔에 출력 (캐시 로드/베이킹 후 호출).
        /// </summary>
        public static void PrintStats(byte[] lowData, byte[] highData)
        {
            Console.WriteLine("\r\n-------------------[ 노이즈 통계 ]------------------------");

            int lowSize = CloudNoiseGenerator.LOW_FREQ_SIZE;
            int highSize = CloudNoiseGenerator.HIGH_FREQ_SIZE;

            PrintChannelStats("Low  R (Perlin-Worley)", lowData, lowSize, channel: 0);
            PrintChannelStats("Low  G (Worley f0)    ", lowData, lowSize, channel: 1);
            PrintChannelStats("Low  B (Worley f1)    ", lowData, lowSize, channel: 2);
            PrintChannelStats("Low  A (Worley f2)    ", lowData, lowSize, channel: 3);
            PrintChannelStats("High R (Worley f0)    ", highData, highSize, channel: 0);
            PrintChannelStats("High G (Worley f1)    ", highData, highSize, channel: 1);
            PrintChannelStats("High B (Worley f2)    ", highData, highSize, channel: 2);

            Console.WriteLine("-----------------------------------------------------------\r\n");
        }

        private static void PrintChannelStats(string label, byte[] data, int size, int channel)
        {
            int total = size * size * size;
            long sum = 0;
            int min = 255;
            int max = 0;

            for (int i = 0; i < total; i++)
            {
                byte v = data[i * 4 + channel];
                sum += v;
                if (v < min) min = v;
                if (v > max) max = v;
            }

            float mean = sum / (float)total / 255f;
            Console.WriteLine($"  {label}: min={min,3}  max={max,3}  mean={mean:F3}");
        }
    }
}