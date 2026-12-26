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
        public const uint HINGE_LOCATION = 6;       // 문짝의 돌쩌귀 자리와 각도 (inc_structure_door.glsl)

        private const string VERTEX_FILE = @"Structures\Shader\StructureInstanced.vert";     // 버텍스 셰이더 (프로젝트 폴더 기준)
        private const string FRAGMENT_FILE = @"Structures\Shader\Structure.frag";            // 프래그먼트 셰이더 (프로젝트 폴더 기준)

        private int _locMarked;             // uMarked 위치
        private int _locMarkedCount;        // uMarkedCount 위치
        private int _locMarkTint;           // uMarkTint 위치
        private int _locShowLod;            // uShowLod 위치
        private int _locParallax;           // uParallax 위치
        private int _locGroundWindow;       // uGroundWindow 위치
        private int _locGroundPreviousWindow;// uGroundPreviousWindow 위치
        private int _locGroundBlend;        // uGroundBlend 위치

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
            BindAttribute(HINGE_LOCATION, "aHinge");
        }

        protected override void GetAllUniformLocations()
        {
            _locMarked = GetUniformLocation("uMarked");
            _locMarkedCount = GetUniformLocation("uMarkedCount");
            _locMarkTint = GetUniformLocation("uMarkTint");
            _locShowLod = GetUniformLocation("uShowLod");
            _locParallax = GetUniformLocation("uParallax");
            _locGroundWindow = GetUniformLocation("uGroundWindow");
            _locGroundPreviousWindow = GetUniformLocation("uGroundPreviousWindow");
            _locGroundBlend = GetUniformLocation("uGroundBlend");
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

        /// <summary>LOD 마다 색을 입혀 보여 주는가 (확인용)</summary>
        public void LoadShowLod(bool isOn) => LoadUniform1i(_locShowLod, isOn ? 1 : 0);

        /// <summary>시차의 세기. 0 이면 끈다</summary>
        public void LoadParallax(float strength) => LoadUniform1f(_locParallax, strength);

        /// <summary>색을 입혀 보여 줄 조각의 첫 번호, 이어진 수, 색. 번호가 -1 이면 없다.</summary>
        public void LoadMarked(int index, int count, Vertex3f color, float amount)
        {
            LoadUniform1i(_locMarked, index);
            LoadUniform1i(_locMarkedCount, index < 0 ? 0 : count);
            LoadUniform4f(_locMarkTint, new Vertex4f(color.x, color.y, color.z, amount));
        }
    }
}