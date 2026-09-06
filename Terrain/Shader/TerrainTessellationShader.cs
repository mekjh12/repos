using Common;
using OpenGL;

namespace Terrain
{
    /// <summary>
    /// 지형 렌더링을 위한 테셀레이션 셰이더입니다. (Zero-allocation)
    /// 높이맵 기반의 지형을 동적 LOD로 처리하며, 단층(Fault) 시뮬레이션을 지원합니다.
    /// 
    /// 텍스처 유닛 할당:
    /// - Unit  0: 고해상도 높이맵 (heightTextureMap)
    /// - Unit  1: 노말맵 (normalMap)
    /// - Unit  2: 피처맵 (featureMap)
    /// - Unit  3~10: 인접 청크 높이맵 8개 (adjacentHeightMap0~7: R, RU, U, LU, L, LD, D, RD)
    /// - Unit 11: 지형 텍스처 0 (gTextureHeight0)
    /// - Unit 12: 지형 텍스처 1 (gTextureHeight1)
    /// - Unit 13: 지형 텍스처 2 (gTextureHeight2)
    /// - Unit 14: 지형 텍스처 3 (gTextureHeight3)
    /// - Unit 15: 지형 텍스처 4 (gTextureHeight4)
    /// - Unit 16: 디테일맵 (detailMap)
    /// - Unit 17: 암석 텍스처 (rockTexture)
    /// - Unit 18: 단층맵 (faultMap)
    /// - Unit 19: 강 맵 (riverMap)
    /// - Unit 20: 이끼 암석 텍스처 (mossRockTexture)
    /// - Unit 21: 도로 텍스처 (roadTexture)
    /// </summary>
    public class TerrainTessellationShader : ShaderProgramBase, IRenderShader
    {
        const string VERTEX_FILE = @"\Terrain\Shader\terrain.vert";
        const string TCS_FILE = @"\Terrain\Shader\terrain.tcs";
        const string TES_FILE = @"\Terrain\Shader\terrain.tes";
        const string FRAGMENT_FILE = @"\Terrain\Shader\near_terrain.frag";

        // ─── 텍스처 유닛 상수 ───────────────────────────────────────────────
        private const int UNIT_HEIGHT_MAP = 0;
        private const int UNIT_NORMAL_MAP = 1;
        private const int UNIT_FEATURE_MAP = 2;   // ★ 신규
        private const int UNIT_ADJACENT_START = 3;   // 3~10 (8개)
        private const int UNIT_TEXTURE_HEIGHT_0 = 11;
        private const int UNIT_TEXTURE_HEIGHT_1 = 12;
        private const int UNIT_TEXTURE_HEIGHT_2 = 13;
        private const int UNIT_TEXTURE_HEIGHT_3 = 14;
        private const int UNIT_TEXTURE_HEIGHT_4 = 15;
        private const int UNIT_DETAIL_MAP = 16;
        private const int UNIT_ROCK_TEXTURE = 17;
        private const int UNIT_FAULT_MAP = 18;
        private const int UNIT_RIVER_MAP = 19;
        private const int UNIT_MOSS_ROCK = 20;
        private const int UNIT_ROAD_TEXTURE = 21;

        // ────────────────────────────────────────────────────────────────────

        private int loc_time;

        private int loc_baseHeight;
        private int loc_maxHeight;

        private int loc_normalMatrix;
        private int loc_model;
        private int loc_normalMap;
        private int loc_gIsDetailMap;

        // 지형 높이맵 텍스처
        private int loc_useHighRes;
        private int loc_heightTextureMap;
        private int loc_blendFactor;
        private int[] loc_adjacentHeightMaps = new int[8];

        // 피처맵
        private int loc_featureMap;

        // --- 지형 텍스처 유니폼 로케이션 ---
        private int loc_textureHeight0;
        private int loc_textureHeight1;
        private int loc_textureHeight2;
        private int loc_textureHeight3;
        private int loc_textureHeight4;

        private int loc_detailMap;
        private int loc_isDetailMap;
        private int loc_rockTexture;
        private int loc_rockMap;
        private int loc_riverRoadMap;
        private int loc_mossRockTexture;
        private int loc_roadTexture;

        // --- 높이 임계값 유니폼 로케이션 ---
        private int loc_height0;
        private int loc_height1;
        private int loc_height2;
        private int loc_height3;
        private int loc_height4;
        private int loc_colorTexcoordScaling;

        // --- 단층(Fault) 관련 유니폼 로케이션 ---
        private int loc_faultMap;
        private int loc_faultMapScale;
        private int loc_faultDisplacementScale;
        private int loc_faultZoneWidth;
        private int loc_faultZoneIntensity;

        private int loc_onFunc;

        private int _locSlopeBlendEdge0;
        private int _locSlopeBlendEdge1;

        // --- 클리핑 평면 유니폼 로케이션 ---
        private int loc_clipPlane;


        public TerrainTessellationShader(string projectPath) : base()
        {
            _name = this.GetType().Name;
            VertFileName = projectPath + VERTEX_FILE;
            FragFileName = projectPath + FRAGMENT_FILE;
            TcsFileName = projectPath + TCS_FILE;
            TesFileName = projectPath + TES_FILE;

            InitCompileShader();
        }

        protected override void BindAttributes()
        {
            base.BindAttribute(0, "position");
            base.BindAttribute(1, "texCoord");
            base.BindAttribute(2, "color");
        }

        protected override void GetAllUniformLocations()
        {
            loc_time = GetUniformLocation("gTime");

            loc_baseHeight = GetUniformLocation("baseHeight");
            loc_maxHeight = GetUniformLocation("maxHeight");

            loc_normalMatrix = GetUniformLocation("normalMatrix");
            loc_model = GetUniformLocation("model");

            loc_heightTextureMap = GetUniformLocation("heightTextureMap");
            loc_useHighRes = GetUniformLocation("useHighRes");
            loc_blendFactor = GetUniformLocation("blendFactor");

            for (int i = 0; i < 8; i++)
                loc_adjacentHeightMaps[i] = GetUniformLocation($"adjacentHeightMap{i}");

            loc_featureMap = GetUniformLocation("gFeatureMap");   // ★ 신규

            loc_normalMap = GetUniformLocation("gNormalMap");

            loc_textureHeight0 = GetUniformLocation("gTextureHeight0");
            loc_textureHeight1 = GetUniformLocation("gTextureHeight1");
            loc_textureHeight2 = GetUniformLocation("gTextureHeight2");
            loc_textureHeight3 = GetUniformLocation("gTextureHeight3");
            loc_textureHeight4 = GetUniformLocation("gTextureHeight4");
            loc_detailMap = GetUniformLocation("gDetailMap");
            loc_isDetailMap = GetUniformLocation("gIsDetailMap");
            loc_rockTexture = GetUniformLocation("gRockTexture");
            loc_riverRoadMap = GetUniformLocation("gRiverMap");
            loc_roadTexture = GetUniformLocation("gRoadTexture");

            loc_height0 = GetUniformLocation("gHeight0");
            loc_height1 = GetUniformLocation("gHeight1");
            loc_height2 = GetUniformLocation("gHeight2");
            loc_height3 = GetUniformLocation("gHeight3");
            loc_height4 = GetUniformLocation("gHeight4");

            loc_gIsDetailMap = GetUniformLocation("gIsDetailMap");
            loc_colorTexcoordScaling = GetUniformLocation("gColorTexcoordScaling");

            loc_faultMap = GetUniformLocation("gFaultMap");
            loc_faultMapScale = GetUniformLocation("gFaultMapScale");
            loc_faultDisplacementScale = GetUniformLocation("gFaultDisplacementScale");
            loc_faultZoneWidth = GetUniformLocation("gFaultZoneWidth");
            loc_faultZoneIntensity = GetUniformLocation("gFaultZoneIntensity");

            loc_onFunc = GetUniformLocation("onFunc");

            loc_mossRockTexture = GetUniformLocation("gMossRockTexture");

            _locSlopeBlendEdge0 = GetUniformLocation("gSlopeBlendEdge0");
            _locSlopeBlendEdge1 = GetUniformLocation("gSlopeBlendEdge1");

            loc_clipPlane = GetUniformLocation("uClipPlane");

        }

        // ─── Load 메서드 ─────────────────────────────────────────────────────
        public void LoadClipPlane(Vertex4f plane)
        {
            Gl.Uniform4(loc_clipPlane, plane.x, plane.y, plane.z, plane.w);
        }

        public void LoadSlopeBlend(float edge0, float edge1)
        {
            LoadUniform1f(_locSlopeBlendEdge0, edge0);
            LoadUniform1f(_locSlopeBlendEdge1, edge1);
        }

        public void LoadUseHighRes(bool isHighRes)
        {
            Gl.Uniform1(loc_useHighRes, isHighRes ? 1 : 0);
        }

        public void LoadTime(float time)
        {
            Gl.Uniform1(loc_time, time);
        }

        public void LoadTileAABBInfo(float baseHeight, float maxHeight)
        {
            Gl.Uniform1(loc_baseHeight, baseHeight);
            Gl.Uniform1(loc_maxHeight, maxHeight);
        }

        public void LoadModelMatrix(Matrix4x4f model) { LoadUniformMatrix4(loc_model, model); }
        public void LoadNormalMatrix(in Matrix3x3f matrix) { LoadUniformMatrix3(loc_normalMatrix, matrix); }

        public void LoadBlendFactor(float blendFactor)
        {
            Gl.Uniform1(loc_blendFactor, blendFactor);
        }

        public void LoadEnableFunc(bool enable)
        {
            Gl.Uniform1(loc_onFunc, enable ? 1 : 0);
        }

        public void LoadIsDetailMap(bool value) { Gl.Uniform1(loc_isDetailMap, value ? 1 : 0); }

        public void LoadColorTexCoordScaling(float scaling) { Gl.Uniform1(loc_colorTexcoordScaling, scaling); }

        public void LoadHeightThresholds(float h0, float h1, float h2, float h3, float h4)
        {
            Gl.Uniform1(loc_height0, h0);
            Gl.Uniform1(loc_height1, h1);
            Gl.Uniform1(loc_height2, h2);
            Gl.Uniform1(loc_height3, h3);
            Gl.Uniform1(loc_height4, h4);
        }

        public void LoadFaultParameters(float scale, float displacement, float width, float intensity)
        {
            Gl.Uniform1(loc_faultMapScale, scale);
            Gl.Uniform1(loc_faultDisplacementScale, displacement);
            Gl.Uniform1(loc_faultZoneWidth, width);
            Gl.Uniform1(loc_faultZoneIntensity, intensity);
        }

        // ─── 텍스처 바인딩 ───────────────────────────────────────────────────

        // Unit 0: 고해상도 높이맵
        public void LoadHeightMapTexture(uint heightTexture)
        {
            Gl.Uniform1(loc_heightTextureMap, UNIT_HEIGHT_MAP);
            Gl.ActiveTexture(TextureUnit.Texture0 + UNIT_HEIGHT_MAP);
            Gl.BindTexture(TextureTarget.Texture2d, heightTexture);
        }

        // Unit 1: 노말맵
        public void LoadNormalMap(uint normalMapTexture)
        {
            Gl.Uniform1(loc_normalMap, UNIT_NORMAL_MAP);
            Gl.ActiveTexture(TextureUnit.Texture0 + UNIT_NORMAL_MAP);
            Gl.BindTexture(TextureTarget.Texture2d, normalMapTexture);
        }

        // Unit 2: 피처맵 ★ 신규
        public void LoadFeatureMap(uint featureTexture)
        {
            Gl.Uniform1(loc_featureMap, UNIT_FEATURE_MAP);
            Gl.ActiveTexture(TextureUnit.Texture0 + UNIT_FEATURE_MAP);
            Gl.BindTexture(TextureTarget.Texture2d, featureTexture);
        }

        /// <summary>
        /// Unit 3~10: 인접 청크의 높이맵 텍스처들을 로드합니다.
        /// 순서: R, RU, U, LU, L, LD, D, RD (시계방향)
        /// </summary>
        public void LoadAdjacentHeightMaps(uint[] adjacentHeightMaps)
        {
            if (adjacentHeightMaps == null || adjacentHeightMaps.Length != 8) return;

            for (int i = 0; i < 8; i++)
            {
                int unit = UNIT_ADJACENT_START + i;
                Gl.ActiveTexture((TextureUnit)(TextureUnit.Texture0 + unit));
                Gl.BindTexture(TextureTarget.Texture2d, adjacentHeightMaps[i]);
                Gl.Uniform1(loc_adjacentHeightMaps[i], unit);
            }
        }

        // Unit 11~15: 지형 텍스처 0~4
        public void LoadTerrainTextures(uint tex0, uint tex1, uint tex2, uint tex3, uint tex4)
        {
            Gl.Uniform1(loc_textureHeight0, UNIT_TEXTURE_HEIGHT_0);
            Gl.ActiveTexture(TextureUnit.Texture0 + UNIT_TEXTURE_HEIGHT_0);
            Gl.BindTexture(TextureTarget.Texture2d, tex0);

            Gl.Uniform1(loc_textureHeight1, UNIT_TEXTURE_HEIGHT_1);
            Gl.ActiveTexture(TextureUnit.Texture0 + UNIT_TEXTURE_HEIGHT_1);
            Gl.BindTexture(TextureTarget.Texture2d, tex1);

            Gl.Uniform1(loc_textureHeight2, UNIT_TEXTURE_HEIGHT_2);
            Gl.ActiveTexture(TextureUnit.Texture0 + UNIT_TEXTURE_HEIGHT_2);
            Gl.BindTexture(TextureTarget.Texture2d, tex2);

            Gl.Uniform1(loc_textureHeight3, UNIT_TEXTURE_HEIGHT_3);
            Gl.ActiveTexture(TextureUnit.Texture0 + UNIT_TEXTURE_HEIGHT_3);
            Gl.BindTexture(TextureTarget.Texture2d, tex3);

            Gl.Uniform1(loc_textureHeight4, UNIT_TEXTURE_HEIGHT_4);
            Gl.ActiveTexture(TextureUnit.Texture0 + UNIT_TEXTURE_HEIGHT_4);
            Gl.BindTexture(TextureTarget.Texture2d, tex4);
        }

        // Unit 16: 디테일맵
        public void LoadDetailMap(uint texture)
        {
            Gl.Uniform1(loc_detailMap, UNIT_DETAIL_MAP);
            Gl.ActiveTexture(TextureUnit.Texture0 + UNIT_DETAIL_MAP);
            Gl.BindTexture(TextureTarget.Texture2d, texture);
        }

        // Unit 17: 암석 텍스처
        public void LoadRockTexture(uint texture)
        {
            Gl.Uniform1(loc_rockTexture, UNIT_ROCK_TEXTURE);
            Gl.ActiveTexture(TextureUnit.Texture0 + UNIT_ROCK_TEXTURE);
            Gl.BindTexture(TextureTarget.Texture2d, texture);
        }

        // Unit 18: 단층맵
        public void LoadFaultMap(uint texture)
        {
            Gl.Uniform1(loc_faultMap, UNIT_FAULT_MAP);
            Gl.ActiveTexture(TextureUnit.Texture0 + UNIT_FAULT_MAP);
            Gl.BindTexture(TextureTarget.Texture2d, texture);
        }

        // Unit 19: 강 맵
        public void LoadRiverRoadMap(uint texture)
        {
            Gl.Uniform1(loc_riverRoadMap, UNIT_RIVER_MAP);
            Gl.ActiveTexture(TextureUnit.Texture0 + UNIT_RIVER_MAP);
            Gl.BindTexture(TextureTarget.Texture2d, texture);
        }

        // Unit 20: 이끼 암석 텍스처
        public void LoadMossRockTexture(uint texture)
        {
            Gl.Uniform1(loc_mossRockTexture, UNIT_MOSS_ROCK);
            Gl.ActiveTexture(TextureUnit.Texture0 + UNIT_MOSS_ROCK);
            Gl.BindTexture(TextureTarget.Texture2d, texture);
        }

        // Unit 21: 도로 텍스처
        public void LoadRoadTexture(uint texture)
        {
            Gl.Uniform1(loc_roadTexture, UNIT_ROAD_TEXTURE);
            Gl.ActiveTexture(TextureUnit.Texture0 + UNIT_ROAD_TEXTURE);
            Gl.BindTexture(TextureTarget.Texture2d, texture);
        }
    }
}