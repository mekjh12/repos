using Common;
using OpenGL;
using System.IO;

namespace Structures
{
    /// <summary>
    /// # 구조물 깊이 셰이더 (StructureDepthShader)
    /// `StructureCullShader` 가 고른 조각의 깊이만 그린다. HiZ 버퍼와 섀도맵에 쓴다. 둘은 프래그먼트 셰이더만 다르다
    ///
    /// | 단계 | 파일 |
    /// |---|---|
    /// | Vertex | `Structures\Shader\StructureDepth.vert` |
    /// | Fragment (HiZ) | `Structures\Shader\StructureDepth.frag` |
    /// | Fragment (섀도맵) | `Structures\Shader\StructureShadow.frag` |
    ///
    /// > 조각의 자리와 행렬은 SSBO 로 받는다. 바인딩 번호는 `StructureCullShader` 와 같다
    /// ! HiZ 의 깊이는 투영 깊이가 아니라 눈에서 잰 거리(m) / 100,000 이다. HiZ 의 지형과 같다. 섀도맵에는 투영 깊이를 그대로 쓴다
    /// </summary>
    public sealed class StructureDepthShader : ShaderProgramBase
    {
        private const string VERTEX_FILE = @"Structures\Shader\StructureDepth.vert";      // 버텍스 셰이더 (프로젝트 폴더 기준)
        private const string FRAGMENT_FILE = @"Structures\Shader\StructureDepth.frag";    // HiZ 의 프래그먼트 셰이더 (프로젝트 폴더 기준)
        private const string SHADOW_FRAGMENT_FILE = @"Structures\Shader\StructureShadow.frag";    // 섀도맵의 프래그먼트 셰이더 (프로젝트 폴더 기준)

        private int _locGroundWindow;           // uGroundWindow 위치
        private int _locGroundPreviousWindow;   // uGroundPreviousWindow 위치
        private int _locGroundBlend;            // uGroundBlend 위치

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        /// <param name="projectPath">프로젝트 폴더 (`StrRes.PROJECT_PATH`)</param>
        /// <param name="isShadow">섀도맵에 쓸 것인가. 아니면 HiZ 에 쓴다</param>
        public StructureDepthShader(string projectPath, bool isShadow)
        {
            _name = nameof(StructureDepthShader) + (isShadow ? "Shadow" : "");     // 저장해 둔 바이너리가 섞이지 않게 이름을 나눈다
            _vertFilename = Path.Combine(projectPath, VERTEX_FILE);
            _fragFilename = Path.Combine(projectPath, isShadow ? SHADOW_FRAGMENT_FILE : FRAGMENT_FILE);

            InitCompileShader();
        }

        protected override void BindAttributes()
        {
            BindAttribute(0, "aPosition");
            BindAttribute(StructureInstancedShader.VISIBLE_LOCATION, "aVisible");
            BindAttribute(StructureInstancedShader.HINGE_LOCATION, "aHinge");
        }

        protected override void GetAllUniformLocations()
        {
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
    }
}