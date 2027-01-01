using OpenGL;
using System;
using Structures;

namespace Landscape
{
    /// <summary>
    /// # 비친 풍경의 텍스처 (RiverReflection)
    /// 수면에 비친 풍경을 담는 절반 해상도 텍스처와, 화면에 물이 있는지 세는 쿼리를 갖는다. 그리는 일은 `RiverRenderer` 가 한다
    ///
    /// ## 비용을 줄이는 길
    /// - 가로와 세로를 절반으로 줄인다 -> 픽셀이 4분의 1 이다
    /// - 물을 그릴 때마다 보인 픽셀이 있는지 센다. 없으면 다음 프레임부터 비침을 구하지 않는다
    /// - 물이 보이는 동안에는 `COUNT_INTERVAL` 프레임에 한 번만 센다
    /// - 쿼리의 답은 기다리지 않는다. 한두 프레임 늦게 온 것을 쓴다 -> 물이 막 보이기 시작한 한두 프레임은 하늘만 비친다
    /// - 끄면 텍스처를 지운다
    ///
    /// ! 메인 스레드 전용이다 (GL 컨텍스트)
    /// </summary>
    public sealed class RiverReflection : IDisposable
    {
        private const int QUERIES = 4;              // 돌려 쓰는 쿼리의 수. 답이 이보다 늦으면 그 프레임은 세지 않는다
        private const int COUNT_INTERVAL = 4;       // 물이 보이는 동안 세는 간격 (프레임)

        private readonly uint[] _queries = new uint[QUERIES];       // 물 픽셀이 있는지 세는 쿼리
        private int _asked;                         // 다음에 물을 쿼리
        private int _waiting;                       // 답을 기다리는 쿼리의 수
        private int _skipped;                       // 세지 않고 지나간 프레임의 수
        private bool _isCounting;                   // 세는 중인가
        private uint _framebuffer;                  // 비친 풍경을 그리는 프레임버퍼 (0 = 없음)
        private uint _texture;                      // 비친 풍경 (RGBA8, a = 구해 둔 곳)
        private int _width;                         // 텍스처의 너비 (픽셀)
        private int _height;                        // 텍스처의 높이 (픽셀)

        /// <summary>비친 풍경 (RGBA8). 만들지 않았으면 0</summary>
        public uint Texture => _texture;

        /// <summary>얼마 전에 그린 화면에 물이 있었는가</summary>
        public bool IsWaterSeen { get; private set; }

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        public RiverReflection()
        {
            Gl.GenQueries(_queries);
        }

        /// <summary>물을 그리기 앞에 부른다. 여기부터 `EndCount` 까지 그린 픽셀이 있는지 센다.</summary>
        public void BeginCount()
        {
            if (_waiting == QUERIES || (IsWaterSeen && ++_skipped < COUNT_INTERVAL)) return;
            _skipped = 0;
            Gl.BeginQuery(QueryTarget.AnySamplesPassed, _queries[_asked]);
            _isCounting = true;
        }

        /// <summary>세기를 마친다.</summary>
        public void EndCount()
        {
            if (!_isCounting) return;
            Gl.EndQuery(QueryTarget.AnySamplesPassed);
            _isCounting = false;
            _asked = (_asked + 1) % QUERIES;
            _waiting++;
        }

        /// <summary>도착한 답을 읽는다. 기다리지 않는다.</summary>
        public void Poll()
        {
            while (_waiting > 0)
            {
                uint query = _queries[(_asked - _waiting + QUERIES) % QUERIES];
                Gl.GetQueryObject(query, QueryObjectParameterName.QueryResultAvailable, out int isArrived);
                if (isArrived == 0) return;

                Gl.GetQueryObject(query, QueryObjectParameterName.QueryResult, out int isSeen);
                IsWaterSeen = isSeen != 0;
                _waiting--;
            }
        }

        /// <summary>텍스처를 붙이고 비운다. 뷰포트를 텍스처의 크기로 바꾼다. 만들지 못하면 false.</summary>
        /// <param name="width">전체 화면의 너비 (픽셀)</param>
        /// <param name="height">전체 화면의 높이 (픽셀)</param>
        public bool Begin(int width, int height)
        {
            Resize((width + 1) / 2, (height + 1) / 2);
            if (_framebuffer == 0) return false;

            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _framebuffer);
            Gl.Viewport(0, 0, _width, _height);
            Gl.ClearColor(0.0f, 0.0f, 0.0f, 0.0f);
            Gl.Clear(ClearBufferMask.ColorBufferBit);
            return true;
        }

        /// <summary>텍스처와 프레임버퍼를 지운다. 없으면 아무것도 하지 않는다.</summary>
        public void Release()
        {
            if (_framebuffer != 0) Gl.DeleteFramebuffers(_framebuffer);
            if (_texture != 0) Gl.DeleteTextures(_texture);
            _framebuffer = 0;
            _texture = 0;
            _width = 0;
            _height = 0;
        }

        /// <summary>GL 자원을 해제한다.</summary>
        public void Dispose()
        {
            Release();
            Gl.DeleteQueries(_queries);
        }

        /// <summary>크기가 바뀌었으면 다시 만든다.</summary>
        private void Resize(int width, int height)
        {
            if (width == _width && height == _height) return;

            Release();
            _width = width;
            _height = height;
            _texture = Gl.GenTexture();
            Gl.ActiveTexture(TextureUnit.Texture0);
            Gl.BindTexture(TextureTarget.Texture2d, _texture);
            Gl.TexImage2D(TextureTarget.Texture2d, 0, InternalFormat.Rgba8, width, height, 0, PixelFormat.Rgba, PixelType.UnsignedByte, IntPtr.Zero);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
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

            // 크기를 남겨 두어 프레임마다 다시 만들지 않는다. 하늘만 비친다
            Console.WriteLine($"[River] 비침 프레임버퍼를 만들지 못해 하늘만 비춘다: {status}");
            Gl.DeleteFramebuffers(framebuffer);
        }
    }
}
