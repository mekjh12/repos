using Common;
using OpenGL;

namespace Shader
{
    /// <summary>
    /// # 계단 줄이기 셰이더 (FxaaShader)
    /// `fxaa.frag`. 다 그린 화면을 읽어 경계의 계단을 부드럽게 한다. 화면을 덮는 사각형은 `dummy.vert` 와 `post.gs.glsl` 을 쓴다
    /// > 세기를 바꾸는 값(`uEdgeThreshold`, `uEdgeMinimum`, `uSubpixel`)은 셰이더의 유니폼 기본값이다
    /// </summary>
    public sealed class FxaaShader : ShaderProgramBase
    {
        private const string VERTEX_FILE = @"\Shader\DeferredShader\dummy.vert";         // 버텍스 셰이더 (프로젝트 폴더 기준)
        private const string GEOMETRY_FILE = @"\Shader\DeferredShader\post.gs.glsl";     // 지오메트리 셰이더 (프로젝트 폴더 기준)
        private const string FRAGMENT_FILE = @"\Shader\DeferredShader\fxaa.frag";        // 프래그먼트 셰이더 (프로젝트 폴더 기준)

        private int _locScene;      // uScene 위치

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        /// <param name="projectPath">프로젝트 폴더 (`StrRes.PROJECT_PATH`)</param>
        public FxaaShader(string projectPath)
        {
            _name = nameof(FxaaShader);
            _vertFilename = projectPath + VERTEX_FILE;
            _geomFilename = projectPath + GEOMETRY_FILE;
            _fragFilename = projectPath + FRAGMENT_FILE;

            InitCompileShader();
        }

        /// <summary>읽을 화면을 붙인다. `Bind` 한 뒤에 부른다.</summary>
        /// <param name="scene">다 그린 화면. 선형 필터여야 한다</param>
        public void LoadScene(uint scene)
        {
            LoadUniform1i(_locScene, 0);
            Gl.ActiveTexture(TextureUnit.Texture0);
            Gl.BindTexture(TextureTarget.Texture2d, scene);
        }

        protected override void BindAttributes() { }

        protected override void GetAllUniformLocations()
        {
            _locScene = GetUniformLocation("uScene");
        }
    }
}