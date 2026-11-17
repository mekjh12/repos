using Common;
using OpenGL;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Terrain.Loader2;

namespace Terrain.Streamer
{
    public class BaseStreamer
    {
        protected readonly TileFormat _format;              // 타일 포맷
        protected readonly int _worldTileSize;              // 타일의 크기 

        /// <summary>현재 좌표에서의 타일 캐시</summary>
        protected readonly Dictionary<(int, int), CachedTile> _cache = new Dictionary<(int, int), CachedTile>();

        protected class CachedTile
        {
            public uint TextureId;          // [필수] 텍스처 ID
            public ulong Handle;            // [필수] 텍스처 핸들
            public AABB3f AABB;             // [필수] 타일의 AABB
            public float[] CpuData;         // [선택] 텍스처 실수형 배열, 포맷에 따라 사용하는 배열이 다름
            public byte[] CpuDataBytes;     // [선택] 텍스처 바이트형 배열
        }

        public BaseStreamer(TileFormat format, int worldTileSize)
        {
            _worldTileSize = worldTileSize;
            _format = format;
        }

        protected uint CreateTexture(TileFormat format)
        {
            uint texId = Gl.GenTexture();
            int tileSize = (int)format.TileSize;

            Gl.BindTexture(TextureTarget.Texture2d, texId);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, Gl.CLAMP_TO_EDGE);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, Gl.CLAMP_TO_EDGE);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter, Gl.LINEAR);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter, Gl.LINEAR);
            Gl.TexStorage2D(TextureTarget.Texture2d, 1, format.InternalFormat, tileSize, tileSize);
            Gl.BindTexture(TextureTarget.Texture2d, 0);

            return texId;
        }


        protected void UploadToGpu(uint texId, byte[] raw)
        {
            int tileSize = (int)_format.TileSize;
            bool isFloat32 = _format.InternalFormat == InternalFormat.R32f;

            Gl.BindTexture(TextureTarget.Texture2d, texId);

            if (isFloat32)
            {
                int count = raw.Length / 4;
                float[] f32 = ArrayPool<float>.Shared.Rent(count);  // 풀에서 빌림
                try
                {
                    System.Buffer.BlockCopy(raw, 0, f32, 0, raw.Length);
                    var h = GCHandle.Alloc(f32, GCHandleType.Pinned);
                    try
                    {
                        Gl.TexSubImage2D(TextureTarget.Texture2d, 0,
                            0, 0, tileSize, tileSize,
                            _format.PixelFormat, PixelType.Float,
                            h.AddrOfPinnedObject());
                    }
                    finally { h.Free(); }
                }
                finally
                {
                    ArrayPool<float>.Shared.Return(f32);  // GPU 업로드 후 즉시 반납
                }
            }
            else
            {
                Gl.PixelStore(PixelStoreParameter.UnpackAlignment, 1);
                var h = GCHandle.Alloc(raw, GCHandleType.Pinned);
                try
                {
                    Gl.TexSubImage2D(TextureTarget.Texture2d, 0,
                        0, 0, tileSize, tileSize,
                        _format.PixelFormat, PixelType.UnsignedByte,
                        h.AddrOfPinnedObject());
                }
                finally { h.Free(); }
                Gl.PixelStore(PixelStoreParameter.UnpackAlignment, 4);
            }

            Gl.BindTexture(TextureTarget.Texture2d, 0);
        }


        // ── 공개 API ───────────────────────────
        public float? SampleHeight(int tileX, int tileY, float localX, float localY)
        {
            if (!_cache.TryGetValue((tileX, tileY), out var tile)
                || tile.CpuData == null) return null;

            int size = (int)_format.TileSize;
            if (size < 2) return null;

            // 가장자리 반 텍셀은 GPU 텍스처(CLAMP_TO_EDGE)와 같게 가장자리 텍셀로 고정한다.
            // (예전: null 을 돌려줘서 타일 경계 ±반 텍셀 띠의 높이를 구할 수 없었음)
            float texelX = ClampSampleTexel(localX - 0.5f, 0f, size - 1);
            float texelY = ClampSampleTexel(localY - 0.5f, 0f, size - 1);

            int ix = Math.Min((int)Math.Floor(texelX), size - 2);   // 오른쪽/아래 끝은 마지막 칸의 s=1
            int iy = Math.Min((int)Math.Floor(texelY), size - 2);
            float s = texelX - ix;
            float t = texelY - iy;

            float h00 = tile.CpuData[iy * size + ix];
            float h10 = tile.CpuData[iy * size + ix + 1];
            float h01 = tile.CpuData[(iy + 1) * size + ix];
            float h11 = tile.CpuData[(iy + 1) * size + ix + 1];

            return (h00 * (1 - s) + h10 * s) * (1 - t)
                 + (h01 * (1 - s) + h11 * s) * t;
        }

        private static float ClampSampleTexel(float v, float lo, float hi)
            => v < lo ? lo : (v > hi ? hi : v);

        public void GetTileCoord(float worldX, float worldY, out int tileX, out int tileY)
        {
            tileX = (int)Math.Floor(worldX / _worldTileSize);
            tileY = (int)Math.Floor(worldY / _worldTileSize);
        }

    }
}