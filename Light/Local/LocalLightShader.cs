using Common;
using OpenGL;

namespace Light
{
    /// <summary>
    /// # 광원 셰이더 (LocalLightShader)
    /// `LocalLight.vert`, `LocalLight.frag`. 광원마다 네모 하나를 인스턴스로 그려 들어오는 빛을 더한다
    /// </summary>
    internal sealed class LocalLightShader : ShaderProgramBase
    {
        private const string VERTEX_FILE = @"\Light\Local\LocalLight.vert";       // 버텍스 셰이더 (프로젝트 폴더 기준)
        private const string FRAGMENT_FILE = @"\Light\Local\LocalLight.frag";     // 프래그먼트 셰이더 (프로젝트 폴더 기준)

        private int _locNormal;     // gNormal 위치
        private int _locDepth;      // gDepth 위치
        private int _locPoint;      // uPointShadow 위치
        private int _locSpot;       // uSpotShadow 위치

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        /// <param name="projectPath">프로젝트 폴더 (`StrRes.PROJECT_PATH`)</param>
        public LocalLightShader(string projectPath)
        {
            _name = nameof(LocalLightShader);
            _vertFilename = projectPath + VERTEX_FILE;
            _fragFilename = projectPath + FRAGMENT_FILE;

            InitCompileShader();
        }

        /// <summary>G-버퍼를 붙인다. `Bind` 한 뒤에 부른다.</summary>
        public void LoadFrame(uint normal, uint depth)
        {
            LoadUniform1i(_locNormal, 0);
            Gl.ActiveTexture(TextureUnit.Texture0);
            Gl.BindTexture(TextureTarget.Texture2d, normal);

            LoadUniform1i(_locDepth, 1);
            Gl.ActiveTexture(TextureUnit.Texture1);
            Gl.BindTexture(TextureTarget.Texture2d, depth);
            Gl.ActiveTexture(TextureUnit.Texture0);
        }

        /// <summary>섀도맵 배열을 붙인다. 그림자가 없어도 부른다 (샘플러의 유닛이 겹치면 안 된다).</summary>
        public void LoadShadows(uint point, uint spot)
        {
            LoadUniform1i(_locPoint, 2);
            Gl.ActiveTexture(TextureUnit.Texture2);
            Gl.BindTexture(TextureTarget.Texture2dArray, point);

            LoadUniform1i(_locSpot, 3);
            Gl.ActiveTexture(TextureUnit.Texture3);
            Gl.BindTexture(TextureTarget.Texture2dArray, spot);
            Gl.ActiveTexture(TextureUnit.Texture0);
        }

        protected override void BindAttributes() { }

        protected override void GetAllUniformLocations()
        {
            _locNormal = GetUniformLocation("gNormal");
            _locDepth = GetUniformLocation("gDepth");
            _locPoint = GetUniformLocation("uPointShadow");
            _locSpot = GetUniformLocation("uSpotShadow");
        }
    }
}
