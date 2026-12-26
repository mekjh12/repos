using OpenGL;
using Common;
using System;

namespace Shader
{
    /// <summary>
    /// 스카이 LUT 빌드 컴퓨트 셰이더
    ///
    /// 128×64 RGBA16F 텍스처에 대기 산란 결과(선형 HDR)를 굽는다.
    /// 공기 원근이 읽는 공기의 색 표(64×16)도 한 번에 굽는다. 픽셀마다 하늘빛을 구하지 않게 하려는 것이다.
    /// 갱신 조건: 태양 방향 변화 0.5° 이상 OR 카메라 고도 변화 10m 이상
    ///
    /// 사용 예:
    ///   skyLutShader.Dispatch(sunDir, cameraAltitude);   // 렌더 루프 초반
    ///   deferredShader.LoadSkyLut(skyLutShader.LutTexture, skyLutShader.AirTexture);
    /// </summary>
    public class SkyLutShader : ShaderProgramBase
    {
        // ── 경로 ─────────────────────────────────────────────
        const string COMPUTE_FILE = @"\Shader\DeferredShader\SkyLut.comp";

        // ── LUT 해상도 ───────────────────────────────────────
        public const int LUT_WIDTH = 128;
        public const int LUT_HEIGHT = 64;
        public const int AIR_WIDTH = 64;        // 공기의 색 표의 너비. inc_sky_light.glsl 의 AIR_LUT_SIZE 와 같아야 한다
        public const int AIR_HEIGHT = 16;       // 공기의 색 표의 높이

        // ── 갱신 임계값 ──────────────────────────────────────
        /// <summary>태양 방향 변화 임계 (코사인 값으로 저장, 0.5° ≈ cos(179.5°))</summary>
        private const float SUN_COS_THRESHOLD = 0.99996f;   // cos(0.5°)
        /// <summary>카메라 고도 변화 임계 (미터)</summary>
        private const float ALT_THRESHOLD = 10.0f;

        // ── Uniform location ─────────────────────────────────
        private int loc_uSunDirection;
        private int loc_uCameraAltitude;

        // ── LUT 텍스처 ───────────────────────────────────────
        private uint _lutTexture;
        private uint _airTexture;               // 공기의 색 표

        /// <summary>디퍼드 셰이더에 넘길 LUT 텍스처 ID</summary>
        public uint LutTexture => _lutTexture;

        /// <summary>공기 원근이 읽는 공기의 색 표. 디퍼드와 연기가 쓴다</summary>
        public uint AirTexture => _airTexture;

        // ── 갱신 판정용 이전 상태 ────────────────────────────
        private Vertex3f _lastSunDir = new Vertex3f(0, 0, -1);  // 초기값: 미매칭 보장
        private float _lastCameraAlt = float.MaxValue;
        private bool _firstDispatch = true;

        // ════════════════════════════════════════════════════
        public SkyLutShader(string projectPath) : base()
        {
            _name = this.GetType().Name;
            ComputeFileName = projectPath + COMPUTE_FILE;
            InitCompileShader();
            _lutTexture = CreateTexture(LUT_WIDTH, LUT_HEIGHT);
            _airTexture = CreateTexture(AIR_WIDTH, AIR_HEIGHT);
        }

        // ── 텍스처 생성 ──────────────────────────────────────
        private static uint CreateTexture(int width, int height)
        {
            uint texture = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2d, texture);

            // RGBA16F, 밉맵 없음
            Gl.TexImage2D(TextureTarget.Texture2d, 0,
                InternalFormat.Rgba16f,
                width, height, 0,
                PixelFormat.Rgba, PixelType.Float,
                IntPtr.Zero);

            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);

            Gl.BindTexture(TextureTarget.Texture2d, 0);
            return texture;
        }

        // ── Uniform location 캐싱 ────────────────────────────
        protected override void GetAllUniformLocations()
        {
            loc_uSunDirection = GetUniformLocation("uSunDirection");
            loc_uCameraAltitude = GetUniformLocation("uCameraAltitude");
        }

        protected override void BindAttributes() { }

        // ── 갱신 조건 ────────────────────────────────────────
        private bool NeedsUpdate(Vertex3f sunDir, float cameraAlt)
        {
            if (_firstDispatch) return true;

            // 태양 방향: dot product로 각도 변화 체크 (0.5° 이상이면 갱신)
            float cosDelta = _lastSunDir.x * sunDir.x
                           + _lastSunDir.y * sunDir.y
                           + _lastSunDir.z * sunDir.z;
            if (cosDelta < SUN_COS_THRESHOLD) return true;

            // 고도 변화 10m 이상이면 갱신
            if (Math.Abs(cameraAlt - _lastCameraAlt) >= ALT_THRESHOLD) return true;

            return false;
        }

        // ── 디스패치 ─────────────────────────────────────────
        /// <summary>
        /// 갱신 조건이 맞을 때만 LUT를 다시 굽는다.
        /// 렌더 루프 초반, DeferredShadingShader.Bind() 이전에 호출한다.
        /// </summary>
        /// <param name="sunDir">태양 방향 (월드 공간, 정규화)</param>
        /// <param name="cameraAltitude">카메라 고도 (미터, 지표 기준)</param>
        public void Dispatch(Vertex3f sunDir, float cameraAltitude)
        {
            if (!NeedsUpdate(sunDir, cameraAltitude)) return;

            Bind();

            // Uniform 업로드
            LoadUniform3f(loc_uSunDirection, sunDir);
            LoadUniform1f(loc_uCameraAltitude, cameraAltitude);

            // LUT 텍스처를 image2D binding=0 에, 공기의 색 표를 binding=1 에 바인딩
            Gl.BindImageTexture(0, _lutTexture, 0, false, 0,
                BufferAccess.WriteOnly, InternalFormat.Rgba16f);
            Gl.BindImageTexture(1, _airTexture, 0, false, 0,
                BufferAccess.WriteOnly, InternalFormat.Rgba16f);

            // 디스패치: 128/8=16, 64/8=8
            Gl.DispatchCompute(LUT_WIDTH / 8, LUT_HEIGHT / 8, 1);

            // 이후 텍스처 샘플링 전 메모리 배리어
            Gl.MemoryBarrier(MemoryBarrierMask.ShaderImageAccessBarrierBit
                           | MemoryBarrierMask.TextureFetchBarrierBit);

            Unbind();

            // 상태 갱신
            _lastSunDir = sunDir;
            _lastCameraAlt = cameraAltitude;
            _firstDispatch = false;
        }

        // ── Dispose ──────────────────────────────────────────
        public override void Dispose()
        {
            if (_lutTexture != 0)
            {
                Gl.DeleteTextures(_lutTexture);
                _lutTexture = 0;
            }
            if (_airTexture != 0)
            {
                Gl.DeleteTextures(_airTexture);
                _airTexture = 0;
            }
            base.Dispose();
        }
    }
}