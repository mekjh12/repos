using OpenGL;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using GdiPixelFormat = System.Drawing.Imaging.PixelFormat;
using GlPixelFormat = OpenGL.PixelFormat;

namespace Structures
{
    /// <summary>
    /// # 구조물 재질 텍스처 (StructureTextureArray)
    /// 구운 재질 그림을 텍스처 배열 두 장에 담는다. 레이어 번호 = 재질 번호
    ///
    /// | 배열 | RGB | A |
    /// |---|---|---|
    /// | `ColorTexture` | 색 | 높이 (1 = 가장 나온 곳) |
    /// | `NormalTexture` | 법선 (R = 오른쪽, G = 위쪽, B = 바깥쪽) | 시차로 파이는 깊이 (mm, 0 = 시차 없음) |
    ///
    /// ---
    /// > 파일은 `{폴더}\{재질}_color.png`, `_normal.png`, `_height.png` 이다. 바위처럼 테마가 정하는 재질은 테마의 그림 `{이름}.png`, `{이름}_normal.png` 를 읽는다
    /// > 그림의 첫 줄이 v = 0 이고 벽의 위쪽이다
    /// ! 색 파일이 없으면 그 레이어를 회색으로 채우고 계속 진행한다 (콘솔에 경고)
    /// > 깊이는 `{재질}.json` 의 `reliefM` (높이 0 과 1 의 실제 차이) 이다
    /// </summary>
    public sealed class StructureTextureArray : IDisposable
    {
        public const int LAYER_SIZE = 1024;                 // 레이어 한 변 (px). 크기가 다른 그림은 이 크기로 맞춘다

        private const float RELIEF_UNIT = 0.001f;           // 법선 배열의 A 한 눈금의 깊이 (m). Structure.frag 의 PARALLAX_MM 과 같아야 한다
        private const float MAX_ANISOTROPY = 8.0f;          // 이방성 필터 배율. 비스듬한 벽이 흐려지지 않게 한다
        private const int GL_TEXTURE_MAX_ANISOTROPY = 0x84FE;   // OpenGL.Net 의 열거형에 없는 값

        private uint _colorTexture;                         // 색 + 높이 배열
        private uint _normalTexture;                        // 법선 배열

        /// <summary>색(RGB)과 높이(A) 배열의 텍스처 id</summary>
        public uint ColorTexture => _colorTexture;

        /// <summary>법선 배열의 텍스처 id</summary>
        public uint NormalTexture => _normalTexture;

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요). 재질을 모두 읽어 GPU 에 올린다.
        /// </summary>
        /// <param name="folder">재질 폴더</param>
        /// <param name="materials">재질 이름. 순서가 레이어 번호가 된다</param>
        /// <param name="parallaxMaterials">시차를 쓰는 재질 이름과, 실제 깊이에 곱하는 값</param>
        /// <param name="files">폴더가 아닌 곳에 있는 재질의 이름과 색 그림 (전체 경로). 법선은 같은 이름에 `_normal` 을 붙인 것이다</param>
        public StructureTextureArray(string folder, IReadOnlyList<string> materials, IReadOnlyDictionary<string, float> parallaxMaterials,
            IReadOnlyDictionary<string, string> files)
        {
            List<byte[]> colors = new List<byte[]>();
            List<byte[]> normals = new List<byte[]>();

            for (int i = 0; i < materials.Count; i++)
            {
                string path = Path.Combine(folder, materials[i]);
                bool isOutside = files.TryGetValue(materials[i], out string file);
                if (isOutside) path = Path.Combine(Path.GetDirectoryName(file) ?? "", Path.GetFileNameWithoutExtension(file) ?? "");
                byte[] color = LoadPixels(isOutside ? file : path + "_color.png") ?? CreateFlat(128, 128, 128);
                byte[] normal = LoadPixels(path + "_normal.png") ?? CreateFlat(128, 128, 255);
                byte[] height = isOutside ? null : LoadPixels(path + "_height.png");

                // 픽셀은 B, G, R, A 순서이다. 높이를 색의 A 에 넣는다 (높이가 없으면 평평하게)
                for (int k = 0; k < color.Length; k += 4) color[k + 3] = height != null ? height[k + 2] : (byte)255;

                // 요철의 깊이를 법선의 A 에 넣는다. 한 재질 안에서는 모두 같은 값이라 밉맵에서도 바뀌지 않는다
                byte relief = 0;
                if (height != null && parallaxMaterials.TryGetValue(materials[i], out float strength))
                    relief = (byte)Math.Min(255.0f, ReadRelief(path + ".json") * strength / RELIEF_UNIT + 0.5f);
                for (int k = 3; k < normal.Length; k += 4) normal[k] = relief;

                colors.Add(color);
                normals.Add(normal);
            }

            _colorTexture = Upload(colors);
            _normalTexture = Upload(normals);
        }

        /// <summary>
        /// 두 배열을 이어진 텍스처 유닛에 붙인다. (색 = unit, 법선 = unit + 1)
        /// </summary>
        /// <param name="unit">첫 텍스처 유닛 번호</param>
        public void Bind(int unit)
        {
            Gl.ActiveTexture(TextureUnit.Texture0 + unit);
            Gl.BindTexture(TextureTarget.Texture2dArray, _colorTexture);
            Gl.ActiveTexture(TextureUnit.Texture0 + unit + 1);
            Gl.BindTexture(TextureTarget.Texture2dArray, _normalTexture);
            Gl.ActiveTexture(TextureUnit.Texture0);
        }

        /// <summary>
        /// GL 자원을 해제한다.
        /// </summary>
        public void Dispose()
        {
            if (_colorTexture != 0) Gl.DeleteTextures(_colorTexture);
            if (_normalTexture != 0) Gl.DeleteTextures(_normalTexture);
            _colorTexture = 0;
            _normalTexture = 0;
        }

        /// <summary>레이어들을 반복되는 밉맵 배열로 올린다.</summary>
        private static uint Upload(List<byte[]> layers)
        {
            int levels = 1;
            for (int size = LAYER_SIZE; size > 1; size >>= 1) levels++;

            uint texture = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2dArray, texture);
            Gl.TexStorage3D(TextureTarget.Texture2dArray, levels, InternalFormat.Rgba8, LAYER_SIZE, LAYER_SIZE, layers.Count);

            for (int layer = 0; layer < layers.Count; layer++)
            {
                GCHandle handle = GCHandle.Alloc(layers[layer], GCHandleType.Pinned);
                try
                {
                    Gl.TexSubImage3D(TextureTarget.Texture2dArray, 0, 0, 0, layer, LAYER_SIZE, LAYER_SIZE, 1,
                        GlPixelFormat.Bgra, PixelType.UnsignedByte, handle.AddrOfPinnedObject());
                }
                finally { handle.Free(); }
            }

            Gl.GenerateMipmap(TextureTarget.Texture2dArray);
            Gl.TexParameter(TextureTarget.Texture2dArray, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.LinearMipmapLinear);
            Gl.TexParameter(TextureTarget.Texture2dArray, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            Gl.TexParameter(TextureTarget.Texture2dArray, TextureParameterName.TextureWrapS, (int)TextureWrapMode.Repeat);
            Gl.TexParameter(TextureTarget.Texture2dArray, TextureParameterName.TextureWrapT, (int)TextureWrapMode.Repeat);
            Gl.TexParameter(TextureTarget.Texture2dArray, (TextureParameterName)GL_TEXTURE_MAX_ANISOTROPY, MAX_ANISOTROPY);
            Gl.BindTexture(TextureTarget.Texture2dArray, 0);
            return texture;
        }

        /// <summary>그림을 LAYER_SIZE 크기의 B, G, R, A 바이트로 읽는다. 읽지 못하면 null.</summary>
        private static byte[] LoadPixels(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                Console.WriteLine($"[Structure] 재질 텍스처 없음: {path}");
                return null;
            }

            try
            {
                using (Bitmap source = new Bitmap(path))
                {
                    if (source.Width == LAYER_SIZE && source.Height == LAYER_SIZE) return CopyPixels(source);

                    using (Bitmap resized = new Bitmap(LAYER_SIZE, LAYER_SIZE, GdiPixelFormat.Format32bppArgb))
                    {
                        using (Graphics g = Graphics.FromImage(resized))
                        using (ImageAttributes attributes = new ImageAttributes())
                        {
                            g.CompositingMode = CompositingMode.SourceCopy;
                            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                            attributes.SetWrapMode(WrapMode.Tile);   // 가장자리를 반대쪽과 섞어 이음새를 지킨다
                            g.DrawImage(source, new Rectangle(0, 0, LAYER_SIZE, LAYER_SIZE),
                                0, 0, source.Width, source.Height, GraphicsUnit.Pixel, attributes);
                        }
                        return CopyPixels(resized);
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Structure] 재질 텍스처를 읽지 못함 ({Path.GetFileName(path)}): {ex.Message}");
                return null;
            }
        }

        /// <summary>재질 설명 파일에서 요철의 깊이(m)를 읽는다. 읽지 못하면 0 (시차 없음).</summary>
        private static float ReadRelief(string path)
        {
            try
            {
                Match match = Regex.Match(File.ReadAllText(path), "\"reliefM\"\\s*:\\s*([0-9.]+)");
                if (match.Success && float.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float relief)) return relief;
                Console.WriteLine($"[Structure] reliefM 이 없음: {path}");
            }
            catch (IOException ex)
            {
                Console.WriteLine($"[Structure] 재질 설명을 읽지 못함: {ex.Message}");
            }
            return 0.0f;
        }

        private static byte[] CopyPixels(Bitmap bitmap)
        {
            byte[] pixels = new byte[LAYER_SIZE * LAYER_SIZE * 4];
            BitmapData data = bitmap.LockBits(new Rectangle(0, 0, LAYER_SIZE, LAYER_SIZE), ImageLockMode.ReadOnly, GdiPixelFormat.Format32bppArgb);
            try
            {
                for (int y = 0; y < LAYER_SIZE; y++)
                    Marshal.Copy(data.Scan0 + y * data.Stride, pixels, y * LAYER_SIZE * 4, LAYER_SIZE * 4);
            }
            finally { bitmap.UnlockBits(data); }
            return pixels;
        }

        /// <summary>한 색으로 채운 레이어 (파일이 없을 때)</summary>
        private static byte[] CreateFlat(byte r, byte g, byte b)
        {
            byte[] pixels = new byte[LAYER_SIZE * LAYER_SIZE * 4];
            for (int i = 0; i < pixels.Length; i += 4)
            {
                pixels[i] = b;
                pixels[i + 1] = g;
                pixels[i + 2] = r;
                pixels[i + 3] = 255;
            }
            return pixels;
        }
    }
}