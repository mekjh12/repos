using Common;
using OpenGL;

namespace Terrain
{
    public class HiZCullComputeShader : ShaderProgramBase
    {
        private const string COMP = @"\Terrain\hiz_cull.comp";

        // ── 유니폼 위치 캐시 ──
        private int _locVP;
        private int _locTileCount;
        private int _locHighCount;
        private int _locOriginTileX;
        private int _locOriginTileY;
        private int _locHZBLevels;
        private int _locHZBSize;
        private int[] _locHZB = new int[8];

        // ── 생성자 ──
        public HiZCullComputeShader(string projectPath) : base()
        {
            _name = this.GetType().Name;
            ComputeFileName = projectPath + COMP;
            InitCompileShader();
        }

        protected override void BindAttributes() { }  // Compute Shader는 어트리뷰트 없음

        protected override void GetAllUniformLocations()
        {
            _locVP = GetUniformLocation("uVP");
            _locTileCount = GetUniformLocation("uTileCount");
            _locHighCount = GetUniformLocation("uHighCount");
            _locOriginTileX = GetUniformLocation("uOriginTileX");
            _locOriginTileY = GetUniformLocation("uOriginTileY");
            _locHZBLevels = GetUniformLocation("uHZBLevels");
            _locHZBSize = GetUniformLocation("uHZBSize");

            for (int i = 0; i < 8; i++)
                _locHZB[i] = GetUniformLocation($"uHZB[{i}]");
        }

        // ── Load 메서드 ──
        public void LoadVP(Matrix4x4f vp)
            => LoadUniformMatrix4(_locVP, vp);

        public void LoadTileCount(int count)
            => LoadUniform1i(_locTileCount, count);

        public void LoadHighCount(int count)
            => LoadUniform1i(_locHighCount, count);

        public void LoadOriginTile(int tileX, int tileY)
        {
            LoadUniform1i(_locOriginTileX, tileX);
            LoadUniform1i(_locOriginTileY, tileY);
        }

        public void LoadHZBTextures(uint[] textures, int levels, int width, int height)
        {
            LoadUniform1i(_locHZBLevels, levels);
            LoadUniform2f(_locHZBSize, new Vertex2f(width, height));

            for (int i = 0; i < levels && i < 8; i++)
            {
                Gl.ActiveTexture(TextureUnit.Texture0 + i);
                Gl.BindTexture(TextureTarget.Texture2d, textures[i]);
                LoadUniform1i(_locHZB[i], i);
            }
        }
    }
}