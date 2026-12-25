using System;
using System.Threading.Tasks;

namespace BillBoard
{
    /// <summary>
    /// # 임포스터 블록 압축 (ImpostorBlockCompressor)
    /// RGBA 픽셀에서 밉맵을 만들고 GPU 가 바로 읽는 4×4 블록으로 압축한다. CPU 만 쓴다
    ///
    /// | 그림 | 형식 | 한 픽셀 | 줄어드는 크기 |
    /// |---|---|---|---|
    /// | 색 + 덮임 | BC3 (DXT5) | 1 바이트 | 1/4 |
    /// | 법선 | BC1 (DXT1) | 0.5 바이트 | 1/8 |
    ///
    /// ## 블록 하나
    /// 1. 픽셀의 색이 가장 넓게 퍼진 방향을 찾아 양 끝의 두 색을 정한다 (덮임이 큰 픽셀을 더 무겁게 본다)
    /// 2. 픽셀마다 두 색 사이의 네 단계 가운데 가까운 것을 고른다
    /// 3. 고른 단계에 맞춰 두 색을 한 번 더 다듬는다. 오차가 줄 때만 쓴다
    ///
    /// ---
    /// > 결과는 가장 큰 밉부터 이어 붙인 한 덩어리이다. 밉의 자리는 `GetLevelBytes` 로 구한다
    /// > 밉은 `glGenerateMipmap` 과 같이 2×2 픽셀의 평균이다. 압축하기 전의 픽셀로 만든다
    /// </summary>
    public static class ImpostorBlockCompressor
    {
        /// <summary>BC3 블록 하나의 바이트 수</summary>
        public const int COLOR_ALPHA_BLOCK = 16;

        /// <summary>BC1 블록 하나의 바이트 수</summary>
        public const int COLOR_BLOCK = 8;

        private const int PIXELS = 16;                  // 블록 하나의 픽셀 수
        private const float MIN_WEIGHT = 8.0f;          // 덮임이 0 인 픽셀의 무게. 필터가 가장자리에서 읽으므로 0 으로 두지 않는다
        private const int AXIS_STEPS = 6;               // 색이 퍼진 방향을 찾는 되풀이 수

        /// <summary>블록 하나를 압축할 때 쓰는 임시 배열. 스레드마다 하나씩 만든다</summary>
        private sealed class Scratch
        {
            public readonly float[] R = new float[PIXELS];              // 픽셀의 빨강 (0 ~ 255)
            public readonly float[] G = new float[PIXELS];              // 픽셀의 초록
            public readonly float[] B = new float[PIXELS];              // 픽셀의 파랑
            public readonly float[] Weight = new float[PIXELS];         // 픽셀의 무게 (덮임)
            public readonly byte[] Alpha = new byte[PIXELS];            // 픽셀의 덮임
            public readonly byte[] Steps = new byte[PIXELS];            // 픽셀마다 고른 단계
            public readonly byte[] Refined = new byte[PIXELS];          // 다듬은 뒤에 고른 단계
            public readonly int[] Levels = new int[8];                  // 덮임의 여덟 단계
        }

        /// <summary>밉 한 장의 바이트 수</summary>
        /// <param name="width">그 밉의 가로 (픽셀)</param>
        /// <param name="height">그 밉의 세로 (픽셀)</param>
        /// <param name="blockBytes">블록 하나의 바이트 수</param>
        public static int GetLevelBytes(int width, int height, int blockBytes) => ((width + 3) / 4) * ((height + 3) / 4) * blockBytes;

        /// <summary>모든 밉의 바이트 수</summary>
        public static int GetTotalBytes(int width, int height, int levels, int blockBytes)
        {
            int bytes = 0;
            for (int i = 0; i < levels; i++) bytes += GetLevelBytes(Math.Max(1, width >> i), Math.Max(1, height >> i), blockBytes);
            return bytes;
        }

        /// <summary>색 + 덮임을 BC3 으로 압축한다.</summary>
        /// <param name="pixels">RGBA 바이트</param>
        /// <param name="width">가로 (픽셀)</param>
        /// <param name="height">세로 (픽셀)</param>
        /// <param name="levels">밉의 수</param>
        public static byte[] CompressColorAlpha(byte[] pixels, int width, int height, int levels)
        {
            return Compress(pixels, pixels, width, height, levels, COLOR_ALPHA_BLOCK);
        }

        /// <summary>세 채널만 BC1 로 압축한다. 네 번째 채널은 버린다. (법선)</summary>
        /// <param name="pixels">RGBA 바이트</param>
        /// <param name="coverage">픽셀의 무게로 쓸 그림. 이 그림의 네 번째 채널을 본다</param>
        /// <param name="width">가로 (픽셀)</param>
        /// <param name="height">세로 (픽셀)</param>
        /// <param name="levels">밉의 수</param>
        public static byte[] CompressColor(byte[] pixels, byte[] coverage, int width, int height, int levels)
        {
            return Compress(pixels, coverage, width, height, levels, COLOR_BLOCK);
        }

        private static byte[] Compress(byte[] pixels, byte[] coverage, int width, int height, int levels, int blockBytes)
        {
            byte[] output = new byte[GetTotalBytes(width, height, levels, blockBytes)];
            int start = 0;
            for (int i = 0; i < levels; i++)
            {
                CompressLevel(pixels, coverage, width, height, blockBytes, output, start);
                start += GetLevelBytes(width, height, blockBytes);
                if (i == levels - 1) break;

                byte[] half = Halve(pixels, width, height);
                coverage = ReferenceEquals(coverage, pixels) ? half : Halve(coverage, width, height);
                pixels = half;
                width = Math.Max(1, width / 2);
                height = Math.Max(1, height / 2);
            }
            return output;
        }

        /// <summary>밉 한 장을 압축한다. 블록 한 줄씩 나눠 여러 스레드로 한다.</summary>
        private static void CompressLevel(byte[] pixels, byte[] coverage, int width, int height, int blockBytes, byte[] output, int start)
        {
            int columns = (width + 3) / 4, rows = (height + 3) / 4;
            Parallel.For(0, rows, () => new Scratch(), (row, loop, scratch) =>
            {
                int offset = start + row * columns * blockBytes;
                for (int column = 0; column < columns; column++, offset += blockBytes)
                {
                    ReadBlock(pixels, coverage, width, height, column * 4, row * 4, scratch);
                    if (blockBytes == COLOR_ALPHA_BLOCK)
                    {
                        WriteAlpha(scratch, output, offset);
                        WriteColor(scratch, output, offset + 8);
                    }
                    else WriteColor(scratch, output, offset);
                }
                return scratch;
            }, scratch => { });
        }

        /// <summary>4×4 픽셀을 읽는다. 그림보다 큰 자리는 가장자리 픽셀로 채운다.</summary>
        private static void ReadBlock(byte[] pixels, byte[] coverage, int width, int height, int x, int y, Scratch scratch)
        {
            for (int i = 0; i < PIXELS; i++)
            {
                int o = (Math.Min(y + i / 4, height - 1) * width + Math.Min(x + i % 4, width - 1)) * 4;
                scratch.R[i] = pixels[o];
                scratch.G[i] = pixels[o + 1];
                scratch.B[i] = pixels[o + 2];
                scratch.Alpha[i] = pixels[o + 3];
                scratch.Weight[i] = coverage[o + 3] + MIN_WEIGHT;
            }
        }

        // ── 색 (BC1 과 BC3 이 함께 쓴다) ─────────────────────────────

        /// <summary>색 블록 8 바이트를 쓴다: 두 색(5:6:5)과 픽셀마다 2비트.</summary>
        private static void WriteColor(Scratch s, byte[] output, int offset)
        {
            FindEnds(s, out float r0, out float g0, out float b0, out float r1, out float g1, out float b1);
            int color0 = Pack(r0, g0, b0), color1 = Pack(r1, g1, b1);
            float error = PickSteps(s, color0, color1, s.Steps);

            if (color0 != color1 && TryRefine(s, s.Steps, out r0, out g0, out b0, out r1, out g1, out b1))
            {
                int refined0 = Pack(r0, g0, b0), refined1 = Pack(r1, g1, b1);
                if (PickSteps(s, refined0, refined1, s.Refined) < error)
                {
                    color0 = refined0;
                    color1 = refined1;
                    Array.Copy(s.Refined, s.Steps, PIXELS);
                }
            }

            // BC1 은 앞의 색이 커야 네 단계를 쓴다. 두 색이 같으면 모두 앞의 색으로 한다
            bool isSwapped = color0 < color1;
            uint bits = 0;
            if (color0 != color1)
                for (int i = 0; i < PIXELS; i++) bits |= (uint)ToCode(isSwapped ? 3 - s.Steps[i] : s.Steps[i]) << (i * 2);
            int first = isSwapped ? color1 : color0, second = isSwapped ? color0 : color1;
            output[offset] = (byte)first;
            output[offset + 1] = (byte)(first >> 8);
            output[offset + 2] = (byte)second;
            output[offset + 3] = (byte)(second >> 8);
            for (int i = 0; i < 4; i++) output[offset + 4 + i] = (byte)(bits >> (i * 8));
        }

        /// <summary>색이 가장 넓게 퍼진 방향의 양 끝을 찾는다.</summary>
        private static void FindEnds(Scratch s, out float r0, out float g0, out float b0, out float r1, out float g1, out float b1)
        {
            float total = 0.0f, meanR = 0.0f, meanG = 0.0f, meanB = 0.0f;
            for (int i = 0; i < PIXELS; i++)
            {
                total += s.Weight[i];
                meanR += s.R[i] * s.Weight[i];
                meanG += s.G[i] * s.Weight[i];
                meanB += s.B[i] * s.Weight[i];
            }
            meanR /= total;
            meanG /= total;
            meanB /= total;

            float rr = 0.0f, rg = 0.0f, rb = 0.0f, gg = 0.0f, gb = 0.0f, bb = 0.0f;
            for (int i = 0; i < PIXELS; i++)
            {
                float r = s.R[i] - meanR, g = s.G[i] - meanG, b = s.B[i] - meanB, w = s.Weight[i];
                rr += r * r * w;
                rg += r * g * w;
                rb += r * b * w;
                gg += g * g * w;
                gb += g * b * w;
                bb += b * b * w;
            }

            // 공분산에 되풀이해 곱하면 가장 넓게 퍼진 방향으로 모인다. 가장 큰 축에서 시작한다
            float x = rr >= gg && rr >= bb ? rr : gg >= bb ? rg : rb;
            float y = rr >= gg && rr >= bb ? rg : gg >= bb ? gg : gb;
            float z = rr >= gg && rr >= bb ? rb : gg >= bb ? gb : bb;
            for (int i = 0; i < AXIS_STEPS; i++)
            {
                float nextX = rr * x + rg * y + rb * z, nextY = rg * x + gg * y + gb * z, nextZ = rb * x + gb * y + bb * z;
                float length = (float)Math.Sqrt(nextX * nextX + nextY * nextY + nextZ * nextZ);
                if (length < 1.0e-6f) break;

                x = nextX / length;
                y = nextY / length;
                z = nextZ / length;
            }

            float min = 0.0f, max = 0.0f;
            float scale = x * x + y * y + z * z;
            if (scale > 1.0e-12f)
                for (int i = 0; i < PIXELS; i++)
                {
                    float along = ((s.R[i] - meanR) * x + (s.G[i] - meanG) * y + (s.B[i] - meanB) * z) / scale;
                    min = Math.Min(min, along);
                    max = Math.Max(max, along);
                }
            r0 = meanR + x * max;
            g0 = meanG + y * max;
            b0 = meanB + z * max;
            r1 = meanR + x * min;
            g1 = meanG + y * min;
            b1 = meanB + z * min;
        }

        /// <summary>픽셀마다 두 색 사이의 가장 가까운 단계(0 = 앞의 색, 3 = 뒤의 색)를 고르고 오차의 합을 돌려준다.</summary>
        private static float PickSteps(Scratch s, int color0, int color1, byte[] steps)
        {
            Unpack(color0, out float r0, out float g0, out float b0);
            Unpack(color1, out float r1, out float g1, out float b1);
            float dx = r1 - r0, dy = g1 - g0, dz = b1 - b0;
            float lengthSquared = dx * dx + dy * dy + dz * dz;
            float error = 0.0f;
            for (int i = 0; i < PIXELS; i++)
            {
                float r = s.R[i] - r0, g = s.G[i] - g0, b = s.B[i] - b0;
                float step = lengthSquared > 0.0f ? (r * dx + g * dy + b * dz) / lengthSquared * 3.0f : 0.0f;
                int picked = Math.Max(0, Math.Min(3, (int)Math.Floor(step + 0.5f)));
                steps[i] = (byte)picked;

                float t = picked / 3.0f;
                r -= dx * t;
                g -= dy * t;
                b -= dz * t;
                error += (r * r + g * g + b * b) * s.Weight[i];
            }
            return error;
        }

        /// <summary>고른 단계는 그대로 두고 오차가 가장 작은 두 색을 구한다 (최소 제곱). 정할 수 없으면 false.</summary>
        private static bool TryRefine(Scratch s, byte[] steps, out float r0, out float g0, out float b0, out float r1, out float g1, out float b1)
        {
            float aa = 0.0f, ab = 0.0f, bb = 0.0f;
            float ar = 0.0f, ag = 0.0f, abl = 0.0f, br = 0.0f, bg = 0.0f, bbl = 0.0f;
            for (int i = 0; i < PIXELS; i++)
            {
                float t = steps[i] / 3.0f, u = 1.0f - t, w = s.Weight[i];
                aa += u * u * w;
                ab += u * t * w;
                bb += t * t * w;
                ar += u * s.R[i] * w;
                ag += u * s.G[i] * w;
                abl += u * s.B[i] * w;
                br += t * s.R[i] * w;
                bg += t * s.G[i] * w;
                bbl += t * s.B[i] * w;
            }
            r0 = g0 = b0 = r1 = g1 = b1 = 0.0f;
            float determinant = aa * bb - ab * ab;
            if (determinant < 1.0e-3f * aa * bb || determinant <= 0.0f) return false;

            r0 = (ar * bb - br * ab) / determinant;
            g0 = (ag * bb - bg * ab) / determinant;
            b0 = (abl * bb - bbl * ab) / determinant;
            r1 = (br * aa - ar * ab) / determinant;
            g1 = (bg * aa - ag * ab) / determinant;
            b1 = (bbl * aa - abl * ab) / determinant;
            return true;
        }

        // ── 덮임 (BC3) ───────────────────────────────────────────────

        /// <summary>덮임 블록 8 바이트를 쓴다: 두 값과 픽셀마다 3비트. 두 가지 방식을 해 보고 오차가 작은 것을 쓴다.</summary>
        private static void WriteAlpha(Scratch s, byte[] output, int offset)
        {
            int min = 255, max = 0, innerMin = 255, innerMax = 0;      // inner: 0 과 255 를 뺀 범위
            for (int i = 0; i < PIXELS; i++)
            {
                int alpha = s.Alpha[i];
                min = Math.Min(min, alpha);
                max = Math.Max(max, alpha);
                if (alpha == 0 || alpha == 255) continue;
                innerMin = Math.Min(innerMin, alpha);
                innerMax = Math.Max(innerMax, alpha);
            }

            // 여덟 단계 (앞 > 뒤), 또는 여섯 단계 + 0 과 255 (앞 <= 뒤). 잎의 가장자리는 0 이 많아 뒤의 것이 나을 때가 있다
            int first = max, second = min;
            ulong bits = PickAlpha(s, first, second, out int error);
            if (error > 0 && innerMin <= innerMax)
            {
                ulong other = PickAlpha(s, innerMin, innerMax, out int otherError);
                if (otherError < error)
                {
                    first = innerMin;
                    second = innerMax;
                    bits = other;
                }
            }
            output[offset] = (byte)first;
            output[offset + 1] = (byte)second;
            for (int i = 0; i < 6; i++) output[offset + 2 + i] = (byte)(bits >> (i * 8));
        }

        /// <summary>픽셀마다 가장 가까운 덮임 단계를 골라 3비트씩 이어 붙인다.</summary>
        private static ulong PickAlpha(Scratch s, int first, int second, out int error)
        {
            int[] levels = s.Levels;
            levels[0] = first;
            levels[1] = second;
            if (first > second) for (int i = 1; i < 7; i++) levels[i + 1] = ((7 - i) * first + i * second) / 7;
            else
            {
                for (int i = 1; i < 5; i++) levels[i + 1] = ((5 - i) * first + i * second) / 5;
                levels[6] = 0;
                levels[7] = 255;
            }

            ulong bits = 0;
            error = 0;
            for (int i = 0; i < PIXELS; i++)
            {
                int picked = 0, nearest = int.MaxValue;
                for (int k = 0; k < 8; k++)
                {
                    int distance = Math.Abs(levels[k] - s.Alpha[i]);
                    if (distance >= nearest) continue;

                    nearest = distance;
                    picked = k;
                }
                error += nearest * nearest;
                bits |= (ulong)picked << (i * 3);
            }
            return bits;
        }

        // ── 작은 계산 ────────────────────────────────────────────────

        /// <summary>가로세로를 반으로 줄인다. 2×2 픽셀의 평균이다.</summary>
        private static byte[] Halve(byte[] pixels, int width, int height)
        {
            int halfWidth = Math.Max(1, width / 2), halfHeight = Math.Max(1, height / 2);
            byte[] output = new byte[halfWidth * halfHeight * 4];
            Parallel.For(0, halfHeight, y =>
            {
                int row0 = Math.Min(y * 2, height - 1) * width, row1 = Math.Min(y * 2 + 1, height - 1) * width;
                for (int x = 0; x < halfWidth; x++)
                {
                    int column0 = Math.Min(x * 2, width - 1), column1 = Math.Min(x * 2 + 1, width - 1);
                    int a = (row0 + column0) * 4, b = (row0 + column1) * 4, c = (row1 + column0) * 4, d = (row1 + column1) * 4;
                    int o = (y * halfWidth + x) * 4;
                    for (int i = 0; i < 4; i++) output[o + i] = (byte)((pixels[a + i] + pixels[b + i] + pixels[c + i] + pixels[d + i] + 2) / 4);
                }
            });
            return output;
        }

        /// <summary>단계(0 ~ 3)를 파일의 번호로 바꾼다. 번호 0 과 1 이 두 끝, 2 와 3 이 그 사이이다</summary>
        private static int ToCode(int step) => step == 0 ? 0 : step == 3 ? 1 : step + 1;

        private static int Pack(float r, float g, float b)
        {
            return (Quantize(r, 31) << 11) | (Quantize(g, 63) << 5) | Quantize(b, 31);
        }

        private static int Quantize(float value, int max)
        {
            return Math.Max(0, Math.Min(max, (int)(value * max / 255.0f + 0.5f)));
        }

        private static void Unpack(int color, out float r, out float g, out float b)
        {
            r = (color >> 11) * (255.0f / 31.0f);
            g = ((color >> 5) & 63) * (255.0f / 63.0f);
            b = (color & 31) * (255.0f / 31.0f);
        }
    }
}