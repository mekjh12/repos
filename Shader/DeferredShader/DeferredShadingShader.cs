using OpenGL;
using Common;

namespace Shader
{
    /// <summary>
    /// Deferred Rendering의 라이팅 패스 셰이더
    /// G-Buffer를 읽어서 Ambient + Diffuse 라이팅 + Shadow 계산
    /// </summary>
    public class DeferredShadingShader : ShaderProgramBase
    {
        const string VERTEX_FILE = @"\Shader\DeferredShader\dummy.vert";
        const string GEOMETRY_FILE = @"\Shader\DeferredShader\post.gs.glsl";
        const string FRAGMENT_FILE = @"\Shader\DeferredShader\deferred_shading.frag";

        private int loc_lightView;
        private int loc_lightProj;
        private int loc_lightProj2;
        private int loc_lightView2;

        private int loc_uSunDirection;
        private int loc_uSunColor;
        private int loc_uSunIntensity;
        private int loc_uFogParams; // x: density, y: falloff, z: maxDist
        private int loc_uFogColor;
        private int loc_uTime;


        public DeferredShadingShader(string projectPath) : base()
        {
            _name = this.GetType().Name;
            VertFileName = projectPath + VERTEX_FILE;
            GeomFileName = projectPath + GEOMETRY_FILE;
            FragFileName = projectPath + FRAGMENT_FILE;
            InitCompileShader();
        }

        protected override void GetAllUniformLocations()
        {
            // G-Buffer 텍스처들은 셰이더 내부에서 고정 바인딩 사용
            loc_lightView = GetUniformLocation("lightView");
            loc_lightProj = GetUniformLocation("lightProj");
            loc_lightView2 = GetUniformLocation("lightView2");
            loc_lightProj2 = GetUniformLocation("lightProj2");

            // 라이팅과 관련된 유니폼
            loc_uSunDirection = GetUniformLocation("uSunDirection");
            loc_uSunColor = GetUniformLocation("uSunColor");
            loc_uSunIntensity = GetUniformLocation("uSunIntensity");
            loc_uFogParams = GetUniformLocation("uFogParams");
            loc_uFogColor = GetUniformLocation("uFogColor");

            // 애니메이션이나 시간 기반 효과를 위한 유니폼
            loc_uTime = GetUniformLocation("uTime");
        }

        protected override void BindAttributes()
        {
            // 풀스크린 쿼드는 geometry shader에서 생성
        }

        public void LoadTime(float time)
        {
            base.LoadUniform1f(loc_uTime, time);
        }

        public void LoadAtmosphereParams(Vertex3f sunDir, Vertex3f sunColor, float intensity)
        {
            base.LoadUniform3f(loc_uSunDirection, sunDir);
            base.LoadUniform3f(loc_uSunColor, sunColor);
            base.LoadUniform1f(loc_uSunIntensity, intensity);
        }

        public void LoadFogParams(float density, float falloff, float maxDist, Vertex3f color)
        {
            base.LoadUniform3f(loc_uFogParams, new Vertex3f(density, falloff, maxDist));
            base.LoadUniform3f(loc_uFogColor, color);
        }

        /// <summary>
        /// G-Buffer 텍스처들을 바인딩
        /// </summary>
        public void LoadGBufferTextures(
            uint albedoTexture,
            uint positionTexture,
            uint normalTexture,
            uint depthTexture)
        {
            // Albedo
            SetInt("gAlbedo", 0);
            Gl.ActiveTexture(TextureUnit.Texture0);
            Gl.BindTexture(TextureTarget.Texture2d, albedoTexture);

            // Position
            SetInt("gPosition", 1);
            Gl.ActiveTexture(TextureUnit.Texture1);
            Gl.BindTexture(TextureTarget.Texture2d, positionTexture);

            // Normal
            SetInt("gNormal", 2);
            Gl.ActiveTexture(TextureUnit.Texture2);
            Gl.BindTexture(TextureTarget.Texture2d, normalTexture);

            // Depth
            SetInt("gDepth", 3);
            Gl.ActiveTexture(TextureUnit.Texture3);
            Gl.BindTexture(TextureTarget.Texture2d, depthTexture);
        }

        /// <summary>
        /// Shadow Map 텍스처 바인딩
        /// </summary>
        public void LoadTerrainShadowMap(uint shadowMapTexture)
        {
            SetInt("gTerrainShadowMap", 4);
            Gl.ActiveTexture(TextureUnit.Texture4);
            Gl.BindTexture(TextureTarget.Texture2d, shadowMapTexture);
        }

        public void LoadInstancesShadowMap(uint shadowMapTexture)
        {
            SetInt("gInstancesShadowMap", 5);
            Gl.ActiveTexture(TextureUnit.Texture5);
            Gl.BindTexture(TextureTarget.Texture2d, shadowMapTexture);
        }

        /// <summary>
        /// Light Space 행렬 로드
        /// </summary>
        public void LoadLightMatrices(in Matrix4x4f lightView, in Matrix4x4f lightProj)
        {
            LoadUniformMatrix4(loc_lightView, lightView);
            LoadUniformMatrix4(loc_lightProj, lightProj);
        }

        public void LoadLightMatrices2(in Matrix4x4f lightView, in Matrix4x4f lightProj)
        {
            LoadUniformMatrix4(loc_lightView2, lightView);
            LoadUniformMatrix4(loc_lightProj2, lightProj);
        }

    }
}