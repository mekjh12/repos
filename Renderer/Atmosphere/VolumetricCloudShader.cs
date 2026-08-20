using Common;
using Geometry;
using OpenGL;
using System;
using System.Xml.Linq;

namespace Renderer
{
    /// <summary>
    /// 대기 산란(O'Neil) 하늘 전용 셰이더.
    /// 구름 관련 유니폼 완전 제거.
    /// </summary>
    public class VolumetricCloudShader : ShaderProgramBase
    {
        const string VERT = @"\Renderer\Atmosphere\volumetricCloud.vert";
        const string FRAG = @"\Renderer\Atmosphere\volumetricCloud.frag";

        // ── 텍스처 ───────────────────────────────────────────────────
        private int loc_sceneDepth;
        private int loc_historyTex;
        private int loc_frameIndex;
        private int loc_isFirstFrame;

        // ── O'Neil 대기 산란 ─────────────────────────────────────────
        private int loc_invWavelength;
        private int loc_innerRadius;
        private int loc_outerRadius;
        private int loc_krESun;
        private int loc_kmESun;
        private int loc_kr4PI;
        private int loc_km4PI;
        private int loc_scale;
        private int loc_scaleDepth;
        private int loc_scaleOverScaleDepth;
        private int loc_samplesF;
        private int loc_g;
        private int loc_g2;
        private int loc_exposure;

        // ── 구름 관련 ──────────────────────────────────────────────
        private int loc_lowFreqNoise;
        private int loc_highFreqNoise;
        private int loc_earthCenter;
        private int loc_atmosphereInnerRadius;
        private int loc_atmosphereOuterRadius;
        private int loc_time;
        private int loc_windDir;
        private int loc_cloudSpeed;
        private int loc_cloudScale;
        private int loc_globalCoverage;
        private int loc_eccentricity;
        private int loc_sampleCountMin;
        private int loc_sampleCountMax;

        // Reprojection 관련 
        private int loc_prevVP;
        private int loc_invVP;

        // ============================================================
        public VolumetricCloudShader(string projectPath) : base()
        {
            _name = nameof(VolumetricCloudShader);
            VertFileName = projectPath + VERT;
            FragFileName = projectPath + FRAG;
            InitCompileShader();
        }

        protected override void BindAttributes() { }

        protected override void GetAllUniformLocations()
        {
            loc_sceneDepth = GetUniformLocation("uSceneDepth");
            loc_earthCenter = GetUniformLocation("uEarthCenter");

            loc_invWavelength = GetUniformLocation("u_InvWavelength");
            loc_innerRadius = GetUniformLocation("u_InnerRadius");
            loc_outerRadius = GetUniformLocation("u_OuterRadius");
            loc_krESun = GetUniformLocation("u_KrESun");
            loc_kmESun = GetUniformLocation("u_KmESun");
            loc_kr4PI = GetUniformLocation("u_Kr4PI");
            loc_km4PI = GetUniformLocation("u_Km4PI");
            loc_scale = GetUniformLocation("u_Scale");
            loc_scaleDepth = GetUniformLocation("u_ScaleDepth");
            loc_scaleOverScaleDepth = GetUniformLocation("u_ScaleOverScaleDepth");
            loc_samplesF = GetUniformLocation("u_SamplesF");
            loc_g = GetUniformLocation("u_G");
            loc_g2 = GetUniformLocation("u_G2");
            loc_exposure = GetUniformLocation("u_Exposure");

            // 체커보드 관련
            loc_historyTex = GetUniformLocation("uHistoryTex");
            loc_frameIndex = GetUniformLocation("uFrameIndex");
            loc_isFirstFrame = GetUniformLocation("uIsFirstFrame");

            // 구름 관련
            loc_lowFreqNoise = GetUniformLocation("uLowFreqNoise");
            loc_highFreqNoise = GetUniformLocation("uHighFreqNoise");
            loc_earthCenter = GetUniformLocation("uEarthCenter");
            loc_atmosphereInnerRadius = GetUniformLocation("uAtmosphereInnerRadius");
            loc_atmosphereOuterRadius = GetUniformLocation("uAtmosphereOuterRadius");
            loc_time = GetUniformLocation("uTime");
            loc_windDir = GetUniformLocation("uWindDir");
            loc_cloudSpeed = GetUniformLocation("uCloudSpeed");
            loc_cloudScale = GetUniformLocation("uCloudScale");
            loc_globalCoverage = GetUniformLocation("uGlobalCoverage");
            loc_eccentricity = GetUniformLocation("uEccentricity");
            loc_sampleCountMin = GetUniformLocation("uSampleCountMin");
            loc_sampleCountMax = GetUniformLocation("uSampleCountMax");

            // Reprojection 관련
            loc_prevVP = GetUniformLocation("uPrevVP");
            loc_invVP = GetUniformLocation("uInvVP");
        }

        public void LoadPrevVP(Matrix4x4f prevVP)
        {
            LoadUniformMatrix4(loc_prevVP, prevVP);
        }

        public void LoadInvVP(Matrix4x4f invVP)
        {
            LoadUniformMatrix4(loc_invVP, invVP);
        }

        // ── 구름 관련 ──────────────────────────────────────────────

        public void LoadLowFreqNoise(uint texId)
        {
            Gl.Uniform1(loc_lowFreqNoise, 2);
            Gl.ActiveTexture(TextureUnit.Texture2);
            Gl.BindTexture(TextureTarget.Texture3d, texId);
        }

        public void LoadHighFreqNoise(uint texId)
        {
            Gl.Uniform1(loc_highFreqNoise, 3);
            Gl.ActiveTexture(TextureUnit.Texture3);
            Gl.BindTexture(TextureTarget.Texture3d, texId);
        }

        public void LoadAtmosphere(Vertex3f earthCenter, float innerRadius, float outerRadius)
        {
            Gl.Uniform3(loc_earthCenter, earthCenter.x, earthCenter.y, earthCenter.z);
            Gl.Uniform1(loc_atmosphereInnerRadius, innerRadius);
            Gl.Uniform1(loc_atmosphereOuterRadius, outerRadius);
        }

        public void LoadTime(float time)
            => Gl.Uniform1(loc_time, time);

        public void LoadWind(Vertex3f windDir, float cloudSpeed)
        {
            Gl.Uniform3(loc_windDir, windDir.x, windDir.y, windDir.z);
            Gl.Uniform1(loc_cloudSpeed, cloudSpeed);
        }

        public void LoadRaymarchParams(int sampleCountMin, int sampleCountMax, float cloudScale)
        {
            Gl.Uniform1(loc_sampleCountMin, sampleCountMin);
            Gl.Uniform1(loc_sampleCountMax, sampleCountMax);
            Gl.Uniform1(loc_cloudScale, cloudScale);
        }

        public void LoadCloudParams(float globalCoverage, float eccentricity)
        {
            Gl.Uniform1(loc_globalCoverage, globalCoverage);
            Gl.Uniform1(loc_eccentricity, eccentricity);
        }

        // ── 텍스처 ───────────────────────────────────────────────────
        public void LoadSceneDepth(uint texId)
        {
            Gl.Uniform1(loc_sceneDepth, 0);
            Gl.ActiveTexture(TextureUnit.Texture0);
            Gl.BindTexture(TextureTarget.Texture2d, texId);
        }

        public void LoadHistoryTex(uint texId)
        {
            Gl.Uniform1(loc_historyTex, 1);   // texture unit 1
            Gl.ActiveTexture(TextureUnit.Texture1);
            Gl.BindTexture(TextureTarget.Texture2d, texId);
        }

        /// <summary>
        /// 사용한 텍스처를 모두 언바인드합니다. 다음 프레임에서 다른 텍스처를 바인드딩 얽히는 문제를 방지하기 위함입니다.
        /// </summary>
        public void UnbindTextures()
        {
            // 사용한 유닛 0~3 전부 클리어
            for (int unit = 0; unit < 4; unit++)
            {
                Gl.ActiveTexture(TextureUnit.Texture0 + unit);
                Gl.BindTexture(TextureTarget.Texture2d, 0);
                Gl.BindTexture(TextureTarget.Texture3d, 0);
            }
            Gl.ActiveTexture(TextureUnit.Texture0);
        }


        public void LoadFrameIndex(int index)
            => Gl.Uniform1(loc_frameIndex, index);

        public void LoadIsFirstFrame(bool isFirst)
            => Gl.Uniform1(loc_isFirstFrame, isFirst ? 1 : 0);


        // ── 지구 중심 ────────────────────────────────────────────────
        public void LoadEarthCenter(Vertex3f earthCenter)
            => Gl.Uniform3(loc_earthCenter,
                           earthCenter.x, earthCenter.y, earthCenter.z);

        // ── O'Neil 대기 산란 ─────────────────────────────────────────
        public void LoadAtmosphereParams(
            Vertex3f invWavelength,
            float innerRadius,
            float outerRadius,
            float krESun,
            float kmESun,
            float kr4PI,
            float km4PI,
            float atmoScale,
            float scaleDepth,
            float scaleOverScaleDepth,
            float samplesF,
            float g,
            float g2,
            float exposure)
        {
            Gl.Uniform3(loc_invWavelength, invWavelength.x, invWavelength.y, invWavelength.z);
            Gl.Uniform1(loc_innerRadius, innerRadius);
            Gl.Uniform1(loc_outerRadius, outerRadius);
            Gl.Uniform1(loc_krESun, krESun);
            Gl.Uniform1(loc_kmESun, kmESun);
            Gl.Uniform1(loc_kr4PI, kr4PI);
            Gl.Uniform1(loc_km4PI, km4PI);
            Gl.Uniform1(loc_scale, atmoScale);
            Gl.Uniform1(loc_scaleDepth, scaleDepth);
            Gl.Uniform1(loc_scaleOverScaleDepth, scaleOverScaleDepth);
            Gl.Uniform1(loc_samplesF, samplesF);
            Gl.Uniform1(loc_g, g);
            Gl.Uniform1(loc_g2, g2);
            Gl.Uniform1(loc_exposure, exposure);
        }
    }
}