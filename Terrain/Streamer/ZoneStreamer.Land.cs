using Common;
using OpenGL;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Terrain.Edit;
using Terrain.Loader2;

namespace Terrain.Streamer
{
    /// <summary>
    /// # 강과 일군 땅
    /// 존을 읽을 때 강의 수면(`River`)과 게임이 일군 땅(`IWorkedLand`, 논밭)에 맞춰 땅을 닦고, 땅 셰이더와 풀이 읽을 그림을 존마다 한 장 올린다
    ///
    /// ## 닦는 때
    /// - 존을 읽을 때 : 원본 고도를 읽은 스레드가 바로 닦는다. 닦지 않은 땅이 화면에 보이지 않는다
    /// - 논밭을 만들거나 지웠을 때, 강의 지도를 처음 만들었을 때 : 올라와 있는 존을 가까운 것부터 하나씩, 백그라운드에서 원본을 다시 읽어 닦는다
    ///
    /// > 원본 고도 파일은 고치지 않는다. 곡괭이로 판 것(`.edit`)은 닦은 땅 위에 더한다
    /// ! 메인 스레드 전용. 백그라운드에서는 `ShapeGround` 와 `BakeLand` 만 부른다
    /// </summary>
    public partial class ZoneStreamer
    {
        // ── 상수 ─────────────────────────────────────────────────────

        public const int LAND_PICTURE_PIXELS = Constants.TERRAIN_ZONE_SIZE * 2 + 1;  // 일군 땅 그림 한 변의 텍셀 수 (0.5 m 간격)
        private const int LAND_MIP_LEVELS = 10;     // 그 그림의 밉 수 (513 -> 1)

        // ── 구조체 ───────────────────────────────────────────────────

        /// <summary>존 하나의 일군 땅.</summary>
        private sealed class LandState
        {
            public int GroundVersion;       // 땅을 닦을 때의 버전 (`GetGroundVersion`, 0 = 닦지 않음)
            public int PictureVersion;      // 그림을 그릴 때의 일군 땅 버전
            public uint TexId;              // 그림 (RGBA8). 0 = 아직 만들지 않음
            public ulong Handle;            // bindless 핸들
            public bool HasPicture;         // 그림에 그린 것이 있는가. 없으면 핸들을 주지 않는다
        }

        /// <summary>백그라운드에서 만든 것.</summary>
        private sealed class LandBake
        {
            public int Zx;                  // 존 X
            public int Zy;                  // 존 Y
            public ZoneCachedTile Tile;     // 부탁할 때의 존
            public int Version;             // 일군 땅 버전 (0 = 없음)
            public int GroundVersion;       // 땅의 버전 (`GetGroundVersion`)
            public float[] Heights;         // 닦은 고도 (null = 땅은 이미 맞다)
            public byte[] Picture;          // 일군 땅 그림 (null = 그릴 것 없음)
        }

        // ── 멤버 ─────────────────────────────────────────────────────

        private readonly Dictionary<ZoneCachedTile, LandState> _landStates
            = new Dictionary<ZoneCachedTile, LandState>();          // 존 → 일군 땅
        private Task<LandBake> _landTask;                          // 백그라운드에서 하는 일 (null = 없음)

        // ── 속성 ─────────────────────────────────────────────────────

        /// <summary>게임이 일군 땅 (논밭). null 이면 닦지 않는다. 첫 `Update` 전에 넣는다</summary>
        public IWorkedLand Land { get; set; }

        /// <summary>강의 수면과 놓은 길에 맞춰 땅을 다듬는 것. null 이면 다듬지 않는다. 첫 `Update` 전에 넣는다</summary>
        public IZoneShaper Shaper { get; set; }

        // ── 공개 함수 ────────────────────────────────────────────────

        /// <summary>존의 일군 땅 그림의 bindless 핸들. 그림이 없거나 존이 없으면 0.</summary>
        public ulong GetLandHandle(int zx, int zy)
        {
            return TryGetZone((zx, zy), out ZoneCachedTile tile) && _landStates.TryGetValue(tile, out LandState state) && state.HasPicture ? state.Handle : 0UL;
        }

        /// <summary>일군 땅 그림이 바뀔 때마다 달라지는 값. 게임이 손댄 적이 없는 존은 0.</summary>
        public int GetLandVersion(int zx, int zy)
        {
            return TryGetZone((zx, zy), out ZoneCachedTile tile) && _landStates.TryGetValue(tile, out LandState state) ? state.PictureVersion : 0;
        }

        /// <summary>일군 땅이나 강이 바뀐 존의 땅과 그림을 새로 한다. 프레임에 한 번 부른다 (메인 스레드, GL 컨텍스트).</summary>
        public void UpdateLand()
        {
            if (Land == null && Shaper == null) return;

            if (_landTask != null)
            {
                if (!_landTask.IsCompleted) return;
                if (_landTask.IsFaulted) Console.WriteLine($"[ZoneStreamer] 일군 땅을 만들지 못함: {_landTask.Exception.InnerException}");
                else ApplyLandBake(_landTask.Result);
                _landTask = null;
                return;     // 한 프레임에 올리는 일 하나만 한다
            }

            // 가까운 존부터 본다
            for (int radius = 0; radius <= RADIUS_NORMAL; radius++)
                for (int dy = -radius; dy <= radius; dy++)
                    for (int dx = -radius; dx <= radius; dx++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != radius) continue;

                        int zx = _currentZoneX + dx, zy = _currentZoneY + dy;
                        IWorkedZone worked = Land?.Find(zx, zy);
                        int ground = GetGroundVersion(zx, zy, worked);
                        if (ground == 0 || !_cache.TryGetValue((zx, zy), out ZoneCachedTile tile) || tile.ElevTexId == 0) continue;

                        LandState state = GetLandState(tile);
                        bool needsGround = state.GroundVersion != ground && tile.ElevCpuData != null;
                        if (!needsGround && state.PictureVersion == (worked?.Version ?? 0)) continue;

                        _landTask = Task.Run(() => BakeLand(zx, zy, tile, worked, ground, needsGround));
                        return;
                    }
        }

        // ── 비공개 함수 ──────────────────────────────────────────────

        /// <summary>존의 일군 땅과 강, 길이 바뀌면 달라지는 값. 모두 없으면 0</summary>
        private int GetGroundVersion(int zx, int zy, IWorkedZone worked)
        {
            int land = worked?.Version ?? 0, shape = Shaper?.GetVersion(zx, zy) ?? 0;
            if (land == 0 && shape == 0) return 0;

            int mixed = unchecked(shape * 16777619 + land);
            return mixed == 0 ? 1 : mixed;
        }

        /// <summary>
        /// 막 읽은 원본 고도를 강의 수면, 길, 일군 땅에 맞춰 닦는다. 어느 스레드에서 불러도 된다.
        /// </summary>
        /// <param name="heights">원본 고도. 그 자리에서 고친다</param>
        /// <param name="version">닦은 땅의 버전 (`GetGroundVersion`). 닦지 않았으면 0</param>
        /// <returns>바뀐 범위. 바뀐 것이 없으면 비어 있다</returns>
        private TexelRect ShapeGround(int zx, int zy, float[] heights, out int version)
        {
            IWorkedZone worked = Land?.Find(zx, zy);
            version = GetGroundVersion(zx, zy, worked);
            return version == 0 || heights.Length != EDIT_TILE_SIZE * EDIT_TILE_SIZE ? TexelRect.Empty : ShapeGround(zx, zy, heights, worked);
        }

        /// <summary>강과 길을 먼저 다듬고 일군 땅을 닦는다. 배미의 바닥은 저장된 높이라 강이 바꾸지 않는다. `PackHeightField` 와 차례가 같아야 한다</summary>
        private TexelRect ShapeGround(int zx, int zy, float[] heights, IWorkedZone worked)
        {
            TexelRect rect = Shaper != null ? Shaper.Shape(heights, zx, zy) : TexelRect.Empty;
            return worked == null ? rect : rect.Union(worked.Shape(heights, zx, zy));
        }

        /// <summary>닦은 땅을 올린 존을 적고, 닦은 곳의 법선을 고친다. 존을 캐시에 넣은 바로 뒤에 부른다.</summary>
        private void RegisterGround(int zx, int zy, ZoneCachedTile tile, int version, TexelRect rect)
        {
            if (version == 0) return;

            GetLandState(tile).GroundVersion = version;
            if (rect.IsEmpty) return;
            PatchNormal(zx, zy, tile, rect);
            PatchNeighborStrips(zx, zy, rect);
        }

        /// <summary>(백그라운드) 존 하나의 땅과 그림을 만든다.</summary>
        private LandBake BakeLand(int zx, int zy, ZoneCachedTile tile, IWorkedZone worked, int ground, bool needsGround)
        {
            LandBake bake = new LandBake
            {
                Zx = zx,
                Zy = zy,
                Tile = tile,
                Version = worked?.Version ?? 0,
                GroundVersion = ground,
                Picture = worked?.Draw(zx, zy),
            };
            if (!needsGround) return bake;

            int size = _elevFormat.GetExpectedFileSize();
            byte[] bytes = _elevPackReader.RentAndRead(zx, zy);
            if (bytes == null) return bake;
            float[] heights = new float[size / sizeof(float)];
            System.Buffer.BlockCopy(bytes, 0, heights, 0, size);
            ArrayPool<byte>.Shared.Return(bytes);

            ShapeGround(zx, zy, heights, worked);
            bake.Heights = heights;
            return bake;
        }

        /// <summary>백그라운드에서 만든 것을 올린다. 그사이 존이 내려갔으면 버린다.</summary>
        private void ApplyLandBake(LandBake bake)
        {
            if (!_cache.TryGetValue((bake.Zx, bake.Zy), out ZoneCachedTile tile) || tile != bake.Tile || tile.ElevTexId == 0) return;

            LandState state = GetLandState(tile);
            if (bake.Heights != null && tile.ElevCpuData != null) ReplaceGround(bake.Zx, bake.Zy, tile, bake.Heights);
            state.GroundVersion = bake.GroundVersion;
            state.PictureVersion = bake.Version;
            state.HasPicture = bake.Picture != null;
            if (state.HasPicture) UploadLandPicture(state, bake.Picture);
        }

        /// <summary>올라와 있는 존의 땅을 통째로 바꾼다. 곡괭이로 판 것은 다시 더한다.</summary>
        private void ReplaceGround(int zx, int zy, ZoneCachedTile tile, float[] heights)
        {
            float[] target = tile.ElevCpuData;
            float[] delta = _editStore != null && _editStore.TryGet(zx, zy, out ZoneEditData edits) ? edits.Delta : null;
            float low = float.MaxValue, high = float.MinValue;
            for (int i = 0; i < target.Length; i++)
            {
                float height = delta != null ? heights[i] + delta[i] : heights[i];
                target[i] = height;
                if (height < low) low = height;
                if (height > high) high = height;
            }
            tile.AABB.Min.z = low;
            tile.AABB.Max.z = high;

            TexelRect all = new TexelRect(0, 0, EDIT_TILE_SIZE - 1, EDIT_TILE_SIZE - 1);
            UploadElevRect(tile, all);
            PatchNormal(zx, zy, tile, all);
            PatchNeighborStrips(zx, zy, all);
            RebuildErrorMap(tile);
        }

        private LandState GetLandState(ZoneCachedTile tile)
        {
            if (!_landStates.TryGetValue(tile, out LandState state)) _landStates.Add(tile, state = new LandState());
            return state;
        }

        private static void UploadLandPicture(LandState state, byte[] picture)
        {
            const int SIZE = LAND_PICTURE_PIXELS;
            if (state.TexId == 0)
            {
                state.TexId = Gl.GenTexture();
                Gl.BindTexture(TextureTarget.Texture2d, state.TexId);
                Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, Gl.CLAMP_TO_EDGE);
                Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, Gl.CLAMP_TO_EDGE);
                Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter, Gl.LINEAR_MIPMAP_LINEAR);
                Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter, Gl.LINEAR);
                Gl.TexStorage2D(TextureTarget.Texture2d, LAND_MIP_LEVELS, InternalFormat.Rgba8, SIZE, SIZE);
                state.Handle = MakeResident(state.TexId);
            }

            Gl.BindBuffer(BufferTarget.PixelUnpackBuffer, 0);
            Gl.BindTexture(TextureTarget.Texture2d, state.TexId);
            GCHandle pin = GCHandle.Alloc(picture, GCHandleType.Pinned);
            try
            {
                Gl.TexSubImage2D(TextureTarget.Texture2d, 0, 0, 0, SIZE, SIZE, PixelFormat.Rgba, PixelType.UnsignedByte, pin.AddrOfPinnedObject());
            }
            finally { pin.Free(); }
            Gl.GenerateMipmap(TextureTarget.Texture2d);
            Gl.BindTexture(TextureTarget.Texture2d, 0);
        }

        /// <summary>존 해제 시 일군 땅의 그림을 함께 해제한다 (ReleaseGpu 에서 호출).</summary>
        private void ReleaseLand(ZoneCachedTile tile)
        {
            if (tile == null || !_landStates.TryGetValue(tile, out LandState state)) return;

            DeleteLandPicture(state);
            _landStates.Remove(tile);
        }

        /// <summary>모든 일군 땅의 그림을 해제한다. 백그라운드에서 pack 을 읽는 일이 있으면 끝나기를 기다린다 (Dispose 에서 호출).</summary>
        private void DisposeLand()
        {
            try { _landTask?.Wait(); }
            catch (AggregateException ex) { Console.WriteLine($"[ZoneStreamer] 일군 땅을 만들지 못함: {ex.InnerException}"); }
            _landTask = null;
            foreach (LandState state in _landStates.Values) DeleteLandPicture(state);
            _landStates.Clear();
        }

        private static void DeleteLandPicture(LandState state)
        {
            if (state.Handle != 0) Gl.MakeTextureHandleNonResidentARB(state.Handle);
            if (state.TexId != 0) Gl.DeleteTextures(state.TexId);
        }
    }
}