using Common;
using OpenGL;
using System.IO;

namespace Structures
{
    /// <summary>
    /// # 그릴 구조물 고르기 셰이더 (StructureCullShader)
    /// `Structures\Shader\StructureCull.comp`. 조각을 거리와 프러스텀, HiZ 로 거르고, LOD 를 골라 간접 명령을 채운다
    ///
    /// | SSBO | 내용 |
    /// |---|---|
    /// | 0 | 조각 (읽기) |
    /// | 1 | 그릴 조각 번호 (쓰기) |
    /// | 2 | 존마다의 행렬과 평면 (읽기) |
    /// | 3 | 모델 크기 (읽기) |
    /// | 4 | 간접 명령 (원자 연산) |
    /// | 5 | 조각마다 문이 열린 정도. 그리는 셰이더만 읽는다 |
    /// </summary>
    public sealed class StructureCullShader : ShaderProgramBase
    {
        public const uint BINDING_INSTANCES = 0;    // 조각
        public const uint BINDING_VISIBLE = 1;      // 그릴 조각 번호
        public const uint BINDING_ZONES = 2;        // 존마다의 행렬과 평면
        public const uint BINDING_MODELS = 3;       // 모델 크기
        public const uint BINDING_COMMANDS = 4;     // 간접 명령
        public const uint BINDING_DOORS = 5;        // 문이 열린 정도. 고를 때는 쓰지 않고 그릴 때 쓴다

        private const string COMPUTE_FILE = @"Structures\Shader\StructureCull.comp";     // 컴퓨트 셰이더 (프로젝트 폴더 기준)
        private const int HIZ_UNIT = 2;             // HiZ 의 텍스처 유닛. 0 과 1 은 재질 텍스처가 쓴다
        private const int LOCAL_SIZE = 64;          // 셰이더의 local_size_x 와 같아야 한다

        private int _locInstanceCount;              // uInstanceCount 위치
        private int _locFoundationCommand;          // uFoundationCommand 위치
        private int _locRenderDistance;             // uRenderDistance 위치
        private int _locLodScale;                   // uLodScale 위치
        private int _locForcedLod;                  // uForcedLod 위치
        private int _locLodBias;                    // uLodBias 위치
        private int _locHiZ;                        // uHiZ 위치
        private int _locHiZLevels;                  // uHiZLevels 위치
        private int _locGroundWindow;               // uGroundWindow 위치
        private int _locGroundPreviousWindow;       // uGroundPreviousWindow 위치
        private int _locGroundBlend;                // uGroundBlend 위치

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
            _locLodScale = GetUniformLocation("uLodScale");
            _locForcedLod = GetUniformLocation("uForcedLod");
            _locLodBias = GetUniformLocation("uLodBias");
            _locHiZ = GetUniformLocation("uHiZ");
            _locHiZLevels = GetUniformLocation("uHiZLevels");
            _locGroundWindow = GetUniformLocation("uGroundWindow");
            _locGroundPreviousWindow = GetUniformLocation("uGroundPreviousWindow");
            _locGroundBlend = GetUniformLocation("uGroundBlend");
        }

        /// <summary>살필 자리 수</summary>
        public void LoadInstanceCount(int count) => LoadUniform1i(_locInstanceCount, count);

        /// <summary>기초 상자의 간접 명령 번호</summary>
        public void LoadFoundationCommand(int command) => LoadUniform1i(_locFoundationCommand, command);

        /// <summary>그리는 거리 (수평, m)</summary>
        public void LoadRenderDistance(float distance) => LoadUniform1f(_locRenderDistance, distance);

        /// <summary>LOD 를 고르는 값</summary>
        /// <param name="scale">세부의 크기(m)에 곱하면 LOD 를 바꾸는 거리(m)가 되는 값</param>
        /// <param name="forcedLod">강제할 LOD (-1 = 거리로 고른다)</param>
        /// <param name="bias">고른 LOD 에 더하는 값. 섀도맵에 쓴다 (0 = 그대로)</param>
        public void LoadLod(float scale, int forcedLod, int bias)
        {
            LoadUniform1f(_locLodScale, scale);
            LoadUniform1i(_locForcedLod, forcedLod);
            LoadUniform1i(_locLodBias, bias);
        }

        /// <summary>가려진 조각을 거를 HiZ (`inc_hiz_test.glsl`). levels 가 0 이면 거르지 않는다</summary>
        /// <param name="texture">밉마다 가장 먼 깊이를 담은 텍스처 하나</param>
        /// <param name="levels">밉의 수</param>
        public void LoadHiZ(uint texture, int levels)
        {
            LoadUniform1i(_locHiZ, HIZ_UNIT);
            LoadUniform1i(_locHiZLevels, levels);
            if (levels == 0) return;

            Gl.ActiveTexture(TextureUnit.Texture0 + HIZ_UNIT);
            Gl.BindTexture(TextureTarget.Texture2d, texture);
            Gl.ActiveTexture(TextureUnit.Texture0);
        }

        /// <summary>화면의 땅에 맞춰 옮기는 값 (`inc_structure_ground.glsl`). ground 가 null 이면 옮기지 않는다</summary>
        /// <param name="ground">화면에 그려지는 땅</param>
        /// <param name="eye">카메라 위치 (월드)</param>
        public void LoadGround(StructureGround ground, Vertex3f eye)
        {
            const float ALL = 1.0e9f;     // 땅을 모르면 온 세상을 창 안으로 본다

            Vertex4f everywhere = new Vertex4f(-ALL, -ALL, ALL, ALL);
            LoadUniform4f(_locGroundWindow, ground != null ? ground.Window : everywhere);
            LoadUniform4f(_locGroundPreviousWindow, ground != null ? ground.PreviousWindow : everywhere);
            LoadUniform4f(_locGroundBlend, new Vertex4f(ground != null ? ground.Lerp : 1.0f, ground != null ? ground.BlendWidth : 1.0f, eye.x, eye.y));
        }

        /// <summary>자리 수에 맞는 작업 그룹 수</summary>
        public static uint GetGroupCount(int instanceCount) => (uint)((instanceCount + LOCAL_SIZE - 1) / LOCAL_SIZE);
    }
}