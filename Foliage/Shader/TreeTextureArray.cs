using Common;
using OpenGL;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using GdiPixelFormat = System.Drawing.Imaging.PixelFormat;
using GlPixelFormat = OpenGL.PixelFormat;

namespace Foliage
{
    /// <summary>
    /// 여러 수종의 텍스처를 Texture2dArray 하나로 묶는다 (레이어 = 수종별 텍스처 한 장).
    /// 배열은 레이어 크기가 같아야 하므로 불러올 때 LAYER_SIZE 로 리사이즈한다.
    ///
    /// 잎용(alphaCutout)은 투명 픽셀의 RGB를 이웃 불투명 색으로 채워
    /// 밉맵에서 잎 가장자리에 검은 테두리가 생기지 않게 한다.
    /// </summary>
    public sealed class TreeTextureArray : IDisposable
    {
        /// <summary>레이어 한 변 크기. 바꾸면 모든 레이어가 이 크기로 리사이즈된다.</summary>
        public const int LAYER_SIZE = 512;

        /// <summary>잎이 위아래로 뒤집혀 보이면 true 로 (TextureStorage 와 방향 맞추기).</summary>
        public static bool FlipY = false;

        private const int DILATE_PASSES = 8;

        private readonly bool _repeat;
        private readonly bool _alphaCutout;
        private uint _texture;
        private string[] _loadedPaths = new string[0];
        private int[] _loadedLayers = new int[0];

        public uint TextureId => _texture;
        public int LayerCount { get; private set; }

        /// <param name="repeat">true = Repeat (껍질), false = ClampToEdge (잎)</param>
        /// <param name="alphaCutout">true = 투명 픽셀 색 번짐 처리 (잎)</param>
        public TreeTextureArray(bool repeat, bool alphaCutout)
        {
            _repeat = repeat;
            _alphaCutout = alphaCutout;
        }

        /// <summary>
        /// 경로 목록으로 배열을 만든다. 반환값[i] = paths[i] 의 레이어 번호 (실패 시 -1).
        /// 직전과 같은 경로 목록이면 다시 올리지 않는다.
        /// </summary>
        public int[] Build(IList<string> paths)
        {
            if (_texture != 0 && SamePaths(paths))
                return (int[])_loadedLayers.Clone();

            DeleteTexture();

            var pixels = new List<byte[]>();
            int[] layers = new int[paths.Count];
            for (int i = 0; i < paths.Count; i++)
            {
                byte[] px = LoadPixels(paths[i], _repeat, _alphaCutout);
                if (px == null) { layers[i] = -1; continue; }
                layers[i] = pixels.Count;
                pixels.Add(px);
            }

            LayerCount = pixels.Count;
            _loadedPaths = new string[paths.Count];
            paths.CopyTo(_loadedPaths, 0);
            _loadedLayers = (int[])layers.Clone();

            if (pixels.Count == 0) return layers;

            int levels = MipLevelCount(LAYER_SIZE);
            _texture = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2dArray, _texture);
            Gl.TexStorage3D(TextureTarget.Texture2dArray, levels, InternalFormat.Rgba8,
                LAYER_SIZE, LAYER_SIZE, pixels.Count);

            for (int layer = 0; layer < pixels.Count; layer++)
            {
                GCHandle h = GCHandle.Alloc(pixels[layer], GCHandleType.Pinned);
                try
                {
                    Gl.TexSubImage3D(TextureTarget.Texture2dArray, 0, 0, 0, layer,
                        LAYER_SIZE, LAYER_SIZE, 1,
                        GlPixelFormat.Bgra, PixelType.UnsignedByte, h.AddrOfPinnedObject());
                }
                finally { h.Free(); }
            }

            Gl.GenerateMipmap(TextureTarget.Texture2dArray);

            int wrap = _repeat ? (int)TextureWrapMode.Repeat : (int)TextureWrapMode.ClampToEdge;
            Gl.TexParameter(TextureTarget.Texture2dArray, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.LinearMipmapLinear);
            Gl.TexParameter(TextureTarget.Texture2dArray, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            Gl.TexParameter(TextureTarget.Texture2dArray, TextureParameterName.TextureWrapS, wrap);
            Gl.TexParameter(TextureTarget.Texture2dArray, TextureParameterName.TextureWrapT, wrap);
            Gl.BindTexture(TextureTarget.Texture2dArray, 0);
            GlErrorLog.Check($"나무 텍스처 배열 ({pixels.Count}장)");

            return layers;
        }

        private bool SamePaths(IList<string> paths)
        {
            if (paths.Count != _loadedPaths.Length) return false;
            for (int i = 0; i < paths.Count; i++)
                if (!string.Equals(paths[i], _loadedPaths[i], StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }

        private static int MipLevelCount(int size)
        {
            int levels = 1;
            while ((size >>= 1) > 0) levels++;
            return levels;
        }

        /// <summary>
        /// 이미지 → LAYER_SIZE² BGRA 바이트 (첫 행 = v 0). 실패하면 null.
        /// 숲의 텍스처 배열과 임포스터 CPU 굽기가 같은 픽셀을 쓰도록 공개한다 (GL 을 쓰지 않는다).
        /// </summary>
        /// <param name="repeat">true = 껍질 (반복), false = 잎</param>
        /// <param name="alphaCutout">true = 투명 픽셀 색 번짐 처리 (잎)</param>
        public static byte[] LoadPixels(string path, bool repeat, bool alphaCutout)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                Console.WriteLine($"[TreeTextureArray] 텍스처 없음: {path}");
                return null;
            }

            try
            {
                const int S = LAYER_SIZE;
                using (var src = new Bitmap(path))
                using (var dst = new Bitmap(S, S, GdiPixelFormat.Format32bppArgb))
                {
                    using (Graphics g = Graphics.FromImage(dst))
                    using (var attr = new ImageAttributes())
                    {
                        g.CompositingMode = CompositingMode.SourceCopy;
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.SmoothingMode = SmoothingMode.None;
                        // 가장자리 샘플: 껍질은 반복, 잎은 거울 (테두리 번짐 방지)
                        attr.SetWrapMode(repeat ? WrapMode.Tile : WrapMode.TileFlipXY);
                        g.DrawImage(src, new Rectangle(0, 0, S, S),
                            0, 0, src.Width, src.Height, GraphicsUnit.Pixel, attr);
                    }

                    if (FlipY) dst.RotateFlip(RotateFlipType.RotateNoneFlipY);

                    BitmapData data = dst.LockBits(new Rectangle(0, 0, S, S),
                        ImageLockMode.ReadOnly, GdiPixelFormat.Format32bppArgb);
                    byte[] px = new byte[S * S * 4];
                    try
                    {
                        for (int y = 0; y < S; y++)
                            Marshal.Copy(data.Scan0 + y * data.Stride, px, y * S * 4, S * 4);
                    }
                    finally { dst.UnlockBits(data); }

                    if (alphaCutout) DilateTransparentColor(px, S, DILATE_PASSES);
                    return px;
                }
            }
            catch (Exception ex)
            {
                // DDS/TGA 처럼 GDI+가 못 여는 형식 → 단색 fallback
                Console.WriteLine($"[TreeTextureArray] 불러오기 실패 ({Path.GetFileName(path)}): {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// 알파 0 픽셀의 RGB를 인접한 불투명 픽셀 평균으로 채운다 (알파는 그대로).
        /// 밉맵에서 투명 영역의 검은색이 잎 가장자리로 섞이는 것을 막는다.
        /// 여러 번(passes) 번져도 닿지 않은 넓은 투명 영역은 잎 전체의 평균색으로 채운다.
        /// 채우지 않으면 밉이 작아질수록 검은색이 섞여, 멀리 있는 나무가 어두워진다.
        /// </summary>
        private static void DilateTransparentColor(byte[] px, int size, int passes)
        {
            int count = size * size;
            bool[] known = new bool[count];
            int knownCount = 0;
            for (int i = 0; i < count; i++)
            {
                known[i] = px[i * 4 + 3] > 0;
                if (known[i]) knownCount++;
            }
            if (knownCount == 0 || knownCount == count) return;

            MeanOpaqueColor(px, out byte meanB, out byte meanG, out byte meanR);

            var newly = new List<int>();
            for (int pass = 0; pass < passes; pass++)
            {
                newly.Clear();
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        int i = y * size + x;
                        if (known[i]) continue;

                        int b = 0, g = 0, r = 0, n = 0;
                        for (int dy = -1; dy <= 1; dy++)
                        {
                            int yy = y + dy;
                            if (yy < 0 || yy >= size) continue;
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                int xx = x + dx;
                                if (xx < 0 || xx >= size || (dx == 0 && dy == 0)) continue;
                                int j = yy * size + xx;
                                if (!known[j]) continue;
                                b += px[j * 4]; g += px[j * 4 + 1]; r += px[j * 4 + 2]; n++;
                            }
                        }
                        if (n == 0) continue;
                        px[i * 4] = (byte)(b / n);
                        px[i * 4 + 1] = (byte)(g / n);
                        px[i * 4 + 2] = (byte)(r / n);
                        newly.Add(i);
                    }
                }
                if (newly.Count == 0) break;
                foreach (int i in newly) known[i] = true;
            }

            FillUnknownColor(px, known, meanB, meanG, meanR);
        }

        /// <summary>
        /// 알파를 무게로 한 잎의 평균색.
        /// </summary>
        private static void MeanOpaqueColor(byte[] px, out byte b, out byte g, out byte r)
        {
            long sumB = 0, sumG = 0, sumR = 0, sumA = 0;
            for (int o = 0; o < px.Length; o += 4)
            {
                int a = px[o + 3];
                sumB += px[o] * a;
                sumG += px[o + 1] * a;
                sumR += px[o + 2] * a;
                sumA += a;
            }
            if (sumA == 0) sumA = 1;
            b = (byte)(sumB / sumA);
            g = (byte)(sumG / sumA);
            r = (byte)(sumR / sumA);
        }

        /// <summary>
        /// 아직 색을 모르는 픽셀을 한 가지 색으로 채운다 (알파는 그대로).
        /// </summary>
        private static void FillUnknownColor(byte[] px, bool[] known, byte b, byte g, byte r)
        {
            for (int i = 0; i < known.Length; i++)
            {
                if (known[i]) continue;
                px[i * 4] = b;
                px[i * 4 + 1] = g;
                px[i * 4 + 2] = r;
            }
        }

        private void DeleteTexture()
        {
            if (_texture != 0) { Gl.DeleteTextures(_texture); _texture = 0; }
            LayerCount = 0;
        }

        public void Dispose() => DeleteTexture();
    }
}