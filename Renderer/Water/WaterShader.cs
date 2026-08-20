using Common;
using OpenGL;
using System;

namespace Renderer
{
    /// <summary>
    /// ThinMatrix 방식 수면 셰이더.
    /// 반사(1/4) + 굴절(1/2) 텍스처를 DuDv/노멀맵으로 왜곡하여 수면을 합성.
    /// </summary>
    public class WaterShader : ShaderProgramBase, IWaterTileShader
    {
        const string VERT = @"\Renderer\Water\water.vert";
        const string FRAG = @"\Renderer\Water\water.frag";

        /// 텍스처 유닛 할당:
        /// - Unit 0: 반사 텍스처       (uReflectionTex)
        /// - Unit 1: 굴절 텍스처       (uRefractionTex)
        /// - Unit 2: DuDv 맵           (uDuDvMap)
        /// - Unit 3: 노멀 맵           (uNormalMap)
        /// - Unit 4: 굴절 깊이 텍스처  (uRefractionDepthTex)
        /// - Unit 5: 높이 맵           (uHeightMap)

        private const int UNIT_REFLECTION = 0;
        private const int UNIT_REFRACTION = 1;
        private const int UNIT_DUDV_MAP = 2;
        private const int UNIT_NORMAL_MAP = 3;
        private const int UNIT_REFRACTION_DEPTH = 4;
        private const int UNIT_HEIGHT_MAP = 5;

        // ─── 유니폼 로케이션 ────────────────────────────────────────
        private int loc_reflectionTex;
        private int loc_refractionTex;
        private int loc_refractionDepthTex;
        private int loc_duDvMap;
        private int loc_normalMap;
        private int loc_featureMap;
        private int loc_heightMap;

        private int loc_model;
        private int loc_cameraPos;
        private int loc_time;
        private int loc_waveStrength;
        private int loc_waveSpeed;
        private int loc_waterColor;
        private int loc_fresnelPower;
        private int loc_nearPlane;
        private int loc_farPlane;
        private int loc_waterHeight;

        // ============================================================
        public WaterShader(string projectPath) : base()
        {
            _name = nameof(WaterShader);
            VertFileName = projectPath + VERT;
            FragFileName = projectPath + FRAG;
            InitCompileShader();
        }

        protected override void BindAttributes()
        {
            base.BindAttribute(0, "position");
            base.BindAttribute(1, "texCoord");
        }

        protected override void GetAllUniformLocations()
        {
            loc_reflectionTex = GetUniformLocation("uReflectionTex");
            loc_refractionTex = GetUniformLocation("uRefractionTex");
            loc_refractionDepthTex = GetUniformLocation("uRefractionDepthTex");
            loc_duDvMap = GetUniformLocation("uDuDvMap");
            loc_normalMap = GetUniformLocation("uNormalMap");
            loc_featureMap = GetUniformLocation("uFeatureMap");
            loc_heightMap = GetUniformLocation("uHeightMap");

            loc_model = GetUniformLocation("uModel");
            loc_cameraPos = GetUniformLocation("uCameraPos");
            loc_time = GetUniformLocation("uTime");
            loc_waveStrength = GetUniformLocation("uWaveStrength");
            loc_waveSpeed = GetUniformLocation("uWaveSpeed");
            loc_waterColor = GetUniformLocation("uWaterColor");
            loc_fresnelPower = GetUniformLocation("uFresnelPower");
            loc_nearPlane = GetUniformLocation("uNearPlane");
            loc_farPlane = GetUniformLocation("uFarPlane");
            loc_waterHeight = GetUniformLocation("uWaterHeight");
        }

        // ─── 텍스처 바인딩 ──────────────────────────────────────────

        public void LoadReflectionTex(uint texId)
        {
            Gl.Uniform1(loc_reflectionTex, UNIT_REFLECTION);
            Gl.ActiveTexture(TextureUnit.Texture0 + UNIT_REFLECTION);
            Gl.BindTexture(TextureTarget.Texture2d, texId);
        }

        public void LoadRefractionTex(uint texId)
        {
            Gl.Uniform1(loc_refractionTex, UNIT_REFRACTION);
            Gl.ActiveTexture(TextureUnit.Texture0 + UNIT_REFRACTION);
            Gl.BindTexture(TextureTarget.Texture2d, texId);
        }

        public void LoadRefractionDepthTex(uint texId)
        {
            Gl.Uniform1(loc_refractionDepthTex, UNIT_REFRACTION_DEPTH);
            Gl.ActiveTexture(TextureUnit.Texture0 + UNIT_REFRACTION_DEPTH);
            Gl.BindTexture(TextureTarget.Texture2d, texId);
        }

        public void LoadDuDvMap(uint texId)
        {
            Gl.Uniform1(loc_duDvMap, UNIT_DUDV_MAP);
            Gl.ActiveTexture(TextureUnit.Texture0 + UNIT_DUDV_MAP);
            Gl.BindTexture(TextureTarget.Texture2d, texId);
        }

        public void LoadNormalMap(uint texId)
        {
            Gl.Uniform1(loc_normalMap, UNIT_NORMAL_MAP);
            Gl.ActiveTexture(TextureUnit.Texture0 + UNIT_NORMAL_MAP);
            Gl.BindTexture(TextureTarget.Texture2d, texId);
        }

        public void LoadHeightMap(uint texId)
        {
            Gl.Uniform1(loc_heightMap, UNIT_HEIGHT_MAP);
            Gl.ActiveTexture(TextureUnit.Texture0 + UNIT_HEIGHT_MAP);
            Gl.BindTexture(TextureTarget.Texture2d, texId);
        }

        // ─── 유니폼 로드 ────────────────────────────────────────────

        public void LoadModelMatrix(Matrix4x4f model)
            => LoadUniformMatrix4(loc_model, model);

        public void LoadCameraPos(Vertex3f pos)
            => Gl.Uniform3(loc_cameraPos, pos.x, pos.y, pos.z);

        public void LoadTime(float time)
            => Gl.Uniform1(loc_time, time);

        public void LoadWaveStrength(float strength)
            => Gl.Uniform1(loc_waveStrength, strength);

        public void LoadWaveSpeed(float speed)
            => Gl.Uniform1(loc_waveSpeed, speed);

        public void LoadWaterColor(float r, float g, float b, float a)
            => Gl.Uniform4(loc_waterColor, r, g, b, a);

        public void LoadFresnelPower(float power)
            => Gl.Uniform1(loc_fresnelPower, power);

        public void LoadDepthRange(float near, float far)
        {
            Gl.Uniform1(loc_nearPlane, near);
            Gl.Uniform1(loc_farPlane, far);
        }
    }
}