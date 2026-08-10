using Common;
using Geometry;
using OpenGL;
using System;
using System.Reflection;

namespace Renderer
{
    public class VolumetricCloudShader : ShaderProgramBase
    {
        const string VERT = @"\Renderer\Cloud\volumetricCloud.vert";
        const string FRAG = @"\Renderer\Cloud\volumetricCloud.frag";

        // ── 텍스처 ───────────────────────────────────────────────────
        private int loc_lowFreqNoise;
        private int loc_highFreqNoise;
        private int loc_weatherTex;
        private int loc_sceneDepth;

        // ── 구형 쉘 ─────────────────────────────────────────────────
        private int loc_earthCenter;
        private int loc_atmosphereInnerRadius;
        private int loc_atmosphereOuterRadius;

        // ── 시간 / 바람 ──────────────────────────────────────────────
        private int loc_time;
        private int loc_windDir;
        private int loc_cloudSpeed;
        private int loc_cloudTopOffset;

        // ── 레이마치 ─────────────────────────────────────────────────
        private int loc_sampleCountMin;
        private int loc_sampleCountMax;
        private int loc_lightSampleCount;
        private int loc_cloudScale;

        // ── 구름 파라미터 ────────────────────────────────────────────
        private int loc_globalCoverage;
        private int loc_eccentricity;

        // ── 화면 크기 ────────────────────────────────────────────────
        private int loc_screenSize;



        // ============================================================
        public VolumetricCloudShader(string projectPath) : base()
        {
            _name = this.GetType().Name;
            VertFileName = projectPath + VERT;
            FragFileName = projectPath + FRAG;
            InitCompileShader();
        }

        protected override void BindAttributes() { }

        protected override void GetAllUniformLocations()
        {
            loc_lowFreqNoise = GetUniformLocation("uLowFreqNoise");
            loc_highFreqNoise = GetUniformLocation("uHighFreqNoise");
            loc_weatherTex = GetUniformLocation("uWeatherTex");
            loc_sceneDepth = GetUniformLocation("uSceneDepth");

            loc_earthCenter = GetUniformLocation("uEarthCenter");
            loc_atmosphereInnerRadius = GetUniformLocation("uAtmosphereInnerRadius");
            loc_atmosphereOuterRadius = GetUniformLocation("uAtmosphereOuterRadius");

            loc_time = GetUniformLocation("uTime");
            loc_windDir = GetUniformLocation("uWindDir");
            loc_cloudSpeed = GetUniformLocation("uCloudSpeed");
            loc_cloudTopOffset = GetUniformLocation("uCloudTopOffset");

            loc_sampleCountMin = GetUniformLocation("uSampleCountMin");
            loc_sampleCountMax = GetUniformLocation("uSampleCountMax");
            loc_lightSampleCount = GetUniformLocation("uLightSampleCount");
            loc_cloudScale = GetUniformLocation("uCloudScale");

            loc_globalCoverage = GetUniformLocation("uGlobalCoverage");
            loc_eccentricity = GetUniformLocation("uEccentricity");

            loc_screenSize = GetUniformLocation("uScreenSize");
        }

        // ── 텍스처 ───────────────────────────────────────────────────
        public void LoadLowFreqNoise(uint texId)
        {
            Gl.Uniform1(loc_lowFreqNoise, 0);
            Gl.ActiveTexture(TextureUnit.Texture0);
            Gl.BindTexture(TextureTarget.Texture3d, texId);
        }
        public void LoadHighFreqNoise(uint texId)
        {
            Gl.Uniform1(loc_highFreqNoise, 1);
            Gl.ActiveTexture(TextureUnit.Texture1);
            Gl.BindTexture(TextureTarget.Texture3d, texId);
        }
        public void LoadWeatherTex(uint texId)
        {
            Gl.Uniform1(loc_weatherTex, 2);
            Gl.ActiveTexture(TextureUnit.Texture2);
            Gl.BindTexture(TextureTarget.Texture2d, texId);
        }
        public void LoadSceneDepth(uint texId)
        {
            Gl.Uniform1(loc_sceneDepth, 3);
            Gl.ActiveTexture(TextureUnit.Texture3);
            Gl.BindTexture(TextureTarget.Texture2d, texId);
        }

        // ── 구형 쉘 ─────────────────────────────────────────────────
        public void LoadAtmosphere(Vertex3f earthCenter,
                                    float innerRadius, float outerRadius)
        {
            Gl.Uniform3(loc_earthCenter, earthCenter.x, earthCenter.y, earthCenter.z);
            Gl.Uniform1(loc_atmosphereInnerRadius, innerRadius);
            Gl.Uniform1(loc_atmosphereOuterRadius, outerRadius);
        }

        // ── 시간 / 바람 ──────────────────────────────────────────────
        public void LoadTime(float time)
            => Gl.Uniform1(loc_time, time);

        public void LoadWind(Vertex3f windDir,
                              float cloudSpeed = 100f,
                              float cloudTopOffset = 500f)
        {
            Gl.Uniform3(loc_windDir, windDir.x, windDir.y, windDir.z);
            Gl.Uniform1(loc_cloudSpeed, cloudSpeed);
            Gl.Uniform1(loc_cloudTopOffset, cloudTopOffset);
        }

        // ── 레이마치 ─────────────────────────────────────────────────
        public void LoadRaymarchParams(int sampleCountMin = 64,
                                        int sampleCountMax = 128,
                                        int lightSampleCount = 6,
                                        float cloudScale = 0.00008f)
        {
            Gl.Uniform1(loc_sampleCountMin, sampleCountMin);
            Gl.Uniform1(loc_sampleCountMax, sampleCountMax);
            Gl.Uniform1(loc_lightSampleCount, lightSampleCount);
            Gl.Uniform1(loc_cloudScale, cloudScale);
        }

        // ── 구름 파라미터 ────────────────────────────────────────────
        public void LoadCloudParams(float globalCoverage = 0.5f,
                                     float eccentricity = 0.2f)
        {
            Gl.Uniform1(loc_globalCoverage, globalCoverage);
            Gl.Uniform1(loc_eccentricity, eccentricity);
        }

        // ── 화면 크기 ────────────────────────────────────────────────
        public void LoadScreenSize(float w, float h)
            => Gl.Uniform2(loc_screenSize, w, h);
    }
}