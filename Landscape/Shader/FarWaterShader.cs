using Common;
using OpenGL;
using System.IO;
using Structures;

namespace Landscape
{
    /// <summary>
    /// # 먼 물의 셰이더 (FarWaterShader)
    /// `FarWater.vert`, `FarWater.frag`. 땅 셰이더가 G-버퍼에 물이라고 표시한 픽셀을 물의 색으로 덮는다
    ///
    /// - 카메라, 조명, 대기는 디퍼드가 올린 UBO 를 그대로 읽는다
    /// - 꼭짓점 버퍼가 없다. 빈 VAO 를 붙이고 꼭짓점 넷을 띠(TriangleStrip)로 그린다. 하늘만 보이면 덮는 픽셀이 없다
    /// </summary>
    public sealed class FarWaterShader : ShaderProgramBase
    {
        private const string VERTEX_FILE = @"Landscape\Shader\FarWater.vert";      // 버텍스 셰이더 (프로젝트 폴더 기준)
        private const string FRAGMENT_FILE = @"Landscape\Shader\FarWater.frag";    // 프래그먼트 셰이더 (프로젝트 폴더 기준)
        private const int ALBEDO_UNIT = 0;          // G-버퍼 알베도의 텍스처 유닛
        private const int NORMAL_UNIT = 1;          // G-버퍼 법선의 텍스처 유닛
        private const int DEPTH_UNIT = 2;           // G-버퍼 깊이의 텍스처 유닛
        private const int SKY_UNIT = 3;             // 하늘 LUT 의 텍스처 유닛
        private const int AIR_UNIT = 4;             // 공기의 색 표의 텍스처 유닛
        private const int REFLECT_UNIT = 5;         // 비친 풍경의 텍스처 유닛

        private int _locAlbedo;                     // gAlbedo 위치
        private int _locNormal;                     // gNormal 위치
        private int _locDepth;                      // gDepth 위치
        private int _locSky;                        // uSkyLut 위치
        private int _locAir;                        // uAirLut 위치
        private int _locReflect;                    // uReflect 위치
        private int _locIsReflected;                // uIsReflected 위치
        private int _locScreenSize;                 // uScreenSize 위치

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        /// <param name="projectPath">프로젝트 폴더 (`StrRes.PROJECT_PATH`)</param>
        public FarWaterShader(string projectPath)
        {
            _name = nameof(FarWaterShader);
            _vertFilename = Path.Combine(projectPath, VERTEX_FILE);
            _fragFilename = Path.Combine(projectPath, FRAGMENT_FILE);

            InitCompileShader();
        }

        /// <summary>프레임마다 한 번 올리는 것. `Bind` 한 뒤에 부른다.</summary>
        /// <param name="albedo">G-버퍼의 알베도</param>
        /// <param name="normal">G-버퍼의 법선</param>
        /// <param name="depth">G-버퍼의 선형 깊이</param>
        /// <param name="skyLut">하늘 LUT (`SkyLutShader.LutTexture`)</param>
        /// <param name="airLut">공기의 색 표 (`SkyLutShader.AirTexture`)</param>
        /// <param name="reflection">비친 풍경. 0 이면 하늘만 비춘다</param>
        /// <param name="width">화면 너비 (픽셀)</param>
        /// <param name="height">화면 높이 (픽셀)</param>
        public void LoadFrame(uint albedo, uint normal, uint depth, uint skyLut, uint airLut, uint reflection, int width, int height)
        {
            LoadTexture(_locAlbedo, ALBEDO_UNIT, albedo);
            LoadTexture(_locNormal, NORMAL_UNIT, normal);
            LoadTexture(_locDepth, DEPTH_UNIT, depth);
            LoadTexture(_locSky, SKY_UNIT, skyLut);
            LoadTexture(_locAir, AIR_UNIT, airLut);
            LoadTexture(_locReflect, REFLECT_UNIT, reflection);
            LoadUniformBool(_locIsReflected, reflection != 0);
            Gl.ActiveTexture(TextureUnit.Texture0);
            LoadUniform2f(_locScreenSize, new Vertex2f(width, height));
        }

        protected override void BindAttributes()
        {
        }

        protected override void GetAllUniformLocations()
        {
            _locAlbedo = GetUniformLocation("gAlbedo");
            _locNormal = GetUniformLocation("gNormal");
            _locDepth = GetUniformLocation("gDepth");
            _locSky = GetUniformLocation("uSkyLut");
            _locAir = GetUniformLocation("uAirLut");
            _locReflect = GetUniformLocation("uReflect");
            _locIsReflected = GetUniformLocation("uIsReflected");
            _locScreenSize = GetUniformLocation("uScreenSize");
        }

        private void LoadTexture(int location, int unit, uint texture)
        {
            LoadUniform1i(location, unit);
            Gl.ActiveTexture(TextureUnit.Texture0 + unit);
            Gl.BindTexture(TextureTarget.Texture2d, texture);
        }
    }
}
