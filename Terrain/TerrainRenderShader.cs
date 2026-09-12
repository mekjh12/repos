using Common;
using OpenGL;

namespace Terrain
{
    // ══════════════════════════════════════════════════════════════════
    // Render Shader 클래스
    // ══════════════════════════════════════════════════════════════════

    /// <summary>
    /// 지형 청크 렌더링 전용 Shader 래퍼.
    /// Vertex Shader가 originX/Y + tileRadius로 청크 월드 위치를 직접 계산한다.
    /// </summary>
    public class TerrainRenderShader : ShaderProgramBase, IRenderShader
    {
        private const string VERT = @"\Terrain\terrain_gpu.vert";
        private const string TCS = @"\Terrain\terrain_gpu.tcs";
        private const string TES = @"\Terrain\terrain_gpu.tes";
        private const string FRAG = @"\Terrain\terrain_gpu.frag";

        private int _locTessMin;
        private int _locTessMax;
        private int _locDistMin;
        private int _locDistMax;

        public TerrainRenderShader(string projectPath) : base()
        {
            _name = GetType().Name;
            VertFileName = projectPath + VERT;
            TcsFileName = projectPath + TCS;
            TesFileName = projectPath + TES;
            FragFileName = projectPath + FRAG;
            InitCompileShader();
        }

        protected override void BindAttributes()
            => BindAttribute(0, "aPos");

        protected override void GetAllUniformLocations()
        {
            _locTessMin = GetUniformLocation("uTessMin");
            _locTessMax = GetUniformLocation("uTessMax");
            _locDistMin = GetUniformLocation("uDistMin");
            _locDistMax = GetUniformLocation("uDistMax");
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
