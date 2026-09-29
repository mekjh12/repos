using Common;
using OpenGL;
using System;

namespace Terrain
{
    public class FarTerrainShader : ShaderProgramBase
    {
        const string VERT = @"\Terrain\Shader\far_terrain.vert";
        const string FRAG = @"\Terrain\Shader\far_terrain.frag";
        const string TCS = @"\Terrain\Shader\far_terrain.tcs";
        const string TES = @"\Terrain\Shader\far_terrain.tes";

        private int loc_tessMin, loc_tessMax, loc_tessDistMin, loc_tessDistMax;
        private int loc_nearRect;

        private int loc_heightMap;

        private int loc_terrainBaseHeight; // ← 추가
        private int loc_terrainMaxHeight;  // ← 추가 (기존 heightScale 대체)
                                           
        private int loc_model;
        private int loc_normalMap;  // ← 추가
        private int loc_cameraPivot;

        private int loc_detailMap;
        private int loc_tex0, loc_tex1, loc_tex2, loc_tex3, loc_tex4;
        private int loc_h0, loc_h1, loc_h2, loc_h3, loc_h4;
        private int loc_colorTexcoordScaling;
        private int loc_rockTexture;
        private int loc_slopeBlendEdge0;
        private int loc_slopeBlendEdge1;

        private int loc_regionX;
        private int loc_regionY;
        private int loc_cameraRegionX;
        private int loc_cameraRegionY;

        private int _locFaultTex, _locHasFault;
        private int _locFaultScale, _locFaultDisp, _locFaultWidth, _locFaultIntensity;

        public FarTerrainShader(string projectPath) : base()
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
            loc_heightMap = GetUniformLocation("uHeightMap");   // ← 이건 맞음
            loc_normalMap = GetUniformLocation("uNormalMap");  // ← 추가

            // 셰이더 변수명에 맞춰 수정
            loc_terrainBaseHeight = GetUniformLocation("baseHeight");
            loc_terrainMaxHeight = GetUniformLocation("maxHeight");
            
            loc_model = GetUniformLocation("model");        // ← 수정
            loc_cameraPivot = GetUniformLocation("cameraPivot"); // ← 추가

            loc_tex0 = GetUniformLocation("gTextureHeight0");
            loc_tex1 = GetUniformLocation("gTextureHeight1");
            loc_tex2 = GetUniformLocation("gTextureHeight2");
            loc_tex3 = GetUniformLocation("gTextureHeight3");
            loc_tex4 = GetUniformLocation("gTextureHeight4");
            loc_detailMap = GetUniformLocation("gDetailMap");

            loc_h0 = GetUniformLocation("gHeight0");
            loc_h1 = GetUniformLocation("gHeight1");
            loc_h2 = GetUniformLocation("gHeight2");
            loc_h3 = GetUniformLocation("gHeight3");
            loc_h4 = GetUniformLocation("gHeight4");

            loc_colorTexcoordScaling = GetUniformLocation("gColorTexcoordScaling");

            loc_rockTexture = GetUniformLocation("gRockTexture");
            loc_slopeBlendEdge0 = GetUniformLocation("gSlopeBlendEdge0");
            loc_slopeBlendEdge1 = GetUniformLocation("gSlopeBlendEdge1");

            loc_regionX = GetUniformLocation("regionX");
            loc_regionY = GetUniformLocation("regionY");
            loc_cameraRegionX = GetUniformLocation("cameraRegionX");
            loc_cameraRegionY = GetUniformLocation("cameraRegionY");

            loc_tessMin = GetUniformLocation("uTessMin");
            loc_tessMax = GetUniformLocation("uTessMax");
            loc_tessDistMin = GetUniformLocation("uTessDistMin");
            loc_tessDistMax = GetUniformLocation("uTessDistMax");
            loc_nearRect = GetUniformLocation("uNearRect");

            // uniform 위치 캐시 구간에 추가
            _locFaultTex = GetUniformLocation("gFaultTexture");
            _locHasFault = GetUniformLocation("gHasFaultMap");
            _locFaultScale = GetUniformLocation("gFaultMapScale");
            _locFaultDisp = GetUniformLocation("gFaultDisplacementScale");
            _locFaultWidth = GetUniformLocation("gFaultZoneWidth");
            _locFaultIntensity = GetUniformLocation("gFaultZoneIntensity");
        }

        private const int FAULT_TEX_UNIT = 9;   // 기존 유닛과 겹치지 않게

        public void LoadFaultTexture(uint texId)
        {
            Gl.Uniform1(_locHasFault, texId != 0 ? 1 : 0);
            if (texId == 0) return;

            Gl.ActiveTexture(TextureUnit.Texture0 + FAULT_TEX_UNIT);
            Gl.BindTexture(TextureTarget.Texture2d, texId);
            Gl.Uniform1(_locFaultTex, FAULT_TEX_UNIT);
        }

        public void LoadFaultParams(float mapScale, float displacement, float zoneWidth, float intensity)
        {
            Gl.Uniform1(_locFaultScale, mapScale);
            Gl.Uniform1(_locFaultDisp, displacement);
            Gl.Uniform1(_locFaultWidth, zoneWidth);
            Gl.Uniform1(_locFaultIntensity, intensity);
        }
        public void LoadTessParams(float tessMin, float tessMax, float distMin, float distMax)
        {
            LoadUniform1f(loc_tessMin, tessMin);
            LoadUniform1f(loc_tessMax, tessMax);
            LoadUniform1f(loc_tessDistMin, distMin);
            LoadUniform1f(loc_tessDistMax, distMax);
        }

        /// <summary>근거리 창 컬링 영역. min > max 를 넘기면 비활성.</summary>
        public void LoadNearRect(float minX, float minY, float maxX, float maxY)
            => LoadUniform4f(loc_nearRect, new Vertex4f(minX, minY, maxX, maxY));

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

        public void LoadCameraPivot(Vertex3f pivot)
        {
            Gl.Uniform3f(loc_cameraPivot, 1, pivot);
        }

        // 높이 관련 로드 메서드 분리
        public void LoadTerrainHeights(float baseHeight, float maxHeight)
        {
            Gl.Uniform1(loc_terrainBaseHeight, baseHeight);
            Gl.Uniform1(loc_terrainMaxHeight, maxHeight);
        }

        public void LoadDetailMap(uint texId)
        {
            Gl.Uniform1(loc_detailMap, 7);
            Gl.ActiveTexture(TextureUnit.Texture7);
            Gl.BindTexture(TextureTarget.Texture2d, texId);
        }

        // Unit 0: 원거리 높이맵
        public void LoadHeightMap(uint texId)
        {
            Gl.Uniform1(loc_heightMap, 0);
            Gl.ActiveTexture(TextureUnit.Texture0);
            Gl.BindTexture(TextureTarget.Texture2d, texId);
        }

        // Unit 6: 원거리 노말맵 추가
        public void LoadNormalMap(uint texId)
        {
            Gl.Uniform1(loc_normalMap, 6);
            Gl.ActiveTexture(TextureUnit.Texture6);
            Gl.BindTexture(TextureTarget.Texture2d, texId);
        }

        // Unit 8: 바위 텍스처
        public void LoadRockTexture(uint texId)
        {
            Gl.Uniform1(loc_rockTexture, 8);
            Gl.ActiveTexture(TextureUnit.Texture8);
            Gl.BindTexture(TextureTarget.Texture2d, texId);
        }

        public void LoadSlopeBlend(float edge0, float edge1)
        {
            LoadUniform1f(loc_slopeBlendEdge0, edge0);
            LoadUniform1f(loc_slopeBlendEdge1, edge1);
        }

        public void LoadModel(Matrix4x4f m) => LoadUniformMatrix4(loc_model, m);

        // Unit 1~5: 지형 텍스처 (기존과 동일)
        public void LoadTerrainTextures(uint t0, uint t1, uint t2, uint t3, uint t4)
        {
            Gl.Uniform1(loc_tex0, 1); Gl.ActiveTexture(TextureUnit.Texture1);
            Gl.BindTexture(TextureTarget.Texture2d, t0);

            Gl.Uniform1(loc_tex1, 2); Gl.ActiveTexture(TextureUnit.Texture2);
            Gl.BindTexture(TextureTarget.Texture2d, t1);

            Gl.Uniform1(loc_tex2, 3); Gl.ActiveTexture(TextureUnit.Texture3);
            Gl.BindTexture(TextureTarget.Texture2d, t2);

            Gl.Uniform1(loc_tex3, 4); Gl.ActiveTexture(TextureUnit.Texture4);
            Gl.BindTexture(TextureTarget.Texture2d, t3);

            Gl.Uniform1(loc_tex4, 5); Gl.ActiveTexture(TextureUnit.Texture5);
            Gl.BindTexture(TextureTarget.Texture2d, t4);
        }

        public void LoadHeightThresholds(float h0, float h1, float h2, float h3, float h4)
        {
            Gl.Uniform1(loc_h0, h0);
            Gl.Uniform1(loc_h1, h1);
            Gl.Uniform1(loc_h2, h2);
            Gl.Uniform1(loc_h3, h3);
            Gl.Uniform1(loc_h4, h4);
        }

        public void LoadColorTexCoordScaling(float v) => Gl.Uniform1(loc_colorTexcoordScaling, v);
    }
}
