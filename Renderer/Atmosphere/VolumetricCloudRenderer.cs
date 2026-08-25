using Common.Abstractions;
using Geometry;
using OpenGL;
using System;
using ZetaExt;

namespace Renderer
{
    public class VolumetricCloudRenderer : IDisposable
    {
        private readonly VolumetricCloudShader _cloudShader;
        private readonly CloudCompositeShader _compositeShader;

        // 노이즈 참조
        private readonly CloudNoiseGenerator _noiseGen;
        private readonly WeatherTexture _weatherTex;
        private float _elapsedTime = 0f;

        private bool _isGaussianBlurEnabled = true;  // ★ 블러 활성화 여부

        // 1/4 FBO
        const int DIVIDE_FACTOR = 4;   // 1/4 해상도
        private uint _cloudFbo;
        private uint _dummyVao;
        private int _cloudW, _cloudH;
        private bool _disposed;

        // 핑퐁 히스토리 버퍼
        private uint _historyTex0;
        private uint _historyTex1;
        private bool _pingPong;
        private Matrix4x4f _prevVP;
        private bool _isPrevVPValid = false;

        private uint _cloudDepthTex;  // ★ 추가

        // 체커보드 프레임 카운터
        private int _frameIndex;       // 0,1,2,3 순환
        private bool _isFirstFrame = true;

        // 기존 상수 그대로 유지
        private const float EARTH_RADIUS = 6_356_000f;
        private const float ATMO_TOP = 100_000f;
        private const float Kr = 0.0025f;
        private const float Km = 0.0010f;
        private const float ESun = 20.0f;
        private const float ScaleDepth = 0.10f;
        private const float G = -0.990f;
        private const float Exposure = 3.0f;
        private const int Samples = 10;

        // 구름 셸 파라미터
        private const float CLOUD_BOTTOM = 1_500f;
        private const float CLOUD_TOP = 4_500f;

        // 블러
        private GaussianBlurShader _blurShader;
        private uint _blurFboH, _blurTexH;   // 가로 블러
        private uint _blurFboV, _blurTexV;   // 세로 블러 (최종)

        private static readonly Vertex3f InvWavelength = new Vertex3f(
            (float)Math.Pow(1.0f / 0.680f, 4f),
            (float)Math.Pow(1.0f / 0.550f, 4f),
            (float)Math.Pow(1.0f / 0.440f, 4f));

        // 속성 
        public uint ReadTex => _pingPong ? _historyTex0 : _historyTex1;
        public uint WriteTex => _pingPong ? _historyTex1 : _historyTex0;

        public bool IsGaussianBlurEnabled 
        { 
            get => _isGaussianBlurEnabled;
            set => _isGaussianBlurEnabled = value;
        }

        // ── 생성자 ───────────────────────────────────────────
        public VolumetricCloudRenderer(string projectPath,
                                   CloudNoiseGenerator noiseGen,
                                   WeatherTexture weatherTex)
        {
            _cloudShader = new VolumetricCloudShader(projectPath);
            _compositeShader = new CloudCompositeShader(projectPath);
            _noiseGen = noiseGen;
            _weatherTex = weatherTex;
            _dummyVao = Gl.GenVertexArray();

            _blurShader = new GaussianBlurShader(projectPath);  // ★ 추가


            Console.WriteLine("[VolumetricCloudRenderer] 초기화 완료");
        }


        // ── FBO 생성 / 크기 변경 시 재생성 ──────────────────
        private void EnsureCloudFbo(int screenW, int screenH)
        {
            int w = Math.Max(1, screenW / DIVIDE_FACTOR);
            int h = Math.Max(1, screenH / DIVIDE_FACTOR);
            if (w == _cloudW && h == _cloudH) return;

            ReleaseCloudFbo();
            _cloudW = w;
            _cloudH = h;

            _historyTex0 = CreateRgba16fTexture(w, h);
            _historyTex1 = CreateRgba16fTexture(w, h);
            _cloudDepthTex = CreateR16fTexture(w, h);

            _cloudFbo = Gl.GenFramebuffer();

            // ★ 블러 버퍼 생성
            _blurTexH = CreateRgba16fTexture(w, h);
            _blurFboH = Gl.GenFramebuffer();
            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _blurFboH);
            Gl.FramebufferTexture2D(FramebufferTarget.Framebuffer,
                FramebufferAttachment.ColorAttachment0,
                TextureTarget.Texture2d, _blurTexH, 0);
            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);

            _blurTexV = CreateRgba16fTexture(w, h);
            _blurFboV = Gl.GenFramebuffer();
            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _blurFboV);
            Gl.FramebufferTexture2D(FramebufferTarget.Framebuffer,
                FramebufferAttachment.ColorAttachment0,
                TextureTarget.Texture2d, _blurTexV, 0);
            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);

            Console.WriteLine($"[CloudFBO] 생성 {w}×{h}");
        }

        private uint CreateR16fTexture(int w, int h)
        {
            uint tex = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2d, tex);
            Gl.TexImage2D(TextureTarget.Texture2d, 0,
                InternalFormat.R16f, w, h, 0,
                PixelFormat.Red, PixelType.Float, IntPtr.Zero);
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
            Gl.BindTexture(TextureTarget.Texture2d, 0);
            return tex;
        }

        private uint CreateRgba16fTexture(int w, int h)
        {
            uint tex = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2d, tex);
            Gl.TexImage2D(TextureTarget.Texture2d, 0,
                InternalFormat.Rgba16f, w, h, 0,
                PixelFormat.Rgba, PixelType.Float, IntPtr.Zero);
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
            Gl.BindTexture(TextureTarget.Texture2d, 0);
            return tex;
        }

        private void ReleaseCloudFbo()
        {
            if (_cloudFbo != 0) { Gl.DeleteFramebuffers(_cloudFbo); _cloudFbo = 0; }
            if (_historyTex0 != 0) { Gl.DeleteTextures(_historyTex0); _historyTex0 = 0; }
            if (_historyTex1 != 0) { Gl.DeleteTextures(_historyTex1); _historyTex1 = 0; }
            if (_cloudDepthTex != 0) { Gl.DeleteTextures(_cloudDepthTex); _cloudDepthTex = 0; }

            // ★ 블러 버퍼 해제
            if (_blurFboH != 0) { Gl.DeleteFramebuffers(_blurFboH); _blurFboH = 0; }
            if (_blurTexH != 0) { Gl.DeleteTextures(_blurTexH); _blurTexH = 0; }
            if (_blurFboV != 0) { Gl.DeleteFramebuffers(_blurFboV); _blurFboV = 0; }
            if (_blurTexV != 0) { Gl.DeleteTextures(_blurTexV); _blurTexV = 0; }

            _cloudW = _cloudH = 0;
            _isFirstFrame = true;
        }

        // ── 메인 렌더 (호출부 시그니처 동일) ────────────────
        public void Render(int deltaTime, Camera camera, uint sceneDepthTexId,
                       int screenWidth, int screenHeight,
                       float cloudCoverage = 0.5f)
        {
            _elapsedTime += deltaTime * 0.001f;

            EnsureCloudFbo(screenWidth, screenHeight);

            uint readTex = _pingPong ? _historyTex0 : _historyTex1;
            uint writeTex = _pingPong ? _historyTex1 : _historyTex0;

            Gl.BindVertexArray(_dummyVao);

            // ━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━
            // Pass 1: 1/4 해상도 구름 + 대기 렌더링
            // ━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━
            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _cloudFbo);
            Gl.FramebufferTexture2D(FramebufferTarget.Framebuffer,
                FramebufferAttachment.ColorAttachment0,
                TextureTarget.Texture2d, writeTex, 0);

            // ★ MRT: 구름 깊이를 ColorAttachment1에 연결
            Gl.FramebufferTexture2D(FramebufferTarget.Framebuffer,
                FramebufferAttachment.ColorAttachment1,
                TextureTarget.Texture2d, _cloudDepthTex, 0);

            int[] drawBuffers = { Gl.COLOR_ATTACHMENT0, Gl.COLOR_ATTACHMENT1 };
            Gl.DrawBuffers(drawBuffers);

            Gl.Viewport(0, 0, _cloudW, _cloudH);
            if (_isFirstFrame) Gl.Clear(ClearBufferMask.ColorBufferBit);

            Gl.Disable(EnableCap.DepthTest);
            Gl.DepthMask(false);
            Gl.Disable(EnableCap.Blend);
            Gl.Disable(EnableCap.CullFace);

            _cloudShader.Bind();

            // 체커보드
            _cloudShader.LoadHistoryTex(readTex);
            _cloudShader.LoadFrameIndex(_frameIndex);
            _cloudShader.LoadIsFirstFrame(_isFirstFrame || !_isPrevVPValid);
            _cloudShader.LoadPrevVP(_prevVP);
            _cloudShader.LoadInvVP(camera.VPMatrix.Inversed());

            // 깊이
            _cloudShader.LoadSceneDepth(sceneDepthTexId);

            // ★ 노이즈 텍스처
            _cloudShader.LoadLowFreqNoise(_noiseGen.LowFreqTextureId);
            _cloudShader.LoadHighFreqNoise(_noiseGen.HighFreqTextureId);

            // ★ 구름 셸
            Vertex3f camPos = camera.Position;
            var earthCenter = new Vertex3f(camPos.x, camPos.y, -EARTH_RADIUS);
            _cloudShader.LoadAtmosphere(earthCenter,
                innerRadius: EARTH_RADIUS + CLOUD_BOTTOM,
                outerRadius: EARTH_RADIUS + CLOUD_TOP);

            // ★ 구름 파라미터
            _cloudShader.LoadTime(_elapsedTime);
            _cloudShader.LoadWind(new Vertex3f(1f, 0f, 0f),
                cloudSpeed: 10f);
            _cloudShader.LoadRaymarchParams(
                sampleCountMin: 32, sampleCountMax: 128,
                cloudScale: 0.0001f);
            _cloudShader.LoadCloudParams(
                globalCoverage: cloudCoverage * 1.1f,  // 전체적으로 낮춤
                eccentricity: 0.6f);                   // 산란 강화 → 태양빛 강조

            // 대기 산란
            BindAtmosphereUniforms(camera);

            Gl.DrawArrays(PrimitiveType.Triangles, 0, 6);

            _cloudShader.UnbindTextures();
            _cloudShader.Unbind();

            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);

            // ━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━
            // Pass 1.5: 가우시안 블러 (격자 제거)
            // ━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━
            
            if (_isGaussianBlurEnabled)
            {
                Gl.Disable(EnableCap.Blend);
                Gl.Disable(EnableCap.DepthTest);
                Gl.DepthMask(false);
                Gl.Disable(EnableCap.CullFace);

                _blurShader.Bind();
                _blurShader.LoadTexelSize(_cloudW, _cloudH);

                // 가로 패스: writeTex → _blurTexH
                Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _blurFboH);
                Gl.Viewport(0, 0, _cloudW, _cloudH);
                _blurShader.LoadCloudTex(writeTex);
                _blurShader.LoadHorizontal(true);
                Gl.DrawArrays(PrimitiveType.Triangles, 0, 6);

                // 세로 패스: _blurTexH → _blurTexV
                Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _blurFboV);
                _blurShader.LoadCloudTex(_blurTexH);
                _blurShader.LoadHorizontal(false);
                Gl.DrawArrays(PrimitiveType.Triangles, 0, 6);

                _blurShader.Unbind();
                Gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
            }

            // ━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━
            // Pass 2: 풀해상도 합성 — writeTex → _blurTexV 로 변경
            // ━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━
            Gl.Viewport(0, 0, screenWidth, screenHeight);
            Gl.Disable(EnableCap.DepthTest);
            Gl.DepthMask(false);
            Gl.Enable(EnableCap.Blend);
            Gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
            Gl.Disable(EnableCap.CullFace);

            _compositeShader.Bind();
            _compositeShader.LoadCloudTex(_isGaussianBlurEnabled ? _blurTexV : writeTex);
            _compositeShader.LoadCloudDepthTex(_cloudDepthTex);
            _compositeShader.LoadSceneDepth(sceneDepthTexId);
            Gl.DrawArrays(PrimitiveType.Triangles, 0, 6);
            _compositeShader.Unbind();

            // 다음 프레임 준비
            _prevVP = camera.VPMatrix;
            _isPrevVPValid = true;
            _frameIndex = (_frameIndex + 1) % 4;
            _pingPong = !_pingPong;
            _isFirstFrame = false;
        }


        // ── O'Neil 파라미터 (기존 로직 그대로) ─────────────
        private void BindAtmosphereUniforms(Camera camera)
        {
            Vertex3f camPos = camera.Position;
            var earthCenter = new Vertex3f(camPos.x, camPos.y, -EARTH_RADIUS);
            float innerR = EARTH_RADIUS;
            float outerR = EARTH_RADIUS + ATMO_TOP;
            float scale = 1.0f / (outerR - innerR);

            _cloudShader.LoadEarthCenter(earthCenter);
            _cloudShader.LoadAtmosphereParams(
                invWavelength: InvWavelength,
                innerRadius: innerR,
                outerRadius: outerR,
                krESun: Kr * ESun,
                kmESun: Km * ESun,
                kr4PI: Kr * 4f * MathF.Pi,
                km4PI: Km * 4f * MathF.Pi,
                atmoScale: scale,
                scaleDepth: ScaleDepth,
                scaleOverScaleDepth: scale / ScaleDepth,
                samplesF: Samples,
                g: G,
                g2: G * G,
                exposure: Exposure);
        }

        // ── Dispose ──────────────────────────────────────────
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            ReleaseCloudFbo();
            if (_dummyVao != 0) Gl.DeleteVertexArrays(_dummyVao);
        }
    }
}