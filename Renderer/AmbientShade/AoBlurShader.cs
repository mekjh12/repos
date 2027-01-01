using Common;
using OpenGL;
using Shader;

namespace Renderer
{
    /// <summary>
    /// # 그늘 섞기 셰이더 (AoBlurShader)
    /// `AoBlur.frag`. 4x4 를 섞어 무늬를 지운다. 같은 평면의 이웃만 섞는다
    /// </summary>
    internal sealed class AoBlurShader : ShaderProgramBase
    {
        private const string VERTEX_FILE = @"\Shader\DeferredShader\dummy.vert";         // 버텍스 셰이더 (프로젝트 폴더 기준)
        private const string GEOMETRY_FILE = @"\Shader\DeferredShader\post.gs.glsl";     // 지오메트리 셰이더 (프로젝트 폴더 기준)
        private const string FRAGMENT_FILE = @"\Renderer\AmbientShade\AoBlur.frag";       // 프래그먼트 셰이더 (프로젝트 폴더 기준)

        private int _locValue;      // uValue 위치
        private int _locNormal;     // gNormal 위치

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        /// <param name="projectPath">프로젝트 폴더 (`StrRes.PROJECT_PATH`)</param>
        public AoBlurShader(string projectPath)
        {
            _name = nameof(AoBlurShader);
            _vertFilename = projectPath + VERTEX_FILE;
            _geomFilename = projectPath + GEOMETRY_FILE;
            _fragFilename = projectPath + FRAGMENT_FILE;

            InitCompileShader();
        }

        /// <summary>읽을 것을 붙인다. `Bind` 한 뒤에 부른다.</summary>
        /// <param name="value">`AoTraceShader` 의 결과</param>
        /// <param name="normal">G-버퍼의 법선</param>
        public void LoadFrame(uint value, uint normal)
        {
            LoadTexture(_locValue, 0, value);
            LoadTexture(_locNormal, 1, normal);
            Gl.ActiveTexture(TextureUnit.Texture0);
        }

        protected override void BindAttributes() { }

        protected override void GetAllUniformLocations()
        {
            _locValue = GetUniformLocation("uValue");
            _locNormal = GetUniformLocation("gNormal");
        }

        private void LoadTexture(int location, int unit, uint texture)
        {
            LoadUniform1i(location, unit);
            Gl.ActiveTexture(TextureUnit.Texture0 + unit);
            Gl.BindTexture(TextureTarget.Texture2d, texture);
        }
    }
}
