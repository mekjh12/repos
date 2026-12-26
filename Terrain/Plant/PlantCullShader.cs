using Common;
using OpenGL;

namespace Terrain.Plant
{
    /// <summary>
    /// # 포기 고르기 셰이더 (PlantCullShader)
    /// `plant_cull.comp`. 보이는 포기를 고르고 LOD 를 정한다. 작업 그룹 하나가 셀 하나이다
    /// </summary>
    public sealed class PlantCullShader : ShaderProgramBase
    {
        private const string COMPUTE_FILE = @"\Terrain\Plant\plant_cull.comp";      // 컴퓨트 셰이더 (프로젝트 폴더 기준)
        private const int HIZ_UNIT = 2;         // HiZ 의 텍스처 유닛

        private int _locCenter;                 // uCenter 위치
        private int _locVariantCount;           // uVariantCount 위치
        private int _locCapacity;               // uCapacity 위치
        private int _locLodDistance;            // uLodDistance 위치
        private int _locFade;                   // uPlantFade 위치
        private int _locThin;                   // uPlantThin 위치
        private int _locDensity;                // uPlantDensity 위치
        private int _locIsShadowed;             // uIsShadowed 위치
        private int _locCellCapacity;           // uPlantCapacity 위치
        private int _locTop;                    // uPlantTop 위치
        private int _locReach;                  // uPlantReach 위치
        private int _locCropTerm;               // uCropTerm 위치
        private int _locHiZ;                    // uHiZ 위치
        private int _locHiZLevels;              // uHiZLevels 위치

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        /// <param name="projectPath">프로젝트 폴더 (`StrRes.PROJECT_PATH`)</param>
        public PlantCullShader(string projectPath)
        {
            _name = nameof(PlantCullShader);
            ComputeFileName = projectPath + COMPUTE_FILE;

            InitCompileShader();
        }

        protected override void BindAttributes() { }

        protected override void GetAllUniformLocations()
        {
            _locCenter = GetUniformLocation("uCenter");
            _locVariantCount = GetUniformLocation("uVariantCount");
            _locCapacity = GetUniformLocation("uCapacity");
            _locLodDistance = GetUniformLocation("uLodDistance");
            _locFade = GetUniformLocation("uPlantFade");
            _locThin = GetUniformLocation("uPlantThin");
            _locDensity = GetUniformLocation("uPlantDensity");
            _locIsShadowed = GetUniformLocation("uIsShadowed");
            _locCellCapacity = GetUniformLocation("uPlantCapacity");
            _locTop = GetUniformLocation("uPlantTop");
            _locReach = GetUniformLocation("uPlantReach");
            _locCropTerm = GetUniformLocation("uCropTerm");
            _locHiZ = GetUniformLocation("uHiZ");
            _locHiZLevels = GetUniformLocation("uHiZLevels");
        }

        /// <summary>고를 층</summary>
        /// <param name="layer">풀의 층</param>
        /// <param name="center">캐릭터 (월드)</param>
        /// <param name="density">그리는 비율 (0 ~ 1)</param>
        /// <param name="term">절기 (0 ~ 24). 작물의 층만 쓴다</param>
        public void LoadLayer(PlantLayer layer, Vertex3f center, float density, float term)
        {
            if (_locVariantCount >= 0) Gl.Uniform1ui(_locVariantCount, 1, (uint)layer.VariantCount);
            if (_locCapacity >= 0) Gl.Uniform1ui(_locCapacity, 1, (uint)layer.CommandCapacity);
            if (_locCellCapacity >= 0) Gl.Uniform1ui(_locCellCapacity, 1, (uint)layer.CellCapacity);
            LoadUniform3f(_locCenter, center);
            LoadUniform2f(_locLodDistance, new Vertex2f(layer.Lod1Distance, layer.Lod2Distance));
            LoadUniform4f(_locFade, layer.Fade);
            LoadUniform1f(_locThin, layer.Thin);
            LoadUniform1f(_locDensity, density);
            LoadUniformBool(_locIsShadowed, layer.IsShadowed);
            LoadUniform1f(_locTop, layer.Top);
            LoadUniform1f(_locReach, layer.Reach);
            LoadUniform1f(_locCropTerm, layer.IsCrop ? term : -1.0f);
        }

        /// <summary>가려진 셀을 거를 HiZ. levels 가 0 이면 거르지 않는다</summary>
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
    }
}