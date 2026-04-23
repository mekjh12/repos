using OpenGL;
using Common;

namespace Shader
{
    /// <summary>
    /// 지형의 법선 벡터를 라인으로 시각화하는 셰이더
    /// Geometry Shader에서 삼각형 법선을 계산하고 RGB 라인으로 표시
    /// Vertex 0: 빨강, Vertex 1: 녹색, Vertex 2: 파랑
    /// </summary>
    public class TerrainNormalLineShader : ShaderProgramBase
    {
        // 기존 지형 셰이더 파일 재사용
        const string VERTEX_FILE = @"\Shader\TerrainShader\common\terrain.vert";
        const string TCS_FILE = @"\Shader\TerrainShader\common\terrain.tcs.glsl";
        const string TES_FILE = @"\Shader\TerrainShader\common\terrain_normal_tes.glsl";

        // 법선 라인 전용 셰이더
        const string GEOM_FILE = @"\Shader\TerrainShader\common\terrain_normal_line.geom.glsl";
        const string FRAGMENT_FILE = @"\Shader\TerrainShader\common\terrain_normal_line.frag";

        private int loc_heightScale;
        private int loc_model;
        private int loc_normalLength;

        private int loc_heightMapHighRes;
        private int loc_adjacentHeightMap0, loc_adjacentHeightMap1, loc_adjacentHeightMap2, loc_adjacentHeightMap3;
        private int loc_adjacentHeightMap4, loc_adjacentHeightMap5, loc_adjacentHeightMap6, loc_adjacentHeightMap7;


        public TerrainNormalLineShader(string projectPath) : base()
        {
            _name = this.GetType().Name;
            VertFileName = projectPath + VERTEX_FILE;
            FragFileName = projectPath + FRAGMENT_FILE;
            TcsFileName = projectPath + TCS_FILE;
            TesFileName = projectPath + TES_FILE;
            GeomFileName = projectPath + GEOM_FILE;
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
            loc_heightScale = GetUniformLocation("heightScale");
            loc_model = GetUniformLocation("model");
            loc_normalLength = GetUniformLocation("normalLength");

            loc_heightMapHighRes = GetUniformLocation("heightMapHighRes");
            loc_adjacentHeightMap0 = GetUniformLocation("adjacentHeightMap0");
            loc_adjacentHeightMap1 = GetUniformLocation("adjacentHeightMap1");
            loc_adjacentHeightMap2 = GetUniformLocation("adjacentHeightMap2");
            loc_adjacentHeightMap3 = GetUniformLocation("adjacentHeightMap3");
            loc_adjacentHeightMap4 = GetUniformLocation("adjacentHeightMap4");
            loc_adjacentHeightMap5 = GetUniformLocation("adjacentHeightMap5");
            loc_adjacentHeightMap6 = GetUniformLocation("adjacentHeightMap6");
            loc_adjacentHeightMap7 = GetUniformLocation("adjacentHeightMap7");
        }

        #region Uniform 로딩 함수

        public void LoadHeightMap(uint textureId)
        {
            Gl.ActiveTexture(TextureUnit.Texture0);
            Gl.BindTexture(TextureTarget.Texture2d, textureId);
            Gl.Uniform1(loc_heightMapHighRes, 0);
        }

        public void LoadAdjacentHeightMaps(uint[] texIds)
        {
            if (texIds == null) return;

            for (int i = 0; i < 8; i++)
            {
                Gl.ActiveTexture(TextureUnit.Texture1 + i);
                Gl.BindTexture(TextureTarget.Texture2d, texIds[i]);
            }
            Gl.Uniform1(loc_adjacentHeightMap0, 1);
            Gl.Uniform1(loc_adjacentHeightMap1, 2);
            Gl.Uniform1(loc_adjacentHeightMap2, 3);
            Gl.Uniform1(loc_adjacentHeightMap3, 4);
            Gl.Uniform1(loc_adjacentHeightMap4, 5);
            Gl.Uniform1(loc_adjacentHeightMap5, 6);
            Gl.Uniform1(loc_adjacentHeightMap6, 7);
            Gl.Uniform1(loc_adjacentHeightMap7, 8);
        }

        public void LoadHeightScale(float value)
        {
            Gl.Uniform1(loc_heightScale, value);
        }

        public void LoadModelMatrix(in Matrix4x4f matrix)
        {
            LoadUniformMatrix4(loc_model, matrix);
        }

        public void LoadNormalLength(float length)
        {
            Gl.Uniform1(loc_normalLength, length);
        }
        #endregion
    }
}