using Common;
using OpenGL;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Terrain.Loader2;

namespace Terrain.Streamer
{
    /// <summary>
    /// # 놓은 길
    /// 존의 피처맵에 길을 적고(풀이 나지 않게), 땅 셰이더가 길바닥을 그릴 그림을 존마다 한 장 올린다
    ///
    /// - 존을 올릴 때 바로 합친다
    /// - 길이 바뀌면 올라와 있는 존을 가까운 것부터 프레임마다 하나씩 새로 합친다
    ///
    /// > 원본 피처맵 파일은 고치지 않는다. 길을 지우면 원본을 다시 읽어 되돌린다
    /// ! 메인 스레드 전용
    /// </summary>
    public partial class ZoneStreamer
    {
        // ── 상수 ─────────────────────────────────────────────────────

        public const int ROAD_PICTURE_PIXELS = Constants.TERRAIN_ZONE_SIZE * 2 + 1;  // 길 그림 한 변의 텍셀 수 (0.5 m 간격)
        private const int ROAD_MIP_LEVELS = 10;                                      // 그 그림의 밉 수 (513 -> 1)
        private const int FEATURE_SIZE = Constants.TERRAIN_ZONE_SIZE + 1;            // 피처맵 한 변의 텍셀 수

        // ── 구조체 ───────────────────────────────────────────────────

        /// <summary>존 하나의 길.</summary>
        private sealed class RoadState
        {
            public int Version;         // 합친 길의 버전
            public uint TexId;          // 길 그림 (RGBA8). 0 = 아직 만들지 않음
            public ulong Handle;        // bindless 핸들
            public bool HasPicture;     // 그림에 길이 있는가. 없으면 핸들을 주지 않는다
        }

        // ── 멤버변수 ─────────────────────────────────────────────────

        private readonly Dictionary<ZoneCachedTile, RoadState> _roadStates
            = new Dictionary<ZoneCachedTile, RoadState>();                  // 존 → 길
        private readonly byte[] _roadFeature = new byte[FEATURE_SIZE * FEATURE_SIZE];   // 피처맵에 길을 적는 버퍼 (재사용)

        // ── 속성 ─────────────────────────────────────────────────────

        /// <summary>놓은 길. null 이면 합치지 않는다. 첫 `Update` 전에 넣는다</summary>
        public IFeatureLayer Road { get; set; }

        // ── 공개함수 ─────────────────────────────────────────────────

        /// <summary>존의 길 그림의 bindless 핸들. 길이 없거나 존이 없으면 0.</summary>
        public ulong GetRoadHandle(int zx, int zy)
        {
            return TryGetZone((zx, zy), out ZoneCachedTile tile) && _roadStates.TryGetValue(tile, out RoadState state) && state.HasPicture ? state.Handle : 0UL;
        }

        /// <summary>존에 합친 길이 바뀔 때마다 달라지는 값. 길이 닿은 적이 없는 존은 0.</summary>
        public int GetRoadVersion(int zx, int zy)
        {
            return TryGetZone((zx, zy), out ZoneCachedTile tile) && _roadStates.TryGetValue(tile, out RoadState state) ? state.Version : 0;
        }

        /// <summary>길이 바뀐 존 하나를 새로 합친다. 프레임에 한 번 부른다 (메인 스레드, GL 컨텍스트).</summary>
        public void UpdateRoad()
        {
            if (Road == null) return;

            // 가까운 존부터 본다
            for (int radius = 0; radius <= RADIUS_NORMAL; radius++)
                for (int dy = -radius; dy <= radius; dy++)
                    for (int dx = -radius; dx <= radius; dx++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != radius) continue;

                        int zx = _currentZoneX + dx, zy = _currentZoneY + dy;
                        if (!_cache.TryGetValue((zx, zy), out ZoneCachedTile tile) || tile.ElevTexId == 0) continue;
                        int version = Road.GetVersion(zx, zy);
                        if (version == (_roadStates.TryGetValue(tile, out RoadState state) ? state.Version : 0)) continue;

                        ApplyRoad(zx, zy, tile, version);
                        return;
                    }
        }

        // ── 비공개함수 ───────────────────────────────────────────────

        /// <summary>막 캐시에 넣은 존에 길을 합친다.</summary>
        private void ApplyRoadOnLoad(int zx, int zy, ZoneCachedTile tile)
        {
            int version = Road?.GetVersion(zx, zy) ?? 0;
            if (version != 0) ApplyRoad(zx, zy, tile, version);
        }

        /// <summary>원본 피처맵을 다시 읽어 길을 적고, 길 그림을 올린다.</summary>
        private void ApplyRoad(int zx, int zy, ZoneCachedTile tile, int version)
        {
            if (!_roadStates.TryGetValue(tile, out RoadState state)) _roadStates.Add(tile, state = new RoadState());
            state.Version = version;

            Array.Clear(_roadFeature, 0, _roadFeature.Length);
            if (_featurePackReader != null && _featurePackReader.HasTile(zx, zy))
            {
                byte[] bytes = _featurePackReader.RentAndRead(zx, zy);
                if (bytes != null)
                {
                    System.Buffer.BlockCopy(bytes, 0, _roadFeature, 0, _roadFeature.Length);
                    ArrayPool<byte>.Shared.Return(bytes);
                }
            }
            bool isMarked = Road.Mark(_roadFeature, zx, zy);
            if (tile.FeatureTexId != 0) UploadToGpu(tile.FeatureTexId, _roadFeature, _featureFormat);
            else if (isMarked)     // 원본에 길도 물도 없던 존
            {
                tile.FeatureTexId = _featureTexPool.Count > 0 ? _featureTexPool.Dequeue() : CreateTexture(_featureFormat);
                UploadToGpu(tile.FeatureTexId, _roadFeature, _featureFormat);
                tile.FeatureHandle = MakeResident(tile.FeatureTexId);
            }

            byte[] picture = Road.Draw(zx, zy);
            state.HasPicture = picture != null;
            if (state.HasPicture) UploadRoadPicture(state, picture);
        }

        /// <summary>존 해제 시 길 그림을 함께 해제한다 (ReleaseGpu 에서 호출).</summary>
        private void ReleaseRoad(ZoneCachedTile tile)
        {
            if (tile == null || !_roadStates.TryGetValue(tile, out RoadState state)) return;

            DeleteRoadPicture(state);
            _roadStates.Remove(tile);
        }

        /// <summary>모든 길 그림을 해제한다 (Dispose 에서 호출).</summary>
        private void DisposeRoad()
        {
            foreach (RoadState state in _roadStates.Values) DeleteRoadPicture(state);
            _roadStates.Clear();
        }

        // ── 정적함수 ─────────────────────────────────────────────────

        private static void UploadRoadPicture(RoadState state, byte[] picture)
        {
            const int SIZE = ROAD_PICTURE_PIXELS;
            if (state.TexId == 0)
            {
                state.TexId = Gl.GenTexture();
                Gl.BindTexture(TextureTarget.Texture2d, state.TexId);
                Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, Gl.CLAMP_TO_EDGE);
                Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, Gl.CLAMP_TO_EDGE);
                Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter, Gl.LINEAR_MIPMAP_LINEAR);
                Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter, Gl.LINEAR);
                Gl.TexStorage2D(TextureTarget.Texture2d, ROAD_MIP_LEVELS, InternalFormat.Rgba8, SIZE, SIZE);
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

        private static void DeleteRoadPicture(RoadState state)
        {
            if (state.Handle != 0) Gl.MakeTextureHandleNonResidentARB(state.Handle);
            if (state.TexId != 0) Gl.DeleteTextures(state.TexId);
        }
    }
}
