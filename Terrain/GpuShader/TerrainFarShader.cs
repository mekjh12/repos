using Common;
using OpenGL;
using System;

namespace Terrain
{
    // ── 텍스처 유닛 배치 ──────────────────────────────────────────
    //  0  : uHeightMap           높이맵
    //  1~5: gTextureHeight0~4    지형 텍스처 (높이별 5단계)
    //  6  : uNormalMap           노말맵
    //  7  : gDetailMap           디테일맵
    //  8  : gRockTexture         바위 텍스처
    //  9  : gFaultTexture        단층맵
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
        private int loc_tessMin, loc_tessMax, loc_tessDistMin, loc_tessDistMax;
        private int loc_nearRect;

        // 변환
        private int loc_model;
        private int loc_cameraPivot;

        // 지형 높이
        private int loc_terrainBaseHeight;
        private int loc_terrainMaxHeight;

        // 텍스처 샘플러
        private int loc_heightMap;
        private int loc_normalMap;
        private int loc_detailMap;
        private int loc_rockTexture;
        private int loc_tex0, loc_tex1, loc_tex2, loc_tex3, loc_tex4;

        // 높이 임계값 (텍스처 혼합 경계)
        private int loc_h0, loc_h1, loc_h2, loc_h3, loc_h4;

        // 지형 파라미터
        private int loc_colorTexcoordScaling;
        private int loc_slopeBlendEdge0;
        private int loc_slopeBlendEdge1;

        // 리전 오프셋
        private int loc_regionX, loc_regionY;
        private int loc_cameraRegionX, loc_cameraRegionY;

        // 단층 시스템
        private int _locFaultTex, _locHasFault;
        private int _locFaultScale, _locFaultDisp, _locFaultWidth, _locFaultIntensity;

        // SDF 피처맵 (수계/도로)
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
            base.BindAttribute(0, "position");
            base.BindAttribute(1, "texCoord");
        }

        protected override void GetAllUniformLocations()
        {
            // 텍스처 샘플러
            loc_heightMap = GetUniformLocation("uHeightMap");
            loc_normalMap = GetUniformLocation("uNormalMap");
            loc_detailMap = GetUniformLocation("gDetailMap");
            loc_rockTexture = GetUniformLocation("gRockTexture");
            loc_tex0 = GetUniformLocation("gTextureHeight0");
            loc_tex1 = GetUniformLocation("gTextureHeight1");
            loc_tex2 = GetUniformLocation("gTextureHeight2");
            loc_tex3 = GetUniformLocation("gTextureHeight3");
            loc_tex4 = GetUniformLocation("gTextureHeight4");

            // 높이 임계값
            loc_h0 = GetUniformLocation("gHeight0");
            loc_h1 = GetUniformLocation("gHeight1");
            loc_h2 = GetUniformLocation("gHeight2");
            loc_h3 = GetUniformLocation("gHeight3");
            loc_h4 = GetUniformLocation("gHeight4");

            // 지형 높이 범위
            loc_terrainBaseHeight = GetUniformLocation("baseHeight");
            loc_terrainMaxHeight = GetUniformLocation("maxHeight");

            // 변환
            loc_model = GetUniformLocation("model");
            loc_cameraPivot = GetUniformLocation("cameraPivot");

            // 지형 파라미터
            loc_colorTexcoordScaling = GetUniformLocation("gColorTexcoordScaling");
            loc_slopeBlendEdge0 = GetUniformLocation("gSlopeBlendEdge0");
            loc_slopeBlendEdge1 = GetUniformLocation("gSlopeBlendEdge1");

            // 리전 오프셋
            loc_regionX = GetUniformLocation("regionX");
            loc_regionY = GetUniformLocation("regionY");
            loc_cameraRegionX = GetUniformLocation("cameraRegionX");
            loc_cameraRegionY = GetUniformLocation("cameraRegionY");

            // 테셀레이션
            loc_tessMin = GetUniformLocation("uTessMin");
            loc_tessMax = GetUniformLocation("uTessMax");
            loc_tessDistMin = GetUniformLocation("uTessDistMin");
            loc_tessDistMax = GetUniformLocation("uTessDistMax");
            loc_nearRect = GetUniformLocation("uNearRect");

            // 단층 시스템
            _locFaultTex = GetUniformLocation("gFaultTexture");
            _locHasFault = GetUniformLocation("gHasFaultMap");
            _locFaultScale = GetUniformLocation("gFaultMapScale");
            _locFaultDisp = GetUniformLocation("gFaultDisplacementScale");
            _locFaultWidth = GetUniformLocation("gFaultZoneWidth");
            _locFaultIntensity = GetUniformLocation("gFaultZoneIntensity");

            // SDF 피처맵
            _locSdfMap = GetUniformLocation("uFeatureSDF");

            // 물 애니메이션
            _locTime = GetUniformLocation("gTime");
        }

        // ── Load 메서드 ───────────────────────────────────────────

        /// <summary>Unit 0: 높이맵</summary>
        public void LoadHeightMap(uint texId)
        {
            Gl.Uniform1(loc_heightMap, HEIGHT_MAP_UNIT);
            Gl.ActiveTexture(TextureUnit.Texture0 + HEIGHT_MAP_UNIT);
            Gl.BindTexture(TextureTarget.Texture2d, texId);
        }

        /// <summary>Unit 6: 노말맵</summary>
        public void LoadNormalMap(uint texId)
        {
            Gl.Uniform1(loc_normalMap, NORMAL_MAP_UNIT);
            Gl.ActiveTexture(TextureUnit.Texture0 + NORMAL_MAP_UNIT);
            Gl.BindTexture(TextureTarget.Texture2d, texId);
        }

        /// <summary>Unit 7: 디테일맵</summary>
        public void LoadDetailMap(uint texId)
        {
            Gl.Uniform1(loc_detailMap, DETAIL_MAP_UNIT);
            Gl.ActiveTexture(TextureUnit.Texture0 + DETAIL_MAP_UNIT);
            Gl.BindTexture(TextureTarget.Texture2d, texId);
        }

        /// <summary>Unit 8: 바위 텍스처</summary>
        public void LoadRockTexture(uint texId)
        {
            Gl.Uniform1(loc_rockTexture, ROCK_TEX_UNIT);
            Gl.ActiveTexture(TextureUnit.Texture0 + ROCK_TEX_UNIT);
            Gl.BindTexture(TextureTarget.Texture2d, texId);
        }

        /// <summary>Unit 1~5: 높이별 지형 텍스처 5단계</summary>
        public void LoadTerrainTextures(uint t0, uint t1, uint t2, uint t3, uint t4)
        {
            Gl.Uniform1(loc_tex0, TEX0_UNIT); Gl.ActiveTexture(TextureUnit.Texture0 + TEX0_UNIT);
            Gl.BindTexture(TextureTarget.Texture2d, t0);

            Gl.Uniform1(loc_tex1, TEX1_UNIT); Gl.ActiveTexture(TextureUnit.Texture0 + TEX1_UNIT);
            Gl.BindTexture(TextureTarget.Texture2d, t1);

            Gl.Uniform1(loc_tex2, TEX2_UNIT); Gl.ActiveTexture(TextureUnit.Texture0 + TEX2_UNIT);
            Gl.BindTexture(TextureTarget.Texture2d, t2);

            Gl.Uniform1(loc_tex3, TEX3_UNIT); Gl.ActiveTexture(TextureUnit.Texture0 + TEX3_UNIT);
            Gl.BindTexture(TextureTarget.Texture2d, t3);

            Gl.Uniform1(loc_tex4, TEX4_UNIT); Gl.ActiveTexture(TextureUnit.Texture0 + TEX4_UNIT);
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

        /// <summary>단층 파라미터</summary>
        public void LoadFaultParams(float mapScale, float displacement, float zoneWidth, float intensity)
        {
            Gl.Uniform1(_locFaultScale, mapScale);
            Gl.Uniform1(_locFaultDisp, displacement);
            Gl.Uniform1(_locFaultWidth, zoneWidth);
            Gl.Uniform1(_locFaultIntensity, intensity);
        }

        /// <summary>테셀레이션 거리 파라미터</summary>
        public void LoadTessParams(float tessMin, float tessMax, float distMin, float distMax)
        {
            LoadUniform1f(loc_tessMin, tessMin);
            LoadUniform1f(loc_tessMax, tessMax);
            LoadUniform1f(loc_tessDistMin, distMin);
            LoadUniform1f(loc_tessDistMax, distMax);
        }

        /// <summary>근거리 창 컬링 영역. min > max 를 넘기면 비활성</summary>
        public void LoadNearRect(float minX, float minY, float maxX, float maxY)
            => LoadUniform4f(loc_nearRect, new Vertex4f(minX, minY, maxX, maxY));

        /// <summary>지형 높이 범위</summary>
        public void LoadTerrainHeights(float baseHeight, float maxHeight)
        {
            Gl.Uniform1(loc_terrainBaseHeight, baseHeight);
            Gl.Uniform1(loc_terrainMaxHeight, maxHeight);
        }

        /// <summary>높이별 텍스처 혼합 임계값</summary>
        public void LoadHeightThresholds(float h0, float h1, float h2, float h3, float h4)
        {
            Gl.Uniform1(loc_h0, h0);
            Gl.Uniform1(loc_h1, h1);
            Gl.Uniform1(loc_h2, h2);
            Gl.Uniform1(loc_h3, h3);
            Gl.Uniform1(loc_h4, h4);
        }

        /// <summary>경사 혼합 경계값</summary>
        public void LoadSlopeBlend(float edge0, float edge1)
        {
            LoadUniform1f(loc_slopeBlendEdge0, edge0);
            LoadUniform1f(loc_slopeBlendEdge1, edge1);
        }

        public void LoadColorTexCoordScaling(float v) => Gl.Uniform1(loc_colorTexcoordScaling, v);

        public void LoadModel(Matrix4x4f m) => LoadUniformMatrix4(loc_model, m);

        public void LoadCameraPivot(Vertex3f pivot) => Gl.Uniform3f(loc_cameraPivot, 1, pivot);

        public void LoadRegionOffset(int regionX, int regionY)
        {
            Gl.Uniform1(loc_regionX, regionX);
            Gl.Uniform1(loc_regionY, regionY);
        }

        public void LoadCameraRegionOffset(int cameraRegionX, int cameraRegionY)
        {
            Gl.Uniform1(loc_cameraRegionX, cameraRegionX);
            Gl.Uniform1(loc_cameraRegionY, cameraRegionY);
        }

        /// <summary>물 UV 스크롤 애니메이션용 시간 (초). 매 프레임 갱신</summary>
        public void LoadTime(float time) => Gl.Uniform1(_locTime, time);
    }
}