using Common;
using OpenGL;
using System.IO;
using Structures;

namespace Landscape
{
    /// <summary>
    /// # 물결과 물방울 셰이더 (RiverSplashShader)
    /// `RiverSplash.vert`, `RiverSplash.frag`. 물결은 수면에 누운 네모, 물방울은 카메라를 보는 네모이다
    ///
    /// - 카메라, 조명, 대기는 디퍼드가 올린 UBO 를 그대로 읽는다
    /// </summary>
    public sealed class RiverSplashShader : ShaderProgramBase
    {
        private const string VERTEX_FILE = @"Landscape\Shader\RiverSplash.vert";      // 버텍스 셰이더 (프로젝트 폴더 기준)
        private const string FRAGMENT_FILE = @"Landscape\Shader\RiverSplash.frag";    // 프래그먼트 셰이더 (프로젝트 폴더 기준)
        private const int DEPTH_UNIT = 0;           // G-버퍼 깊이의 텍스처 유닛
        private const int AIR_UNIT = 1;             // 공기의 색 표의 텍스처 유닛

        private int _locDepth;                      // gDepth 위치
        private int _locAir;                        // uAirLut 위치
        private int _locScreenSize;                 // uScreenSize 위치

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        /// <param name="projectPath">프로젝트 폴더 (`StrRes.PROJECT_PATH`)</param>
        public RiverSplashShader(string projectPath)
        {
            _name = nameof(RiverSplashShader);
            _vertFilename = Path.Combine(projectPath, VERTEX_FILE);
            _fragFilename = Path.Combine(projectPath, FRAGMENT_FILE);

            InitCompileShader();
        }

        /// <summary>프레임마다 한 번 올리는 것. `Bind` 한 뒤에 부른다.</summary>
        /// <param name="depth">G-버퍼의 선형 깊이</param>
        /// <param name="airLut">공기의 색 표 (`SkyLutShader.AirTexture`)</param>
        /// <param name="width">화면 너비 (픽셀)</param>
        /// <param name="height">화면 높이 (픽셀)</param>
        public void LoadFrame(uint depth, uint airLut, int width, int height)
        {
            LoadTexture(_locDepth, DEPTH_UNIT, depth);
            LoadTexture(_locAir, AIR_UNIT, airLut);
            Gl.ActiveTexture(TextureUnit.Texture0);
            LoadUniform2f(_locScreenSize, new Vertex2f(width, height));
        }

        protected override void BindAttributes()
        {
            BindAttribute(0, "aPlace");
            BindAttribute(1, "aShape");
        }

        protected override void GetAllUniformLocations()
        {
            _locDepth = GetUniformLocation("gDepth");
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
