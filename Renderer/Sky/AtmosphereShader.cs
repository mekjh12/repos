using Common;
using OpenGL;
using System;

namespace Renderer
{
    /// <summary>
    /// O'Neil 대기 산란 셰이더 래퍼
    /// GPU Gems 2, Chapter 16 기반
    /// 산란 적분: 버텍스 셰이더
    /// 위상함수:  프래그먼트 셰이더
    /// </summary>
    public class AtmosphereShader : ShaderProgramBase
    {
        // ── 셰이더 파일 경로 ─────────────────────────────────
        private const string VERTEX_FILE = @"\Renderer\Sky\atmosphere.vert";
        private const string FRAGMENT_FILE = @"\Renderer\Sky\atmosphere.frag";

        // ── 유니폼 위치 캐시 ──────────────────────────────────

        // MVP
        private int loc_mvp;

        // 카메라
        private int loc_CameraPos;
        private int loc_CameraHeight;
        private int loc_CameraHeight2;

        // 태양
        private int loc_LightDir;

        // 파장
        private int loc_InvWavelength;

        // 반지름
        private int loc_InnerRadius;
        private int loc_OuterRadius;
        private int loc_OuterRadius2;

        // 산란 상수
        private int loc_KrESun;
        private int loc_KmESun;
        private int loc_Kr4PI;
        private int loc_Km4PI;

        // 스케일
        private int loc_Scale;
        private int loc_ScaleDepth;
        private int loc_ScaleOverScaleDepth;

        // 샘플 수 (float만 사용, vert에서 int() 캐스팅)
        private int loc_SamplesF;

        // 위상함수 파라미터 (frag)
        private int loc_G;
        private int loc_G2;

        // HDR (frag)
        private int loc_Exposure;

        // ── 생성자 ──────────────────────────────────────────
        public AtmosphereShader(string projectPath) : base()
        {
            _name = this.GetType().Name;
            VertFileName = projectPath + VERTEX_FILE;
            FragFileName = projectPath + FRAGMENT_FILE;
            InitCompileShader();
        }

        // ── 버텍스 속성 바인딩 ───────────────────────────────
        protected override void BindAttributes()
        {
            base.BindAttribute(0, "position");
            base.BindAttribute(1, "texCoord");
        }

        // ── 유니폼 위치 획득 ─────────────────────────────────
        protected override void GetAllUniformLocations()
        {
            loc_mvp = GetUniformLocation("mvp");

            // 카메라
            loc_CameraPos = GetUniformLocation("u_CameraPos");
            loc_CameraHeight = GetUniformLocation("u_CameraHeight");
            loc_CameraHeight2 = GetUniformLocation("u_CameraHeight2");

            // 태양
            loc_LightDir = GetUniformLocation("u_LightDir");

            // 파장
            loc_InvWavelength = GetUniformLocation("u_InvWavelength");

            // 반지름 (InnerRadius2, OuterRadius 제거 — vert에서 직접 계산)
            loc_InnerRadius = GetUniformLocation("u_InnerRadius");
            loc_OuterRadius = GetUniformLocation("u_OuterRadius");
            loc_OuterRadius2 = GetUniformLocation("u_OuterRadius2");

            // 산란 상수
            loc_KrESun = GetUniformLocation("u_KrESun");
            loc_KmESun = GetUniformLocation("u_KmESun");
            loc_Kr4PI = GetUniformLocation("u_Kr4PI");
            loc_Km4PI = GetUniformLocation("u_Km4PI");

            // 스케일
            loc_Scale = GetUniformLocation("u_Scale");
            loc_ScaleDepth = GetUniformLocation("u_ScaleDepth");
            loc_ScaleOverScaleDepth = GetUniformLocation("u_ScaleOverScaleDepth");

            // 샘플 수
            loc_SamplesF = GetUniformLocation("u_SamplesF");

            // 위상함수 (frag)
            loc_G = GetUniformLocation("u_G");
            loc_G2 = GetUniformLocation("u_G2");

            // HDR (frag)
            loc_Exposure = GetUniformLocation("u_Exposure");
        }

        // ── Load 메서드 ─────────────────────────────────────

        public void LoadMVPMatrix(Matrix4x4f mvp)
        {
            LoadUniformMatrix4(loc_mvp, mvp);
        }

        public void LoadCameraPos(Vertex3f pos)
            => Gl.Uniform3(loc_CameraPos, pos.x, pos.y, pos.z);

        public void LoadCameraHeight(float height)
        {
            Gl.Uniform1(loc_CameraHeight, height);
            Gl.Uniform1(loc_CameraHeight2, height * height);
        }

        public void LoadLightDir(Vertex3f dir)
            => Gl.Uniform3(loc_LightDir, dir.x, dir.y, dir.z);

        public void LoadInvWavelength(Vertex3f invWL)
            => Gl.Uniform3(loc_InvWavelength, invWL.x, invWL.y, invWL.z);

        public void LoadRadii(float inner, float outer)
        {
            Gl.Uniform1(loc_InnerRadius, inner);
            Gl.Uniform1(loc_OuterRadius, outer);
            Gl.Uniform1(loc_OuterRadius2, outer * outer);
        }

        public void LoadScatteringConstants(float kr, float km, float eSun)
        {
            const float PI = 3.14159265f;
            Gl.Uniform1(loc_KrESun, kr * eSun);
            Gl.Uniform1(loc_KmESun, km * eSun);
            Gl.Uniform1(loc_Kr4PI, kr * 4.0f * PI);
            Gl.Uniform1(loc_Km4PI, km * 4.0f * PI);
        }

        public void LoadScale(float inner, float outer, float scaleDepth)
        {
            float scale = 1.0f / (outer - inner);
            Gl.Uniform1(loc_Scale, scale);
            Gl.Uniform1(loc_ScaleDepth, scaleDepth);
            Gl.Uniform1(loc_ScaleOverScaleDepth, scale / scaleDepth);
        }

        /// <summary>
        /// 샘플 수 (float만 전달, vert에서 int() 캐스팅하여 사용)
        /// </summary>
        public void LoadSamples(int samples)
            => Gl.Uniform1(loc_SamplesF, (float)samples);

        public void LoadMieParams(float g)
        {
            Gl.Uniform1(loc_G, g);
            Gl.Uniform1(loc_G2, g * g);
        }

        public void LoadExposure(float exposure)
            => Gl.Uniform1(loc_Exposure, exposure);
    }
}