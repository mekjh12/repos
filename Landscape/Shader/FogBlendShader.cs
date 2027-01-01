using Common;
using OpenGL;
using System.IO;
using Structures;

namespace Landscape
{
    /// <summary>
    /// # 안개를 덮는 셰이더 (FogBlendShader)
    /// `Fog.vert`, `FogBlend.frag`. 절반 해상도로 구한 안개를 화면 크기로 키워 덮는다
    ///
    /// - 카메라와 조명은 디퍼드가 올린 UBO 를, 안개의 값은 `FogRenderer` 가 올린 UBO 를 읽는다
    /// - 꼭짓점 버퍼가 없다. 빈 VAO 를 붙이고 꼭짓점 셋을 그린다
    /// </summary>
    internal sealed class FogBlendShader : ShaderProgramBase
    {
        private const string VERTEX_FILE = @"Landscape\Shader\Fog.vert";          // 버텍스 셰이더 (프로젝트 폴더 기준)
        private const string FRAGMENT_FILE = @"Landscape\Shader\FogBlend.frag";   // 프래그먼트 셰이더 (프로젝트 폴더 기준)
        private const int DEPTH_UNIT = 0;           // G-버퍼의 선형 깊이의 텍스처 유닛
        private const int HALF_UNIT = 1;            // `FogTraceShader` 로 구한 것의 텍스처 유닛
        private const int AIR_UNIT = 2;             // 공기의 색 표 (`SkyLutShader.AirTexture`)의 텍스처 유닛

        private int _locDepth;              // gDepth 위치
        private int _locHalf;               // uFogHalf 위치
        private int _locAir;                // uAirLut 위치
        private int _locScreenSize;         // uScreenSize 위치

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        /// <param name="projectPath">프로젝트 폴더 (`StrRes.PROJECT_PATH`)</param>
        public FogBlendShader(string projectPath)
        {
            _name = nameof(FogBlendShader);
            _vertFilename = Path.Combine(projectPath, VERTEX_FILE);
            _fragFilename = Path.Combine(projectPath, FRAGMENT_FILE);

            InitCompileShader();
        }

        /// <summary>프레임마다 한 번 올리는 것. `Bind` 한 뒤에 부른다.</summary>
        /// <param name="depth">G-버퍼의 선형 깊이</param>
        /// <param name="half">`FogTraceShader` 로 구한 것</param>
        /// <param name="air">공기의 색 표 (`SkyLutShader.AirTexture`)</param>
        /// <param name="width">전체 화면의 너비 (픽셀)</param>
        /// <param name="height">전체 화면의 높이 (픽셀)</param>
        public void LoadFrame(uint depth, uint half, uint air, int width, int height)
        {
            LoadTexture(_locDepth, DEPTH_UNIT, depth);
            LoadTexture(_locHalf, HALF_UNIT, half);
            LoadTexture(_locAir, AIR_UNIT, air);
            Gl.ActiveTexture(TextureUnit.Texture0);
            LoadUniform2f(_locScreenSize, new Vertex2f(width, height));
        }

        protected override void BindAttributes()
        {
        }

        protected override void GetAllUniformLocations()
        {
            _locDepth = GetUniformLocation("gDepth");
            _locHalf = GetUniformLocation("uFogHalf");
            _locAir = GetUniformLocation("uAirLut");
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
