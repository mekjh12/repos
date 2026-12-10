using OpenGL;
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

namespace UiText2
{
    /// <summary>
    /// PNG 파일을 OpenGL 텍스처로 로드한다.
    /// </summary>
    internal static class LoaderFont
    {
        public static uint LoadTexture(string fileName)
        {
            if (!File.Exists(fileName))
            {
                Debug.WriteLine($"[TextGL] 파일 없음: {fileName}");
                return 0;
            }

            uint id = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2d, id);

            using (Bitmap bmp = new Bitmap(fileName))
            {
                BitmapData data = bmp.LockBits(
                    new Rectangle(0, 0, bmp.Width, bmp.Height),
                    ImageLockMode.ReadOnly,
                    System.Drawing.Imaging.PixelFormat.Format32bppArgb);

                Gl.TexImage2D(TextureTarget.Texture2d,
                              0, InternalFormat.Rgba,
                              data.Width, data.Height, 0,
                              OpenGL.PixelFormat.Bgra, PixelType.UnsignedByte,
                              data.Scan0);

                bmp.UnlockBits(data);
            } // end using Bitmap

            // GL_CLAMP 은 레거시. 코어 프로파일에서는 ClampToEdge 를 써야
            // 글리프 가장자리에 보더 색이 섞이지 않는다.
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);

            return id;
        }
    }
}