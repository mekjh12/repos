using Common;
using OpenGL;

namespace Terrain
{
    public class TerrainSharedEdgeTessCompute : ShaderProgramBase
    {
        private const string COMP = @"\Terrain\GpuShader\terrain_shared_edge_tess.comp";

        private int _locGridOrigin;
        private int _locCellSize;
        private int _locTessMin, _locTessMax, _locDistMin, _locDistMax;

        public TerrainSharedEdgeTessCompute(string projectPath) : base()
        {
            _name = GetType().Name;
            ComputeFileName = projectPath + COMP;
            InitCompileShader();
        }

        protected override void BindAttributes() { }

        protected override void GetAllUniformLocations()
        {
            _locGridOrigin = GetUniformLocation("uGridOrigin");
            _locCellSize = GetUniformLocation("uCellSize");
            _locTessMin = GetUniformLocation("uTessMin");
            _locTessMax = GetUniformLocation("uTessMax");
            _locDistMin = GetUniformLocation("uDistMin");
            _locDistMax = GetUniformLocation("uDistMax");
        }

        public void LoadGrid(float originX, float originY, float cellSize)
        {
            Gl.Uniform2f(_locGridOrigin, 1, new Vertex2f(originX, originY));
            LoadUniform1f(_locCellSize, cellSize);
        }

        public void LoadTessParams(float tessMin, float tessMax, float distMin, float distMax)
        {
            LoadUniform1f(_locTessMin, tessMin);
            LoadUniform1f(_locTessMax, tessMax);
            LoadUniform1f(_locDistMin, distMin);
            LoadUniform1f(_locDistMax, distMax);
        }
    }
}