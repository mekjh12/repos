using Common;
using OpenGL;
using System;

namespace Terrain
{
    // ── 텍스처 유닛 배치 ──────────────────────────────────────────
    //  0  : uHeightMap           높이맵
    //  1~5: uTextureHeight0~4    지형 텍스처 (높이별 5단계)
    //  6  : uNormalMap           노말맵
    //  7  : uDetailMap           디테일맵
    //  8  : uRockTexture         바위 텍스처
    //  9  : uFaultTexture        단층맵
    //  10 : uFeatureSDF          SDF 피처맵 (수계/도로)
    // ─────────────────────────────────────────────────────────────
    public class TerrainFarShader : ShaderProgramBase
    {
        const string VERT = @"\Terrain\GpuShader\terrain_far.vert";
        const string FRAG = @"\Terrain\GpuShader\terrain_far.frag";
        const string TCS = @"\Terrain\GpuShader\terrain_far.tcs";
        const string TES = @"\Terrain\GpuShader\terrain_far.tes";

        // ── 텍스처 유닛 상수 ──────────────────────────────────────
        private const int HEIGHT_MAP_UNIT = 0;
        private const int TEX0_UNIT = 1;
        private const int TEX1_UNIT = 2;
        private const int TEX2_UNIT = 3;
        private const int TEX3_UNIT = 4;
        private const int TEX4_UNIT = 5;
        private const int NORMAL_MAP_UNIT = 6;
        private const int DETAIL_MAP_UNIT = 7;
        private const int ROCK_TEX_UNIT = 8;
        private const int FAULT_TEX_UNIT = 9;
        private const int SDF_MAP_UNIT = 10;

        // ── Uniform 위치 ──────────────────────────────────────────

        // 테셀레이션
        private int _locTessMin, _locTessMax, _locTessDistMin, _locTessDistMax;
        private int _locNearRect;

        // 변환
        private int _locModel;
        private int _locCameraPivot;

        // 지형 높이 범위
        private int _locTerrainBaseHeight;
        private int _locTerrainMaxHeight;

        // 텍스처 샘플러
        private int _locHeightMap;
        private int _locNormalMap;
        private int _locDetailMap;
        private int _locRockTexture;
        private int _locTex0, _locTex1, _locTex2, _locTex3, _locTex4;

        // 리전 오프셋
        private int _locRegionX, _locRegionY;

        // 단층 시스템
        private int _locFaultTex;
        private int _locHasFault;

        // SDF 피처맵
        private int _locSdfMap;

        // 물 애니메이션
        private int _locTime;

        // ─────────────────────────────────────────────────────────

        public TerrainFarShader(string projectPath) : base()
        {
            _name = this.GetType().Name;
            VertFileName = projectPath + VERT;
            FragFileName = projectPath + FRAG;
            TcsFileName = projectPath + TCS;
            TesFileName = projectPath + TES;
            InitCompileShader();
        }

        protected override void BindAttributes()
        {
            BindAttribute(0, "position");
        }

        protected override void GetAllUniformLocations()
        {
            // 텍스처 샘플러
            _locHeightMap = GetUniformLocation("uHeightMap");
            _locNormalMap = GetUniformLocation("uNormalMap");
            _locDetailMap = GetUniformLocation("uDetailMap");
            _locRockTexture = GetUniformLocation("uRockTexture");
            _locTex0 = GetUniformLocation("uTextureHeight0");
            _locTex1 = GetUniformLocation("uTextureHeight1");
            _locTex2 = GetUniformLocation("uTextureHeight2");
            _locTex3 = GetUniformLocation("uTextureHeight3");
            _locTex4 = GetUniformLocation("uTextureHeight4");

            // 지형 높이 범위
            _locTerrainBaseHeight = GetUniformLocation("baseHeight");
            _locTerrainMaxHeight = GetUniformLocation("maxHeight");

            // 변환
            _locModel = GetUniformLocation("model");
            _locCameraPivot = GetUniformLocation("cameraPivot");

            // 리전 오프셋
            _locRegionX = GetUniformLocation("regionX");
            _locRegionY = GetUniformLocation("regionY");

            // 테셀레이션
            _locTessMin = GetUniformLocation("uTessMin");
            _locTessMax = GetUniformLocation("uTessMax");
            _locTessDistMin = GetUniformLocation("uTessDistMin");
            _locTessDistMax = GetUniformLocation("uTessDistMax");
            _locNearRect = GetUniformLocation("uNearRect");

            // 단층 시스템
            _locFaultTex = GetUniformLocation("uFaultTexture");
            _locHasFault = GetUniformLocation("uHasFaultMap");

            // SDF 피처맵
            _locSdfMap = GetUniformLocation("uFeatureSDF");

            // 물 애니메이션
            _locTime = GetUniformLocation("uTime");
        }

        // ── Load 메서드 ───────────────────────────────────────────

        public void LoadHeightMap(uint texId)
        {
            Gl.Uniform1(_locHeightMap, HEIGHT_MAP_UNIT);
            Gl.ActiveTexture(TextureUnit.Texture0 + HEIGHT_MAP_UNIT);
            Gl.BindTexture(TextureTarget.Texture2d, texId);
        }

        public void LoadNormalMap(uint texId)
        {
            Gl.Uniform1(_locNormalMap, NORMAL_MAP_UNIT);
            Gl.ActiveTexture(TextureUnit.Texture0 + NORMAL_MAP_UNIT);
            Gl.BindTexture(TextureTarget.Texture2d, texId);
        }

        public void LoadDetailMap(uint texId)
        {
            Gl.Uniform1(_locDetailMap, DETAIL_MAP_UNIT);
            Gl.ActiveTexture(TextureUnit.Texture0 + DETAIL_MAP_UNIT);
            Gl.BindTexture(TextureTarget.Texture2d, texId);
        }

        public void LoadRockTexture(uint texId)
        {
            Gl.Uniform1(_locRockTexture, ROCK_TEX_UNIT);
            Gl.ActiveTexture(TextureUnit.Texture0 + ROCK_TEX_UNIT);
            Gl.BindTexture(TextureTarget.Texture2d, texId);
        }

        public void LoadTerrainTextures(uint t0, uint t1, uint t2, uint t3, uint t4)
        {
            Gl.Uniform1(_locTex0, TEX0_UNIT); Gl.ActiveTexture(TextureUnit.Texture0 + TEX0_UNIT);
            Gl.BindTexture(TextureTarget.Texture2d, t0);

            Gl.Uniform1(_locTex1, TEX1_UNIT); Gl.ActiveTexture(TextureUnit.Texture0 + TEX1_UNIT);
            Gl.BindTexture(TextureTarget.Texture2d, t1);

            Gl.Uniform1(_locTex2, TEX2_UNIT); Gl.ActiveTexture(TextureUnit.Texture0 + TEX2_UNIT);
            Gl.BindTexture(TextureTarget.Texture2d, t2);

            Gl.Uniform1(_locTex3, TEX3_UNIT); Gl.ActiveTexture(TextureUnit.Texture0 + TEX3_UNIT);
            Gl.BindTexture(TextureTarget.Texture2d, t3);

            Gl.Uniform1(_locTex4, TEX4_UNIT); Gl.ActiveTexture(TextureUnit.Texture0 + TEX4_UNIT);
            Gl.BindTexture(TextureTarget.Texture2d, t4);
        }

        /// <summary>Unit 9: 단층맵. texId == 0 이면 비활성</summary>
        public void LoadFaultTexture(uint texId)
        {
            Gl.Uniform1(_locHasFault, texId != 0 ? 1 : 0);
            if (texId == 0) return;

            Gl.ActiveTexture(TextureUnit.Texture0 + FAULT_TEX_UNIT);
            Gl.BindTexture(TextureTarget.Texture2d, texId);
            Gl.Uniform1(_locFaultTex, FAULT_TEX_UNIT);
        }

        /// <summary>Unit 10: SDF 피처맵 (수계/도로)</summary>
        public void LoadSdfMap(uint texId)
        {
            Gl.ActiveTexture(TextureUnit.Texture0 + SDF_MAP_UNIT);
            Gl.BindTexture(TextureTarget.Texture2d, texId);
            Gl.Uniform1(_locSdfMap, SDF_MAP_UNIT);
        }

        public void LoadTessParams(float tessMin, float tessMax, float distMin, float distMax)
        {
            LoadUniform1f(_locTessMin, tessMin);
            LoadUniform1f(_locTessMax, tessMax);
            LoadUniform1f(_locTessDistMin, distMin);
            LoadUniform1f(_locTessDistMax, distMax);
        }

        public void LoadNearRect(float minX, float minY, float maxX, float maxY)
            => LoadUniform4f(_locNearRect, new Vertex4f(minX, minY, maxX, maxY));

        public void LoadTerrainHeights(float baseHeight, float maxHeight)
        {
            Gl.Uniform1(_locTerrainBaseHeight, baseHeight);
            Gl.Uniform1(_locTerrainMaxHeight, maxHeight);
        }

        public void LoadModel(Matrix4x4f m) => LoadUniformMatrix4(_locModel, m);
        public void LoadCameraPivot(Vertex3f p) => Gl.Uniform3f(_locCameraPivot, 1, p);

        public void LoadRegionOffset(int regionX, int regionY)
        {
            Gl.Uniform1(_locRegionX, regionX);
            Gl.Uniform1(_locRegionY, regionY);
        }

        /// <summary>물 UV 스크롤 애니메이션용 시간 (초). 매 프레임 갱신</summary>
        public void LoadTime(float time) => Gl.Uniform1(_locTime, time);
    }
}