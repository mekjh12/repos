using Common;
using OpenGL;

namespace Shader
{
    public class FarTerrainNormalShader : ShaderProgramBase
    {
        const string VERT = @"\Shader\TerrainShader\far_terrain.vert";
        const string GEOM = @"\Shader\TerrainShader\far_terrain_normal.geom";
        const string FRAG = @"\Shader\TerrainShader\terrain_normal_line.frag";

        private int loc_heightMap;
        private int loc_heightScale;
        private int loc_model;
        private int loc_normalLength;

        public FarTerrainNormalShader(string projectPath) : base()
        {
            _name = this.GetType().Name;
            VertFileName = projectPath + VERT;
            GeomFileName = projectPath + GEOM;
            FragFileName = projectPath + FRAG;
            InitCompileShader();
        }

        protected override void BindAttributes()
        {
            base.BindAttribute(0, "position");
            base.BindAttribute(1, "texCoord");
        }

        protected override void GetAllUniformLocations()
        {
            loc_heightMap = GetUniformLocation("uHeightMap");
            loc_heightScale = GetUniformLocation("heightScale");
            loc_model = GetUniformLocation("model");
            loc_normalLength = GetUniformLocation("normalLength");
        }

        public void LoadHeightMap(uint texId)
        {
            Gl.Uniform1(loc_heightMap, 0);
            Gl.ActiveTexture(TextureUnit.Texture0);
            Gl.BindTexture(TextureTarget.Texture2d, texId);
        }

        public void LoadHeightScale(float v) => Gl.Uniform1(loc_heightScale, v);
        public void LoadModel(Matrix4x4f m) => LoadUniformMatrix4(loc_model, m);
        public void LoadNormalLength(float v) => Gl.Uniform1(loc_normalLength, v);
    }
}