using Common;
using OpenGL;
using System;
using System.IO;

namespace Structures
{
    /// <summary>
    /// # 구조물 셰이더 (StructureShader)
    /// 구조물 하나를 유니폼으로 그린다. 놓일 자리 미리보기와 모서리에 쓴다. 놓인 조각은 `StructureInstancedShader` 가 한꺼번에 그린다
    ///
    /// | 단계 | 파일 |
    /// |---|---|
    /// | Vertex | `Structures\Shader\Structure.vert` |
    /// | Fragment | `Structures\Shader\Structure.frag` |
    ///
    /// - 재질 번호가 0 이상이면 텍스처 배열의 색과 법선을 쓴다 (꼭짓점 색을 곱한다). 음수이면 꼭짓점 색만 쓴다
    /// - 텍스처 좌표를 구하는 방법은 `inc_structure.glsl` 에 있다
    ///
    /// ---
    /// > 텍스처 유닛은 셰이더에 고정되어 있다 (색 0, 법선 1)
    /// > 가까운 면에는 시차가 있다 (`Structure.frag`)
    /// </summary>
    public sealed class StructureShader : ShaderProgramBase
    {
        private const string VERTEX_FILE = @"Structures\Shader\Structure.vert";      // 버텍스 셰이더 (프로젝트 폴더 기준)
        private const string FRAGMENT_FILE = @"Structures\Shader\Structure.frag";    // 프래그먼트 셰이더 (프로젝트 폴더 기준)
        private const float TEXTURE_SIZE = 2.4f;    // 텍스처 한 변의 실제 길이 (m). inc_structure.glsl 의 STRUCTURE_TEXTURE_SIZE 와 같아야 한다
        private const int COLOR_UNIT = 0;           // 색 배열의 텍스처 유닛 (법선은 그다음 유닛). Structure.frag 의 binding 과 같아야 한다

        private int _locViewProj;           // uViewProj 위치
        private int _locModel;              // uModel 위치
        private int _locEye;                // uEye 위치
        private int _locParallax;           // uParallax 위치
        private int _locTint;               // uTint 위치
        private int _locTextureSpace;       // uTextureSpace 위치
        private int _locLayerOverride;      // uLayerOverride 위치
        private int _locDoorOpen;           // uDoorOpen 위치

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        /// <param name="projectPath">프로젝트 폴더 (`StrRes.PROJECT_PATH`)</param>
        public StructureShader(string projectPath)
        {
            _name = nameof(StructureShader);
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
            BindAttribute(StructureInstancedShader.HINGE_LOCATION, "aHinge");
        }

        protected override void GetAllUniformLocations()
        {
            _locViewProj = GetUniformLocation("uViewProj");
            _locModel = GetUniformLocation("uModel");
            _locEye = GetUniformLocation("uEye");
            _locParallax = GetUniformLocation("uParallax");
            _locTint = GetUniformLocation("uTint");
            _locTextureSpace = GetUniformLocation("uTextureSpace");
            _locLayerOverride = GetUniformLocation("uLayerOverride");
            _locDoorOpen = GetUniformLocation("uDoorOpen");
        }

        /// <summary>투영 x 뷰 x 존 원점 이동 행렬</summary>
        public void LoadViewProj(in Matrix4x4f matrix) => LoadUniformMatrix4(_locViewProj, matrix);

        /// <summary>존 원점 기준 카메라 자리. 시차에 쓴다</summary>
        public void LoadEye(Vertex3f eye) => LoadUniform3f(_locEye, eye);

        /// <summary>시차의 세기. 0 이면 끈다</summary>
        public void LoadParallax(float strength) => LoadUniform1f(_locParallax, strength);

        /// <summary>메시 좌표를 존 원점 기준 좌표로 바꾸는 행렬</summary>
        public void LoadModel(in Matrix4x4f matrix) => LoadUniformMatrix4(_locModel, matrix);

        /// <summary>섞을 색과 비율. amount 가 0 이면 원래 색 그대로이다.</summary>
        public void LoadTint(Vertex3f color, float amount)
            => LoadUniform4f(_locTint, new Vertex4f(color.x, color.y, color.z, amount));

        /// <summary>재질 배열을 셰이더가 읽는 텍스처 유닛에 붙인다.</summary>
        public void BindTextures(StructureTextureArray textures) => textures.Bind(COLOR_UNIT);

        /// <summary>메시 좌표를 미터로 바꾸는 배율과, 텍스처의 세로 기준에서 메시 원점까지의 높이. 텍스처 좌표를 구하는 데 쓴다.</summary>
        public void LoadTextureSpace(float scaleX, float scaleY, float scaleZ, float height)
        {
            // 높은 산에서도 정밀도가 떨어지지 않게 반복 한 번 안의 값으로 줄인다. (무늬는 같다)
            float offset = (float)Math.IEEERemainder(height, TEXTURE_SIZE);
            LoadUniform4f(_locTextureSpace, new Vertex4f(scaleX, scaleY, scaleZ, offset));
        }

        /// <summary>꼭짓점의 재질 번호 대신 쓸 번호. 음수이면 꼭짓점의 번호를 그대로 쓴다.</summary>
        public void LoadLayerOverride(float layer) => LoadUniform1f(_locLayerOverride, layer);

        /// <summary>문이 열린 정도 (0 = 닫힘, 1 = 활짝)</summary>
        public void LoadDoorOpen(float open) => LoadUniform1f(_locDoorOpen, open);
    }
}