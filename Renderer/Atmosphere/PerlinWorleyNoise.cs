using System;
using ZetaExt;

namespace Renderer
{
    /// <summary>
    /// 논문 "Real-Time Volumetric Cloudscapes" (Andrew Schneider) 기반
    /// 
    /// [참조 TGA 분석 기반 목표값]
    ///   Low R (Perlin-Worley): mean=0.50, 0.3~0.7 정규분포형
    ///   Low G/B/A (Worley FBM): mean=0.69, 0.5~0.9 집중
    ///   High R/G/B (Worley FBM): mean=0.69 동일
    /// </summary>
    public class PerlinWorleyNoise
    {
        private readonly int[] _perm;
        private readonly Random _rng;

        public PerlinWorleyNoise(int seed = 42)
        {
            _rng = new Random(seed);
            _perm = BuildPermutationTable(_rng);
        }

        // ============================================================
        //  PUBLIC API
        // ============================================================

        /// <summary>
        /// Perlin-Worley 합성 노이즈 (논문 4.3.1)
        /// 목표: mean≈0.50, 0.3~0.7 분포
        /// 결과: [0, 1]
        /// </summary>
        public float PerlinWorley(float x, float y, float z,
                                   int worleyOctaves = 3,
                                   float worleyFreqScale = 2.0f,
                                   float worleyCellCount = 4)
        {
            float perlin = Perlin(x, y, z) * 0.5f + 0.5f;   // [-1,1] → [0,1]
            float worleyFbm = WorleyFbm(x, y, z,
                                         worleyOctaves,
                                         worleyFreqScale,
                                         worleyCellCount);

            // 논문: Remap(Perlin, WorleyFBM, 1, 0, 1)
            // Saturate 필수 — 범위 밖 값이 극단적 흑백 만듦
            return Saturate(Remap(perlin, worleyFbm, 1.0f, 0.0f, 1.0f));
        }

        /// <summary>
        /// Worley FBM
        /// 참조 TGA 역산 결과: 반전(1-worley) 없이 worley 직접 사용, norm=0.8
        /// 목표: mean≈0.69, 0.5~0.9 분포
        /// 결과: [0, 1]
        /// </summary>
        public float WorleyFbm(float x, float y, float z,
                                int octaves = 3,
                                float freqScale = 2.0f,
                                float cellCount = 4)
        {
            float value = 0.0f;
            float amplitude = 0.625f;   // 논문 가중치: 0.625, 0.25, 0.125
            float freq = cellCount;

            for (int i = 0; i < octaves; i++)
            {
                // 참조 TGA 역산: 반전 없이 worley 직접 합산
                // (1-worley 반전 시 mean≈0.3으로 너무 어두움)
                float w = Worley(x * freq, y * freq, z * freq);
                value += w * amplitude;
                freq *= freqScale;
                amplitude *= 0.5f;
            }

            return Saturate(value);
        }

        /// <summary>
        /// 단일 Worley (Cellular) 노이즈
        /// 결과: [0, 1] — 0=특징점 중심, 1=셀 경계
        /// </summary>
        public float Worley(float x, float y, float z)
        {
            int ix = (int)MathF.Floor(x);
            int iy = (int)MathF.Floor(y);
            int iz = (int)MathF.Floor(z);

            float minDist = float.MaxValue;

            for (int dz = -1; dz <= 1; dz++)
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int cx = ix + dx;
                        int cy = iy + dy;
                        int cz = iz + dz;

                        float fx = cx + FeatureRng(cx, cy, cz, 0);
                        float fy = cy + FeatureRng(cx, cy, cz, 1);
                        float fz = cz + FeatureRng(cx, cy, cz, 2);

                        float ddx = x - fx;
                        float ddy = y - fy;
                        float ddz = z - fz;
                        float dist = MathF.Sqrt(ddx * ddx + ddy * ddy + ddz * ddz);

                        if (dist < minDist) minDist = dist;
                    }

            // 참조 TGA 역산 기반 norm=0.8
            // freq=4 스케일 raw 거리 p95=0.75, norm=0.8이면 mean≈0.69 달성
            return Saturate(minDist / 0.8f);
        }

        /// <summary>
        /// 표준 Gradient Perlin 노이즈 (Ken Perlin, 2002)
        /// 결과: [-1, 1]
        /// </summary>
        public float Perlin(float x, float y, float z)
        {
            int X = (int)MathF.Floor(x) & 255;
            int Y = (int)MathF.Floor(y) & 255;
            int Z = (int)MathF.Floor(z) & 255;

            x -= MathF.Floor(x);
            y -= MathF.Floor(y);
            z -= MathF.Floor(z);

            float u = Fade(x);
            float v = Fade(y);
            float w = Fade(z);

            int A = _perm[X] + Y;
            int AA = _perm[A] + Z;
            int AB = _perm[A + 1] + Z;
            int B = _perm[X + 1] + Y;
            int BA = _perm[B] + Z;
            int BB = _perm[B + 1] + Z;

            return Lerp(w,
                Lerp(v,
                    Lerp(u, Grad(_perm[AA], x, y, z),
                             Grad(_perm[BA], x - 1, y, z)),
                    Lerp(u, Grad(_perm[AB], x, y - 1, z),
                             Grad(_perm[BB], x - 1, y - 1, z))),
                Lerp(v,
                    Lerp(u, Grad(_perm[AA + 1], x, y, z - 1),
                             Grad(_perm[BA + 1], x - 1, y, z - 1)),
                    Lerp(u, Grad(_perm[AB + 1], x, y - 1, z - 1),
                             Grad(_perm[BB + 1], x - 1, y - 1, z - 1))));
        }

        // ============================================================
        //  PRIVATE HELPERS
        // ============================================================

        private static float Remap(float value,
                                    float oldMin, float oldMax,
                                    float newMin, float newMax)
        {
            float t = (value - oldMin) / (oldMax - oldMin + 1e-6f);
            return newMin + t * (newMax - newMin);
        }

        private static float Saturate(float v) => MathF.Clamp(v, 0.0f, 1.0f);
        private static float Fade(float t) => t * t * t * (t * (t * 6 - 15) + 10);
        private static float Lerp(float t, float a, float b) => a + t * (b - a);

        private static float Grad(int hash, float x, float y, float z)
        {
            int h = hash & 15;
            float u = h < 8 ? x : y;
            float v = h < 4 ? y : (h == 12 || h == 14 ? x : z);
            return ((h & 1) == 0 ? u : -u) + ((h & 2) == 0 ? v : -v);
        }

        private static float FeatureRng(int cx, int cy, int cz, int axis)
        {
            uint h = WangHash((uint)(cx * 1619 + cy * 31337 + cz * 6971 + axis * 1013));
            return (h & 0xFFFF) / 65535.0f;
        }

        private static uint WangHash(uint seed)
        {
            seed = (seed ^ 61u) ^ (seed >> 16);
            seed *= 9u;
            seed ^= seed >> 4;
            seed *= 0x27d4eb2du;
            seed ^= seed >> 15;
            return seed;
        }

        private static int[] BuildPermutationTable(Random rng)
        {
            int[] p = new int[256];
            for (int i = 0; i < 256; i++) p[i] = i;

            for (int i = 255; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                (p[i], p[j]) = (p[j], p[i]);
            }

            int[] perm = new int[512];
            for (int i = 0; i < 512; i++) perm[i] = p[i & 255];
            return perm;
        }
    }
}