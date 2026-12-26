using Common.Abstractions;
using OpenGL;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Terrain.Loader2;

namespace Terrain.Streamer
{
    /// <summary>
    /// # 마당 마스크
    /// 구조물 둘레의 다져진 흙바닥(마당, 고샅)을 존마다 R8 257×257 텍스처 한 장에 담는다. 지형과 풀 셰이더가 함께 읽는다
    ///
    /// - 내용은 `GroundCover` 가 채운다. 구조물이 바뀐 존만 다시 그린다 (`IGroundCover.GetVersion`)
    /// - 한 프레임에 존 하나만 그린다. 마을이 한꺼번에 나타나도 끊기지 않는다
    /// - 흙이 있는 존에만 텍스처를 만든다 (없으면 핸들 0)
    ///
    /// > 편집 마스크(ZoneStreamer.EditMask.cs)와 같은 방식으로 `ZoneCachedTile` 을 키로 보관하고 함께 해제한다
    /// ! 메인 스레드 전용
    /// </summary>
    public partial class ZoneStreamer
    {
        // ── 구조체 ───────────────────────────────────────────────────

        /// <summary>존 하나의 마당 마스크.</summary>
        private sealed class YardMaskTexture
        {
            public uint TexId;      // 텍스처 ID (R8, LINEAR). 0 = 아직 만들지 않음
            public ulong Handle;    // bindless 핸들
            public int Version;     // 그릴 때의 구조물 버전
            public bool HasSoil;    // 흙이 있는가. 없으면 핸들을 주지 않는다
        }

        // ── 멤버 ─────────────────────────────────────────────────────

        private readonly Dictionary<ZoneCachedTile, YardMaskTexture> _yardMasks
            = new Dictionary<ZoneCachedTile, YardMaskTexture>();    // 존 → 마당 마스크
        private readonly byte[] _yardBuf = new byte[EDIT_TILE_SIZE * EDIT_TILE_SIZE];   // 그리는 그림 (재사용)

        // ── 속성 ─────────────────────────────────────────────────────

        /// <summary>마당과 고샅을 알려 주는 것. null 이면 흙바닥을 그리지 않는다</summary>
        public IGroundCover GroundCover { get; set; }

        // ── 공개 함수 ────────────────────────────────────────────────

        /// <summary>존 마당 마스크 bindless 핸들. 흙이 없거나 존이 없으면 0.</summary>
        public ulong GetYardMaskHandle(int zx, int zy)
        {
            return TryGetZone((zx, zy), out ZoneCachedTile tile) && _yardMasks.TryGetValue(tile, out YardMaskTexture mask) && mask.HasSoil
                ? mask.Handle : 0UL;
        }

        /// <summary>마당 마스크를 다시 그릴 때마다 달라지는 값. 구조물이 없던 존은 0.</summary>
        public int GetYardVersion(int zx, int zy)
        {
            return TryGetZone((zx, zy), out ZoneCachedTile tile) && _yardMasks.TryGetValue(tile, out YardMaskTexture mask) ? mask.Version : 0;
        }

        /// <summary>구조물이 바뀐 존 하나의 마당을 다시 그린다. 프레임에 한 번 부른다 (메인 스레드, GL 컨텍스트).</summary>
        public void UpdateYardMasks()
        {
            if (GroundCover == null) return;

            // 가까운 존부터 본다
            for (int radius = 0; radius <= RADIUS_NORMAL; radius++)
                for (int dy = -radius; dy <= radius; dy++)
                    for (int dx = -radius; dx <= radius; dx++)
                    {
                        if (System.Math.Max(System.Math.Abs(dx), System.Math.Abs(dy)) != radius) continue;

                        int zx = _currentZoneX + dx, zy = _currentZoneY + dy;
                        if (!_cache.TryGetValue((zx, zy), out ZoneCachedTile tile) || tile.ElevTexId == 0) continue;

                        int version = GroundCover.GetVersion(zx, zy);
                        bool isKnown = _yardMasks.TryGetValue(tile, out YardMaskTexture mask);
                        if ((isKnown ? mask.Version : 0) == version) continue;      // 구조물이 없는 존의 버전은 0 이다

                        DrawYardMask(zx, zy, tile, mask, version);
                        return;
                    }
        }

        // ── 비공개 함수 ──────────────────────────────────────────────

        /// <summary>존 하나의 마당을 그려 텍스처에 올린다. mask 가 null 이면 새로 만든다.</summary>
        private void DrawYardMask(int zx, int zy, ZoneCachedTile tile, YardMaskTexture mask, int version)
        {
            if (mask == null)
            {
                mask = new YardMaskTexture();
                _yardMasks.Add(tile, mask);
            }
            mask.Version = version;
            mask.HasSoil = GroundCover.FillYards(zx, zy, _yardBuf, EDIT_TILE_SIZE);
            if (!mask.HasSoil) return;

            if (mask.TexId == 0)
            {
                mask.TexId = CreateEditMaskTexture();
                mask.Handle = MakeResident(mask.TexId);
            }

            Gl.BindBuffer(BufferTarget.PixelUnpackBuffer, 0);
            Gl.PixelStore((PixelStoreParameter)Gl.UNPACK_ALIGNMENT, 1);
            Gl.BindTexture(TextureTarget.Texture2d, mask.TexId);
            GCHandle pin = GCHandle.Alloc(_yardBuf, GCHandleType.Pinned);
            try
            {
                Gl.TexSubImage2D(TextureTarget.Texture2d, 0, 0, 0, EDIT_TILE_SIZE, EDIT_TILE_SIZE,
                    PixelFormat.Red, PixelType.UnsignedByte, pin.AddrOfPinnedObject());
            }
            finally { pin.Free(); }
            Gl.BindTexture(TextureTarget.Texture2d, 0);
            Gl.PixelStore((PixelStoreParameter)Gl.UNPACK_ALIGNMENT, 4);
        }

        /// <summary>존 해제 시 마스크를 함께 해제한다 (ReleaseGpu 에서 호출).</summary>
        private void ReleaseYardMask(ZoneCachedTile tile)
        {
            if (tile == null || !_yardMasks.TryGetValue(tile, out YardMaskTexture mask)) return;

            DeleteYardMask(mask);
            _yardMasks.Remove(tile);
        }

        /// <summary>모든 마스크를 해제한다 (Dispose 에서 호출).</summary>
        private void DisposeYardMask()
        {
            foreach (YardMaskTexture mask in _yardMasks.Values) DeleteYardMask(mask);
            _yardMasks.Clear();
        }

        private static void DeleteYardMask(YardMaskTexture mask)
        {
            if (mask.Handle != 0) Gl.MakeTextureHandleNonResidentARB(mask.Handle);
            if (mask.TexId != 0) Gl.DeleteTextures(mask.TexId);
        }
    }
}