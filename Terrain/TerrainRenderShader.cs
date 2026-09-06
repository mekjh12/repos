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
        private const string VERT = @"\Terrain\terrain.vert";
        private const string FRAG = @"\Terrain\terrain.frag";

        private int _locVp;
        private int _locOrigin;
        private int _locTileRadius;
        private int _locTileSize;

        public TerrainRenderShader(string projectPath) : base()
        {
            _name = GetType().Name;
            VertFileName = projectPath + VERT;
            FragFileName = projectPath + FRAG;
            InitCompileShader();
        }

        protected override void BindAttributes()
        {
            BindAttribute(0, "aPos");
        }

        protected override void GetAllUniformLocations()
        {
            _locVp  = GetUniformLocation("vp");
            _locOrigin = GetUniformLocation("uOrigin");
            _locTileRadius = GetUniformLocation("uTileRadius");
            _locTileSize = GetUniformLocation("uTileSize");
        }

        public void LoadViewProj(Matrix4x4f vp)
            => LoadUniformMatrix4(_locVp, vp);
    }
}
