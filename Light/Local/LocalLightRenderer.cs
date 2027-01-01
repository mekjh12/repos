using Common;
using Common.Abstractions;
using OpenGL;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using ZetaExt;

namespace Light
{
    /// <summary>
    /// # 점광원과 스폿광 그리기 (LocalLightRenderer)
    /// 보이는 광원의 빛을 그림 한 장에 더한다. 디퍼드가 그것을 햇빛과 함께 알베도에 곱한다
    ///
    /// ## 빠르게 하는 것 (FGED2 8.2, 9.4)
    /// 1. 시야 밖이거나 아주 작게 보이는 광원은 버린다
    /// 2. 광원마다 화면의 사각형만 그린다. 모든 광원을 인스턴스로 **한 번에** 그린다
    /// 3. 사각형을 공의 가장 먼 깊이에 놓고 깊이 검사를 하여, 공보다 뒤의 땅과 하늘은 셰이더를 돌지 않는다
    ///
    /// ## 그림자
    /// `UpdateShadows` 를 `Render` 앞에 부르면 가까운 광원에 그림자가 생긴다 (`LocalShadowMaps`)
    ///
    /// ---
    /// > 보이는 광원이 없으면 아무것도 하지 않고 `Texture` 가 0 이다
    /// ! 카메라 UBO 를 읽는다. 디퍼드 앞에 부른다. 메인 스레드 전용이다
    /// ! 그림자가 없는 광원(먼 것, 9번째부터)은 벽 너머에도 빛이 닿는다
    /// </summary>
    public sealed class LocalLightRenderer : IDisposable
    {
        public const int MAX_LIGHTS = 128;                  // 한 프레임에 그리는 광원의 수. 셰이더의 MAX_LIGHTS 와 같다
        private const float MIN_PIXEL_RADIUS = 1f;          // 이보다 작게 보이는 광원은 버린다 (픽셀)

        /// <summary>셰이더에 올리는 광원 하나 (std140, vec4 6개). `inc_local_light.glsl` 의 LocalLight 와 1:1</summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct LightData
        {
            public Vertex4f PositionRadius;     // 카메라 상대 위치, 반지름
            public Vertex4f ColorCone;          // 색 x 밝기, 바깥 각의 코사인
            public Vertex4f AxisCone;           // 원뿔의 축, 안쪽 각의 코사인
            public Vertex4f Rect;               // 화면의 사각형 (NDC)
            public Vertex4f Depth;              // 가장 가까운 깊이, 가장 먼 깊이 (m), 네모의 NDC 깊이, 그림자의 진하기
            public Vertex4f Shadow;             // 섀도맵을 그린 자리(카메라 상대), 자리 번호 (-1 = 그림자 없음)
        }

        /// <summary>이번 프레임에 그릴 광원</summary>
        private struct Candidate
        {
            public float PixelRadius;           // 화면에서의 크기 (픽셀)
            public LightData Data;              // 셰이더에 올릴 값
        }

        private static readonly Comparison<Candidate> BY_SIZE = (a, b) => b.PixelRadius.CompareTo(a.PixelRadius);    // 큰 것부터

        private readonly LocalLightShader _shader;                              // 광원 셰이더
        private readonly uint _vao;                                             // 빈 정점 배열. 네모는 버텍스 셰이더가 만든다
        private readonly uint _ubo;                                             // 광원 목록
        private readonly List<PointLight> _lights = new List<PointLight>();      // 월드의 광원
        private readonly List<Candidate> _candidates = new List<Candidate>();    // 이번 프레임에 보이는 광원
        private readonly LightData[] _data = new LightData[MAX_LIGHTS];         // 올릴 배열
        private readonly float[] _black = new float[4];                         // 그림을 지우는 값
        private readonly LocalShadowMaps _shadows;                             // 가까운 광원의 섀도맵
        private uint _framebuffer;                                              // 빛을 모으는 프레임버퍼 (0 = 없음)
        private uint _texture;                                                  // 빛을 모으는 그림 (R11F_G11F_B10F)
        private int _width;                                                     // 그림의 너비 (픽셀)
        private int _height;                                                    // 그림의 높이 (픽셀)
        private bool _isDrawn;                                                  // 이번 프레임에 그렸는가

        /// <summary>이번 프레임의 빛 (선형 HDR, 알베도를 곱하기 전). 그리지 않았으면 0</summary>
        public uint Texture => _isDrawn ? _texture : 0;

        /// <summary>이번 프레임에 그린 광원의 수</summary>
        public int VisibleCount { get; private set; }

        /// <summary>월드에 있는 광원의 수 (꺼진 것도 센다)</summary>
        public int Count => _lights.Count;

        /// <summary>그림자를 쓰는가</summary>
        public bool IsShadowEnabled { get; set; } = true;

        /// <summary>지금 그림자가 있는 광원의 수</summary>
        public int ShadowCount => IsShadowEnabled ? _shadows.ActiveCount : 0;

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        /// <param name="projectPath">프로젝트 폴더 (`StrRes.PROJECT_PATH`)</param>
        public LocalLightRenderer(string projectPath)
        {
            _shader = new LocalLightShader(projectPath);
            _shadows = new LocalShadowMaps();
            _vao = Gl.GenVertexArray();
            _ubo = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.UniformBuffer, _ubo);
            Gl.BufferData(BufferTarget.UniformBuffer, (uint)(MAX_LIGHTS * Marshal.SizeOf<LightData>()), IntPtr.Zero, BufferUsage.DynamicDraw);
            Gl.BindBuffer(BufferTarget.UniformBuffer, 0);
        }

        /// <summary>광원을 넣는다.</summary>
        public void Add(PointLight light) => _lights.Add(light);

        /// <summary>광원을 뺀다.</summary>
        public void Remove(PointLight light) => _lights.Remove(light);

        /// <summary>
        /// 가까운 광원의 섀도맵을 그린다. `Render` 앞에 부른다. 끝나면 프레임버퍼 0 이 붙어 있고 면 제거는 꺼져 있다
        /// </summary>
        /// <param name="camera">화면의 카메라</param>
        /// <param name="caster">그림자를 드리우는 것</param>
        public void UpdateShadows(Camera camera, ILocalShadowCaster caster)
        {
            if (IsShadowEnabled) _shadows.Update(camera, _lights, caster);
        }

        /// <summary>마지막으로 부른 뒤에 섀도맵을 다시 그린 광원의 수</summary>
        public int TakeShadowRedrawCount() => _shadows.TakeRedrawCount();

        /// <summary>
        /// 보이는 광원의 빛을 그림에 더한다. 끝나면 깊이 검사와 섞기는 꺼져 있고
        /// 프레임버퍼와 뷰포트는 부른 쪽에서 다시 붙인다
        /// </summary>
        /// <param name="camera">카메라. `CloseNear` 가 정해진 뒤여야 한다</param>
        /// <param name="normal">G-버퍼의 법선 텍스처</param>
        /// <param name="depth">G-버퍼의 선형 깊이 텍스처</param>
        /// <param name="depthRenderbuffer">G-버퍼의 깊이 렌더버퍼</param>
        /// <param name="width">G-버퍼의 너비 (픽셀)</param>
        /// <param name="height">G-버퍼의 높이 (픽셀)</param>
        public void Render(Camera camera, uint normal, uint depth, uint depthRenderbuffer, int width, int height)
        {
            _isDrawn = false;
            VisibleCount = 0;
            if (width <= 0 || height <= 0) return;

            int count = Collect(camera, height);
            if (count == 0) return;

            Resize(width, height);
            if (_framebuffer == 0) return;

            Gl.BindBufferBase(BufferTarget.UniformBuffer, UboBindings.LocalLight, _ubo);
            Gl.BindBuffer(BufferTarget.UniformBuffer, _ubo);
            Gl.BufferSubData(BufferTarget.UniformBuffer, IntPtr.Zero, (uint)(count * Marshal.SizeOf<LightData>()), _data);
            Gl.BindBuffer(BufferTarget.UniformBuffer, 0);

            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _framebuffer);
            // G-버퍼를 다시 만들면 렌더버퍼가 바뀌므로 그릴 때마다 붙인다
            Gl.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthStencilAttachment,
                RenderbufferTarget.Renderbuffer, depthRenderbuffer);
            Gl.Viewport(0, 0, width, height);
            Gl.ClearBuffer(OpenGL.Buffer.Color, 0, _black);

            Gl.Disable(EnableCap.CullFace);
            Gl.Enable(EnableCap.DepthTest);
            Gl.DepthMask(false);
            Gl.DepthFunc(DepthFunction.Gequal);
            Gl.Enable(EnableCap.Blend);
            Gl.BlendFunc(BlendingFactor.One, BlendingFactor.One);

            _shader.Bind();
            _shader.LoadFrame(normal, depth);
            _shader.LoadShadows(_shadows.PointMap, _shadows.SpotMap);
            Gl.BindVertexArray(_vao);
            Gl.DrawArraysInstanced(PrimitiveType.TriangleStrip, 0, 4, count);
            Gl.BindVertexArray(0);
            _shader.Unbind();

            Gl.Disable(EnableCap.Blend);
            Gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);     // 글자와 메뉴가 쓰는 값으로 돌려놓는다
            Gl.Disable(EnableCap.DepthTest);
            Gl.DepthFunc(DepthFunction.Less);
            Gl.DepthMask(true);

            VisibleCount = count;
            _isDrawn = true;
        }

        /// <summary>GL 자원을 지운다. 셰이더도 함께 지운다</summary>
        public void Dispose()
        {
            ReleaseTarget();
            _shadows.Dispose();
            _shader.Dispose();
            Gl.DeleteVertexArrays(_vao);
            Gl.DeleteBuffers(_ubo);
        }

        /// <summary>보이는 광원을 골라 `_data` 에 채우고 수를 돌려준다. 넘치면 화면에서 작은 것부터 뺀다</summary>
        private int Collect(Camera camera, int height)
        {
            _candidates.Clear();
            if (_lights.Count == 0) return 0;

            Vertex3f eye = camera.Position;
            Vertex3f right = camera.Right, up = camera.Up, forward = camera.Forward;
            float focal = camera.FocalLength, aspect = camera.AspectRatio;
            float near = camera.CloseNear;

            for (int i = 0; i < _lights.Count; i++)
            {
                PointLight light = _lights[i];
                if (!light.IsEnabled || light.Intensity <= 0f) continue;

                Vertex3f relative = light.Position - eye;
                Vertex3f center = new Vertex3f(relative.Dot(right), relative.Dot(up), relative.Dot(forward));
                float radius = light.Radius;
                if (!LightExtent.IsSphereInView(center, radius, focal, aspect, near)) continue;

                float pixelRadius = center.z > radius ? radius * focal / center.z * height * 0.5f : height;
                if (pixelRadius < MIN_PIXEL_RADIUS) continue;
                if (!LightExtent.TryGetScreenRect(center, radius, focal, aspect, out Vertex4f rect)) continue;

                float nearZ = Math.Max(center.z - radius, near);
                float farZ = center.z + radius;
                Vertex3f color = light.Color * light.Intensity;

                Vertex4f shadow = new Vertex4f(0f, 0f, 0f, -1f);
                float strength = 0f;
                if (IsShadowEnabled && _shadows.TryGet(light, out Vertex3f drawn, out int slot, out strength))
                {
                    Vertex3f from = drawn - eye;
                    shadow = new Vertex4f(from.x, from.y, from.z, slot);
                }

                _candidates.Add(new Candidate
                {
                    PixelRadius = pixelRadius,
                    Data = new LightData
                    {
                        PositionRadius = new Vertex4f(relative.x, relative.y, relative.z, radius),
                        ColorCone = new Vertex4f(color.x, color.y, color.z, light.ConeOuterCos),
                        AxisCone = light.ConeAxis,
                        Rect = rect,
                        Depth = new Vertex4f(nearZ, farZ, LightExtent.GetNdcDepth(farZ, near, Camera.CLOSE_FAR), strength),
                        Shadow = shadow,
                    }
                });
            }

            if (_candidates.Count > MAX_LIGHTS) _candidates.Sort(BY_SIZE);

            int count = Math.Min(_candidates.Count, MAX_LIGHTS);
            for (int i = 0; i < count; i++) _data[i] = _candidates[i].Data;
            return count;
        }

        /// <summary>화면의 크기가 바뀌었으면 그림을 다시 만든다.</summary>
        private void Resize(int width, int height)
        {
            if (width == _width && height == _height) return;

            ReleaseTarget();
            _width = width;
            _height = height;

            _texture = Gl.GenTexture();
            Gl.ActiveTexture(TextureUnit.Texture0);
            Gl.BindTexture(TextureTarget.Texture2d, _texture);
            Gl.TexImage2D(TextureTarget.Texture2d, 0, InternalFormat.R11fG11fB10f, width, height, 0, PixelFormat.Rgb, PixelType.Float, IntPtr.Zero);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Nearest);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Nearest);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
            Gl.BindTexture(TextureTarget.Texture2d, 0);

            uint framebuffer = Gl.GenFramebuffer();
            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, framebuffer);
            Gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2d, _texture, 0);
            FramebufferStatus status = Gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
            if (status == FramebufferStatus.FramebufferComplete)
            {
                _framebuffer = framebuffer;
                return;
            }

            // 크기를 남겨 두어 프레임마다 다시 만들지 않는다
            Console.WriteLine($"[LocalLight] 프레임버퍼를 만들지 못해 광원을 그리지 않는다: {status}");
            Gl.DeleteFramebuffers(framebuffer);
        }

        private void ReleaseTarget()
        {
            if (_framebuffer != 0) Gl.DeleteFramebuffers(_framebuffer);
            if (_texture != 0) Gl.DeleteTextures(_texture);
            _framebuffer = 0;
            _texture = 0;
            _width = 0;
            _height = 0;
            _isDrawn = false;
        }
    }
}
