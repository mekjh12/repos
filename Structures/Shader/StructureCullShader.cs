using Common;
using System.IO;

namespace Structures
{
    /// <summary>
    /// # 그릴 구조물 고르기 셰이더 (StructureCullShader)
    /// `Structures\Shader\StructureCull.comp`. 조각을 거리와 프러스텀으로 거르고 간접 명령을 채운다
    ///
    /// | SSBO | 내용 |
    /// |---|---|
    /// | 0 | 조각 (읽기) |
    /// | 1 | 그릴 조각 번호 (쓰기) |
    /// | 2 | 존마다의 행렬과 평면 (읽기) |
    /// | 3 | 모델 크기 (읽기) |
    /// | 4 | 간접 명령 (원자 연산) |
    /// </summary>
    public sealed class StructureCullShader : ShaderProgramBase
    {
        public const uint BINDING_INSTANCES = 0;    // 조각
        public const uint BINDING_VISIBLE = 1;      // 그릴 조각 번호
        public const uint BINDING_ZONES = 2;        // 존마다의 행렬과 평면
        public const uint BINDING_MODELS = 3;       // 모델 크기
        public const uint BINDING_COMMANDS = 4;     // 간접 명령

        private const string COMPUTE_FILE = @"Structures\Shader\StructureCull.comp";     // 컴퓨트 셰이더 (프로젝트 폴더 기준)
        private const int LOCAL_SIZE = 64;          // 셰이더의 local_size_x 와 같아야 한다

        private int _locInstanceCount;              // uInstanceCount 위치
        private int _locFoundationCommand;          // uFoundationCommand 위치
        private int _locRenderDistance;             // uRenderDistance 위치

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        /// <param name="projectPath">프로젝트 폴더 (`StrRes.PROJECT_PATH`)</param>
        public StructureCullShader(string projectPath)
        {
            _name = nameof(StructureCullShader);
            _compFilename = Path.Combine(projectPath, COMPUTE_FILE);

            InitCompileShader();
        }

        protected override void BindAttributes() { }

        protected override void GetAllUniformLocations()
        {
            _locInstanceCount = GetUniformLocation("uInstanceCount");
            _locFoundationCommand = GetUniformLocation("uFoundationCommand");
            _locRenderDistance = GetUniformLocation("uRenderDistance");
        }

        /// <summary>살필 자리 수</summary>
        public void LoadInstanceCount(int count) => LoadUniform1i(_locInstanceCount, count);

        /// <summary>기초 상자의 간접 명령 번호</summary>
        public void LoadFoundationCommand(int command) => LoadUniform1i(_locFoundationCommand, command);

        /// <summary>그리는 거리 (수평, m)</summary>
        public void LoadRenderDistance(float distance) => LoadUniform1f(_locRenderDistance, distance);

        /// <summary>자리 수에 맞는 작업 그룹 수</summary>
        public static uint GetGroupCount(int instanceCount) => (uint)((instanceCount + LOCAL_SIZE - 1) / LOCAL_SIZE);
    }
}