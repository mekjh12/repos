using Common;
using OpenGL;
using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Terrain.Streamer;
using ZetaExt;
using Structures;

namespace Landscape
{
    /// <summary>
    /// # 안개 (FogRenderer)
    /// 디퍼드와 강을 그린 화면 위에 안개를 덮는다. 안개가 없는 때에는 아무것도 그리지 않는다
    ///
    /// ## 그리기
    /// 1. 1/4 해상도로 안개를 지나고 남는 빛을 구한다 (`FogTrace.frag`, `inc_fog.glsl`)
    /// 2. 1/8 해상도로 안개의 색을 구한다 (`FogColor.frag`)
    /// 3. 남는 빛을 깊이가 비슷한 이웃끼리 섞어 화면 크기로 키우고, 색으로 덮는다 (`FogBlend.frag`)
    ///
    /// ## 바닥 지도 (`FogMap`)
    /// 안개는 그 자리의 낮은 땅과 수면에서 잰 높이로 옅어진다. 캐릭터가 멀리 가거나 강의 지도가 생기면 백그라운드에서 다시 만든다
    ///
    /// ---
    /// > 안개의 양은 `Weather` 가 시각과 절기에서 정한다
    /// > 연기는 안개 뒤에 그리고, 스스로 같은 식으로 옅어진다 (`ChimneySmoke.Fog`)
    /// ! 디퍼드가 올린 UBO 를 읽는다. 강 뒤, 연기 앞에 그린다
    /// ! 메인 스레드 전용이다
    /// </summary>
    public sealed class FogRenderer : IDisposable
    {
        private const int TRACE_SCALE = 4;              // 남는 빛의 그림이 화면보다 작은 비율. 셰이더의 값과 같아야 한다
        private const int COLOR_SCALE = 8;              // 색의 그림이 화면보다 작은 비율. 셰이더의 값과 같아야 한다
        private const float LOW_DENSITY = 0.055f;       // 깔린 안개의 가장 짙은 곳 (1/m). 바닥에서 약 55 m 앞에 5% 가 남는다
        private const float LOW_TOP = 6.5f;             // 깔린 안개의 높이 (m). 무늬에 따라 3분의 1에서 두 배까지 달라진다
        private const float HAZE_DENSITY = 0.0016f;     // 깔린 안개와 함께 끼는 옅은 안개의 짙기 (1/m)
        private const float HAZE_TOP = 26.0f;           // 옅은 안개의 두께 (m)
        private const float THICK_DENSITY = 0.023f;     // 온통 안개의 짙기 (1/m). 약 130 m 앞에서 5% 가 남는다
        private const float THICK_TOP = 140.0f;         // 온통 안개의 두께 (m)
        private const float DRIFT_SHARE = 0.12f;        // 바람의 빠르기 가운데 안개가 흘러가는 비율
        private const float LARGE_SIZE = 520.0f;        // 큰 무늬 한 변 (m). inc_fog.glsl 의 FOG_LARGE 와 같아야 한다
        private const float SMALL_SIZE = 170.0f;        // 작은 무늬 한 변 (m). inc_fog.glsl 의 FOG_SMALL 과 같아야 한다
        private const float SMALL_DRIFT = 1.6f;         // 작은 무늬가 큰 무늬보다 빨리 흐르는 비율. 모양이 천천히 바뀐다
        private const int TILE = 1024;                  // 고도 타일 한 변 (m)
        private const int REBUILD_TILES = 2;            // 지도의 가운데에서 이만큼 벗어나면 다시 만든다 (타일)

        /// <summary>셰이더의 FogBlock. inc_fog.glsl 과 1:1 (4 x vec4)</summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct Block
        {
            public Vertex4f Window;         // xy = 지도의 왼쪽 아래 (월드 m), z = 1 / 한 변
            public Vertex4f Low;            // 짙기, 높이, 땅의 양, 강의 양
            public Vertex4f Wide;           // 짙기, 1 / 두께, 남김, 하늘이 흐린 정도
            public Vertex4f Drift;          // 무늬가 흘러간 거리
        }

        /// <summary>작은 그림 하나와 그 프레임버퍼</summary>
        private struct Target
        {
            public uint Framebuffer;    // 0 = 없음
            public uint Texture;        // 0 = 없음
            public int Width;           // 너비 (픽셀)
            public int Height;          // 높이 (픽셀)

            /// <summary>그릴 수 있으면 true</summary>
            public bool IsReady => Framebuffer != 0;

            public void Bind()
            {
                Gl.BindFramebuffer(FramebufferTarget.Framebuffer, Framebuffer);
                Gl.Viewport(0, 0, Width, Height);
            }

            public void Release()
            {
                if (Framebuffer != 0) Gl.DeleteFramebuffers(Framebuffer);
                if (Texture != 0) Gl.DeleteTextures(Texture);
                Framebuffer = 0;
                Texture = 0;
            }
        }

        private readonly TilePackReader _elevation;     // 32 m 간격의 고도 (null = 파일 없음)
        private readonly FogTraceShader _traceShader;   // 안개를 재는 셰이더
        private readonly FogColorShader _colorShader;   // 안개의 색을 구하는 셰이더
        private readonly FogBlendShader _blendShader;   // 안개를 덮는 셰이더
        private readonly uint _vao;                     // 화면을 덮는 삼각형을 그릴 빈 VAO
        private readonly uint _block;                   // FogBlock 의 UBO
        private readonly uint _noise;                   // 무늬 텍스처
        private readonly Block[] _values = new Block[1];    // 올릴 값 (재사용)
        private uint _mapTexture;                       // 바닥 지도 텍스처 (0 = 아직 없음)
        private Vertex4f _window;                       // 올려 둔 지도의 자리
        private Task<FogMap> _loading;                  // 지도를 만드는 일 (null = 끝남)
        private RiverMap _mapRiver;                     // 지도를 만들 때 쓴 강
        private int _mapX = int.MinValue;               // 지도의 가운데 타일 X
        private int _mapY = int.MinValue;               // 지도의 가운데 타일 Y
        private double _driftX;                         // 큰 무늬가 흘러간 거리 X (m)
        private double _driftY;                         // 큰 무늬가 흘러간 거리 Y (m)
        private Target _trace;                          // 남는 빛과 깊이 (RG16F)
        private Target _color;                          // 안개의 색 (RGBA16F)
        private int _width;                             // 그림을 만든 때의 화면 너비 (픽셀)
        private int _height;                            // 그림을 만든 때의 화면 높이 (픽셀)

        /// <summary>안개의 때와 양</summary>
        public FogWeather Weather { get; } = new FogWeather();

        /// <summary>풀과 나무가 함께 읽는 바람. 안개의 무늬를 흘린다</summary>
        public Wind Wind { get; set; }

        /// <summary>이번 프레임에 안개를 그리는가</summary>
        public bool IsVisible => _mapTexture != 0 && Weather.IsFoggy;

        /// <summary>온통 안개 때문에 하늘이 흐린 정도 (0 ~ 1)</summary>
        public float Overcast => _mapTexture == 0 ? 0.0f : Math.Min(1.0f, Weather.Thick);

        /// <summary>바닥 지도 텍스처</summary>
        internal uint MapTexture => _mapTexture;

        /// <summary>무늬 텍스처</summary>
        internal uint NoiseTexture => _noise;

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        /// <param name="projectPath">프로젝트 폴더 (`StrRes.PROJECT_PATH`)</param>
        /// <param name="elevation">`mid_elev_low.pack`. 없으면 null 이고 안개를 그리지 않는다</param>
        public FogRenderer(string projectPath, TilePackReader elevation)
        {
            _elevation = elevation;
            if (elevation == null) Console.WriteLine("[Fog] mid_elev_low.pack 이 없어 안개를 그리지 않는다");

            _traceShader = new FogTraceShader(projectPath);
            _colorShader = new FogColorShader(projectPath);
            _blendShader = new FogBlendShader(projectPath);
            _vao = Gl.GenVertexArray();
            _noise = UploadNoise(FogNoise.Make());

            _block = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.UniformBuffer, _block);
            Gl.BufferData(BufferTarget.UniformBuffer, (uint)Marshal.SizeOf<Block>(), IntPtr.Zero, BufferUsage.DynamicDraw);
            Gl.BindBuffer(BufferTarget.UniformBuffer, 0);
            Upload();
        }

        /// <summary>안개의 양과 무늬를 옮기고, 필요하면 바닥 지도를 다시 만든다. 매 프레임 부른다.</summary>
        /// <param name="duration">이번 프레임 시간 (초). 0 보다 작으면 안개의 양을 바로 맞춘다</param>
        /// <param name="clock">절기와 시각</param>
        /// <param name="worldX">캐릭터의 월드 X</param>
        /// <param name="worldY">캐릭터의 월드 Y</param>
        /// <param name="river">강의 지도. 아직 없으면 null</param>
        public void Update(float duration, WorldClock clock, float worldX, float worldY, RiverMap river)
        {
            UpdateMap(worldX, worldY, river);
            Weather.Update(clock, duration);

            if (Wind != null && duration > 0.0f)
            {
                Vertex4f flow = Wind.Flow;
                double move = Wind.Speed * DRIFT_SHARE * duration;
                _driftX += flow.x * move;
                _driftY += flow.y * move;
            }
            Upload();
        }

        /// <summary>안개를 덮는다. 끝나면 `target` 과 전체 화면의 뷰포트를 다시 붙인다</summary>
        /// <param name="target">지금까지 그린 화면의 프레임버퍼</param>
        /// <param name="depth">G-버퍼의 선형 깊이 텍스처</param>
        /// <param name="airLut">공기의 색 표 (`SkyLutShader.AirTexture`)</param>
        /// <param name="width">화면 너비 (픽셀)</param>
        /// <param name="height">화면 높이 (픽셀)</param>
        public void Render(uint target, uint depth, uint airLut, int width, int height)
        {
            if (!IsVisible)
            {
                ReleaseTargets();
                return;
            }
            if (width <= 1 || height <= 1) return;

            Resize(width, height);
            if (!_trace.IsReady || !_color.IsReady) return;

            Gl.Disable(EnableCap.DepthTest);
            Gl.Disable(EnableCap.CullFace);
            Gl.Disable(EnableCap.Blend);
            Gl.BindVertexArray(_vao);

            GpuTimerManager.Begin("Fog_Trace");
            _trace.Bind();
            _traceShader.Bind();
            _traceShader.LoadFrame(depth, _mapTexture, _noise, width, height);
            Gl.DrawArrays(PrimitiveType.Triangles, 0, 3);
            _traceShader.Unbind();
            GpuTimerManager.End("Fog_Trace");

            GpuTimerManager.Begin("Fog_Color");
            _color.Bind();
            _colorShader.Bind();
            _colorShader.LoadFrame(depth, airLut, width, height);
            Gl.DrawArrays(PrimitiveType.Triangles, 0, 3);
            _colorShader.Unbind();
            GpuTimerManager.End("Fog_Color");

            GpuTimerManager.Begin("Fog_Blend");
            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, target);
            Gl.Viewport(0, 0, width, height);
            Gl.Enable(EnableCap.Blend);
            Gl.BlendFuncSeparate(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha, BlendingFactor.Zero, BlendingFactor.One);
            _blendShader.Bind();
            _blendShader.LoadFrame(depth, _trace.Texture, _color.Texture);
            Gl.DrawArrays(PrimitiveType.Triangles, 0, 3);
            _blendShader.Unbind();
            GpuTimerManager.End("Fog_Blend");

            Gl.BindVertexArray(0);
            Gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
            Gl.Disable(EnableCap.Blend);
        }

        /// <summary>GL 자원을 해제한다. 만들던 지도는 버린다.</summary>
        public void Dispose()
        {
            ReleaseTargets();
            _traceShader.Dispose();
            _colorShader.Dispose();
            _blendShader.Dispose();
            Gl.DeleteVertexArrays(_vao);
            Gl.DeleteBuffers(_block);
            Gl.DeleteTextures(_noise);
            if (_mapTexture != 0) Gl.DeleteTextures(_mapTexture);
            _mapTexture = 0;
            _loading = null;
        }

        /// <summary>다 만든 지도를 올리고, 캐릭터가 멀리 갔거나 강의 지도가 바뀌었으면 새로 만들기 시작한다.</summary>
        private void UpdateMap(float worldX, float worldY, RiverMap river)
        {
            if (_elevation == null) return;
            if (_loading != null)
            {
                if (!_loading.IsCompleted) return;
                if (_loading.IsFaulted) Console.WriteLine($"[Fog] 바닥 지도를 만들지 못함: {_loading.Exception.InnerException}");
                else UploadMap(_loading.Result);
                _loading = null;
            }

            int tileX = (int)Math.Floor(worldX / TILE), tileY = (int)Math.Floor(worldY / TILE);
            bool isNear = _mapX != int.MinValue && Math.Abs(tileX - _mapX) <= REBUILD_TILES && Math.Abs(tileY - _mapY) <= REBUILD_TILES;
            if (isNear && ReferenceEquals(river, _mapRiver)) return;

            _mapX = tileX;
            _mapY = tileY;
            _mapRiver = river;
            TilePackReader elevation = _elevation;
            _loading = Task.Run(() => FogMap.Make(elevation, river, tileX, tileY));
        }

        /// <summary>안개의 값을 UBO 에 올린다.</summary>
        private void Upload()
        {
            float land = _mapTexture == 0 ? 0.0f : Weather.Land, water = _mapTexture == 0 ? 0.0f : Weather.Water;
            float thick = _mapTexture == 0 ? 0.0f : Weather.Thick;

            // 보통보다 짙게 하면 넓이가 아니라 짙기가 늘어난다
            float low = Math.Max(land, water);
            float haze = HAZE_DENSITY * land, dense = THICK_DENSITY * thick, wide = haze + dense;
            float invTop = wide > 0.0f ? (haze / HAZE_TOP + dense / THICK_TOP) / wide : 0.0f;
            float largeX = Wrap(-_driftX / LARGE_SIZE), largeY = Wrap(-_driftY / LARGE_SIZE);
            float smallX = Wrap(-_driftX * SMALL_DRIFT / SMALL_SIZE), smallY = Wrap(-_driftY * SMALL_DRIFT / SMALL_SIZE);

            _values[0] = new Block
            {
                Window = _window,
                Low = new Vertex4f(low > 0.0f ? LOW_DENSITY : 0.0f, LOW_TOP, land, water),
                Wide = new Vertex4f(wide, invTop, 0.0f, Overcast),
                Drift = new Vertex4f(largeX, largeY, smallX, smallY)
            };
            Gl.BindBuffer(BufferTarget.UniformBuffer, _block);
            StructureInstanceBuffer.SetSubData(BufferTarget.UniformBuffer, _values, Marshal.SizeOf<Block>(), 0);
            Gl.BindBuffer(BufferTarget.UniformBuffer, 0);
            Gl.BindBufferBase(BufferTarget.UniformBuffer, UboBindings.Fog, _block);
        }

        /// <summary>바닥 지도를 텍스처로 올린다.</summary>
        private void UploadMap(FogMap map)
        {
            bool isNew = _mapTexture == 0;
            if (isNew) _mapTexture = Gl.GenTexture();
            Gl.ActiveTexture(TextureUnit.Texture0);
            Gl.BindTexture(TextureTarget.Texture2d, _mapTexture);

            GCHandle handle = GCHandle.Alloc(map.Data, GCHandleType.Pinned);
            try
            {
                if (isNew) Gl.TexImage2D(TextureTarget.Texture2d, 0, InternalFormat.Rgba16f, FogMap.SIDE, FogMap.SIDE, 0, PixelFormat.Rgba, PixelType.Float, handle.AddrOfPinnedObject());
                else Gl.TexSubImage2D(TextureTarget.Texture2d, 0, 0, 0, FogMap.SIDE, FogMap.SIDE, PixelFormat.Rgba, PixelType.Float, handle.AddrOfPinnedObject());
            }
            finally { handle.Free(); }

            if (isNew) SetSampling(TextureMinFilter.Linear, TextureMagFilter.Linear, TextureWrapMode.ClampToEdge);
            Gl.BindTexture(TextureTarget.Texture2d, 0);

            // 칸 (0, 0) 의 텍셀 가운데가 지도의 왼쪽 아래에 온다
            const float SIZE = FogMap.SIDE * FogMap.CELL;
            _window = new Vertex4f(map.OriginX - FogMap.CELL * 0.5f, map.OriginY - FogMap.CELL * 0.5f, 1.0f / SIZE, 0.0f);
        }

        /// <summary>화면의 크기가 바뀌었으면 작은 그림 둘을 다시 만든다.</summary>
        private void Resize(int width, int height)
        {
            if (width == _width && height == _height) return;

            ReleaseTargets();
            _width = width;
            _height = height;
            _trace = CreateTarget((width + TRACE_SCALE - 1) / TRACE_SCALE, (height + TRACE_SCALE - 1) / TRACE_SCALE,
                InternalFormat.Rg16f, PixelFormat.Rg, TextureMinFilter.Nearest, TextureMagFilter.Nearest);
            _color = CreateTarget((width + COLOR_SCALE - 1) / COLOR_SCALE, (height + COLOR_SCALE - 1) / COLOR_SCALE,
                InternalFormat.Rgba16f, PixelFormat.Rgba, TextureMinFilter.Linear, TextureMagFilter.Linear);
        }

        private void ReleaseTargets()
        {
            _trace.Release();
            _color.Release();
            _width = 0;
            _height = 0;
        }

        /// <summary>그림 하나와 그 프레임버퍼를 만든다. 못 만들면 `IsReady` 가 false 이다</summary>
        private static Target CreateTarget(int width, int height, InternalFormat format, PixelFormat pixel,
            TextureMinFilter min, TextureMagFilter mag)
        {
            Target target = new Target { Width = width, Height = height, Texture = Gl.GenTexture() };
            Gl.ActiveTexture(TextureUnit.Texture0);
            Gl.BindTexture(TextureTarget.Texture2d, target.Texture);
            Gl.TexImage2D(TextureTarget.Texture2d, 0, format, width, height, 0, pixel, PixelType.Float, IntPtr.Zero);
            SetSampling(min, mag, TextureWrapMode.ClampToEdge);
            Gl.BindTexture(TextureTarget.Texture2d, 0);

            uint framebuffer = Gl.GenFramebuffer();
            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, framebuffer);
            Gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2d, target.Texture, 0);
            FramebufferStatus status = Gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
            if (status == FramebufferStatus.FramebufferComplete)
            {
                target.Framebuffer = framebuffer;
                return target;
            }

            // 크기를 남겨 두어 프레임마다 다시 만들지 않는다
            Console.WriteLine($"[Fog] 프레임버퍼를 만들지 못해 안개를 그리지 않는다: {status}");
            Gl.DeleteFramebuffers(framebuffer);
            return target;
        }

        private static uint UploadNoise(ushort[] pixels)
        {
            uint texture = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2d, texture);
            GCHandle handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
            try
            {
                Gl.TexImage2D(TextureTarget.Texture2d, 0, InternalFormat.Rg16, FogNoise.SIZE, FogNoise.SIZE, 0, PixelFormat.Rg, PixelType.UnsignedShort, handle.AddrOfPinnedObject());
            }
            finally { handle.Free(); }

            Gl.GenerateMipmap(TextureTarget.Texture2d);
            SetSampling(TextureMinFilter.LinearMipmapLinear, TextureMagFilter.Linear, TextureWrapMode.Repeat);
            Gl.BindTexture(TextureTarget.Texture2d, 0);
            return texture;
        }

        /// <summary>붙어 있는 텍스처를 읽는 방법을 정한다.</summary>
        private static void SetSampling(TextureMinFilter min, TextureMagFilter mag, TextureWrapMode wrap)
        {
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter, (int)min);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter, (int)mag);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, (int)wrap);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, (int)wrap);
        }

        /// <summary>0 이상 1 미만으로 돌린다. 오래 켜 두어도 무늬가 흔들리지 않는다</summary>
        private static float Wrap(double value) => (float)(value - Math.Floor(value));
    }
}
