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
    /// 가까운 땅에 까는 잔풀의 그림 두 장을 올리고 바인드리스 핸들을 갖는다. 셰이더는 `inc_grass_turf.glsl`
    ///
    /// | 파일 | 내용 |
    /// |---|---|
    /// | `turf_color.png` | RGB = 풀밭 색에 곱하는 배율 (128 = 1배), A = 높이 |
    /// | `turf_normal.png` | R = +x, G = +y, B = 위 |
    ///
    /// - 그림 한 변이 2 m 이고 상하좌우로 이어진다. 그림의 위쪽이 +y 이다
    /// ! 색 그림의 평균은 채널마다 128 이어야 한다. 다르면 멀어질 때 풀밭의 색이 바뀐다
    /// > 파일이 없으면 핸들이 0 이고, 셰이더는 무늬 없이 풀밭 색만 칠한다
    /// </summary>
    public sealed class GrassTurfTexture : IDisposable
    {
        private const string COLOR_FILE = "turf_color.png";         // 색과 높이
        private const string NORMAL_FILE = "turf_normal.png";       // 법선
        private const int GL_TEXTURE_MAX_ANISOTROPY = 0x84FE;       // OpenGL.Net 의 열거형에 없는 값
        private const float MAX_ANISOTROPY = 8.0f;                  // 비스듬히 볼 때 뭉개지지 않게 하는 정도

        private uint _colorTexture;         // 색과 높이
        private uint _normalTexture;        // 법선

        /// <summary>색 텍스처의 핸들. 파일이 없으면 0</summary>
        public ulong ColorHandle { get; }

        /// <summary>법선 텍스처의 핸들. 파일이 없으면 0</summary>
        public ulong NormalHandle { get; }

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        /// <param name="folder">그림이 있는 폴더 (`Res/Grass`)</param>
        public GrassTurfTexture(string folder)
        {
            _colorTexture = Load(Path.Combine(folder, COLOR_FILE));
            _normalTexture = Load(Path.Combine(folder, NORMAL_FILE));
            if (_colorTexture == 0 || _normalTexture == 0) return;     // 한 장만으로는 쓰지 않는다

            ColorHandle = MakeHandle(_colorTexture);
            NormalHandle = MakeHandle(_normalTexture);
        }

        /// <summary>GL 자원을 해제한다.</summary>
        public void Dispose()
        {
            if (_colorTexture != 0 && ColorHandle != 0) Gl.MakeTextureHandleNonResidentARB(ColorHandle);
            if (_normalTexture != 0 && NormalHandle != 0) Gl.MakeTextureHandleNonResidentARB(NormalHandle);
            if (_colorTexture != 0) Gl.DeleteTextures(_colorTexture);
            if (_normalTexture != 0) Gl.DeleteTextures(_normalTexture);
            _colorTexture = 0;
            _normalTexture = 0;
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