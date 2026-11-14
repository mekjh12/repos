using OpenGL;
using System;
using System.Runtime.InteropServices;

namespace BillBoard
{
    /// <summary>
    /// OpenGL 렌더 타겟 (FBO + 컬러 텍스처 N장 + 선택적 깊이 렌더버퍼).
    /// 기존 BillBoard.RenderTarget2D 를 다시 정리한 것. 바뀐 점:
    ///   - unsafe 제거 (GCHandle) → AllowUnsafeBlocks 불필요
    ///   - MRT 첨부별 읽기 ReadColor(index) / 클리어 ClearColor(index), ClearDepth
    ///   - Bind() 가 FBO · DrawBuffers · 뷰포트를 한 번에 설정
    ///   - Dispose 후 핸들을 0 으로
    ///
    /// 사용 패턴
    ///   using (var rt = new RenderTarget2D(w, h, false, SurfaceFormat.Color, DepthFormat.Depth24, 2))
    ///   {
    ///       rt.Bind(); rt.ClearColor(0, ...); rt.ClearDepth();
    ///       ... 그리기 ...
    ///       rt.ReadColor(0, bytes);
    ///       RenderTarget2D.Unbind();
    ///   }
    /// </summary>
    public class RenderTarget2D : IDisposable
    {
        private uint _frameBuffer;
        private readonly uint[] _colorTextures;
        private uint _depthHandle;

        public int Width { get; }
        public int Height { get; }
        public SurfaceFormat Format { get; }
        public DepthFormat DepthFormat { get; }
        public int ColorAttachmentCount => _colorTextures.Length;

        public uint FrameBuffer => _frameBuffer;
        /// <summary>첫 번째 컬러 텍스처 (기존 호환).</summary>
        public uint TextureHandle => _colorTextures[0];
        public uint DepthHandle => _depthHandle;
        public uint GetColorTexture(int index) => _colorTextures[index];

        public RenderTarget2D(int width, int height, bool generateMips,
            SurfaceFormat format, DepthFormat depthFormat, int colorAttachmentCount = 1)
        {
            if (width <= 0 || height <= 0) throw new ArgumentException($"[RenderTarget2D] 크기 오류: {width}x{height}");
            if (colorAttachmentCount < 1) throw new ArgumentException("[RenderTarget2D] 컬러 첨부는 1개 이상이어야 합니다.");

            Width = width;
            Height = height;
            Format = format;
            DepthFormat = depthFormat;
            _colorTextures = new uint[colorAttachmentCount];

            try
            {
                Create(generateMips);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private void Create(bool generateMips)
        {
            _frameBuffer = Gl.GenFramebuffer();
            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _frameBuffer);

            for (int i = 0; i < _colorTextures.Length; i++)
            {
                _colorTextures[i] = Gl.GenTexture();
                Gl.BindTexture(TextureTarget.Texture2d, _colorTextures[i]);
                Gl.TexImage2D(TextureTarget.Texture2d, 0, GetInternalFormat(),
                    Width, Height, 0, GetPixelFormat(), GetPixelType(), IntPtr.Zero);

                Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter,
                    (int)(generateMips ? TextureMinFilter.LinearMipmapLinear : TextureMinFilter.Linear));
                Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
                Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
                Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
                if (generateMips) Gl.GenerateMipmap(TextureTarget.Texture2d);

                Gl.FramebufferTexture2D(FramebufferTarget.Framebuffer,
                    FramebufferAttachment.ColorAttachment0 + i, TextureTarget.Texture2d, _colorTextures[i], 0);
            }
            Gl.DrawBuffers(DrawBufferList());

            if (DepthFormat != DepthFormat.None)
            {
                _depthHandle = Gl.GenRenderbuffer();
                Gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, _depthHandle);
                Gl.RenderbufferStorage(RenderbufferTarget.Renderbuffer, GetDepthStorage(), Width, Height);
                Gl.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment,
                    RenderbufferTarget.Renderbuffer, _depthHandle);
                Gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, 0);
            }

            FramebufferStatus status = Gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
            Gl.BindTexture(TextureTarget.Texture2d, 0);

            if (status != FramebufferStatus.FramebufferComplete)
                throw new InvalidOperationException($"[RenderTarget2D] FBO 생성 실패: {status}");
        }

        private int[] DrawBufferList()
        {
            var list = new int[_colorTextures.Length];
            for (int i = 0; i < list.Length; i++) list[i] = (int)(FramebufferAttachment.ColorAttachment0 + i);
            return list;
        }

        // =================================================================
        //  바인딩 · 클리어
        // =================================================================

        /// <summary>FBO 바인딩 + 모든 컬러 첨부에 출력 + 뷰포트 = 전체.</summary>
        public void Bind()
        {
            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _frameBuffer);
            Gl.DrawBuffers(DrawBufferList());
            Gl.Viewport(0, 0, Width, Height);
        }

        /// <summary>기본 프레임버퍼(0)로. 뷰포트는 호출 측이 다시 설정할 것.</summary>
        public static void Unbind() => Gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);

        /// <summary>컬러 첨부 하나를 지운다 (Bind 이후). rgba 4개.</summary>
        public void ClearColor(int index, float[] rgba) => Gl.ClearBuffer(OpenGL.Buffer.Color, index, rgba);

        /// <summary>깊이를 지운다 (Bind 이후).</summary>
        public void ClearDepth(float depth = 1f) => Gl.ClearBuffer(OpenGL.Buffer.Depth, 0, new[] { depth });

        // =================================================================
        //  읽기
        // =================================================================

        /// <summary>
        /// 컬러 첨부 하나를 읽는다 (GL 순서: 아래 행부터).
        /// Color 형식이면 byte[Width×Height×4], Rgba32 형식이면 float[Width×Height×4].
        /// </summary>
        public void ReadColor<T>(int index, T[] dst) where T : struct
        {
            if (index < 0 || index >= _colorTextures.Length) throw new ArgumentOutOfRangeException(nameof(index));
            int need = Width * Height * 4;
            if (dst == null || dst.Length < need) throw new ArgumentException($"[RenderTarget2D] 배열이 작습니다: {need} 필요");

            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _frameBuffer);
            Gl.ReadBuffer(ReadBufferMode.ColorAttachment0 + index);
            GCHandle h = GCHandle.Alloc(dst, GCHandleType.Pinned);
            try
            {
                Gl.ReadPixels(0, 0, Width, Height, GetPixelFormat(), GetPixelType(), h.AddrOfPinnedObject());
            }
            finally { h.Free(); }
        }

        /// <summary>기존 호환: 첫 번째 컬러 첨부를 읽고 기본 프레임버퍼로 돌아간다.</summary>
        public void GetData<T>(T[] data) where T : struct
        {
            ReadColor(0, data);
            Unbind();
        }

        // =================================================================
        //  형식
        // =================================================================

        private InternalFormat GetInternalFormat()
        {
            switch (Format)
            {
                case SurfaceFormat.Color: return InternalFormat.Rgba8;
                case SurfaceFormat.Rgba32: return InternalFormat.Rgba32f;
                default: throw new ArgumentException($"지원하지 않는 형식: {Format}");
            }
        }

        private PixelFormat GetPixelFormat() => PixelFormat.Rgba;

        private PixelType GetPixelType()
            => Format == SurfaceFormat.Rgba32 ? PixelType.Float : PixelType.UnsignedByte;

        private InternalFormat GetDepthStorage()
        {
            switch (DepthFormat)
            {
                case DepthFormat.Depth16: return InternalFormat.DepthComponent16;
                case DepthFormat.Depth24: return InternalFormat.DepthComponent24;
                case DepthFormat.Depth32: return InternalFormat.DepthComponent32;
                default: throw new ArgumentException($"지원하지 않는 깊이 형식: {DepthFormat}");
            }
        }

        public void Dispose()
        {
            if (_frameBuffer != 0) { Gl.DeleteFramebuffers(_frameBuffer); _frameBuffer = 0; }
            if (_depthHandle != 0) { Gl.DeleteRenderbuffers(_depthHandle); _depthHandle = 0; }
            for (int i = 0; i < _colorTextures.Length; i++)
            {
                if (_colorTextures[i] == 0) continue;
                Gl.DeleteTextures(_colorTextures[i]);
                _colorTextures[i] = 0;
            }
        }
    }

    /// <summary>컬러 첨부 형식.</summary>
    public enum SurfaceFormat
    {
        /// <summary>RGBA8</summary>
        Color,
        /// <summary>RGBA32F</summary>
        Rgba32,
    }

    /// <summary>깊이 렌더버퍼 형식.</summary>
    public enum DepthFormat
    {
        None,
        Depth16,
        Depth24,
        Depth32,
    }
}
