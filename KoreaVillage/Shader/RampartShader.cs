using Common;
using OpenGL;
using Structures;
using System;
using System.IO;

namespace KoreaVillage
{
    /// <summary>성벽을 그리는 곳</summary>
    public enum RampartPass
    {
        Color,          // G-버퍼
        Depth,          // HiZ
        Shadow,         // 섀도맵
    }

    /// <summary>
    /// # 성벽 셰이더 (RampartShader)
    /// 성벽의 메시를 그린다. 그리는 곳마다 프래그먼트 셰이더만 다르고, 모두 구조물의 것을 쓴다
    ///
    /// | 단계 | 파일 |
    /// |---|---|
    /// | Vertex | `KoreaVillage\Shader\Rampart.vert` |
    /// | Fragment (G-버퍼) | `Structures\Shader\Structure.frag` |
    /// | Fragment (HiZ) | `Structures\Shader\StructureDepth.frag` |
    /// | Fragment (섀도맵) | `Structures\Shader\StructureShadow.frag` |
    /// </summary>
    public sealed class RampartShader : ShaderProgramBase
    {
        private const string VERTEX_FILE = @"KoreaVillage\Shader\Rampart.vert";                 // 버텍스 셰이더 (프로젝트 폴더 기준)
        private const string COLOR_FRAGMENT_FILE = @"Structures\Shader\Structure.frag";         // G-버퍼의 프래그먼트 셰이더 (프로젝트 폴더 기준)
        private const string DEPTH_FRAGMENT_FILE = @"Structures\Shader\StructureDepth.frag";    // HiZ 의 프래그먼트 셰이더 (프로젝트 폴더 기준)
        private const string SHADOW_FRAGMENT_FILE = @"Structures\Shader\StructureShadow.frag";  // 섀도맵의 프래그먼트 셰이더 (프로젝트 폴더 기준)

        private int _locViewProj;               // uViewProj 위치
        private int _locEye;                    // uEye 위치
        private int _locZoneBlend;              // uZoneBlend 위치
        private int _locParallax;               // uParallax 위치
        private int _locGroundWindow;           // uGroundWindow 위치
        private int _locGroundPreviousWindow;   // uGroundPreviousWindow 위치
        private int _locGroundBlend;            // uGroundBlend 위치

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        /// <param name="projectPath">프로젝트 폴더 (`StrRes.PROJECT_PATH`)</param>
        /// <param name="pass">그리는 곳</param>
        public RampartShader(string projectPath, RampartPass pass)
        {
            _name = nameof(RampartShader) + pass;      // 저장해 둔 바이너리가 섞이지 않게 이름을 나눈다
            _vertFilename = Path.Combine(projectPath, VERTEX_FILE);
            _fragFilename = Path.Combine(projectPath, pass == RampartPass.Color ? COLOR_FRAGMENT_FILE : pass == RampartPass.Depth ? DEPTH_FRAGMENT_FILE : SHADOW_FRAGMENT_FILE);

            InitCompileShader();
        }

        protected override void BindAttributes()
        {
            BindAttribute(0, "aPosition");
            BindAttribute(1, "aLiftCoord");
            BindAttribute(2, "aColor");
            BindAttribute(3, "aNormal");
            BindAttribute(4, "aTangent");
        }

        protected override void GetAllUniformLocations()
        {
            _locViewProj = GetUniformLocation("uViewProj");
            _locEye = GetUniformLocation("uEye");
            _locZoneBlend = GetUniformLocation("uZoneBlend");
            _locParallax = GetUniformLocation("uParallax");
            _locGroundWindow = GetUniformLocation("uGroundWindow");
            _locGroundPreviousWindow = GetUniformLocation("uGroundPreviousWindow");
            _locGroundBlend = GetUniformLocation("uGroundBlend");
        }

        /// <summary>화면의 땅에 맞춰 옮기는 값 (`inc_structure_ground.glsl`)</summary>
        /// <param name="ground">화면에 그려지는 땅</param>
        /// <param name="eye">카메라 위치 (월드)</param>
        public void LoadGround(StructureGround ground, Vertex3f eye)
        {
            LoadUniform4f(_locGroundWindow, ground.Window);
            LoadUniform4f(_locGroundPreviousWindow, ground.PreviousWindow);
            LoadUniform4f(_locGroundBlend, new Vertex4f(ground.Lerp, ground.BlendWidth, eye.x, eye.y));
        }

        /// <summary>돌 사이의 줄눈이 파여 보이는 정도. 구조물과 같은 값을 준다</summary>
        public void LoadParallax(float parallax) => LoadUniform1f(_locParallax, parallax);

        /// <summary>그릴 토막의 행렬, 토막의 원점 기준 카메라 자리, 존의 로딩 페이드</summary>
        public void LoadChunk(in Matrix4x4f viewProj, Vertex3f eye, float blend)
        {
            LoadUniformMatrix4(_locViewProj, viewProj);
            LoadUniform3f(_locEye, eye);
            LoadUniform1f(_locZoneBlend, blend);
        }
    }
}
