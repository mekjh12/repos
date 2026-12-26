using Common;
using OpenGL;

namespace Terrain.Plant
{
    /// <summary>
    /// # 포기 그리기 셰이더 (PlantDrawShader)
    /// `plant.vert`, `plant.frag`. 고른 포기를 G-버퍼에 그린다
    /// </summary>
    public sealed class PlantDrawShader : ShaderProgramBase
    {
        public const uint VISIBLE_LOCATION = 3;     // 포기 번호의 정점 속성 자리

        private const string VERTEX_FILE = @"\Terrain\Plant\plant.vert";        // 정점 셰이더 (프로젝트 폴더 기준)
        private const string FRAGMENT_FILE = @"\Terrain\Plant\plant.frag";      // 픽셀 셰이더 (프로젝트 폴더 기준)

        private int _locCenter;                     // uCenter 위치
        private int _locFade;                       // uPlantFade 위치
        private int _locThin;                       // uPlantThin 위치
        private int _locCellCapacity;               // uPlantCapacity 위치
        private int _locTop;                        // uPlantTop 위치
        private int _locWindFlow;                   // uWindFlow 위치
        private int _locWindStrength;               // uWindStrength 위치
        private int _locPressCount;                 // uPressCount 위치

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        /// <param name="projectPath">프로젝트 폴더 (`StrRes.PROJECT_PATH`)</param>
        public PlantDrawShader(string projectPath)
        {
            _name = nameof(PlantDrawShader);
            VertFileName = projectPath + VERTEX_FILE;
            FragFileName = projectPath + FRAGMENT_FILE;

            InitCompileShader();
        }

        protected override void BindAttributes() { }

        protected override void GetAllUniformLocations()
        {
            _locCenter = GetUniformLocation("uCenter");
            _locFade = GetUniformLocation("uPlantFade");
            _locThin = GetUniformLocation("uPlantThin");
            _locCellCapacity = GetUniformLocation("uPlantCapacity");
            _locTop = GetUniformLocation("uPlantTop");
            _locWindFlow = GetUniformLocation("uWindFlow");
            _locWindStrength = GetUniformLocation("uWindStrength");
            _locPressCount = GetUniformLocation("uPressCount");
        }

        /// <summary>그릴 층. 고를 때와 같은 값이어야 한다</summary>
        /// <param name="layer">풀의 층</param>
        /// <param name="center">캐릭터 (월드)</param>
        public void LoadLayer(PlantLayer layer, Vertex3f center)
        {
            if (_locCellCapacity >= 0) Gl.Uniform1ui(_locCellCapacity, 1, (uint)layer.CellCapacity);
            LoadUniform3f(_locCenter, center);
            LoadUniform4f(_locFade, layer.Fade);
            LoadUniform1f(_locThin, layer.Thin);
            LoadUniform1f(_locTop, layer.Top);
        }

        /// <summary>바람과 밟힌 자리</summary>
        /// <param name="flow">바람 (`Wind.Flow`)</param>
        /// <param name="strength">바람에 눕는 세기</param>
        /// <param name="pressCount">눌린 자리의 수</param>
        public void LoadMotion(Vertex4f flow, float strength, int pressCount)
        {
            LoadUniform4f(_locWindFlow, flow);
            LoadUniform1f(_locWindStrength, strength);
            LoadUniform1i(_locPressCount, pressCount);
        }
    }
}