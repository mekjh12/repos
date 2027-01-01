using OpenGL;
using System;
using ZetaExt;

namespace Renderer
{
    /// <summary>
    /// # 구석의 그늘 (AmbientShade)
    /// 처마 밑, 담 밑처럼 하늘이 가려진 곳의 **하늘빛**을 줄인다 (화면의 깊이만 보는 SSAO, GTAO)
    ///
    /// ## 그리기 (모두 절반 해상도)
    /// 1. 깊이를 줄인다. 식생은 음수로 적는다 (`AoDepth.frag`)
    /// 2. 픽셀마다 한 방향의 지평선을 잰다 (`AoTrace.frag`)
    /// 3. 4x4 를 섞어 무늬를 지운다 (`AoBlur.frag`)
    ///
    /// 디퍼드가 `Texture` 를 깊이에 맞춰 키워 읽고, `Strength` 만큼 거듭제곱해 하늘빛에 곱한다
    ///
    /// ---
    /// > 풀과 나뭇잎은 남을 가리지 않는다. 가리게 하면 걸을 때 땅이 깜빡인다
    /// ! 화면에 보이지 않는 것은 가리지 못한다
    /// ! 카메라 UBO 를 읽는다. 디퍼드 앞에 부른다. 메인 스레드 전용이다
    /// </summary>
    public sealed class AmbientShade : IDisposable
    {
        private const float DEFAULT_STRENGTH = 1.5f;    // 처음의 세기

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

        private readonly AoDepthShader _depthShader;    // 깊이를 줄이는 셰이더
        private readonly AoTraceShader _traceShader;    // 지평선을 재는 셰이더
        private readonly AoBlurShader _blurShader;      // 섞는 셰이더
        private readonly uint _vao;                     // 빈 정점 배열. 사각형은 지오메트리 셰이더가 만든다
        private Target _depth;                          // 절반 해상도의 깊이 (R32F)
        private Target _trace;                          // 잰 값과 깊이 (RG16F)
        private Target _blur;                           // 섞은 값과 깊이 (RG16F)
        private int _width;                             // 그림을 만든 때의 화면 너비 (픽셀)
        private int _height;                            // 그림을 만든 때의 화면 높이 (픽셀)
        private bool _isDrawn;                          // 이번 프레임에 그렸는가

        /// <summary>구석의 그늘을 그릴 것인가</summary>
        public bool IsEnabled { get; set; } = true;

        /// <summary>짙기. 1 = 계산 그대로, 클수록 짙다</summary>
        public float Strength { get; set; } = DEFAULT_STRENGTH;

        /// <summary>이번 프레임의 결과 (x = 열린 만큼, y = 깊이 m). 그리지 않았으면 0</summary>
        public uint Texture => _isDrawn ? _blur.Texture : 0;

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        /// <param name="projectPath">프로젝트 폴더 (`StrRes.PROJECT_PATH`)</param>
        public AmbientShade(string projectPath)
        {
            _depthShader = new AoDepthShader(projectPath);
            _traceShader = new AoTraceShader(projectPath);
            _blurShader = new AoBlurShader(projectPath);
            _vao = Gl.GenVertexArray();
        }

        /// <summary>
        /// G-버퍼에서 구석의 그늘을 구한다. 끝나면 깊이 검사, 면 제거, 섞기는 꺼져 있고
        /// 프레임버퍼와 뷰포트는 부른 쪽에서 다시 붙인다
        /// </summary>
        /// <param name="normal">G-버퍼의 법선 텍스처</param>
        /// <param name="depth">G-버퍼의 선형 깊이 텍스처</param>
        /// <param name="width">G-버퍼의 너비 (픽셀)</param>
        /// <param name="height">G-버퍼의 높이 (픽셀)</param>
        public void Render(uint normal, uint depth, int width, int height)
        {
            _isDrawn = false;
            if (!IsEnabled)
            {
                ReleaseTargets();
                return;
            }
            if (width <= 1 || height <= 1) return;

            Resize(width, height);
            if (!_depth.IsReady || !_trace.IsReady || !_blur.IsReady) return;

            Gl.Disable(EnableCap.DepthTest);
            Gl.Disable(EnableCap.CullFace);
            Gl.Disable(EnableCap.Blend);
            Gl.BindVertexArray(_vao);

            GpuTimerManager.Begin("Shade_Depth");
            _depth.Bind();
            _depthShader.Bind();
            _depthShader.LoadFrame(normal, depth);
            Gl.DrawArrays(PrimitiveType.Points, 0, 1);
            _depthShader.Unbind();
            GpuTimerManager.End("Shade_Depth");

            GpuTimerManager.Begin("Shade_Trace");
            _trace.Bind();
            _traceShader.Bind();
            _traceShader.LoadFrame(normal, _depth.Texture);
            Gl.DrawArrays(PrimitiveType.Points, 0, 1);
            _traceShader.Unbind();
            GpuTimerManager.End("Shade_Trace");

            GpuTimerManager.Begin("Shade_Blur");
            _blur.Bind();
            _blurShader.Bind();
            _blurShader.LoadFrame(_trace.Texture, normal);
            Gl.DrawArrays(PrimitiveType.Points, 0, 1);
            _blurShader.Unbind();
            GpuTimerManager.End("Shade_Blur");

            Gl.BindVertexArray(0);
            _isDrawn = true;
        }

        /// <summary>GL 자원을 지운다. 셰이더도 함께 지운다</summary>
        public void Dispose()
        {
            ReleaseTargets();
            _depthShader.Dispose();
            _traceShader.Dispose();
            _blurShader.Dispose();
            Gl.DeleteVertexArrays(_vao);
        }

        /// <summary>화면의 크기가 바뀌었으면 그림 셋을 다시 만든다.</summary>
        private void Resize(int width, int height)
        {
            if (width == _width && height == _height) return;

            ReleaseTargets();
            _width = width;
            _height = height;
            int halfWidth = (width + 1) / 2, halfHeight = (height + 1) / 2;
            _depth = CreateTarget(halfWidth, halfHeight, InternalFormat.R32f, PixelFormat.Red);
            _trace = CreateTarget(halfWidth, halfHeight, InternalFormat.Rg16f, PixelFormat.Rg);
            _blur = CreateTarget(halfWidth, halfHeight, InternalFormat.Rg16f, PixelFormat.Rg);
        }

        private void ReleaseTargets()
        {
            _depth.Release();
            _trace.Release();
            _blur.Release();
            _width = 0;
            _height = 0;
            _isDrawn = false;
        }

        /// <summary>그림 하나와 그 프레임버퍼를 만든다. 못 만들면 `IsReady` 가 false 이다</summary>
        private static Target CreateTarget(int width, int height, InternalFormat format, PixelFormat pixel)
        {
            Target target = new Target { Width = width, Height = height, Texture = Gl.GenTexture() };
            Gl.ActiveTexture(TextureUnit.Texture0);
            Gl.BindTexture(TextureTarget.Texture2d, target.Texture);
            Gl.TexImage2D(TextureTarget.Texture2d, 0, format, width, height, 0, pixel, PixelType.Float, IntPtr.Zero);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Nearest);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Nearest);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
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
            Console.WriteLine($"[AmbientShade] 프레임버퍼를 만들지 못해 구석의 그늘을 그리지 않는다: {status}");
            Gl.DeleteFramebuffers(framebuffer);
            return target;
        }
    }
}
