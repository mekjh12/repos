using OpenGL;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Terrain.Edit;
using Terrain.Farm;
using Terrain.Loader2;

namespace Terrain.Streamer
{
    /// <summary>
    /// # 강과 논밭
    /// 존을 읽을 때 강의 수면(`River`)과 배미(`FarmGround.Shape`)에 맞춰 땅을 닦고, 땅 셰이더와 풀이 읽을 논밭 그림을 존마다 한 장 올린다
    ///
    /// ## 닦는 때
    /// - 존을 읽을 때 : 원본 고도를 읽은 스레드가 바로 닦는다. 닦지 않은 땅이 화면에 보이지 않는다
    /// - 논밭을 만들거나 지웠을 때, 강의 지도를 처음 만들었을 때 : 올라와 있는 존을 가까운 것부터 하나씩, 백그라운드에서 원본을 다시 읽어 닦는다
    ///
    /// > 원본 고도 파일은 고치지 않는다. 곡괭이로 판 것(`.edit`)은 닦은 땅 위에 더한다
    /// ! 메인 스레드 전용. 백그라운드에서는 `ShapeGround` 와 `BakeFarm` 만 부른다
    /// </summary>
    public partial class ZoneStreamer
    {
        // ── 상수 ─────────────────────────────────────────────────────

        private const int FARM_MIP_LEVELS = 10;     // 논밭 그림의 밉 수 (513 -> 1)

        // ── 구조체 ───────────────────────────────────────────────────

        /// <summary>존 하나의 논밭.</summary>
        private sealed class ZoneFarmState
        {
            public int GroundVersion;       // 땅을 닦을 때의 버전 (`GetGroundVersion`, 0 = 닦지 않음)
            public int PictureVersion;      // 그림을 그릴 때의 논밭 버전
            public uint TexId;              // 그림 (RGBA8). 0 = 아직 만들지 않음
            public ulong Handle;            // bindless 핸들
            public bool HasFarm;            // 그림에 논밭이 있는가. 없으면 핸들을 주지 않는다
        }

        /// <summary>백그라운드에서 만든 것.</summary>
        private sealed class FarmBake
        {
            public int Zx;                  // 존 X
            public int Zy;                  // 존 Y
            public ZoneCachedTile Tile;     // 부탁할 때의 존
            public int Version;             // 논밭 버전 (0 = 논밭 없음)
            public int GroundVersion;       // 땅의 버전 (`GetGroundVersion`)
            public float[] Heights;         // 닦은 고도 (null = 땅은 이미 맞다)
            public byte[] Picture;          // 논밭 그림 (null = 논밭 없음)
        }

        // ── 멤버 ─────────────────────────────────────────────────────

        private readonly Dictionary<ZoneCachedTile, ZoneFarmState> _farmStates
            = new Dictionary<ZoneCachedTile, ZoneFarmState>();      // 존 → 논밭
        private Task<FarmBake> _farmTask;                           // 백그라운드에서 하는 일 (null = 없음)

        // ── 속성 ─────────────────────────────────────────────────────

        /// <summary>월드의 논밭. null 이면 땅을 닦지 않는다. 첫 `Update` 전에 넣는다</summary>
        public FarmStore Farms { get; set; }

        /// <summary>강의 수면에 맞춰 땅을 다듬는 것. null 이면 다듬지 않는다. 첫 `Update` 전에 넣는다</summary>
        public IZoneShaper River { get; set; }

        // ── 공개 함수 ────────────────────────────────────────────────

        /// <summary>존의 논밭 그림 bindless 핸들. 논밭이 없거나 존이 없으면 0.</summary>
        public ulong GetFarmHandle(int zx, int zy)
        {
            return TryGetZone((zx, zy), out ZoneCachedTile tile) && _farmStates.TryGetValue(tile, out ZoneFarmState state) && state.HasFarm ? state.Handle : 0UL;
        }

        /// <summary>논밭 그림이 바뀔 때마다 달라지는 값. 논밭이 닿은 적이 없는 존은 0.</summary>
        public int GetFarmVersion(int zx, int zy)
        {
            return TryGetZone((zx, zy), out ZoneCachedTile tile) && _farmStates.TryGetValue(tile, out ZoneFarmState state) ? state.PictureVersion : 0;
        }

        /// <summary>논밭이나 강이 바뀐 존의 땅과 그림을 새로 한다. 프레임에 한 번 부른다 (메인 스레드, GL 컨텍스트).</summary>
        public void UpdateFarms()
        {
            if (Farms == null && River == null) return;

            if (_farmTask != null)
            {
                if (!_farmTask.IsCompleted) return;
                if (_farmTask.IsFaulted) Console.WriteLine($"[ZoneStreamer] 논밭을 만들지 못함: {_farmTask.Exception.InnerException}");
                else ApplyFarmBake(_farmTask.Result);
                _farmTask = null;
                return;     // 한 프레임에 올리는 일 하나만 한다
            }

            // 가까운 존부터 본다
            for (int radius = 0; radius <= RADIUS_NORMAL; radius++)
                for (int dy = -radius; dy <= radius; dy++)
                    for (int dx = -radius; dx <= radius; dx++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != radius) continue;

                        int zx = _currentZoneX + dx, zy = _currentZoneY + dy;
                        ZoneFarm farm = Farms?.Find(zx, zy);
                        int ground = GetGroundVersion(zx, zy, farm);
                        if (ground == 0 || !_cache.TryGetValue((zx, zy), out ZoneCachedTile tile) || tile.ElevTexId == 0) continue;

                        ZoneFarmState state = GetFarmState(tile);
                        bool needsGround = state.GroundVersion != ground && tile.ElevCpuData != null;
                        if (!needsGround && state.PictureVersion == (farm?.Version ?? 0)) continue;

                        _farmTask = Task.Run(() => BakeFarm(zx, zy, tile, farm, ground, needsGround));
                        return;
                    }
        }

        // ── 비공개 함수 ──────────────────────────────────────────────

        /// <summary>존의 땅에 닿는 논밭과 강이 바뀌면 달라지는 값. 둘 다 없으면 0</summary>
        private int GetGroundVersion(int zx, int zy, ZoneFarm farm)
        {
            return (farm?.Version ?? 0) * 2 + (River != null && River.Touches(zx, zy) ? 1 : 0);
        }

        /// <summary>
        /// 막 읽은 원본 고도를 강의 수면과 배미에 맞춰 닦는다. 어느 스레드에서 불러도 된다.
        /// </summary>
        /// <param name="heights">원본 고도. 그 자리에서 고친다</param>
        /// <param name="version">닦은 땅의 버전 (`GetGroundVersion`). 닦지 않았으면 0</param>
        /// <returns>바뀐 범위. 바뀐 것이 없으면 비어 있다</returns>
        private TexelRect ShapeGround(int zx, int zy, float[] heights, out int version)
        {
            ZoneFarm farm = Farms?.Find(zx, zy);
            version = GetGroundVersion(zx, zy, farm);
            return version == 0 || heights.Length != EDIT_TILE_SIZE * EDIT_TILE_SIZE ? TexelRect.Empty : ShapeGround(zx, zy, heights, farm, version);
        }

        /// <summary>강을 먼저 다듬고 배미를 닦는다. 배미의 바닥은 저장된 높이라 강이 바꾸지 않는다. `PackHeightField` 와 차례가 같아야 한다</summary>
        private TexelRect ShapeGround(int zx, int zy, float[] heights, ZoneFarm farm, int version)
        {
            TexelRect rect = (version & 1) != 0 ? River.Shape(heights, zx, zy) : TexelRect.Empty;
            return farm == null || farm.Plots.Length == 0 ? rect : rect.Union(FarmGround.Shape(heights, zx, zy, farm.Plots));
        }

        /// <summary>닦은 땅을 올린 존을 적고, 닦은 곳의 법선을 고친다. 존을 캐시에 넣은 바로 뒤에 부른다.</summary>
        private void RegisterGround(int zx, int zy, ZoneCachedTile tile, int version, TexelRect rect)
        {
            if (version == 0) return;

            GetFarmState(tile).GroundVersion = version;
            if (rect.IsEmpty) return;
            PatchNormal(zx, zy, tile, rect);
            PatchNeighborStrips(zx, zy, rect);
        }

        /// <summary>(백그라운드) 존 하나의 땅과 그림을 만든다.</summary>
        private FarmBake BakeFarm(int zx, int zy, ZoneCachedTile tile, ZoneFarm farm, int ground, bool needsGround)
        {
            FarmBake bake = new FarmBake
            {
                Zx = zx,
                Zy = zy,
                Tile = tile,
                Version = farm?.Version ?? 0,
                GroundVersion = ground,
                Picture = farm == null ? null : FarmGround.DrawPicture(zx, zy, farm.Plots),
            };
            if (!needsGround) return bake;

            int size = _elevFormat.GetExpectedFileSize();
            byte[] bytes = _elevPackReader.RentAndRead(zx, zy);
            if (bytes == null) return bake;
            float[] heights = new float[size / sizeof(float)];
            System.Buffer.BlockCopy(bytes, 0, heights, 0, size);
            ArrayPool<byte>.Shared.Return(bytes);

            ShapeGround(zx, zy, heights, farm, ground);
            bake.Heights = heights;
            return bake;
        }

        /// <summary>백그라운드에서 만든 것을 올린다. 그사이 존이 내려갔으면 버린다.</summary>
        private void ApplyFarmBake(FarmBake bake)
        {
            if (!_cache.TryGetValue((bake.Zx, bake.Zy), out ZoneCachedTile tile) || tile != bake.Tile || tile.ElevTexId == 0) return;

            ZoneFarmState state = GetFarmState(tile);
            if (bake.Heights != null && tile.ElevCpuData != null) ReplaceGround(bake.Zx, bake.Zy, tile, bake.Heights);
            state.GroundVersion = bake.GroundVersion;
            state.PictureVersion = bake.Version;
            state.HasFarm = bake.Picture != null;
            if (state.HasFarm) UploadFarmPicture(state, bake.Picture);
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

        private ZoneFarmState GetFarmState(ZoneCachedTile tile)
        {
            if (!_farmStates.TryGetValue(tile, out ZoneFarmState state)) _farmStates.Add(tile, state = new ZoneFarmState());
            return state;
        }

        private static void UploadFarmPicture(ZoneFarmState state, byte[] picture)
        {
            const int SIZE = FarmGround.PICTURE_PIXELS;
            if (state.TexId == 0)
            {
                state.TexId = Gl.GenTexture();
                Gl.BindTexture(TextureTarget.Texture2d, state.TexId);
                Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, Gl.CLAMP_TO_EDGE);
                Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, Gl.CLAMP_TO_EDGE);
                Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter, Gl.LINEAR_MIPMAP_LINEAR);
                Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter, Gl.LINEAR);
                Gl.TexStorage2D(TextureTarget.Texture2d, FARM_MIP_LEVELS, InternalFormat.Rgba8, SIZE, SIZE);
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

        /// <summary>존 해제 시 논밭 그림을 함께 해제한다 (ReleaseGpu 에서 호출).</summary>
        private void ReleaseFarm(ZoneCachedTile tile)
        {
            if (tile == null || !_farmStates.TryGetValue(tile, out ZoneFarmState state)) return;

            DeleteFarmPicture(state);
            _farmStates.Remove(tile);
        }

        /// <summary>모든 논밭 그림을 해제한다. 백그라운드에서 pack 을 읽는 일이 있으면 끝나기를 기다린다 (Dispose 에서 호출).</summary>
        private void DisposeFarms()
        {
            try { _farmTask?.Wait(); }
            catch (AggregateException ex) { Console.WriteLine($"[ZoneStreamer] 논밭을 만들지 못함: {ex.InnerException}"); }
            _farmTask = null;
            foreach (ZoneFarmState state in _farmStates.Values) DeleteFarmPicture(state);
            _farmStates.Clear();
        }

        private static void DeleteFarmPicture(ZoneFarmState state)
        {
            if (state.Handle != 0) Gl.MakeTextureHandleNonResidentARB(state.Handle);
            if (state.TexId != 0) Gl.DeleteTextures(state.TexId);
        }
    }
}