using Common.Abstractions;
using Geometry;
using OpenGL;
using System;
using ZetaExt;
using static Renderer.VolumetricCloudShader;

namespace Renderer
{
    /// <summary>
    /// # 볼류메트릭 구름 렌더러
    /// 디퍼드가 하늘까지 그린 화면 위에 구름만 덮는다.
    ///
    /// ## 순서
    /// 1. 1/4 해상도 버퍼에 구름을 그린다. 2x2 가운데 한 픽셀만 새로 계산하고 나머지는 이전 프레임에서 가져온다
    /// 2. (선택) 가우시안 블러
    /// 3. 화면의 하늘 픽셀에만 덮는다
    ///
    /// ! 카메라는 구름층 아래에 있어야 한다. `CLOUD_BOTTOM` 위로 올라가면 구름을 그리지 않는다
    /// > 하늘색은 하늘 LUT 가 맡는다. 여기서는 계산하지 않는다
    /// </summary>
    public class VolumetricCloudRenderer : IDisposable
    {
        private const int DIVIDE_FACTOR = 4;            // 구름 버퍼의 해상도 분할 비율 (4 = 가로, 세로 1/4)
        private const float OVERSAMPLE_FACTOR = 1.3f;   // 화면보다 넓게 그리는 배율 (카메라를 돌릴 때 가장자리가 비지 않게)
        private const float EARTH_RADIUS = 6_356_000f;  // 지구 반지름 (m). inc_cloud.glsl 의 CLOUD_EARTH_RADIUS 와 같은 값
        private const float CLOUD_BOTTOM = 3_000f;      // 구름층 하단 고도 (m). 가장 높은 산보다 높아야 한다
        private const float CLOUD_TOP = 6_500f;         // 구름층 상단 고도 (m). 실제 구름은 층의 80% 높이까지만 생긴다
        private const float RECENTER_DISTANCE = 1_000f; // 카메라가 이만큼 움직이면 지구 중심을 카메라 밑으로 옮긴다 (m)

        private readonly VolumetricCloudShader _cloudShader;    // 구름을 그리는 셰이더
        private readonly CloudCompositeShader _compositeShader; // 화면에 덮는 셰이더
        private readonly GaussianBlurShader _blurShader;        // 가우시안 블러 셰이더
        private readonly CloudNoiseGenerator _noiseGen;         // 3D 노이즈 텍스처
        private readonly WeatherTexture _weatherTex;            // 날씨 텍스처 (아직 쓰지 않는다. null 이어도 된다)

        private float _elapsedTime = 0f;                // 경과 시간 (초, 바람)
        private int _frameIndex = 0;                    // 이번에 계산할 체커보드 번호 (0~3)
        private bool _pingPong = false;                 // 히스토리 텍스처 두 장 가운데 어느 쪽에 쓰는가
        private bool _isFirstFrame = true;              // 히스토리를 쓸 수 없는 프레임인가
        private Matrix4x4f _prevVP;                     // 이전 프레임의 뷰-투영 행렬
        private Vertex3f _earthAnchor;                  // 지구 중심을 맞춘 카메라 위치
        private float _cameraFov;                       // 마지막으로 올린 시야각 (도)
        private bool _disposed;                         // 해제했는가

        private uint _dummyVao;                         // 정점 없이 그리기 위한 빈 VAO
        private uint _cloudFbo;                         // 구름 버퍼 FBO
        private uint _historyTex0, _historyTex1;        // 구름 결과 두 장 (번갈아 쓴다)
        private uint _blurTexH, _blurFboH;              // 가로 블러 결과
        private uint _blurTexV, _blurFboV;              // 세로 블러 결과
        private int _cloudW, _cloudH;                   // 구름 버퍼 크기

        private bool _cloudParamDirty = true;           // 구름 파라미터를 다시 올려야 하는가
        private float _cloudCoverage = 0.8f;            // 구름의 양 (0 = 맑음, 1 = 흐림)
        private float _cloudSpeed = 10f;                // 구름이 흐르는 속도 (m/s)
        private float _cloudScale = 0.0001f;            // 노이즈 스케일 (작을수록 덩어리가 크다)
        private float _eccentricity = 0.6f;             // 앞쪽 산란의 비대칭 계수
        private int _sampleCountMin = 16;               // 최소 샘플 수 (머리 위)
        private int _sampleCountMax = 64;               // 최대 샘플 수 (지평선 쪽은 두 배까지 쓴다)

        /// <summary>구름을 그리는가.</summary>
        public bool IsEnabled { get; set; } = true;

        /// <summary>가우시안 블러를 쓰는가. 1/4 해상도에서는 없어도 매끄러워서 기본은 꺼짐이다.</summary>
        public bool IsGaussianBlurEnabled { get; set; } = false;

        /// <summary>구름의 양 (0 = 맑음, 1 = 흐림).</summary>
        public float CloudCoverage
        {
            get => _cloudCoverage;
            set { if (_cloudCoverage != value) { _cloudCoverage = value; _cloudParamDirty = true; } }
        }

        /// <summary>구름이 흐르는 속도 (m/s).</summary>
        public float CloudSpeed
        {
            get => _cloudSpeed;
            set { if (_cloudSpeed != value) { _cloudSpeed = value; _cloudParamDirty = true; } }
        }

        /// <summary>노이즈 스케일. 작을수록 구름 덩어리가 크다.</summary>
        public float CloudScale
        {
            get => _cloudScale;
            set { if (_cloudScale != value) { _cloudScale = value; _cloudParamDirty = true; } }
        }

        /// <summary>앞쪽 산란의 비대칭 계수. 클수록 태양 둘레의 구름이 밝다.</summary>
        public float Eccentricity
        {
            get => _eccentricity;
            set { if (_eccentricity != value) { _eccentricity = value; _cloudParamDirty = true; } }
        }

        /// <summary>최소 샘플 수 (머리 위).</summary>
        public int SampleCountMin
        {
            get => _sampleCountMin;
            set { if (_sampleCountMin != value) { _sampleCountMin = value; _cloudParamDirty = true; } }
        }

        /// <summary>최대 샘플 수. 지평선 쪽은 이 값의 두 배까지 쓴다.</summary>
        public int SampleCountMax
        {
            get => _sampleCountMax;
            set { if (_sampleCountMax != value) { _sampleCountMax = value; _cloudParamDirty = true; } }
        }

        /// <summary>이전 프레임의 구름 결과.</summary>
        public uint ReadTex => _pingPong ? _historyTex0 : _historyTex1;

        /// <summary>이번 프레임의 구름 결과.</summary>
        public uint WriteTex => _pingPong ? _historyTex1 : _historyTex0;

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
        }

        /// <summary>
        /// 기본 프레임버퍼에 구름을 덮는다. 디퍼드가 하늘과 지면을 다 그린 뒤에 부른다.
        /// </summary>
        /// <param name="deltaTime">지난 프레임 시간 (ms)</param>
        /// <param name="camera">카메라</param>
        /// <param name="sceneDepthTexId">G-버퍼의 선형 깊이 텍스처</param>
        /// <param name="w">화면 너비</param>
        /// <param name="h">화면 높이</param>
        public void Render(int deltaTime, Camera camera, uint sceneDepthTexId, int w, int h)
        {
            _elapsedTime += deltaTime * 0.001f;

            // 그리지 않은 동안의 히스토리는 낡았으므로 다시 켤 때 새로 시작한다
            if (!IsEnabled || camera.Position.z >= CLOUD_BOTTOM)
            {
                _isFirstFrame = true;
                return;
            }

            EnsureCloudFbo(w, h);
            UpdateCloudParam(camera, h);

            Gl.BindVertexArray(_dummyVao);
            Gl.Disable(EnableCap.DepthTest);
            Gl.DepthMask(false);
            Gl.Disable(EnableCap.Blend);
            Gl.Disable(EnableCap.CullFace);

            Gl.Viewport(0, 0, _cloudW, _cloudH);
            RenderCloud();
            if (IsGaussianBlurEnabled) RenderBlur();

            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
            Gl.Viewport(0, 0, w, h);
            RenderComposite(sceneDepthTexId);

            // 부르기 전의 상태로 되돌린다. DepthMask 가 꺼진 채 남으면 다음 프레임의 깊이가 지워지지 않는다
            Gl.BindVertexArray(0);
            Gl.Disable(EnableCap.Blend);
            Gl.Enable(EnableCap.DepthTest);
            Gl.DepthMask(true);
            Gl.Enable(EnableCap.CullFace);

            // 다음 프레임 준비
            _prevVP = camera.VPMatrix;
            _frameIndex = (_frameIndex + 1) % 4;
            _pingPong = !_pingPong;
            _isFirstFrame = false;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            ReleaseCloudFbo();
            _cloudShader.Dispose();
            _compositeShader.Dispose();
            _blurShader.Dispose();
            if (_dummyVao != 0) { Gl.DeleteVertexArrays(_dummyVao); _dummyVao = 0; }
        }

        /// <summary>저해상도 버퍼에 구름을 그린다.</summary>
        private void RenderCloud()
        {
            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _cloudFbo);
            Gl.FramebufferTexture2D(FramebufferTarget.Framebuffer,
                FramebufferAttachment.ColorAttachment0,
                TextureTarget.Texture2d, WriteTex, 0);

            _cloudShader.Bind();
            _cloudShader.BindCloudUBO();
            _cloudShader.SetTime(_elapsedTime);
            _cloudShader.SetFrameIndex(_frameIndex);
            _cloudShader.SetIsFirstFrame(_isFirstFrame ? 1 : 0);
            _cloudShader.LoadPrevVP(_prevVP);
            _cloudShader.LoadHistoryTex(ReadTex);
            _cloudShader.LoadLowFreqNoise(_noiseGen.LowFreqTextureId);
            _cloudShader.LoadHighFreqNoise(_noiseGen.HighFreqTextureId);

            Gl.DrawArrays(PrimitiveType.Triangles, 0, 6);

            _cloudShader.UnbindTextures();
            _cloudShader.Unbind();
        }

        /// <summary>구름 결과를 가로, 세로로 흐린다.</summary>
        private void RenderBlur()
        {
            _blurShader.Bind();
            _blurShader.LoadTexelSize(_cloudW, _cloudH);

            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _blurFboH);
            _blurShader.LoadCloudTex(WriteTex);
            _blurShader.LoadHorizontal(true);
            Gl.DrawArrays(PrimitiveType.Triangles, 0, 6);

            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _blurFboV);
            _blurShader.LoadCloudTex(_blurTexH);
            _blurShader.LoadHorizontal(false);
            Gl.DrawArrays(PrimitiveType.Triangles, 0, 6);

            _blurShader.Unbind();
        }

        /// <summary>화면의 하늘 픽셀에 구름을 덮는다.</summary>
        private void RenderComposite(uint sceneDepthTexId)
        {
            Gl.Enable(EnableCap.Blend);
            Gl.BlendFunc(BlendingFactor.One, BlendingFactor.OneMinusSrcAlpha);

            _compositeShader.Bind();
            _compositeShader.LoadOversampleFactor(OVERSAMPLE_FACTOR);
            _compositeShader.LoadCloudTex(IsGaussianBlurEnabled ? _blurTexV : WriteTex);
            _compositeShader.LoadSceneDepth(sceneDepthTexId);
            Gl.DrawArrays(PrimitiveType.Triangles, 0, 6);
            _compositeShader.Unbind();

            Gl.ActiveTexture(TextureUnit.Texture0);
        }

        /// <summary>구름 파라미터가 바뀌었거나 카메라가 멀리 움직였으면 UBO 를 다시 올린다.</summary>
        private void UpdateCloudParam(Camera camera, int screenH)
        {
            Vertex3f pos = camera.Position;
            float dx = pos.x - _earthAnchor.x;
            float dy = pos.y - _earthAnchor.y;

            bool isMoved = dx * dx + dy * dy > RECENTER_DISTANCE * RECENTER_DISTANCE;
            bool isFovChanged = camera.FOV != _cameraFov;
            if (!_cloudParamDirty && !isMoved && !isFovChanged) return;

            _earthAnchor = pos;
            _cameraFov = camera.FOV;
            _cloudParamDirty = false;

            // 화면 가운데에서 구름 버퍼 한 픽셀이 차지하는 각도
            float pixelAngle = 2f * (float)Math.Tan(_cameraFov * 0.5 * Math.PI / 180.0) * DIVIDE_FACTOR / screenH;

            _cloudShader.UploadCloudParam(new CloudParamData
            {
                EarthCenter = new Vertex4f(pos.x, pos.y, -EARTH_RADIUS, 0f),
                WindDir = new Vertex4f(1f, 0f, 0f, 0f),
                AtmosphereInnerRadius = EARTH_RADIUS + CLOUD_BOTTOM,
                AtmosphereOuterRadius = EARTH_RADIUS + CLOUD_TOP,
                CloudScale = _cloudScale,
                GlobalCoverage = _cloudCoverage * 1.1f,
                CloudSpeed = _cloudSpeed,
                Eccentricity = _eccentricity,
                OversampleFactor = OVERSAMPLE_FACTOR,
                PixelAngle = pixelAngle,
                SampleCountMin = _sampleCountMin,
                SampleCountMax = _sampleCountMax,
            });
        }

        /// <summary>화면 크기에 맞는 구름 버퍼를 준비한다. 크기가 같으면 아무것도 하지 않는다.</summary>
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
            _cloudFbo = Gl.GenFramebuffer();

            _blurTexH = CreateRgba16fTexture(w, h);
            _blurFboH = CreateFboWithColorAttachment(_blurTexH);
            _blurTexV = CreateRgba16fTexture(w, h);
            _blurFboV = CreateFboWithColorAttachment(_blurTexV);

            _cloudParamDirty = true;   // 픽셀 각도가 바뀐다
            Console.WriteLine($"구름 렌더링 버퍼 해상도 변경 {w}x{h}");
        }

        /// <summary>구름 버퍼를 모두 해제한다.</summary>
        private void ReleaseCloudFbo()
        {
            DeleteFbo(ref _cloudFbo);
            DeleteTexture(ref _historyTex0);
            DeleteTexture(ref _historyTex1);
            DeleteFbo(ref _blurFboH);
            DeleteTexture(ref _blurTexH);
            DeleteFbo(ref _blurFboV);
            DeleteTexture(ref _blurTexV);

            _cloudW = _cloudH = 0;
            _isFirstFrame = true;
        }

        private static void DeleteFbo(ref uint id)
        {
            if (id == 0) return;
            Gl.DeleteFramebuffers(id);
            id = 0;
        }

        private static void DeleteTexture(ref uint id)
        {
            if (id == 0) return;
            Gl.DeleteTextures(id);
            id = 0;
        }

        private static uint CreateFboWithColorAttachment(uint texId)
        {
            uint fbo = Gl.GenFramebuffer();
            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, fbo);
            Gl.FramebufferTexture2D(FramebufferTarget.Framebuffer,
                FramebufferAttachment.ColorAttachment0,
                TextureTarget.Texture2d, texId, 0);
            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
            return fbo;
        }

        private static uint CreateRgba16fTexture(int w, int h)
        {
            uint tex = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2d, tex);
            Gl.TexImage2D(TextureTarget.Texture2d, 0, InternalFormat.Rgba16f, w, h, 0, PixelFormat.Rgba, PixelType.Float, IntPtr.Zero);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
            Gl.BindTexture(TextureTarget.Texture2d, 0);
            return tex;
        }
    }
}