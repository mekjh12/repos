using OpenGL;
using Renderer;
using System;
using System.Threading.Tasks;
using ZetaExt;

namespace Renderer
{
    /// <summary>
    /// 논문 "Real-Time Volumetric Cloudscapes" 4.3.3 Weather Texture
    ///
    /// 60,000 x 60,000m 월드 공간을 커버하는 2D 텍스처.
    /// 매 프레임 샘플링으로 구름 시스템의 날씨 속성을 결정.
    ///
    /// [채널 구성]
    ///   R = Cloud Coverage  : 운량       [0, 1]  0=맑음, 1=완전 흐림
    ///   G = Precipitation   : 강수 확률  [0, 1]  0=맑음, 1=폭우
    ///   B = Cloud Type      : 구름 타입  [0, 1]  0=Stratus, 0.5=Stratocumulus, 1=Cumulus
    ///
    /// [논문 규칙]
    ///   - 강수(G) > 0 이면 CloudType → Cumulonimbus 편향
    ///   - Coverage 최소 70% 보장 (비오는 곳)
    ///   - 아티스트가 런타임에 override 가능
    /// </summary>
    public class WeatherTexture : IDisposable
    {
        // ── 텍스처 해상도 ──────────────────────────────────────────
        public const int TEXTURE_SIZE = 512;    // 512x512 (월드 60km 커버)

        // ── GPU 텍스처 ID ─────────────────────────────────────────
        public uint TextureId { get; private set; }

        // ── 날씨 파라미터 (런타임 override용) ────────────────────
        public float GlobalCoverage { get; set; } = 0.5f;   // 전역 운량 스케일
        public float GlobalPrecip { get; set; } = 0.0f;   // 전역 강수 스케일
        public float CloudTypeBase { get; set; } = 0.0f;   // 기본 구름 타입 오프셋

        private bool _disposed = false;

        // ── 내부 CPU 픽셀 버퍼 (런타임 업데이트용) ───────────────
        private byte[] _pixelData;

        // ============================================================
        //  PUBLIC API
        // ============================================================

        /// <summary>
        /// 날씨 텍스처 베이킹 + GPU 업로드. Init3d() 안에서 한 번만 호출.
        /// </summary>
        public void BakeAndUpload(int seed = 123)
        {
            _pixelData = BakeWeather(seed, TEXTURE_SIZE);
            TextureId = UploadTexture2D(_pixelData, TEXTURE_SIZE);
            Console.WriteLine($"[WeatherTex] TextureId={TextureId}  Size={TEXTURE_SIZE}²");
        }

        /// <summary>
        /// 런타임에 날씨 파라미터를 바꾸고 GPU 텍스처를 업데이트.
        /// (예: 폭풍 접근 연출)
        /// </summary>
        public void UpdateGpu()
        {
            if (TextureId == 0 || _pixelData == null) return;

            Gl.BindTexture(TextureTarget.Texture2d, TextureId);
            unsafe
            {
                fixed (byte* ptr = _pixelData)
                {
                    Gl.TexSubImage2D(TextureTarget.Texture2d,
                        0, 0, 0,
                        TEXTURE_SIZE, TEXTURE_SIZE,
                        PixelFormat.Rgb,
                        PixelType.UnsignedByte,
                        new IntPtr(ptr));
                }
            }
            Gl.BindTexture(TextureTarget.Texture2d, 0);
        }

        // ============================================================
        //  BAKE
        // ============================================================
        private byte[] BakeWeather(int seed, int size)
        {
            // RGB = 3 채널
            byte[] data = new byte[size * size * 3];
            var noise = new PerlinWorleyNoise(seed);
            var rng = new Random(seed);

            // 여러 스케일의 Perlin로 자연스러운 날씨 패턴 생성
            Parallel.For(0, size, y =>
            {
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)size;
                    float v = y / (float)size;

                    // ── Coverage (R) ──────────────────────────────
                    // 큰 스케일 Perlin → 넓은 날씨 전선 표현
                    float cov = noise.Perlin(u * 3f, v * 3f, 0.5f) * 0.5f + 0.5f;
                    // 중간 스케일 디테일 추가
                    cov += (noise.Perlin(u * 6f, v * 6f, 1.5f) * 0.5f + 0.5f) * 0.3f;
                    cov = Saturate(cov / 1.3f);                    // 정규화
                    cov = Saturate(cov * GlobalCoverage * 2.0f);   // 전역 스케일

                    // ── Precipitation (G) ─────────────────────────
                    // Coverage가 높은 지역에서만 강수 발생
                    float precip = noise.Perlin(u * 4f, v * 4f, 2.5f) * 0.5f + 0.5f;
                    precip = Saturate((precip - 0.5f) * 2.0f);     // 상위 50%만
                    precip = Saturate(precip * cov);                // 구름 있는 곳만
                    precip = Saturate(precip + GlobalPrecip);

                    // ── Cloud Type (B) ────────────────────────────
                    // 0.0 = Stratus, 0.5 = Stratocumulus, 1.0 = Cumulus
                    float cloudType = noise.Perlin(u * 2f, v * 2f, 3.5f) * 0.5f + 0.5f;
                    cloudType = Saturate(cloudType + CloudTypeBase);

                    // 논문 규칙: 강수가 있으면 Cumulonimbus 방향으로 편향
                    // Coverage 최소 70% 보장
                    if (precip > 0.0f)
                    {
                        cloudType = Lerp(cloudType, 1.0f, precip);  // Cumulus 방향
                        cov = Math.Max(cov, 0.7f);             // 최소 70% 운량
                    }

                    int idx = (y * size + x) * 3;
                    data[idx + 0] = FloatToByte(cov);
                    data[idx + 1] = FloatToByte(precip);
                    data[idx + 2] = FloatToByte(cloudType);
                }
            });

            return data;
        }

        // ============================================================
        //  GPU UPLOAD
        // ============================================================
        private static unsafe uint UploadTexture2D(byte[] data, int size)
        {
            uint texId = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2d, texId);

            // 래핑: Repeat (월드 타일링)
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureWrapS, (int)TextureWrapMode.Repeat);
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureWrapT, (int)TextureWrapMode.Repeat);

            // 필터: Bilinear
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureMinFilter, (int)TextureMinFilter.LinearMipmapLinear);
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);

            fixed (byte* ptr = data)
            {
                Gl.TexImage2D(TextureTarget.Texture2d,
                    0,
                    InternalFormat.Rgb8,
                    size, size,
                    0,
                    PixelFormat.Rgb,
                    PixelType.UnsignedByte,
                    new IntPtr(ptr));
            }

            Gl.GenerateMipmap(TextureTarget.Texture2d);
            Gl.BindTexture(TextureTarget.Texture2d, 0);

            return texId;
        }

        // ============================================================
        //  HELPERS
        // ============================================================
        private static float Saturate(float v) => MathF.Clamp(v, 0f, 1f);
        private static float Lerp(float a, float b, float t) => a + (b - a) * t;
        private static byte FloatToByte(float v) => (byte)(MathF.Clamp(v, 0f, 1f) * 255f);

        // ============================================================
        //  IDisposable
        // ============================================================
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (TextureId != 0) Gl.DeleteTextures(TextureId);
        }
    }
}