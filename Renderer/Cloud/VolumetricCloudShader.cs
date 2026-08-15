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
        const string VERT = @"\Renderer\Cloud\volumetricCloud.vert";
        const string FRAG = @"\Renderer\Cloud\volumetricCloud.frag";

        // ── 텍스처 ───────────────────────────────────────────────────
        private int loc_sceneDepth;

        // ── 지구 중심 ────────────────────────────────────────────────
        private int loc_earthCenter;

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
        }

        // ── 텍스처 ───────────────────────────────────────────────────
        public void LoadSceneDepth(uint texId)
        {
            Gl.Uniform1(loc_sceneDepth, 0);
            Gl.ActiveTexture(TextureUnit.Texture0);
            Gl.BindTexture(TextureTarget.Texture2d, texId);
        }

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