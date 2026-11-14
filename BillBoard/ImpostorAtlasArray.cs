using OpenGL;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace BillBoard
{
    /// <summary>
    /// 여러 임포스터를 Texture2DArray 두 개로 묶는다 (레이어 = 임포스터 하나).
    ///   AlbedoTexture      : 기본색 + 덮임 정도
    ///   NormalDepthTexture : 법선 + 깊이
    ///
    /// 모든 임포스터의 설정(아틀라스 크기, 칸 크기)이 같아야 한다.
    /// 밉맵은 칸이 1px 이 될 때까지만 만든다 (그 아래는 칸끼리 섞임).
    /// </summary>
    public sealed class ImpostorAtlasArray : IDisposable
    {
        private uint _albedo;
        private uint _normalDepth;

        public uint AlbedoTexture => _albedo;
        public uint NormalDepthTexture => _normalDepth;
        public int LayerCount { get; private set; }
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

            _albedo = CreateArray(valid, levels, d => d.Albedo);
            _normalDepth = CreateArray(valid, levels, d => d.NormalDepth);
            return layers;
        }

        private uint CreateArray(List<ImpostorData> items, int levels, Func<ImpostorData, byte[]> pixels)
        {
            uint tex = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2dArray, tex);
            Gl.TexStorage3D(TextureTarget.Texture2dArray, levels, InternalFormat.Rgba8, Width, Height, items.Count);

            for (int layer = 0; layer < items.Count; layer++)
            {
                GCHandle h = GCHandle.Alloc(pixels(items[layer]), GCHandleType.Pinned);
                try
                {
                    Gl.TexSubImage3D(TextureTarget.Texture2dArray, 0, 0, 0, layer, Width, Height, 1,
                        PixelFormat.Rgba, PixelType.UnsignedByte, h.AddrOfPinnedObject());
                }
                finally { h.Free(); }
            }

            Gl.GenerateMipmap(TextureTarget.Texture2dArray);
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
            if (_normalDepth != 0) { Gl.DeleteTextures(_normalDepth); _normalDepth = 0; }
            LayerCount = 0;
            Width = Height = 0;
            Settings = null;
        }

        public void Dispose() => DeleteTextures();
    }
}
