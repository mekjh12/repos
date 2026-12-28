using Common;
using OpenGL;
using System.IO;

namespace Structures
{
    /// <summary>
    /// # 말뚝과 줄 셰이더 (TetherShader)
    /// `Tether.vert`, `Tether.frag`. 카메라 기준의 꼭짓점을 G-버퍼에 그린다
    /// </summary>
    public sealed class TetherShader : ShaderProgramBase
    {
        public const int POSITION_LOCATION = 0;     // aPosition 의 자리
        public const int NORMAL_LOCATION = 1;       // aNormal 의 자리
        public const int COLOR_LOCATION = 2;        // aColor 의 자리
        private const string VERTEX_FILE = @"Structures\Shader\Tether.vert";      // 버텍스 셰이더 (프로젝트 폴더 기준)
        private const string FRAGMENT_FILE = @"Structures\Shader\Tether.frag";    // 프래그먼트 셰이더 (프로젝트 폴더 기준)

        private int _locViewProj;           // uViewProj 위치

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        /// <param name="projectPath">프로젝트 폴더 (`StrRes.PROJECT_PATH`)</param>
        public TetherShader(string projectPath)
        {
            _name = nameof(TetherShader);
            _vertFilename = Path.Combine(projectPath, VERTEX_FILE);
            _fragFilename = Path.Combine(projectPath, FRAGMENT_FILE);

            InitCompileShader();
        }

        /// <summary>카메라의 자리를 뺀 뷰-투영 행렬. `Bind` 한 뒤에 부른다.</summary>
        public void LoadViewProj(Matrix4x4f viewProj) => LoadUniformMatrix4(_locViewProj, viewProj);

        protected override void BindAttributes()
        {
            BindAttribute(POSITION_LOCATION, "aPosition");
            BindAttribute(NORMAL_LOCATION, "aNormal");
            BindAttribute(COLOR_LOCATION, "aColor");
        }

        protected override void GetAllUniformLocations()
        {
            _locViewProj = GetUniformLocation("uViewProj");
        }
    }
}
