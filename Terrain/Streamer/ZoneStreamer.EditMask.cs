using OpenGL;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Terrain.Edit;
using Terrain.Loader2;

namespace Terrain.Streamer
{
    /// <summary>
    /// 편집 마스크 (파거나 올린 곳 = 흙색). 존마다 R8 257×257 텍스처 한 장.
    /// 값 = min(1, |델타| × EDIT_MASK_GAIN). 셰이더가 이 값만큼 지면색을 흙색으로 덮는다.
    ///
    /// 편집이 일어난 존에서만 지연 생성한다 (없으면 핸들 0 = 흙색 없음).
    /// 오차 맵(ZoneStreamer.ErrorMap.cs)처럼 ZoneCachedTile 객체를 키로 보관하고,
    /// ReleaseGpu / Dispose 에서 함께 해제한다.
    /// 마스크는 델타에서 만들어지므로 저장 파일을 늘리지 않는다 (읽어올 때 델타로 복원).
    /// 메인 스레드 전용.
    /// </summary>
    public partial class ZoneStreamer
    {
        // ── 상수 ─────────────────────────────────────────────────────

        private const float EDIT_MASK_GAIN = 10f;           // 델타(m) → 마스크 배율 (0.1m 이상 바뀌면 완전한 흙색)

        // ── 구조체 ───────────────────────────────────────────────────

        /// <summary>존 하나의 편집 마스크 텍스처.</summary>
        private sealed class EditMaskTexture
        {
            public uint TexId;      // 텍스처 ID (R8, LINEAR)
            public ulong Handle;    // bindless 핸들
        }

        // ── 멤버 ─────────────────────────────────────────────────────

        private readonly Dictionary<ZoneCachedTile, EditMaskTexture> _editMasks
            = new Dictionary<ZoneCachedTile, EditMaskTexture>();  // 존 → 편집 마스크
        private byte[] _editMaskBuf;                            // 바뀐 사각형을 마스크 값으로 바꿔 담는 임시 버퍼 (재사용)

        // ── 공개 함수 ────────────────────────────────────────────────

        /// <summary>존 편집 마스크 bindless 핸들. 편집된 적 없거나 존이 없으면 0.</summary>
        public ulong GetEditMaskHandle(int zx, int zy)
        {
            return TryGetZone((zx, zy), out ZoneCachedTile tile) && _editMasks.TryGetValue(tile, out EditMaskTexture mask)
                ? mask.Handle : 0UL;
        }

        // ── 비공개 함수 ──────────────────────────────────────────────

        /// <summary>
        /// 델타의 바뀐 사각형을 마스크 값으로 바꿔 텍스처에 올린다.
        /// 텍스처가 없으면 만들고(전체 0으로 채움) 핸들을 발급한다.
        /// FlushEditUploads 에서 고도 업로드와 같은 범위로 부른다.
        /// </summary>
        private void UploadEditMaskRect(ZoneCachedTile tile, ZoneEditData data, TexelRect rect)
        {
            if (rect.IsEmpty) return;

            // 처음 만들 때는 전체를 델타로 채운다 (이미 편집된 값이 있을 수 있다)
            if (!_editMasks.TryGetValue(tile, out EditMaskTexture mask))
            {
                uint texId = CreateEditMaskTexture();
                ulong handle = MakeResident(texId);
                if (handle == 0)
                {
                    Gl.DeleteTextures(texId);
                    return;
                }
                mask = new EditMaskTexture { TexId = texId, Handle = handle };
                _editMasks[tile] = mask;
                rect = new TexelRect(0, 0, EDIT_TILE_SIZE - 1, EDIT_TILE_SIZE - 1);
            }

            // 델타 → 마스크 값 (0~255). 버퍼는 사각형 크기에 맞춰 줄 간격 없이 채운다.
            int width = rect.Width;
            int height = rect.Height;
            if (_editMaskBuf == null) _editMaskBuf = new byte[EDIT_TILE_SIZE * EDIT_TILE_SIZE];

            float[] delta = data.Delta;
            int n = 0;
            for (int y = rect.MinY; y <= rect.MaxY; y++)
            {
                int row = y * EDIT_TILE_SIZE;
                for (int x = rect.MinX; x <= rect.MaxX; x++)
                {
                    float v = System.Math.Abs(delta[row + x]) * EDIT_MASK_GAIN;
                    _editMaskBuf[n++] = (byte)(v >= 1f ? 255 : (int)(v * 255f + 0.5f));
                }
            }

            Gl.BindBuffer(BufferTarget.PixelUnpackBuffer, 0);
            Gl.PixelStore((PixelStoreParameter)Gl.UNPACK_ALIGNMENT, 1);

            Gl.BindTexture(TextureTarget.Texture2d, mask.TexId);
            GCHandle pin = GCHandle.Alloc(_editMaskBuf, GCHandleType.Pinned);
            try
            {
                Gl.TexSubImage2D(TextureTarget.Texture2d, 0,
                    rect.MinX, rect.MinY, width, height,
                    PixelFormat.Red, PixelType.UnsignedByte, pin.AddrOfPinnedObject());
            }
            finally { pin.Free(); }
            Gl.BindTexture(TextureTarget.Texture2d, 0);

            Gl.PixelStore((PixelStoreParameter)Gl.UNPACK_ALIGNMENT, 4);
        }

        /// <summary>마스크 텍스처 한 장을 만든다 (R8, LINEAR, CLAMP_TO_EDGE, 전체 0).</summary>
        private uint CreateEditMaskTexture()
        {
            uint texId = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2d, texId);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, Gl.CLAMP_TO_EDGE);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, Gl.CLAMP_TO_EDGE);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter, Gl.LINEAR);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter, Gl.LINEAR);
            Gl.TexStorage2D(TextureTarget.Texture2d, 1, InternalFormat.R8, EDIT_TILE_SIZE, EDIT_TILE_SIZE);
            Gl.BindTexture(TextureTarget.Texture2d, 0);
            return texId;
        }

        /// <summary>존 해제 시 마스크를 함께 해제한다 (ReleaseGpu 에서 호출).</summary>
        private void ReleaseEditMask(ZoneCachedTile tile)
        {
            if (tile == null || !_editMasks.TryGetValue(tile, out EditMaskTexture mask)) return;

            if (mask.Handle != 0) Gl.MakeTextureHandleNonResidentARB(mask.Handle);
            Gl.DeleteTextures(mask.TexId);
            _editMasks.Remove(tile);
        }

        /// <summary>모든 마스크를 해제한다 (Dispose 에서 호출).</summary>
        private void DisposeEditMask()
        {
            foreach (EditMaskTexture mask in _editMasks.Values)
            {
                if (mask.Handle != 0) Gl.MakeTextureHandleNonResidentARB(mask.Handle);
                Gl.DeleteTextures(mask.TexId);
            }
            _editMasks.Clear();
            _editMaskBuf = null;
        }
    }
}