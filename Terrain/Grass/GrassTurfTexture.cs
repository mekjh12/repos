using OpenGL;
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using GdiPixelFormat = System.Drawing.Imaging.PixelFormat;
using GlPixelFormat = OpenGL.PixelFormat;

namespace Terrain.Grass
{
    /// <summary>
    /// # 땅의 풀 무늬 텍스처 (GrassTurfTexture)
    /// 가까운 땅에 까는 잔풀의 그림(`turf.png`)을 올리고 바인드리스 핸들을 갖는다. 셰이더는 `inc_grass_turf.glsl`
    ///
    /// | 채널 | 내용 |
    /// |---|---|
    /// | R | 밝기. 풀밭 색에 곱하는 배율의 절반 (128 = 1배) |
    /// | G | 색조. 128 보다 크면 마른 색 |
    /// | B, A | 법선의 x (동쪽), y (북쪽). 128 = 0 |
    ///
    /// - 그림 한 변이 2 m 이고 상하좌우로 이어진다. 그림의 위쪽이 +y 이다
    /// - 한 장에 담은 것은 읽는 횟수를 줄이려는 것이다. 색 그림과 법선 그림을 따로 읽을 때는 GPU 0.56 ms 가 들었다
    /// ! 모든 채널의 평균이 128 이어야 한다. 다르면 멀어질 때 풀밭의 색이 바뀐다
    /// > 파일이 없으면 핸들이 0 이고, 셰이더는 무늬 없이 풀밭 색만 칠한다
    /// </summary>
    public sealed class GrassTurfTexture : IDisposable
    {
        private const string FILE_NAME = "turf.png";                // 무늬 그림
        private const int GL_TEXTURE_MAX_ANISOTROPY = 0x84FE;       // OpenGL.Net 의 열거형에 없는 값
        private const float MAX_ANISOTROPY = 4.0f;                  // 비스듬히 볼 때 뭉개지지 않게 하는 정도

        private uint _texture;      // 무늬 텍스처

        /// <summary>텍스처의 핸들. 파일이 없으면 0</summary>
        public ulong Handle { get; }

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        /// <param name="folder">그림이 있는 폴더 (`Res/Grass`)</param>
        public GrassTurfTexture(string folder)
        {
            _texture = Load(Path.Combine(folder, FILE_NAME));
            if (_texture != 0) Handle = MakeHandle(_texture);
        }

        /// <summary>GL 자원을 해제한다.</summary>
        public void Dispose()
        {
            if (_texture == 0) return;

            if (Handle != 0) Gl.MakeTextureHandleNonResidentARB(Handle);
            Gl.DeleteTextures(_texture);
            _texture = 0;
        }

        /// <summary>반복되는 밉맵 텍스처로 읽는다. 읽지 못하면 0.</summary>
        private static uint Load(string path)
        {
            if (!File.Exists(path))
            {
                Console.WriteLine($"[Grass] 풀 무늬 텍스처 없음: {path}");
                return 0;
            }

            try
            {
                using (Bitmap bitmap = new Bitmap(path))
                {
                    BitmapData data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.ReadOnly, GdiPixelFormat.Format32bppArgb);
                    try { return Upload(data); }
                    finally { bitmap.UnlockBits(data); }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Grass] 풀 무늬 텍스처를 읽지 못함 ({Path.GetFileName(path)}): {ex.Message}");
                return 0;
            }
        }

        private static uint Upload(BitmapData data)
        {
            uint texture = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2d, texture);
            Gl.TexImage2D(TextureTarget.Texture2d, 0, InternalFormat.Rgba8, data.Width, data.Height, 0, GlPixelFormat.Bgra, PixelType.UnsignedByte, data.Scan0);
            Gl.GenerateMipmap(TextureTarget.Texture2d);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.LinearMipmapLinear);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, (int)TextureWrapMode.Repeat);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, (int)TextureWrapMode.Repeat);
            Gl.TexParameter(TextureTarget.Texture2d, (TextureParameterName)GL_TEXTURE_MAX_ANISOTROPY, MAX_ANISOTROPY);
            Gl.BindTexture(TextureTarget.Texture2d, 0);
            return texture;
        }

        /// <summary>셰이더가 바로 읽을 수 있는 핸들을 만든다. ! 만든 뒤에는 텍스처의 설정을 바꿀 수 없다</summary>
        private static ulong MakeHandle(uint texture)
        {
            ulong handle = Gl.GetTextureHandleARB(texture);
            Gl.MakeTextureHandleResidentARB(handle);
            return handle;
        }
    }
}