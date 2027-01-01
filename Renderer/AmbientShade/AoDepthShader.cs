using Common;
using OpenGL;
using Shader;

namespace Renderer
{
    /// <summary>
    /// # 깊이 줄이기 셰이더 (AoDepthShader)
    /// `AoDepth.frag`. 깊이를 절반 해상도로 줄인다. 식생은 음수로 적는다
    /// </summary>
    internal sealed class AoDepthShader : ShaderProgramBase
    {
        private const string VERTEX_FILE = @"\Shader\DeferredShader\dummy.vert";         // 버텍스 셰이더 (프로젝트 폴더 기준)
        private const string GEOMETRY_FILE = @"\Shader\DeferredShader\post.gs.glsl";     // 지오메트리 셰이더 (프로젝트 폴더 기준)
        private const string FRAGMENT_FILE = @"\Renderer\AmbientShade\AoDepth.frag";      // 프래그먼트 셰이더 (프로젝트 폴더 기준)

        private int _locNormal;     // gNormal 위치
        private int _locDepth;      // gDepth 위치

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        /// <param name="projectPath">프로젝트 폴더 (`StrRes.PROJECT_PATH`)</param>
        public AoDepthShader(string projectPath)
        {
            _name = nameof(AoDepthShader);
            _vertFilename = projectPath + VERTEX_FILE;
            _geomFilename = projectPath + GEOMETRY_FILE;
            _fragFilename = projectPath + FRAGMENT_FILE;

            InitCompileShader();
        }

        /// <summary>G-버퍼를 붙인다. `Bind` 한 뒤에 부른다.</summary>
        public void LoadFrame(uint normal, uint depth)
        {
            LoadTexture(_locNormal, 0, normal);
            LoadTexture(_locDepth, 1, depth);
            Gl.ActiveTexture(TextureUnit.Texture0);
        }

        protected override void BindAttributes() { }

        protected override void GetAllUniformLocations()
        {
            _locNormal = GetUniformLocation("gNormal");
            _locDepth = GetUniformLocation("gDepth");
        }

        private void LoadTexture(int location, int unit, uint texture)
        {
            LoadUniform1i(location, unit);
            Gl.ActiveTexture(TextureUnit.Texture0 + unit);
            Gl.BindTexture(TextureTarget.Texture2d, texture);
        }
    }
}
