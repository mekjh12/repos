using Common;
using OpenGL;
using System.IO;
using Structures;

namespace Landscape
{
    /// <summary>
    /// # 안개를 덮는 셰이더 (FogBlendShader)
    /// `Fog.vert`, `FogBlend.frag`. 1/4 해상도의 남는 빛을 화면 크기로 키우고, 1/8 해상도의 색으로 덮는다
    ///
    /// - 꼭짓점 버퍼가 없다. 빈 VAO 를 붙이고 꼭짓점 셋을 그린다
    /// </summary>
    internal sealed class FogBlendShader : ShaderProgramBase
    {
        private const string VERTEX_FILE = @"Landscape\Shader\Fog.vert";          // 버텍스 셰이더 (프로젝트 폴더 기준)
        private const string FRAGMENT_FILE = @"Landscape\Shader\FogBlend.frag";   // 프래그먼트 셰이더 (프로젝트 폴더 기준)
        private const int DEPTH_UNIT = 0;           // G-버퍼의 선형 깊이의 텍스처 유닛
        private const int TRACE_UNIT = 1;           // `FogTraceShader` 로 구한 것의 텍스처 유닛
        private const int COLOR_UNIT = 2;           // `FogColorShader` 로 구한 것의 텍스처 유닛

        private int _locDepth;              // gDepth 위치
        private int _locTrace;              // uFogTrace 위치
        private int _locColor;              // uFogColor 위치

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
        /// <param name="trace">`FogTraceShader` 로 구한 것</param>
        /// <param name="color">`FogColorShader` 로 구한 것</param>
        public void LoadFrame(uint depth, uint trace, uint color)
        {
            LoadTexture(_locDepth, DEPTH_UNIT, depth);
            LoadTexture(_locTrace, TRACE_UNIT, trace);
            LoadTexture(_locColor, COLOR_UNIT, color);
            Gl.ActiveTexture(TextureUnit.Texture0);
        }

        protected override void BindAttributes()
        {
        }

        protected override void GetAllUniformLocations()
        {
            _locDepth = GetUniformLocation("gDepth");
            _locTrace = GetUniformLocation("uFogTrace");
            _locColor = GetUniformLocation("uFogColor");
        }

        private void LoadTexture(int location, int unit, uint texture)
        {
            LoadUniform1i(location, unit);
            Gl.ActiveTexture(TextureUnit.Texture0 + unit);
            Gl.BindTexture(TextureTarget.Texture2d, texture);
        }
    }
}
