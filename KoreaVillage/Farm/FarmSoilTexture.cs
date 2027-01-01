using OpenGL;
using System;
using System.Runtime.InteropServices;

namespace KoreaVillage
{
    /// <summary>
    /// # 논밭의 흙 무늬 (FarmSoilTexture)
    /// 그루터기의 줄과 밭이랑을 한 장에 미리 그려 둔다. 땅 셰이더가 픽셀마다 노이즈로 그리던 것을 한 번 읽기로 바꾼다. 셰이더는 `inc_farm_ground.glsl`
    ///
    /// | 채널 | 내용 |
    /// |---|---|
    /// | R | 논 : 마른 정도 (0 = 진흙, 1 = 그루터기와 볏짚) |
    /// | G | 논 : 진흙의 밝기. 색에 곱하는 배율의 절반 (128 = 1배) |
    /// | B | 밭 : 이랑의 높낮이 (0 = 고랑, 1 = 등). 흙덩이가 들어 있다 |
    /// | A | 밭 : 흙의 밝기. 색에 곱하는 배율의 절반 |
    ///
    /// - 그림의 가로가 이랑이 뻗은 쪽, 세로가 이랑을 가로지르는 쪽이다. 한 변이 `SIZE_METERS` 이고 상하좌우로 이어진다
    /// - 멀어지면 밉이 저절로 고른 색을 준다 -> 셰이더가 거리로 무늬를 뺄 필요가 없다
    /// - 파일 없이 코드로 만든다
    /// - 핸들을 `TerrainRenderer3.FarmSoilHandle` 에 넣으면 지형이 읽는다. 지형은 무늬의 내용을 모른다
    /// ! 줄 간격은 `SIZE_METERS` 를 나누어떨어지게 해야 이음매가 없다. 이랑의 간격은 셰이더의 `FARM_FURROW` 와 같아야 한다
    /// </summary>
    public sealed class FarmSoilTexture : IDisposable
    {
        public const int PIXELS = 512;                              // 그림 한 변의 텍셀 수
        public const float SIZE_METERS = 4.0f;                      // 그림 한 변의 길이 (m). inc_farm_ground.glsl 의 FARM_SOIL_SIZE 와 같게

        private const int HILLS = 16;                               // 한 변의 벼 포기 수 (간격 0.25 m)
        private const int FURROWS = 5;                              // 한 변의 이랑 수 (간격 0.8 m)
        private const int GL_TEXTURE_MAX_ANISOTROPY = 0x84FE;       // OpenGL.Net 의 열거형에 없는 값
        private const float MAX_ANISOTROPY = 4.0f;                  // 비스듬히 볼 때 뭉개지지 않게 하는 정도

        private uint _texture;      // 무늬 텍스처

        /// <summary>텍스처의 바인드리스 핸들</summary>
        public ulong Handle { get; }

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        public FarmSoilTexture()
        {
            _texture = Upload(CreatePixels());
            Handle = Gl.GetTextureHandleARB(_texture);      // ! 만든 뒤에는 텍스처의 설정을 바꿀 수 없다
            Gl.MakeTextureHandleResidentARB(Handle);
        }

        /// <summary>GL 자원을 해제한다.</summary>
        public void Dispose()
        {
            if (_texture == 0) return;

            Gl.MakeTextureHandleNonResidentARB(Handle);
            Gl.DeleteTextures(_texture);
            _texture = 0;
        }

        /// <summary>무늬를 그린다 (RGBA8). 언제나 같은 그림이 나온다.</summary>
        public static byte[] CreatePixels()
        {
            byte[] pixels = new byte[PIXELS * PIXELS * 4];
            for (int y = 0; y < PIXELS; y++)
                for (int x = 0; x < PIXELS; x++)
                {
                    float u = (x + 0.5f) / PIXELS, v = (y + 0.5f) / PIXELS;
                    float grain = GetNoise(u, v, 76, 76, 1) * 0.6f + GetNoise(u, v, 172, 172, 2) * 0.4f - 0.5f;      // 흙 알갱이

                    // 논 : 포기마다 자리와 크기가 조금씩 다른 그루터기와 흩어진 볏짚
                    float hillX = u * HILLS, hillY = v * HILLS;
                    int cellX = (int)hillX, cellY = (int)hillY;
                    float luck = GetHash(cellX, cellY, 3);
                    float dx = hillX - cellX - 0.5f - (luck - 0.5f) * 0.35f, dy = hillY - cellY - 0.5f - (GetHash(cellX, cellY, 4) - 0.5f) * 0.35f;
                    float distance = (float)Math.Sqrt(dx * dx + dy * dy);
                    float stub = luck < 0.08f ? 0.0f
                        : (1.0f - Smooth(0.11f, 0.25f, distance + (GetNoise(u, v, 212, 212, 5) - 0.5f) * 0.18f)) * (0.55f + 0.75f * GetNoise(u, v, 256, 256, 6));
                    float straw = Smooth(0.62f, 0.80f, GetNoise(u, v, 20, 152, 7));
                    float shade = 1.0f - 0.30f * (1.0f - Smooth(0.18f, 0.38f, distance)) * (1.0f - Math.Min(stub, 1.0f));

                    // 밭 : 이랑과 흙덩이
                    float clod = GetNoise(u, v, 29, 29, 8) - 0.5f;
                    float ridge = 0.5f + 0.5f * (float)Math.Cos(v * FURROWS * 2.0 * Math.PI) + clod * 0.45f;

                    int i = (y * PIXELS + x) * 4;
                    pixels[i] = ToByte(stub * (0.7f + 0.3f * luck) + straw * 0.35f);
                    pixels[i + 1] = ToByte(shade * (1.0f + grain * 0.6f) * 0.5f);
                    pixels[i + 2] = ToByte(Smooth(0.1f, 0.8f, ridge));
                    pixels[i + 3] = ToByte((1.0f + grain * 0.7f + clod * 0.35f) * 0.5f);
                }
            return pixels;
        }

        private static uint Upload(byte[] pixels)
        {
            uint texture = Gl.GenTexture();
            Gl.BindBuffer(BufferTarget.PixelUnpackBuffer, 0);
            Gl.BindTexture(TextureTarget.Texture2d, texture);
            GCHandle pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
            try
            {
                Gl.TexImage2D(TextureTarget.Texture2d, 0, InternalFormat.Rgba8, PIXELS, PIXELS, 0, PixelFormat.Rgba, PixelType.UnsignedByte, pin.AddrOfPinnedObject());
            }
            finally { pin.Free(); }
            Gl.GenerateMipmap(TextureTarget.Texture2d);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.LinearMipmapLinear);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, (int)TextureWrapMode.Repeat);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, (int)TextureWrapMode.Repeat);
            Gl.TexParameter(TextureTarget.Texture2d, (TextureParameterName)GL_TEXTURE_MAX_ANISOTROPY, MAX_ANISOTROPY);
            Gl.BindTexture(TextureTarget.Texture2d, 0);
            return texture;
        }

        /// <summary>끝과 끝이 이어지는 값 노이즈 (0 ~ 1)</summary>
        /// <param name="u">가로 자리 (0 ~ 1)</param>
        /// <param name="v">세로 자리 (0 ~ 1)</param>
        /// <param name="cellsX">가로로 나누는 칸 수</param>
        /// <param name="cellsY">세로로 나누는 칸 수</param>
        /// <param name="salt">무늬의 번호</param>
        private static float GetNoise(float u, float v, int cellsX, int cellsY, int salt)
        {
            float x = u * cellsX, y = v * cellsY;
            int x0 = (int)x, y0 = (int)y, x1 = (x0 + 1) % cellsX, y1 = (y0 + 1) % cellsY;
            float s = x - x0, t = y - y0;
            s = s * s * (3.0f - 2.0f * s);
            t = t * t * (3.0f - 2.0f * t);
            float low = GetHash(x0, y0, salt) * (1.0f - s) + GetHash(x1, y0, salt) * s;
            float high = GetHash(x0, y1, salt) * (1.0f - s) + GetHash(x1, y1, salt) * s;
            return low * (1.0f - t) + high * t;
        }

        /// <summary>칸마다 정해진 난수 (0 ~ 1)</summary>
        private static float GetHash(int x, int y, int salt)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + salt * 1274126177);
                h = (h ^ (h >> 13)) * 1103515245u;
                return ((h ^ (h >> 16)) & 0xFFFFFF) / (float)0x1000000;
            }
        }

        private static float Smooth(float from, float to, float value)
        {
            float t = Math.Max(0.0f, Math.Min(1.0f, (value - from) / (to - from)));
            return t * t * (3.0f - 2.0f * t);
        }

        private static byte ToByte(float value) => (byte)(Math.Max(0.0f, Math.Min(1.0f, value)) * 255.0f + 0.5f);
    }
}