using Common.Abstractions;
using Geometry;
using OpenGL;
using System;
using ZetaExt;
using static Renderer.VolumetricCloudShader;

namespace Renderer
{
    public class VolumetricCloudRenderer : IDisposable
    {
        // ── 셰이더 ───────────────────────────────────────────────
        private readonly VolumetricCloudShader _cloudShader;
        private readonly CloudCompositeShader _compositeShader;
        private readonly GaussianBlurShader _blurShader;

        // ── 노이즈 참조 ──────────────────────────────────────────
        private readonly CloudNoiseGenerator _noiseGen;
        private readonly WeatherTexture _weatherTex;

        // ── 상태 ─────────────────────────────────────────────────
        private float _elapsedTime = 0f;
        private int _frameIndex = 0;
        private bool _pingPong = false;
        private bool _isFirstFrame = true;
        private bool _isPrevVPValid = false;
        private Matrix4x4f _prevVP;
        private bool _disposed;

        public bool IsGaussianBlurEnabled { get; set; } = true;
        public bool IsEnabled { get; set; } = true;

        // ── FBO / 텍스처 ─────────────────────────────────────────
        private uint _cloudFbo;
        private uint _dummyVao;
        private uint _historyTex0, _historyTex1;
        private uint _cloudDepthTex;
        private uint _blurTexH, _blurFboH;
        private uint _blurTexV, _blurFboV;
        private int _cloudW, _cloudH;

        // ── 해상도 상수 ──────────────────────────────────────────
        private const int DIVIDE_FACTOR = 32;           // 렌더 타겟 해상도 분할 비율 (1/4 해상도로 대기 계산)
        private const float OVERSAMPLE_FACTOR = 1.3f;  // 언더샘플링 보정용 오버샘플 배율

        // ── 대기 산란 상수 (O'Neil) ──────────────────────────────
        private const float EARTH_RADIUS = 6_356_000f;  // 지구 극반경 [m] (타원체 단축)
        private const float ATMO_TOP = 100_000f;        // 대기권 상단 고도 [m] (카르만 선 기준)
        private const float Kr = 0.0025f;               // 레일리 산란 계수 (파장 의존, 하늘색 원인)
        private const float Km = 0.0010f;               // 미 산란 계수 (에어로졸·먼지, 태양 주변 글로우)
        private const float ESun = 20.0f;               // 태양 광도 스케일 (장면 밝기 기준값)
        private const float ScaleDepth = 0.10f;         // 레일리 밀도가 최대의 1/e 되는 고도 비율
        private const float G = -0.990f;                // 미 산란 비대칭 인자 (음수 = 전방 산란 강조)
        private const float Exposure = 3.0f;            // HDR 톤매핑 노출값 (최종 색상 밝기 클램프)
        private const int Samples = 10;                 // 시선 방향 1차 적분 샘플 수 (많을수록 고품질)

        // ── 구름 셸 파라미터 ─────────────────────────────────────
        private const float CLOUD_BOTTOM = 1_000f;      // 구름 레이어 하단 고도 [m] (적운 하부 기준)
        private const float CLOUD_TOP = 4_500f;         // 구름 레이어 상단 고도 [m] (적운 상부 기준)

        // 역파장^4 (레일리 산란 강도: RGB 각 채널별 파장의 4제곱 역수)
        private static readonly Vertex3f InvWavelength = new Vertex3f(
            (float)Math.Pow(1.0 / 0.680, 4),            // R: 680nm (적색)
            (float)Math.Pow(1.0 / 0.550, 4),            // G: 550nm (녹색)
            (float)Math.Pow(1.0 / 0.440, 4));           // B: 440nm (청색, 값이 가장 커서 하늘이 파랗게 보임)

        // ── CloudParam: dirty 관리 프로퍼티 ──────────────────────
        private float _cloudCoverage = 0.8f;            // 구름 피복률 [0~1] (0 = 맑음, 1 = 완전 흐림)
        private float _cloudSpeed = 10f;                // 구름 이동 속도 [m/s] (노이즈 UV 오프셋 증분)
        private float _cloudScale = 0.0001f;            // 구름 노이즈 공간 주파수 (작을수록 큰 구름 덩어리)
        private float _eccentricity = 0.6f;             // 미 산란 위상 편심률 (구름 내 빛 투과 방향성)
        private int _sampleCountMin = 16;               // 레이마치 최소 샘플 수 (원거리·저밀도 구간)
        private int _sampleCountMax = 64;              // 레이마치 최대 샘플 수 (근거리·고밀도 구간)
        private bool _cloudParamDirty = true;           // 구름 파라미터 변경 여부 플래그 (true = GPU 업로드 필요)

        public float CloudCoverage
        {
            get => _cloudCoverage;
            set { if (_cloudCoverage != value) { _cloudCoverage = value; _cloudParamDirty = true; } }
        }
        public float CloudSpeed
        {
            get => _cloudSpeed;
            set { if (_cloudSpeed != value) { _cloudSpeed = value; _cloudParamDirty = true; } }
        }
        public float CloudScale
        {
            get => _cloudScale;
            set { if (_cloudScale != value) { _cloudScale = value; _cloudParamDirty = true; } }
        }
        public float Eccentricity
        {
            get => _eccentricity;
            set { if (_eccentricity != value) { _eccentricity = value; _cloudParamDirty = true; } }
        }
        public int SampleCountMin
        {
            get => _sampleCountMin;
            set { if (_sampleCountMin != value) { _sampleCountMin = value; _cloudParamDirty = true; } }
        }
        public int SampleCountMax
        {
            get => _sampleCountMax;
            set { if (_sampleCountMax != value) { _sampleCountMax = value; _cloudParamDirty = true; } }
        }

        // ── 속성 ─────────────────────────────────────────────────
        public uint ReadTex => _pingPong ? _historyTex0 : _historyTex1;
        public uint WriteTex => _pingPong ? _historyTex1 : _historyTex0;

        // ── 생성자 ───────────────────────────────────────────────
        public VolumetricCloudRenderer(string projectPath,
                                       CloudNoiseGenerator noiseGen,
                                       WeatherTexture weatherTex)
        {
            _cloudShader = new VolumetricCloudShader(projectPath);
            _compositeShader = new CloudCompositeShader(projectPath);
            _blurShader = new GaussianBlurShader(projectPath);
            _noiseGen = noiseGen;
            _weatherTex = weatherTex;
            _dummyVao = Gl.GenVertexArray();

            // AtmosphereData: 물리 상수 → 생성자에서 1회만 업로드
            _cloudShader.Bind();
            _cloudShader.UploadAtmosphere(BuildAtmosphereData());
            _cloudShader.Unbind();
        }

        // ── 메인 렌더 ────────────────────────────────────────────
        public void Render(int deltaTime, Camera camera, uint sceneDepthTexId, int w, int h)
        {
            if (!IsEnabled) return;

            _elapsedTime += deltaTime * 0.001f;

            EnsureCloudFbo(w, h);

            Gl.BindVertexArray(_dummyVao);

            // ── Pass 1: 1/4 해상도 구름 + 대기 렌더링 ────────────
            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _cloudFbo);
            Gl.FramebufferTexture2D(FramebufferTarget.Framebuffer,
                FramebufferAttachment.ColorAttachment0,
                TextureTarget.Texture2d, WriteTex, 0);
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

            // ── UBO / Uniform 업로드 전략 ─────────────────────────
            // [1] FrameData  : 매 프레임 개별 uniform으로 업로드
            // [2] CloudParam : dirty 시에만 UBO 업로드
            // [3] Atmosphere : 생성자 1회 업로드 후 Skip

            // [1] 개별 uniform (매 프레임)
            _cloudShader.SetTime(_elapsedTime);
            _cloudShader.SetFrameIndex(_frameIndex);
            _cloudShader.SetIsFirstFrame((_isFirstFrame || !_isPrevVPValid) ? 1 : 0);

            // [2] CloudParam UBO (dirty 시에만)
            if (_cloudParamDirty)
            {
                Vertex3f camPos = camera.Position;
                Vertex3f earthCenter = new Vertex3f(camPos.x, camPos.y, -EARTH_RADIUS);
                _cloudShader.UploadCloudParam(BuildCloudParamData(earthCenter));
                _cloudParamDirty = false;
            }

            // Sampler 바인딩
            _cloudShader.LoadSceneDepth(sceneDepthTexId);
            _cloudShader.LoadHistoryTex(ReadTex);
            _cloudShader.LoadLowFreqNoise(_noiseGen.LowFreqTextureId);
            _cloudShader.LoadHighFreqNoise(_noiseGen.HighFreqTextureId);
            _cloudShader.LoadPrevVP(_prevVP);

            Gl.DrawArrays(PrimitiveType.Triangles, 0, 6);

            _cloudShader.UnbindTextures();
            _cloudShader.Unbind();
            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);

            // ── Pass 1.5: 가우시안 블러 (선택적) ─────────────────
            if (IsGaussianBlurEnabled)
            {
                Gl.Disable(EnableCap.Blend);
                Gl.Disable(EnableCap.DepthTest);
                Gl.DepthMask(false);
                Gl.Disable(EnableCap.CullFace);

                _blurShader.Bind();
                _blurShader.LoadTexelSize(_cloudW, _cloudH);

                Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _blurFboH);
                Gl.Viewport(0, 0, _cloudW, _cloudH);
                _blurShader.LoadCloudTex(WriteTex);
                _blurShader.LoadHorizontal(true);
                Gl.DrawArrays(PrimitiveType.Triangles, 0, 6);

                Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _blurFboV);
                _blurShader.LoadCloudTex(_blurTexH);
                _blurShader.LoadHorizontal(false);
                Gl.DrawArrays(PrimitiveType.Triangles, 0, 6);

                _blurShader.Unbind();
                Gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
            }

            // ── Pass 2: 풀 해상도 합성 ───────────────────────────
            Gl.Viewport(0, 0, w, h);
            Gl.Disable(EnableCap.DepthTest);
            Gl.DepthMask(false);
            Gl.Enable(EnableCap.Blend);
            Gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
            Gl.Disable(EnableCap.CullFace);

            _compositeShader.Bind();
            _compositeShader.LoadOversampleFactor(OVERSAMPLE_FACTOR);
            _compositeShader.LoadCloudTex(IsGaussianBlurEnabled ? _blurTexV : WriteTex);
            _compositeShader.LoadCloudDepthTex(_cloudDepthTex);
            _compositeShader.LoadSceneDepth(sceneDepthTexId);
            Gl.DrawArrays(PrimitiveType.Triangles, 0, 6);
            _compositeShader.Unbind();

            // ── 다음 프레임 준비 ──────────────────────────────────
            _prevVP = camera.VPMatrix;
            _isPrevVPValid = true;
            _frameIndex = (_frameIndex + 1) % 4;
            _pingPong = !_pingPong;
            _isFirstFrame = false;
        }

        // ── UBO 데이터 빌더 ──────────────────────────────────────

        /// <summary>
        /// [isDirty] 외부 조정 파라미터. 바뀔 때만 업로드된다.
        /// </summary>
        private CloudParamData BuildCloudParamData(Vertex3f earthCenter) => new CloudParamData
        {
            EarthCenter = new Vertex4f(earthCenter.x, earthCenter.y, earthCenter.z, 0f),
            WindDir = new Vertex4f(1f, 0f, 0f, 0f),
            AtmosphereInnerRadius = EARTH_RADIUS + CLOUD_BOTTOM,
            AtmosphereOuterRadius = EARTH_RADIUS + CLOUD_TOP,
            CloudScale = _cloudScale,
            GlobalCoverage = _cloudCoverage * 1.1f,
            CloudSpeed = _cloudSpeed,
            Eccentricity = _eccentricity,
            OversampleFactor = OVERSAMPLE_FACTOR,
            SampleCountMin = _sampleCountMin,
            SampleCountMax = _sampleCountMax,
        };

        /// <summary>
        /// [1회] 물리 상수 기반 대기 산란 데이터. 생성자에서만 호출된다.
        /// </summary>
        private AtmosphereData BuildAtmosphereData()
        {
            float innerR = EARTH_RADIUS;
            float outerR = EARTH_RADIUS + ATMO_TOP;
            float scale = 1.0f / (outerR - innerR);

            return new AtmosphereData
            {
                InvWavelength = new Vertex4f(InvWavelength.x, InvWavelength.y, InvWavelength.z, 0f),
                InnerRadius = innerR,
                OuterRadius = outerR,
                KrESun = Kr * ESun,
                KmESun = Km * ESun,
                Kr4PI = Kr * 4f * MathF.Pi,
                Km4PI = Km * 4f * MathF.Pi,
                Scale = scale,
                ScaleDepth = ScaleDepth,
                ScaleOverScaleDepth = scale / ScaleDepth,
                SamplesF = Samples,
                G = G,
                G2 = G * G,
                Exposure = Exposure,
                _pad = 0f,
            };
        }

        // ── FBO 관리 ─────────────────────────────────────────────
        private void EnsureCloudFbo(int screenW, int screenH)
        {
            int w = Math.Max(1, (int)(screenW / DIVIDE_FACTOR * OVERSAMPLE_FACTOR));
            int h = Math.Max(1, (int)(screenH / DIVIDE_FACTOR * OVERSAMPLE_FACTOR));
            if (w == _cloudW && h == _cloudH) return;

            ReleaseCloudFbo();
            _cloudW = w;
            _cloudH = h;

            _historyTex0 = CreateRgba16fTexture(w, h);
            _historyTex1 = CreateRgba16fTexture(w, h);
            _cloudDepthTex = CreateR16fTexture(w, h);

            _cloudFbo = Gl.GenFramebuffer();

            _blurTexH = CreateRgba16fTexture(w, h);
            _blurFboH = CreateFboWithColorAttachment(_blurTexH);

            _blurTexV = CreateRgba16fTexture(w, h);
            _blurFboV = CreateFboWithColorAttachment(_blurTexV);

            // 해상도 변경 시 OversampleFactor 포함 재업로드 필요
            _cloudParamDirty = true;

            Console.WriteLine($"구름 렌더링 버퍼 해상도 변경 {w}x{h}");
        }

        private uint CreateFboWithColorAttachment(uint texId)
        {
            uint fbo = Gl.GenFramebuffer();
            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, fbo);
            Gl.FramebufferTexture2D(FramebufferTarget.Framebuffer,
                FramebufferAttachment.ColorAttachment0,
                TextureTarget.Texture2d, texId, 0);
            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
            return fbo;
        }

        private void ReleaseCloudFbo()
        {
            void DelFbo(ref uint h) { if (h != 0) { Gl.DeleteFramebuffers(h); h = 0; } }
            void DelTex(ref uint h) { if (h != 0) { Gl.DeleteTextures(h); h = 0; } }

            DelFbo(ref _cloudFbo);
            DelTex(ref _historyTex0);
            DelTex(ref _historyTex1);
            DelTex(ref _cloudDepthTex);
            DelFbo(ref _blurFboH); DelTex(ref _blurTexH);
            DelFbo(ref _blurFboV); DelTex(ref _blurTexV);

            _cloudW = _cloudH = 0;
            _isFirstFrame = true;
        }

        private uint CreateR16fTexture(int w, int h) => CreateTexture(w, h, InternalFormat.R16f, PixelFormat.Red);
        private uint CreateRgba16fTexture(int w, int h) => CreateTexture(w, h, InternalFormat.Rgba16f, PixelFormat.Rgba);

        private static uint CreateTexture(int w, int h, InternalFormat internalFmt, PixelFormat fmt)
        {
            uint tex = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2d, tex);
            Gl.TexImage2D(TextureTarget.Texture2d, 0, internalFmt, w, h, 0, fmt, PixelType.Float, IntPtr.Zero);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
            Gl.BindTexture(TextureTarget.Texture2d, 0);
            return tex;
        }

        // ── Dispose ──────────────────────────────────────────────
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            ReleaseCloudFbo();
            _cloudShader.Dispose();
            if (_dummyVao != 0) { Gl.DeleteVertexArrays(_dummyVao); _dummyVao = 0; }
        }
    }
}