using Common;
using OpenGL;
using System.IO;

namespace Structures
{
    /// <summary>
    /// # 놓인 구조물 셰이더 (StructureInstancedShader)
    /// `StructureCullShader` 가 고른 조각을 한꺼번에 G-버퍼에 기록한다
    ///
    /// | 단계 | 파일 |
    /// |---|---|
    /// | Vertex | `Structures\Shader\StructureInstanced.vert` |
    /// | Fragment | `Structures\Shader\Structure.frag` (미리보기와 같이 쓴다) |
    ///
    /// > 조각의 자리와 행렬은 SSBO 로 받는다. 바인딩 번호는 `StructureCullShader` 와 같다
    /// </summary>
    public sealed class StructureInstancedShader : ShaderProgramBase
    {
        public const uint VISIBLE_LOCATION = 5;     // visible 버퍼를 읽는 정점 속성 (divisor 1)

        private const string VERTEX_FILE = @"Structures\Shader\StructureInstanced.vert";     // 버텍스 셰이더 (프로젝트 폴더 기준)
        private const string FRAGMENT_FILE = @"Structures\Shader\Structure.frag";            // 프래그먼트 셰이더 (프로젝트 폴더 기준)

        private int _locMarked;             // uMarked 위치
        private int _locMarkedCount;        // uMarkedCount 위치
        private int _locMarkTint;           // uMarkTint 위치

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        /// <param name="projectPath">프로젝트 폴더 (`StrRes.PROJECT_PATH`)</param>
        public StructureInstancedShader(string projectPath)
        {
            _name = nameof(StructureInstancedShader);
            _vertFilename = Path.Combine(projectPath, VERTEX_FILE);
            _fragFilename = Path.Combine(projectPath, FRAGMENT_FILE);

            InitCompileShader();
        }

        protected override void BindAttributes()
        {
            BindAttribute(0, "aPosition");
            BindAttribute(1, "aColor");
            BindAttribute(2, "aNormal");
            BindAttribute(3, "aTangent");
            BindAttribute(4, "aMaterial");
            BindAttribute(VISIBLE_LOCATION, "aVisible");
        }

        protected override void GetAllUniformLocations()
        {
            _locMarked = GetUniformLocation("uMarked");
            _locMarkedCount = GetUniformLocation("uMarkedCount");
            _locMarkTint = GetUniformLocation("uMarkTint");
        }

        /// <summary>색을 입혀 보여 줄 조각의 첫 번호, 이어진 수, 색. 번호가 -1 이면 없다.</summary>
        public void LoadMarked(int index, int count, Vertex3f color, float amount)
        {
            LoadUniform1i(_locMarked, index);
            LoadUniform1i(_locMarkedCount, index < 0 ? 0 : count);
            LoadUniform4f(_locMarkTint, new Vertex4f(color.x, color.y, color.z, amount));
        }
    }
}