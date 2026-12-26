using Common;
using OpenGL;

namespace Terrain.Plant
{
    /// <summary>
    /// # 포기 심기 셰이더 (PlantPlaceShader)
    /// 셀 하나에 포기를 심는다. 셀마다 한 번 부른다
    /// - `plant_place.comp` : 풀. 난수로 흩어 심는다
    /// - `crop_place.comp` : 작물. 배미의 방향으로 줄 맞춰 심는다. 쓰지 않는 값은 올려도 무시된다
    /// </summary>
    public sealed class PlantPlaceShader : ShaderProgramBase
    {
        private const string PLANT_FILE = @"\Terrain\Plant\plant_place.comp";       // 풀을 심는 컴퓨트 셰이더 (프로젝트 폴더 기준)
        private const string CROP_FILE = @"\Terrain\Plant\crop_place.comp";         // 작물을 심는 컴퓨트 셰이더 (프로젝트 폴더 기준)

        private int _locCell;               // uCell 위치
        private int _locSlot;               // uSlot 위치
        private int _locLayer;              // uLayer 위치
        private int _locCandidateSide;      // uCandidateSide 위치
        private int _locCapacity;           // uPlantCapacity 위치
        private int _locHeightHandle;       // uHeightHandle 위치
        private int _locNormalHandle;       // uNormalHandle 위치
        private int _locFeatureHandle;      // uZoneFeatureHandle 위치
        private int _locEditMaskHandle;     // uEditMaskHandle 위치
        private int _locYardMaskHandle;     // uYardMaskHandle 위치
        private int _locFarmHandle;         // uFarmHandle 위치
        private int _locClearCount;         // uGrassClearCount 위치

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        /// <param name="projectPath">프로젝트 폴더 (`StrRes.PROJECT_PATH`)</param>
        /// <param name="isCrop">작물을 심는가</param>
        public PlantPlaceShader(string projectPath, bool isCrop = false)
        {
            _name = isCrop ? "CropPlaceShader" : nameof(PlantPlaceShader);       // 셰이더 바이너리의 이름이 되므로 서로 달라야 한다
            ComputeFileName = projectPath + (isCrop ? CROP_FILE : PLANT_FILE);

            InitCompileShader();
        }

        protected override void BindAttributes() { }

        protected override void GetAllUniformLocations()
        {
            _locCell = GetUniformLocation("uCell");
            _locSlot = GetUniformLocation("uSlot");
            _locLayer = GetUniformLocation("uLayer");
            _locCandidateSide = GetUniformLocation("uCandidateSide");
            _locCapacity = GetUniformLocation("uPlantCapacity");
            _locHeightHandle = GetUniformLocation("uHeightHandle");
            _locNormalHandle = GetUniformLocation("uNormalHandle");
            _locFeatureHandle = GetUniformLocation("uZoneFeatureHandle");
            _locEditMaskHandle = GetUniformLocation("uEditMaskHandle");
            _locYardMaskHandle = GetUniformLocation("uYardMaskHandle");
            _locFarmHandle = GetUniformLocation("uFarmHandle");
            _locClearCount = GetUniformLocation("uGrassClearCount");
        }

        /// <summary>심을 층</summary>
        /// <param name="layer">풀의 층</param>
        public void LoadLayer(PlantLayer layer)
        {
            LoadUniform1i(_locLayer, layer.Index);
            LoadUniform1i(_locCandidateSide, layer.CandidateSide);
            if (_locCapacity >= 0) Gl.Uniform1ui(_locCapacity, 1, (uint)layer.CellCapacity);
        }

        /// <summary>심을 셀</summary>
        /// <param name="cellX">셀 X (월드 / 16 m)</param>
        /// <param name="cellY">셀 Y</param>
        /// <param name="slot">셀의 자리 번호</param>
        public void LoadCell(int cellX, int cellY, uint slot)
        {
            LoadUniform2i(_locCell, cellX, cellY);
            if (_locSlot >= 0) Gl.Uniform1ui(_locSlot, 1, slot);
        }

        /// <summary>셀이 든 존의 그림. 없는 것은 0 이다</summary>
        public void LoadZone(ulong height, ulong normal, ulong feature, ulong editMask, ulong yardMask, ulong farm)
        {
            LoadUniformHandle(_locHeightHandle, height);
            LoadUniformHandle(_locNormalHandle, normal);
            LoadUniformHandle(_locFeatureHandle, feature);
            LoadUniformHandle(_locEditMaskHandle, editMask);
            LoadUniformHandle(_locYardMaskHandle, yardMask);
            LoadUniformHandle(_locFarmHandle, farm);
        }

        /// <summary>비울 구조물 자리의 수</summary>
        public void LoadClearCount(int count) => LoadUniform1i(_locClearCount, count);
    }
}