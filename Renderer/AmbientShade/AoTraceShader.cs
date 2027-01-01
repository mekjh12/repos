using Common;
using OpenGL;
using Shader;

namespace Renderer
{
    /// <summary>
    /// # 지평선 재기 셰이더 (AoTraceShader)
    /// `AoTrace.frag`. 한 방향의 양쪽을 훑어 하늘이 열린 만큼을 구한다
    /// > 반지름(`uRadius`)과 화면 반지름의 한계(`uMaxPixels`)는 셰이더의 유니폼 기본값이다
    /// </summary>
    internal sealed class AoTraceShader : ShaderProgramBase
    {
        private const string VERTEX_FILE = @"\Shader\DeferredShader\dummy.vert";         // 버텍스 셰이더 (프로젝트 폴더 기준)
        private const string GEOMETRY_FILE = @"\Shader\DeferredShader\post.gs.glsl";     // 지오메트리 셰이더 (프로젝트 폴더 기준)
        private const string FRAGMENT_FILE = @"\Renderer\AmbientShade\AoTrace.frag";      // 프래그먼트 셰이더 (프로젝트 폴더 기준)

        private int _locNormal;     // gNormal 위치
        private int _locDepth;      // uDepth 위치

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        /// <param name="projectPath">프로젝트 폴더 (`StrRes.PROJECT_PATH`)</param>
        public AoTraceShader(string projectPath)
        {
            _name = nameof(AoTraceShader);
            _vertFilename = projectPath + VERTEX_FILE;
            _geomFilename = projectPath + GEOMETRY_FILE;
            _fragFilename = projectPath + FRAGMENT_FILE;

            InitCompileShader();
        }

        /// <summary>읽을 것을 붙인다. `Bind` 한 뒤에 부른다.</summary>
        /// <param name="normal">G-버퍼의 법선</param>
        /// <param name="halfDepth">절반 해상도의 깊이</param>
        public void LoadFrame(uint normal, uint halfDepth)
        {
            LoadTexture(_locNormal, 0, normal);
            LoadTexture(_locDepth, 1, halfDepth);
            Gl.ActiveTexture(TextureUnit.Texture0);
        }

        protected override void BindAttributes() { }

        protected override void GetAllUniformLocations()
        {
            _locNormal = GetUniformLocation("gNormal");
            _locDepth = GetUniformLocation("uDepth");
        }

        private void LoadTexture(int location, int unit, uint texture)
        {
            LoadUniform1i(location, unit);
            Gl.ActiveTexture(TextureUnit.Texture0 + unit);
            Gl.BindTexture(TextureTarget.Texture2d, texture);
        }
    }
}
