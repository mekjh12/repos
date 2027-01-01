using Common;
using OpenGL;
using Shader;
using System;

namespace GlWindow
{
    /// <summary>
    /// Deferred Rendering을 위한 G-Buffer 렌더 타겟 (픽셀당 12B + 깊이 렌더버퍼 4B)
    /// - ColorAttachment0: RGBA8    (알베도 RGB, A 예비)
    /// - ColorAttachment1: RGB10A2  (팔면체 법선 RG, B 모델별 값, A 셰이딩 모델 2비트)  → inc_gbuffer.glsl
    /// - ColorAttachment2: R32F     (선형 깊이 = viewZ / DEPTH_SCALE)
    /// - DepthAttachment: Renderbuffer (깊이 테스트 전용)
    /// 월드 위치와 Structure 는 저장하지 않는다 (필요하면 선형 깊이로 복원).
    /// </summary>
    public class GBuffer
    {
        // 멤버 변수로 한 번만 할당
        private static readonly int[] MRT_DRAW_BUFFERS = new int[]
        {
            Gl.COLOR_ATTACHMENT0,
            Gl.COLOR_ATTACHMENT1,
            Gl.COLOR_ATTACHMENT2
        };

        public uint FramebufferId { get; private set; }

        public uint AlbedoTextureId { get; private set; }     // Albedo/Color
        public uint NormalTextureId { get; private set; }     // 팔면체 법선 + 모델 (RGB10A2)
        public uint DepthTextureId { get; private set; }      // Linear Depth

        /// <summary>깊이 검사용 렌더버퍼. 뒤 패스가 G-버퍼의 깊이로 가릴 때 붙인다 (`LocalLightRenderer`)</summary>
        public uint DepthRenderbufferId => _depthRenderbuffer;

        private uint _depthRenderbuffer;  // 깊이 테스트 전용

        private int _width;
        private int _height;

        /// <summary>
        /// G-Buffer 초기화
        /// </summary>
        public void Initialize(int width, int height)
        {
            _width = width;
            _height = height;

            // FBO 생성
            FramebufferId = Gl.GenFramebuffer();
            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, FramebufferId);

            // ============================================
            // ColorAttachment0: RGBA8 (알베도)
            // ============================================
            AlbedoTextureId = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2d, AlbedoTextureId);
            Gl.TexImage2D(
                TextureTarget.Texture2d,
                0,
                InternalFormat.Rgba8,
                width, height,
                0,
                PixelFormat.Rgba,
                PixelType.UnsignedByte,
                IntPtr.Zero
            );
            SetTextureParameters(TextureTarget.Texture2d);
            Gl.FramebufferTexture2D(
                FramebufferTarget.Framebuffer,
                FramebufferAttachment.ColorAttachment0,
                TextureTarget.Texture2d,
                AlbedoTextureId,
                0
            );

            // ============================================
            // ColorAttachment1: RGB10A2 (법선)
            // RG: 팔면체 법선, B: 모델별 값(식생 = 투과), A: 셰이딩 모델 (2비트, 모델/3)
            // UNORM 이라 셰이더는 0~1 로 써야 한다.
            // ============================================
            NormalTextureId = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2d, NormalTextureId);
            Gl.TexImage2D(
                TextureTarget.Texture2d,
                0,
                InternalFormat.Rgb10A2,
                width, height,
                0,
                PixelFormat.Rgba,
                PixelType.UnsignedInt2101010Rev,
                IntPtr.Zero
            );
            SetTextureParameters(TextureTarget.Texture2d);
            Gl.FramebufferTexture2D(
                FramebufferTarget.Framebuffer,
                FramebufferAttachment.ColorAttachment1,
                TextureTarget.Texture2d,
                NormalTextureId,
                0
            );

            // ============================================
            // ColorAttachment2: R32F (선형 깊이)
            // ============================================
            DepthTextureId = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2d, DepthTextureId);
            Gl.TexImage2D(
                TextureTarget.Texture2d,
                0,
                InternalFormat.R32f,
                width, height,
                0,
                PixelFormat.Red,
                PixelType.Float,
                IntPtr.Zero
            );
            SetTextureParameters(TextureTarget.Texture2d);
            Gl.FramebufferTexture2D(
                FramebufferTarget.Framebuffer,
                FramebufferAttachment.ColorAttachment2,
                TextureTarget.Texture2d,
                DepthTextureId,
                0
            );

            // ============================================
            // DepthAttachment: Renderbuffer (깊이 테스트 전용)
            // ============================================
            _depthRenderbuffer = Gl.GenRenderbuffer();
            Gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, _depthRenderbuffer);
            Gl.RenderbufferStorage(
                RenderbufferTarget.Renderbuffer,
                InternalFormat.Depth24Stencil8,
                width, height
            );
            Gl.FramebufferRenderbuffer(
                FramebufferTarget.Framebuffer,
                FramebufferAttachment.DepthStencilAttachment,
                RenderbufferTarget.Renderbuffer,
                _depthRenderbuffer
            );

            // ============================================
            // MRT 드로우 버퍼 설정 (3개)
            // ============================================
            Gl.DrawBuffers(MRT_DRAW_BUFFERS);

            // FBO 완성도 체크
            var status = Gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
            if (status != FramebufferStatus.FramebufferComplete)
            {
                throw new Exception($"RenderTarget Framebuffer incomplete: {status}");
            }

            Gl.BindTexture(TextureTarget.Texture2d, 0);
            Gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, 0);
            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);

            Console.WriteLine($"*** G-Buffer RenderTarget 생성 완료: {width}x{height}");
            Console.WriteLine($"\t- Attachment0: RGBA8 (알베도)");
            Console.WriteLine($"\t- Attachment1: RGB10A2 (팔면체 법선 + 셰이딩 모델)");
            Console.WriteLine($"\t- Attachment2: R32F (선형 깊이)");
            Console.WriteLine($"\t- Depth: Renderbuffer");

            // 메모리 사용량
            long memoryBytes = (long)width * height * (
                4 +      // RGBA8
                4 +      // RGB10A2 (법선)
                4 +      // R32F (깊이)
                4        // Depth renderbuffer
            );
            Console.WriteLine($"   - 예상 메모리: {memoryBytes / 1024.0 / 1024.0:F2} MB");
        }

        /// <summary>
        /// 텍스처 공통 파라미터 설정
        /// </summary>
        private void SetTextureParameters(TextureTarget target)
        {
            Gl.TexParameter(target, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Nearest);
            Gl.TexParameter(target, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Nearest);
            Gl.TexParameter(target, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            Gl.TexParameter(target, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
        }


        public void Bind()
        {
            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, FramebufferId);
            Gl.DrawBuffers(MRT_DRAW_BUFFERS);
        }

        public void Unbind()
        {
            Gl.BindFramebuffer(FramebufferTarget.DrawFramebuffer, 0);
            Gl.DrawBuffer(DrawBufferMode.Back);
        }

        /// <summary>
        /// FBO의 특정 컬러 버퍼를 대상 프레임버퍼로 복사합니다.
        /// </summary>
        /// <param name="screenWidth">대상 프레임버퍼의 너비 (픽셀)</param>
        /// <param name="screenHeight">대상 프레임버퍼의 높이 (픽셀)</param>
        /// <param name="targetFramebufferId">복사 대상 프레임버퍼 ID. 0이면 기본 화면 프레임버퍼로 복사합니다. (기본값: 0)</param>
        /// <param name="attachmentIndex">읽어올 컬러 어태치먼트 인덱스. 0 = 알베도, 1 = 법선(인코딩 값 그대로), 2 = 깊이 (기본값: 0)</param>
        /// <param name="blitFramebufferFilter">크기가 다를 때 사용할 필터링 방식. (기본값: Nearest)</param>
        public void BlitToScreen(int screenWidth, int screenHeight, uint targetFramebufferId = 0, int attachmentIndex = 0, BlitFramebufferFilter blitFramebufferFilter = BlitFramebufferFilter.Nearest)
        {
            Gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, FramebufferId);
            Gl.BindFramebuffer(FramebufferTarget.DrawFramebuffer, targetFramebufferId);

            // 읽을 attachment 선택
            ReadBufferMode readBuffer = (ReadBufferMode)(Gl.COLOR_ATTACHMENT0 + attachmentIndex);
            Gl.ReadBuffer(readBuffer);

            Gl.BlitFramebuffer(
                0, 0, _width, _height,
                0, 0, screenWidth, screenHeight,
                ClearBufferMask.ColorBufferBit,
                blitFramebufferFilter
            );

            Gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, 0);
        }

        /// <summary>
        /// G-Buffer 디버그 시각화 (좌상 알베도 / 우상 법선(인코딩 값) / 우하 깊이 히트맵)
        /// </summary>
        public void BlitDebugView(int screenWidth, int screenHeight, RenderDepthBufferShader depthShader)
        {
            Gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, FramebufferId);
            Gl.BindFramebuffer(FramebufferTarget.DrawFramebuffer, 0);

            int halfW = screenWidth / 2;
            int halfH = screenHeight / 2;

            // 좌상: 알베도
            Gl.ReadBuffer(ReadBufferMode.ColorAttachment0);
            Gl.BlitFramebuffer(
                0, 0, _width, _height,
                0, halfH, halfW, screenHeight,
                ClearBufferMask.ColorBufferBit,
                BlitFramebufferFilter.Nearest
            );

            // 우상: 법선 (팔면체 인코딩 값 그대로 — 색은 법선 방향이 아니라 인코딩 값)
            Gl.ReadBuffer(ReadBufferMode.ColorAttachment1);
            Gl.BlitFramebuffer(
                0, 0, _width, _height,
                halfW, halfH, screenWidth, screenHeight,
                ClearBufferMask.ColorBufferBit,
                BlitFramebufferFilter.Nearest
            );

            // FBO 언바인드
            Gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, 0);

            // 우하: 깊이 (히트맵 색상 셰이더 사용)
            Gl.Viewport(halfW, 0, halfW, halfH);

            depthShader.Bind();
            depthShader.LoadIsPerspective(true);
            depthShader.LoadCameraNear(0.1f);    // 실제 카메라 값으로 교체
            depthShader.LoadCameraFar(100000.0f); // 실제 카메라 값으로 교체
            depthShader.LoadDepthTexture(TextureUnit.Texture0, DepthTextureId);

            Gl.DrawArrays(PrimitiveType.Points, 0, 1);

            depthShader.Unbind();

            // 뷰포트 복원
            Gl.Viewport(0, 0, screenWidth, screenHeight);
        }

        public void Dispose()
        {
            if (_depthRenderbuffer != 0) Gl.DeleteRenderbuffers(_depthRenderbuffer);
            if (DepthTextureId != 0) Gl.DeleteTextures(DepthTextureId);
            if (NormalTextureId != 0) Gl.DeleteTextures(NormalTextureId);
            if (AlbedoTextureId != 0) Gl.DeleteTextures(AlbedoTextureId);
            if (FramebufferId != 0) Gl.DeleteFramebuffers(FramebufferId);
        }
    }
}