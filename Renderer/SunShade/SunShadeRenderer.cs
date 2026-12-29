using Common;
using OpenGL;
using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Terrain.Streamer;

namespace Renderer
{
    /// <summary>
    /// # 산과 구름의 그림자 (SunShadeRenderer)
    /// 섀도맵에는 가까운 집과 나무만 든다. 몇 km 떨어진 산과 구름이 해를 가리는 것은 여기서 지도 두 장으로 만든다
    ///
    /// | 지도 | 크기 | 내용 | 다시 만드는 때 |
    /// |---|---|---|---|
    /// | 산 | 1024 x 1024 (32 km) | 이 높이보다 낮으면 해가 산에 가린다 | 해가 움직일 때, 캐릭터가 멀리 갈 때 |
    /// | 구름 | 256 x 256 (10 km, 되풀이) | 구름을 뚫고 나온 햇빛의 비율 | 해가 움직일 때, 구름의 양이 바뀔 때 |
    ///
    /// - 만들어 둔 지도는 텍스처 유닛 `GROUND_UNIT`, `CLOUD_UNIT` 에 붙여 둔다. 햇빛을 쓰는 셰이더가 `GetSunReach()` 로 읽는다 (`inc_sun_shade.glsl`)
    /// - 땅, 집, 나무, 풀, 물, 안개, 연기가 모두 같은 값을 읽으므로 함께 어두워진다
    /// - 구름은 바람에 흘러간 만큼 읽는 자리만 옮긴다. 다시 굽지 않는다
    ///
    /// ---
    /// > 땅의 높이는 `mid_elev_low.pack` 에서 백그라운드로 읽는다
    /// ! 구름 지도를 구운 뒤(`CloudMapRenderer.Update`), 디퍼드 앞에 `Update` 를 부른다
    /// ! 메인 스레드 전용이다
    /// </summary>
    public sealed class SunShadeRenderer : IDisposable
    {
        private const int GROUND_SIDE = 1024;           // 산 지도 한 변의 텍셀 수
        private const int GROUND_TILES = GROUND_SIDE / ElevationGrid.TILE_CELLS;    // 산 지도 한 변의 고도 타일 수
        private const int TILE = ElevationGrid.TILE_CELLS * ElevationGrid.CELL;     // 고도 타일 한 변 (m)
        private const int REBUILD_TILES = 3;            // 지도의 가운데에서 이만큼 벗어나면 땅을 다시 읽는다 (타일)
        private const int DOUBLINGS = 9;                // 보는 거리를 두 배로 늘리는 횟수. 2^9 칸 = 16 km 앞의 산까지 본다
        private const float NO_GROUND = -10000.0f;      // 땅이 없는 곳의 높이 (m). 아무것도 가리지 않는다
        private const int CLOUD_SIDE = 256;             // 구름 지도 한 변의 텍셀 수. inc_sun_shade.glsl 의 CLOUD_MEAN_LOD 가 이 크기에 맞춘 값이다
        private const float CLOUD_STRENGTH = 0.8f;      // 구름 그림자의 세기. 가장 짙은 구름 밑에서도 햇빛의 (1 - 세기) 는 남는다
        private const float CLOUD_HORIZON = 8.0f;       // 해가 낮으면 구름 그림자를 지우는 세기. 지평선에서 구름을 지우는 값(CLOUD_HORIZON_FADE)과 같다
        private const float MIN_SUN_Z = 0.01f;          // 해가 이보다 낮으면 (약 0.6도) 그림자를 만들지 않는다. 땅에 닿는 햇빛이 이미 없다
        private const float MIN_SLANT_Z = 0.08f;        // 구름의 자리를 구할 때 쓰는 해의 가장 낮은 기울기
        private const float GROUND_SUN_COS = 0.9999996f;    // 해가 이보다 크게 움직이면 산 지도를 다시 만든다 (cos 0.05도)
        private const float CLOUD_SUN_COS = 0.99999f;       // 해가 이보다 크게 움직이면 구름 지도를 다시 굽는다 (cos 0.25도)
        private const int GROUND_UNIT = 10;             // 산 지도의 텍스처 유닛. inc_sun_shade.glsl 의 uMountainShade 와 같아야 한다
        private const int CLOUD_UNIT = 11;              // 구름 지도의 텍스처 유닛. inc_sun_shade.glsl 의 uCloudShade 와 같아야 한다

        /// <summary>셰이더의 SunShadeBlock. inc_sun_shade.glsl 과 1:1 (3 x vec4)</summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct Block
        {
            public Vertex4f Ground;         // xy = 산 지도의 왼쪽 아래 (월드 m), z = 1 / 한 변, w = 세기
            public Vertex4f Slant;          // xy = 1 m 올라갈 때 햇빛이 옆으로 가는 거리, z = 구름 밑면의 높이, w = 구름의 세기
            public Vertex4f Cloud;          // xy = 구름이 흘러간 거리 (무늬 한 변의 비율), z = 1 / 무늬 한 변
        }

        private readonly TilePackReader _elevation;     // 32 m 간격의 고도 (null = 파일 없음)
        private readonly MountainShadeShader _mountainShader;   // 산 지도를 만드는 셰이더
        private readonly CloudShadeShader _cloudShader; // 구름 지도를 굽는 셰이더
        private readonly uint _block;                   // SunShadeBlock 의 UBO
        private readonly uint[] _shades = new uint[2];  // 산 지도. 번갈아 읽고 쓴다 (RG32F)
        private readonly uint _cloud;                   // 구름 지도 (R8, 밉맵 있음)
        private uint _heights;                          // 땅의 높이 (R32F, 0 = 아직 없음)
        private int _shown;                             // 다 만든 산 지도의 번호
        private Task<float[]> _loading;                 // 땅을 읽는 일 (null = 끝남)
        private int _loadX = int.MinValue;              // 읽은(읽는) 땅의 가운데 타일 X
        private int _loadY = int.MinValue;              // 읽은(읽는) 땅의 가운데 타일 Y
        private Vertex2f _corner;                       // 올려 둔 땅의 왼쪽 아래 (월드 m)
        private bool _isGroundNew;                      // 땅이 바뀌어 산 지도를 다시 만들어야 하는가
        private Vertex3f _groundSun;                    // 산 지도를 만들 때의 해
        private Vertex3f _cloudSun;                     // 구름 지도를 구울 때의 해
        private float _cloudCoverage = -1.0f;           // 구름 지도를 구울 때의 구름의 양
        private float _cloudScale;                      // 구름 지도를 구울 때의 노이즈 스케일

        /// <summary>그림자를 드리우는가</summary>
        public bool IsEnabled { get; set; } = true;

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        /// <param name="projectPath">프로젝트 폴더 (`StrRes.PROJECT_PATH`)</param>
        /// <param name="elevation">`mid_elev_low.pack`. 없으면 null 이고 산의 그림자가 없다</param>
        public SunShadeRenderer(string projectPath, TilePackReader elevation)
        {
            _elevation = elevation;
            if (elevation == null) Console.WriteLine("[SunShade] mid_elev_low.pack 이 없어 산의 그림자를 드리우지 않는다");

            _mountainShader = new MountainShadeShader(projectPath);
            _cloudShader = new CloudShadeShader(projectPath);
            for (int i = 0; i < _shades.Length; i++) _shades[i] = CreateTexture(InternalFormat.Rg32f, PixelFormat.Rg, GROUND_SIDE, TextureWrapMode.ClampToEdge, false);
            _cloud = CreateTexture(InternalFormat.R8, PixelFormat.Red, CLOUD_SIDE, TextureWrapMode.Repeat, true);

            _block = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.UniformBuffer, _block);
            Gl.BufferData(BufferTarget.UniformBuffer, (uint)Marshal.SizeOf<Block>(), IntPtr.Zero, BufferUsage.DynamicDraw);
            Gl.BindBuffer(BufferTarget.UniformBuffer, 0);
        }

        /// <summary>필요한 지도를 다시 만들고, 햇빛을 쓰는 셰이더가 읽을 자리에 붙인다. 디퍼드 앞에 매 프레임 부른다.</summary>
        /// <param name="worldX">캐릭터의 월드 X</param>
        /// <param name="worldY">캐릭터의 월드 Y</param>
        /// <param name="sunDir">표면에서 태양으로 가는 방향 (정규화)</param>
        /// <param name="clouds">구름. 없으면 null</param>
        public void Update(float worldX, float worldY, Vertex3f sunDir, CloudMapRenderer clouds)
        {
            Block block = new Block();
            if (IsEnabled)
            {
                UpdateGround(worldX, worldY);
                if (sunDir.z > MIN_SUN_Z)
                {
                    float slant = 1.0f / Math.Max(sunDir.z, MIN_SLANT_Z);
                    block.Slant = new Vertex4f(sunDir.x * slant, sunDir.y * slant, CloudMapRenderer.CLOUD_BOTTOM, 0.0f);
                    if (_heights != 0)
                    {
                        BakeMountains(sunDir);
                        block.Ground = new Vertex4f(_corner.x, _corner.y, 1.0f / (GROUND_SIDE * ElevationGrid.CELL), 1.0f);
                    }
                    if (clouds != null && clouds.IsVisible)
                    {
                        BakeClouds(sunDir, clouds);
                        Vertex2f shift = clouds.WindShift;
                        block.Slant.w = CLOUD_STRENGTH * Math.Min(1.0f, sunDir.z * CLOUD_HORIZON);
                        block.Cloud = new Vertex4f(shift.x, shift.y, clouds.CloudScale, 0.0f);
                    }
                }
            }

            Gl.BindBuffer(BufferTarget.UniformBuffer, _block);
            Gl.BufferSubData(BufferTarget.UniformBuffer, IntPtr.Zero, (uint)Marshal.SizeOf<Block>(), block);
            Gl.BindBuffer(BufferTarget.UniformBuffer, 0);
            Gl.BindBufferBase(BufferTarget.UniformBuffer, UboBindings.SunShade, _block);

            Gl.ActiveTexture(TextureUnit.Texture0 + GROUND_UNIT);
            Gl.BindTexture(TextureTarget.Texture2d, _shades[_shown]);
            Gl.ActiveTexture(TextureUnit.Texture0 + CLOUD_UNIT);
            Gl.BindTexture(TextureTarget.Texture2d, _cloud);
            Gl.ActiveTexture(TextureUnit.Texture0);
        }

        /// <summary>GL 자원을 해제한다. 읽던 땅은 버린다.</summary>
        public void Dispose()
        {
            _mountainShader.Dispose();
            _cloudShader.Dispose();
            Gl.DeleteBuffers(_block);
            Gl.DeleteTextures(_shades);
            Gl.DeleteTextures(_cloud);
            if (_heights != 0) Gl.DeleteTextures(_heights);
            _heights = 0;
            _loading = null;
        }

        /// <summary>다 읽은 땅을 올리고, 캐릭터가 멀리 갔으면 새로 읽기 시작한다.</summary>
        private void UpdateGround(float worldX, float worldY)
        {
            if (_elevation == null) return;
            if (_loading != null)
            {
                if (!_loading.IsCompleted) return;
                if (_loading.IsFaulted) Console.WriteLine($"[SunShade] 땅의 높이를 읽지 못함: {_loading.Exception.InnerException}");
                else UploadGround(_loading.Result);
                _loading = null;
            }

            int tileX = (int)Math.Floor(worldX / TILE), tileY = (int)Math.Floor(worldY / TILE);
            if (_loadX != int.MinValue && Math.Abs(tileX - _loadX) <= REBUILD_TILES && Math.Abs(tileY - _loadY) <= REBUILD_TILES) return;

            _loadX = tileX;
            _loadY = tileY;
            TilePackReader elevation = _elevation;
            _loading = Task.Run(() => ReadGround(elevation, tileX - GROUND_TILES / 2, tileY - GROUND_TILES / 2));
        }

        /// <summary>땅의 높이를 텍스처로 올린다.</summary>
        private void UploadGround(float[] ground)
        {
            if (_heights == 0) _heights = CreateTexture(InternalFormat.R32f, PixelFormat.Red, GROUND_SIDE, TextureWrapMode.ClampToEdge, false);
            Gl.BindTexture(TextureTarget.Texture2d, _heights);
            GCHandle handle = GCHandle.Alloc(ground, GCHandleType.Pinned);
            try
            {
                Gl.TexSubImage2D(TextureTarget.Texture2d, 0, 0, 0, GROUND_SIDE, GROUND_SIDE, PixelFormat.Red, PixelType.Float, handle.AddrOfPinnedObject());
            }
            finally { handle.Free(); }
            Gl.BindTexture(TextureTarget.Texture2d, 0);

            // 칸 (0, 0) 의 텍셀 가운데가 땅의 왼쪽 아래에 온다
            _corner = new Vertex2f((_loadX - GROUND_TILES / 2) * TILE - ElevationGrid.CELL * 0.5f, (_loadY - GROUND_TILES / 2) * TILE - ElevationGrid.CELL * 0.5f);
            _isGroundNew = true;
        }

        /// <summary>해나 땅이 바뀌었으면 산 지도를 다시 만든다.</summary>
        private void BakeMountains(Vertex3f sunDir)
        {
            if (!_isGroundNew && Dot(sunDir, _groundSun) > GROUND_SUN_COS) return;

            _isGroundNew = false;
            _groundSun = sunDir;
            float flat = (float)Math.Sqrt(sunDir.x * sunDir.x + sunDir.y * sunDir.y);
            if (flat < 1e-4f) flat = 1e-4f;         // 해가 머리 위이면 아무것도 가리지 않는다
            float slope = sunDir.z / flat;          // 1 m 갈 때 햇빛이 올라가는 높이
            Vertex2f toward = new Vertex2f(sunDir.x / flat, sunDir.y / flat);

            _mountainShader.Bind();
            uint source = _heights;
            float reach = ElevationGrid.CELL;
            for (int i = 0; i <= DOUBLINGS; i++)
            {
                _shown = 1 - _shown;
                float part = reach / (GROUND_SIDE * ElevationGrid.CELL);
                _mountainShader.Dispatch(source, _shades[_shown], GROUND_SIDE, i == 0, new Vertex2f(toward.x * part, toward.y * part), reach * slope, reach);
                Gl.MemoryBarrier(MemoryBarrierMask.TextureFetchBarrierBit | MemoryBarrierMask.ShaderImageAccessBarrierBit);
                source = _shades[_shown];
                if (i > 0) reach *= 2.0f;           // 첫 번째는 한 칸만 본다. 두 번째부터 두 배씩 늘어난다
            }
            _mountainShader.Unbind();
            Gl.BindTexture(TextureTarget.Texture2d, 0);
        }

        /// <summary>해나 구름의 양이 바뀌었으면 구름 지도를 다시 굽는다.</summary>
        private void BakeClouds(Vertex3f sunDir, CloudMapRenderer clouds)
        {
            bool isSame = clouds.CloudCoverage == _cloudCoverage && clouds.CloudScale == _cloudScale;
            if (isSame && Dot(sunDir, _cloudSun) > CLOUD_SUN_COS) return;

            _cloudSun = sunDir;
            _cloudCoverage = clouds.CloudCoverage;
            _cloudScale = clouds.CloudScale;

            _cloudShader.Bind();
            uint noise = clouds.BindShape();
            _cloudShader.Dispatch(noise, _cloud, CLOUD_SIDE, sunDir, CloudMapRenderer.CLOUD_BOTTOM, CloudMapRenderer.CLOUD_TOP);
            _cloudShader.Unbind();
            Gl.MemoryBarrier(MemoryBarrierMask.TextureFetchBarrierBit | MemoryBarrierMask.ShaderImageAccessBarrierBit | MemoryBarrierMask.TextureUpdateBarrierBit);

            // 가장 작은 밉맵이 지도 전체의 평균이다. 셰이더가 읽는다
            Gl.BindTexture(TextureTarget.Texture2d, _cloud);
            Gl.GenerateMipmap(TextureTarget.Texture2d);
            Gl.BindTexture(TextureTarget.Texture2d, 0);
        }

        /// <summary>땅의 높이를 읽는다. 땅이 없는 곳은 아주 낮게 한다 (백그라운드)</summary>
        private static float[] ReadGround(TilePackReader elevation, int tileX, int tileY)
        {
            float[] ground = ElevationGrid.Read(elevation, tileX, tileY, GROUND_TILES);
            for (int i = 0; i < ground.Length; i++) if (float.IsNaN(ground[i])) ground[i] = NO_GROUND;
            return ground;
        }

        private static uint CreateTexture(InternalFormat format, PixelFormat pixels, int side, TextureWrapMode wrap, bool hasMipmap)
        {
            uint texture = Gl.GenTexture();
            Gl.ActiveTexture(TextureUnit.Texture0);
            Gl.BindTexture(TextureTarget.Texture2d, texture);
            Gl.TexImage2D(TextureTarget.Texture2d, 0, format, side, side, 0, pixels, PixelType.Float, IntPtr.Zero);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter, (int)(hasMipmap ? TextureMinFilter.LinearMipmapNearest : TextureMinFilter.Linear));
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, (int)wrap);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, (int)wrap);
            if (hasMipmap) Gl.GenerateMipmap(TextureTarget.Texture2d);      // 굽기 전에도 읽을 수 있게 한다
            Gl.BindTexture(TextureTarget.Texture2d, 0);
            return texture;
        }

        private static float Dot(Vertex3f a, Vertex3f b) => a.x * b.x + a.y * b.y + a.z * b.z;
    }
}
