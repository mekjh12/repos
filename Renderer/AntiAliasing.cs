using OpenGL;
using Shader;
using System;

namespace Renderer
{
    /// <summary>
    /// # 계단 줄이기 (AntiAliasing)
    /// 3D 화면을 텍스처에 그려 두었다가, 경계의 계단을 부드럽게 하며 화면(프레임버퍼 0)으로 옮긴다 (FXAA)
    ///
    /// ## 쓰는 순서
    /// 1. `Begin`: 이 뒤에 그리는 것은 텍스처에 들어간다
    /// 2. 디퍼드와 연기를 그린다
    /// 3. `End`: 화면으로 옮긴다
    /// 4. 깊이 복사, 글자와 메뉴. 글자는 흐려지지 않는다
    ///
    /// - 끄면 `Begin` 이 프레임버퍼 0 을 붙인다. 이것이 없을 때와 똑같이 그린다
    /// - 텍스처는 창의 크기가 바뀌면 다시 만든다
    /// ! 텍스처에는 깊이가 없다. `Begin` 과 `End` 사이에서는 깊이 테스트가 듣지 않는다
    /// </summary>
    public sealed class AntiAliasing : IDisposable
    {
        private readonly FxaaShader _shader;    // 계단 줄이기 셰이더
        private readonly uint _vao;             // 빈 정점 배열. 사각형은 지오메트리 셰이더가 만든다
        private uint _framebuffer;              // 3D 화면을 그리는 프레임버퍼
        private uint _scene;                    // 3D 화면 (RGBA8)
        private int _width;                     // 텍스처의 너비 (픽셀)
        private int _height;                    // 텍스처의 높이 (픽셀)
        private bool _isDrawing;                // 텍스처에 그리는 중인가. Begin 과 End 사이에서 껐다 켜도 짝이 맞는다

        /// <summary>계단을 줄일 것인가</summary>
        public bool IsEnabled { get; set; } = true;

        /// <summary>지금 3D 화면을 그리는 프레임버퍼. `Begin` 과 `End` 사이에서 다른 곳에 그렸다가 돌아올 때 붙인다</summary>
        public uint Target => _isDrawing ? _framebuffer : 0;

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        /// <param name="projectPath">프로젝트 폴더 (`StrRes.PROJECT_PATH`)</param>
        public AntiAliasing(string projectPath)
        {
            _shader = new FxaaShader(projectPath);
            _vao = Gl.GenVertexArray();
        }

        /// <summary>그릴 곳을 붙인다. 켜져 있으면 텍스처, 꺼져 있으면 프레임버퍼 0 이다.</summary>
        /// <param name="width">화면 너비 (픽셀)</param>
        /// <param name="height">화면 높이 (픽셀)</param>
        public void Begin(int width, int height)
        {
            _isDrawing = IsEnabled && width > 0 && height > 0;
            if (_isDrawing) Resize(width, height);

            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _isDrawing ? _framebuffer : 0);
            Gl.Viewport(0, 0, width, height);
        }

        /// <summary>그린 화면을 프레임버퍼 0 으로 옮기며 계단을 줄인다. 끝나면 프레임버퍼 0 이 붙어 있다.</summary>
        public void End()
        {
            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
            if (!_isDrawing) return;
            _isDrawing = false;

            bool isDepthTested = Gl.IsEnabled(EnableCap.DepthTest);
            bool isCulled = Gl.IsEnabled(EnableCap.CullFace);
            Gl.Disable(EnableCap.DepthTest);
            Gl.Disable(EnableCap.CullFace);
            Gl.Disable(EnableCap.Blend);
            Gl.Viewport(0, 0, _width, _height);

            _shader.Bind();
            _shader.LoadScene(_scene);
            Gl.BindVertexArray(_vao);
            Gl.DrawArrays(PrimitiveType.Points, 0, 1);
            Gl.BindVertexArray(0);
            Gl.BindTexture(TextureTarget.Texture2d, 0);
            _shader.Unbind();

            if (isDepthTested) Gl.Enable(EnableCap.DepthTest);
            if (isCulled) Gl.Enable(EnableCap.CullFace);
        }

        /// <summary>
        /// GL 자원을 지운다. 셰이더도 함께 지운다
        /// </summary>
        public void Dispose()
        {
            DeleteTarget();
            Gl.DeleteVertexArrays(_vao);
            _shader.Dispose();
        }

        /// <summary>크기가 바뀌었으면 텍스처와 프레임버퍼를 다시 만든다.</summary>
        private void Resize(int width, int height)
        {
            if (_framebuffer != 0 && width == _width && height == _height) return;

            DeleteTarget();
            _width = width;
            _height = height;

            _scene = Gl.GenTexture();
            Gl.ActiveTexture(TextureUnit.Texture0);
            Gl.BindTexture(TextureTarget.Texture2d, _scene);
            Gl.TexImage2D(TextureTarget.Texture2d, 0, InternalFormat.Rgba8, width, height, 0, PixelFormat.Rgba, PixelType.UnsignedByte, IntPtr.Zero);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
            Gl.BindTexture(TextureTarget.Texture2d, 0);

            _framebuffer = Gl.GenFramebuffer();
            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _framebuffer);
            Gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2d, _scene, 0);
            FramebufferStatus status = Gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
            if (status == FramebufferStatus.FramebufferComplete) return;

            // 만들지 못하면 끄고 그대로 그린다. 화면이 검게 나오는 것보다 낫다
            Console.WriteLine($"[AntiAliasing] 프레임버퍼를 만들지 못해 끕니다: {status}");
            DeleteTarget();
            IsEnabled = false;
            _isDrawing = false;
        }

        /// <summary>텍스처와 프레임버퍼를 지운다.</summary>
        private void DeleteTarget()
        {
            if (_framebuffer != 0) Gl.DeleteFramebuffers(_framebuffer);
            if (_scene != 0) Gl.DeleteTextures(_scene);
            _framebuffer = 0;
            _scene = 0;
        }
    }
}