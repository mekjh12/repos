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
            _locHiZ = GetUniformLocation("uHiZ");
            _locHiZLevels = GetUniformLocation("uHiZLevels");
        }

        /// <summary>명령과 구간</summary>
        /// <param name="variantCount">모양의 수</param>
        /// <param name="capacity">명령 하나가 그릴 수 있는 포기 수</param>
        public void LoadCommands(uint variantCount, uint capacity)
        {
            if (_locVariantCount >= 0) Gl.Uniform1ui(_locVariantCount, 1, variantCount);
            if (_locCapacity >= 0) Gl.Uniform1ui(_locCapacity, 1, capacity);
        }

        /// <summary>거리에 따라 바뀌는 값</summary>
        /// <param name="center">캐릭터 (월드)</param>
        /// <param name="lod1">LOD 1 이 시작하는 거리 (m)</param>
        /// <param name="lod2">LOD 2 가 시작하는 거리 (m)</param>
        /// <param name="fade">가라앉기 시작과 끝, 솎기 시작과 끝 (m)</param>
        /// <param name="thin">솎기가 끝난 곳에 남는 비율</param>
        public void LoadDistance(Vertex3f center, float lod1, float lod2, Vertex4f fade, float thin)
        {
            LoadUniform3f(_locCenter, center);
            LoadUniform2f(_locLodDistance, new Vertex2f(lod1, lod2));
            LoadUniform4f(_locFade, fade);
            LoadUniform1f(_locThin, thin);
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