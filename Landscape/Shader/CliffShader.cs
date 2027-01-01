using Common;
using OpenGL;
using System.IO;
using Structures;

namespace Landscape
{
    /// <summary>
    /// # 절벽 셰이더 (CliffShader)
    /// 절벽 메시를 G-버퍼나 섀도맵에 그린다. 둘은 프래그먼트 셰이더만 다르다
    ///
    /// | 단계 | 파일 |
    /// |---|---|
    /// | Vertex | `Landscape\Shader\Cliff.vert` |
    /// | Fragment (G-버퍼) | `Landscape\Shader\Cliff.frag` |
    /// | Fragment (섀도맵) | `Structures\Shader\StructureShadow.frag` |
    /// </summary>
    public sealed class CliffShader : ShaderProgramBase
    {
        private const string VERTEX_FILE = @"Landscape\Shader\Cliff.vert";                       // 버텍스 셰이더 (프로젝트 폴더 기준)
        private const string FRAGMENT_FILE = @"Landscape\Shader\Cliff.frag";                     // 프래그먼트 셰이더 (프로젝트 폴더 기준)
        private const string SHADOW_FRAGMENT_FILE = @"Structures\Shader\StructureShadow.frag";    // 섀도맵의 프래그먼트 셰이더 (프로젝트 폴더 기준)

        private int _locViewProj;               // uViewProj 위치
        private int _locZoneEye;                // uZoneEye 위치
        private int _locZoneBlend;              // uZoneBlend 위치
        private int _locEye;                    // uEye 위치
        private int _locClipDepth;              // uClipDepth 위치
        private int _locPullRate;               // uPullRate 위치
        private int _locGroundWindow;           // uGroundWindow 위치
        private int _locGroundPreviousWindow;   // uGroundPreviousWindow 위치
        private int _locGroundBlend;            // uGroundBlend 위치

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        /// <param name="projectPath">프로젝트 폴더 (`StrRes.PROJECT_PATH`)</param>
        /// <param name="isShadow">섀도맵에 쓸 것인가. 아니면 G-버퍼에 쓴다</param>
        public CliffShader(string projectPath, bool isShadow)
        {
            _name = nameof(CliffShader) + (isShadow ? "Shadow" : "");      // 저장해 둔 바이너리가 섞이지 않게 이름을 나눈다
            _vertFilename = Path.Combine(projectPath, VERTEX_FILE);
            _fragFilename = Path.Combine(projectPath, isShadow ? SHADOW_FRAGMENT_FILE : FRAGMENT_FILE);

            InitCompileShader();
        }

        protected override void BindAttributes()
        {
            BindAttribute(0, "aPosition");
            BindAttribute(1, "aNormal");
            BindAttribute(2, "aShade");
        }

        protected override void GetAllUniformLocations()
        {
            _locViewProj = GetUniformLocation("uViewProj");
            _locZoneEye = GetUniformLocation("uZoneEye");
            _locZoneBlend = GetUniformLocation("uZoneBlend");
            _locEye = GetUniformLocation("uEye");
            _locClipDepth = GetUniformLocation("uClipDepth");
            _locPullRate = GetUniformLocation("uPullRate");
            _locGroundWindow = GetUniformLocation("uGroundWindow");
            _locGroundPreviousWindow = GetUniformLocation("uGroundPreviousWindow");
            _locGroundBlend = GetUniformLocation("uGroundBlend");
        }

        /// <summary>깊이를 땅과 똑같은 식으로 구하고 조금 당겨, 붙은 곳에서 땅과 번갈아 보이지 않게 한다. 화면에 그릴 때만 부른다</summary>
        /// <param name="clipDepth">땅을 그린 클립의 `Camera.ClipDepth`</param>
        /// <param name="pullRate">깊이를 카메라 쪽으로 당기는 정도 (카메라까지의 거리 대비)</param>
        public void LoadDepth(Vertex2f clipDepth, float pullRate)
        {
            LoadUniform2f(_locClipDepth, clipDepth);
            LoadUniform1f(_locPullRate, pullRate);
        }

        /// <summary>정밀한 땅이 그려지는 창. 창의 가장자리에서 절벽이 점점이 사라진다 (`inc_structure_ground.glsl`)</summary>
        /// <param name="ground">화면에 그려지는 땅</param>
        /// <param name="eye">카메라 위치 (월드)</param>
        public void LoadGround(StructureGround ground, Vertex3f eye)
        {
            LoadUniform4f(_locGroundWindow, ground.Window);
            LoadUniform4f(_locGroundPreviousWindow, ground.PreviousWindow);
            LoadUniform4f(_locGroundBlend, new Vertex4f(ground.Lerp, ground.BlendWidth, eye.x, eye.y));
        }

        /// <summary>그릴 존의 행렬, 존 원점 기준 카메라 자리, 로딩 페이드</summary>
        public void LoadZone(in Matrix4x4f viewProj, Vertex3f eye, float blend)
        {
            LoadUniformMatrix4(_locViewProj, viewProj);
            LoadUniform2f(_locZoneEye, new Vertex2f(eye.x, eye.y));
            LoadUniform3f(_locEye, eye);
            LoadUniform1f(_locZoneBlend, blend);
        }
    }
}
