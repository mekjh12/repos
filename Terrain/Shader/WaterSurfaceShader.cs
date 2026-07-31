using Common;
using OpenGL;

namespace Terrain
{
    public class WaterSurfaceShader : ShaderProgramBase
    {
        const string VERT = @"\Terrain\Shader\water_surface.vert";
        const string FRAG = @"\Terrain\Shader\water_surface.frag";
        //const string GEOM = @"\Terrain\Shader\water_surface.geom";

        private int loc_model;
        private int loc_waterOffset;
        private int loc_waterColor;
        private int loc_gFeatureMap;
        private int loc_heightTextureMap;
        private int loc_fresnelPower;
        private int loc_fresnelColor;

        private int loc_time;
        private int loc_flowSpeed;
        private int loc_waterNormalMap;

        private int loc_gPosition;
        private int loc_gAlbedo;
        private int loc_screenSize;
        private int loc_ssrStrength;

        private int loc_skyTexture;
        private int loc_foamDepth;
        private int loc_foamStrength;
        private int loc_waveScale;

        public WaterSurfaceShader(string projectPath) : base()
        {
            _name = this.GetType().Name;
            VertFileName = projectPath + VERT;
            FragFileName = projectPath + FRAG;
            //GeomFileName = projectPath + GEOM;
            InitCompileShader();
        }

        protected override void BindAttributes()
        {
            // 버텍스 포맷: vec3(x, y, z)
            //   x, y = 0~1 정규화 좌표 (월드매트릭스로 타일 크기 스케일)
            //   z    = 실제 수면 높이
            base.BindAttribute(0, "position");
        }

        protected override void GetAllUniformLocations()
        {
            loc_model = GetUniformLocation("model");
            loc_waterOffset = GetUniformLocation("uWaterOffset");
            loc_waterColor = GetUniformLocation("uWaterColor");
            loc_gFeatureMap = GetUniformLocation("gFeatureMap");
            loc_heightTextureMap = GetUniformLocation("heightTextureMap");
            loc_fresnelPower = GetUniformLocation("uFresnelPower");
            loc_fresnelColor = GetUniformLocation("uFresnelColor");
            loc_time = GetUniformLocation("uTime");
            loc_flowSpeed = GetUniformLocation("uFlowSpeed");
            loc_waterNormalMap = GetUniformLocation("uWaterNormalMap");
            loc_gPosition = GetUniformLocation("uGPosition");
            loc_gAlbedo = GetUniformLocation("uGAlbedo");
            loc_screenSize = GetUniformLocation("uScreenSize");
            loc_ssrStrength = GetUniformLocation("uSSRStrength");
            loc_skyTexture = GetUniformLocation("uSkyTexture");
            loc_foamDepth = GetUniformLocation("uFoamDepth");
            loc_foamStrength = GetUniformLocation("uFoamStrength");
            loc_waveScale = GetUniformLocation("uWaveScale");


        }

        public void LoadTime(float time)
        {
            Gl.Uniform1(loc_time, time);
        }

        public void LoadFlowSpeed(float speed)
        {
            Gl.Uniform1(loc_flowSpeed, speed);
        }

        public void LoadFresnelPower(float power)
        {
            Gl.Uniform1(loc_fresnelPower, power);
        }

        public void LoadFresnelColor(float r, float g, float b, float a)
        {
            LoadUniform4f(loc_fresnelColor, new Vertex4f(r, g, b, a));
        }

        public void LoadModelMatrix(Matrix4x4f m)
            => LoadUniformMatrix4(loc_model, m);

        // Unit 2: 타일 featureMap
        public void LoadFeatureMap(uint texId)
        {
            Gl.Uniform1(loc_gFeatureMap, 2);
            Gl.ActiveTexture(TextureUnit.Texture2);
            Gl.BindTexture(TextureTarget.Texture2d, texId);
        }

        // Unit 3: 타일 heightMap
        public void LoadHeightTextureMap(uint texId)
        {
            Gl.Uniform1(loc_heightTextureMap, 3);
            Gl.ActiveTexture(TextureUnit.Texture3);
            Gl.BindTexture(TextureTarget.Texture2d, texId);
        }

        // Unit 4: 수면 노멀맵 (공용 1장)
        public void LoadWaterNormalMap(uint texId)
        {
            Gl.Uniform1(loc_waterNormalMap, 4);
            Gl.ActiveTexture(TextureUnit.Texture4);
            Gl.BindTexture(TextureTarget.Texture2d, texId);
        }

        // Unit 5: G-Buffer 월드 위치
        public void LoadGPosition(uint texId)
        {
            Gl.Uniform1(loc_gPosition, 5);
            Gl.ActiveTexture(TextureUnit.Texture5);
            Gl.BindTexture(TextureTarget.Texture2d, texId);
        }

        // Unit 6: G-Buffer 알베도
        public void LoadGAlbedo(uint texId)
        {
            Gl.Uniform1(loc_gAlbedo, 6);
            Gl.ActiveTexture(TextureUnit.Texture6);
            Gl.BindTexture(TextureTarget.Texture2d, texId);
        }

        // 메서드 추가 — Unit 8
        public void LoadSkyTexture(uint texId)
        {
            Gl.Uniform1(loc_skyTexture, 8);
            Gl.ActiveTexture(TextureUnit.Texture8);
            Gl.BindTexture(TextureTarget.Texture2d, texId);
        }

        public void LoadWaterOffset(float offset)
            => Gl.Uniform1(loc_waterOffset, offset);

        public void LoadWaterColor(float r, float g, float b, float a)
            => LoadUniform4f(loc_waterColor, new Vertex4f(r, g, b, a));

        public void LoadScreenSize(float w, float h)
            => Gl.Uniform2(loc_screenSize, w, h);

        public void LoadSSRStrength(float strength)
            => Gl.Uniform1(loc_ssrStrength, strength);

        public void LoadFoamDepth(float depth)
            => Gl.Uniform1(loc_foamDepth, depth);

        public void LoadFoamStrength(float strength)
            => Gl.Uniform1(loc_foamStrength, strength);

        public void LoadWaveScale(float scale)
            => Gl.Uniform1(loc_waveScale, scale);
    }
}