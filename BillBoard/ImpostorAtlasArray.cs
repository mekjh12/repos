using Common;
using OpenGL;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace BillBoard
{
    /// <summary>
    /// 여러 임포스터를 Texture2DArray 두 개로 묶는다 (레이어 = 임포스터 하나).
    ///   AlbedoTexture : 기본색 + 덮임 정도 (BC3)
    ///   NormalTexture : 법선 (BC1)
    ///
    /// 모든 임포스터의 설정(아틀라스 크기, 칸 크기)이 같아야 한다.
    /// 밉맵은 칸이 1px 이 될 때까지만 만든다 (그 아래는 칸끼리 섞임).
    /// 압축한 그림(ImpostorData.Compress)과 밉을 그대로 올린다. 압축하지 않은 임포스터는 여기서 압축한다.
    /// 2048² 한 장(두 그림, 모든 밉)이 약 8 MB 이다. 압축하지 않으면 약 45 MB.
    /// </summary>
    public sealed class ImpostorAtlasArray : IDisposable
    {
        private uint _albedo;       // 기본색 + 덮임 텍스처 (0 = 없음)
        private uint _normal;       // 법선 텍스처 (0 = 없음)

        public uint AlbedoTexture => _albedo;
        public uint NormalTexture => _normal;
        public int LayerCount { get; private set; }
        /// <summary>두 텍스처의 크기 [바이트] (모든 레이어, 모든 밉).</summary>
        public long GpuBytes { get; private set; }
        public int Width { get; private set; }
        public int Height { get; private set; }
        /// <summary>레이어들이 공유하는 설정 (첫 임포스터 기준).</summary>
        public ImpostorSettings Settings { get; private set; }

        /// <summary>
        /// 배열을 다시 만든다. 반환값[i] = items[i] 의 레이어 번호 (null 이면 -1).
        /// </summary>
        public int[] Build(IList<ImpostorData> items)
        {
            DeleteTextures();
            if (items == null) return new int[0];

            var layers = new int[items.Count];
            var valid = new List<ImpostorData>();
            for (int i = 0; i < items.Count; i++)
            {
                ImpostorData d = items[i];
                if (d == null) { layers[i] = -1; continue; }
                d.Compress();
                d.Validate();
                if (valid.Count > 0 && (d.Width != valid[0].Width || d.Height != valid[0].Height
                                        || d.Settings.FrameSize != valid[0].Settings.FrameSize))
                    throw new ArgumentException($"[Impostor] 배열의 임포스터 크기가 다릅니다: '{d.Key}' {d.Width}x{d.Height}");
                layers[i] = valid.Count;
                valid.Add(d);
            }
            if (valid.Count == 0) return layers;

            Settings = valid[0].Settings.Clone();
            Width = valid[0].Width;
            Height = valid[0].Height;
            LayerCount = valid.Count;
            int levels = Settings.MipLevels;

            _albedo = CreateArray(valid, levels, InternalFormat.CompressedRgbaS3tcDxt5Ext, ImpostorBlockCompressor.COLOR_ALPHA_BLOCK, d => d.AlbedoBlocks);
            _normal = CreateArray(valid, levels, InternalFormat.CompressedRgbS3tcDxt1Ext, ImpostorBlockCompressor.COLOR_BLOCK, d => d.NormalBlocks);
            for (int i = 0; i < valid.Count; i++) GpuBytes += valid[i].GpuBytes;
            GlErrorLog.Check("임포스터 배열");
            Console.WriteLine($"[Impostor] 배열 {LayerCount}장 {Width}x{Height}, 압축 {GpuBytes / 1048576.0:F0} MB");
            return layers;
        }

        private uint CreateArray(List<ImpostorData> items, int levels, InternalFormat format, int blockBytes, Func<ImpostorData, byte[]> blocks)
        {
            uint tex = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2dArray, tex);
            Gl.TexStorage3D(TextureTarget.Texture2dArray, levels, format, Width, Height, items.Count);

            for (int layer = 0; layer < items.Count; layer++)
            {
                GCHandle h = GCHandle.Alloc(blocks(items[layer]), GCHandleType.Pinned);
                try
                {
                    IntPtr data = h.AddrOfPinnedObject();
                    for (int level = 0; level < levels; level++)
                    {
                        int width = Math.Max(1, Width >> level), height = Math.Max(1, Height >> level);
                        int bytes = ImpostorBlockCompressor.GetLevelBytes(width, height, blockBytes);
                        Gl.CompressedTexSubImage3D(TextureTarget.Texture2dArray, level, 0, 0, layer, width, height, 1,
                            (PixelFormat)format, bytes, data);
                        data += bytes;
                    }
                }
                finally { h.Free(); }
            }

            Gl.TexParameter(TextureTarget.Texture2dArray, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.LinearMipmapLinear);
            Gl.TexParameter(TextureTarget.Texture2dArray, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            Gl.TexParameter(TextureTarget.Texture2dArray, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            Gl.TexParameter(TextureTarget.Texture2dArray, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
            Gl.BindTexture(TextureTarget.Texture2dArray, 0);
            return tex;
        }

        private void DeleteTextures()
        {
            if (_albedo != 0) { Gl.DeleteTextures(_albedo); _albedo = 0; }
            if (_normal != 0) { Gl.DeleteTextures(_normal); _normal = 0; }
            LayerCount = 0;
            GpuBytes = 0;
            Width = Height = 0;
            Settings = null;
        }

        public void Dispose() => DeleteTextures();
    }
}