using Common;
using OpenGL;

namespace Terrain.Plant
{
    /// <summary>
    /// # 포기를 놓는 셰이더의 바탕 (PlantPoseShader)
    /// 포기를 제자리에 놓고 눕히는 값(`inc_plant_pose.glsl`)을 올린다
    /// - `PlantDrawShader` : 화면
    /// - `PlantShadowShader` : 섀도맵
    /// </summary>
    public abstract class PlantPoseShader : ShaderProgramBase
    {
        public const uint VISIBLE_LOCATION = 3;     // 포기 번호의 정점 속성 자리

        private int _locCenter;                     // uCenter 위치
        private int _locFade;                       // uPlantFade 위치
        private int _locThin;                       // uPlantThin 위치
        private int _locDensity;                    // uPlantDensity 위치
        private int _locCellCapacity;               // uPlantCapacity 위치
        private int _locTop;                        // uPlantTop 위치
        private int _locCropTerm;                   // uCropTerm 위치
        private int _locWindFlow;                   // uWindFlow 위치
        private int _locWindStrength;               // uWindStrength 위치
        private int _locPressCount;                 // uPressCount 위치

        /// <summary>그릴 층. 고를 때와 같은 값이어야 한다</summary>
        /// <param name="layer">풀의 층</param>
        /// <param name="center">캐릭터 (월드)</param>
        /// <param name="density">그리는 비율 (0 ~ 1)</param>
        /// <param name="term">절기 (0 ~ 24). 작물의 층만 쓴다</param>
        public void LoadLayer(PlantLayer layer, Vertex3f center, float density, float term)
        {
            if (_locCellCapacity >= 0) Gl.Uniform1ui(_locCellCapacity, 1, (uint)layer.CellCapacity);
            LoadUniform3f(_locCenter, center);
            LoadUniform4f(_locFade, layer.Fade);
            LoadUniform1f(_locThin, layer.Thin);
            LoadUniform1f(_locDensity, density);
            LoadUniform1f(_locTop, layer.Top);
            LoadUniform1f(_locCropTerm, layer.IsCrop ? term : -1.0f);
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

        protected override void BindAttributes() { }

        protected override void GetAllUniformLocations()
        {
            _locCenter = GetUniformLocation("uCenter");
            _locFade = GetUniformLocation("uPlantFade");
            _locThin = GetUniformLocation("uPlantThin");
            _locDensity = GetUniformLocation("uPlantDensity");
            _locCellCapacity = GetUniformLocation("uPlantCapacity");
            _locTop = GetUniformLocation("uPlantTop");
            _locCropTerm = GetUniformLocation("uCropTerm");
            _locWindFlow = GetUniformLocation("uWindFlow");
            _locWindStrength = GetUniformLocation("uWindStrength");
            _locPressCount = GetUniformLocation("uPressCount");
        }
    }
}