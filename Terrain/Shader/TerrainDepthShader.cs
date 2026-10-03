using Common;
using OpenGL;

namespace Terrain
{
    /// <summary>
    /// HiZ 깊이 피라미드 생성 전용 셰이더. (Zero-allocation)
    /// 테셀레이션으로 높이맵을 처리하고 깊이값만 출력한다.
    /// VP 행렬은 CameraBlock UBO(binding=0)에서 직접 읽으므로 별도 업로드 불필요.
    /// model 행렬 대신 uWMin/uWMax 유니폼으로 타일 월드 범위를 직접 전달한다.
    /// </summary>
    public class TerrainDepthShader : ShaderProgramBase
    {
        private const string VERTEX_FILE = @"\Terrain\GpuShader\hiz_terrain.vert";
        private const string TCS_FILE = @"\Terrain\GpuShader\hiz_terrain.tcs";
        private const string TES_FILE = @"\Terrain\GpuShader\hiz_terrain.tes";
        private const string FRAGMENT_FILE = @"\Terrain\GpuShader\hiz_terrain.frag";

        // 유니폼 위치 캐시
        private int _locWMin;
        private int _locWMax;
        private int _locHeightMap;
        private int _locTessMin, _locTessMax, _locDistMin, _locDistMax;

        public TerrainDepthShader(string projectPath) : base()
        {
            _name = nameof(TerrainDepthShader);
            VertFileName = projectPath + VERTEX_FILE;
            TcsFileName = projectPath + TCS_FILE;
            TesFileName = projectPath + TES_FILE;
            FragFileName = projectPath + FRAGMENT_FILE;

            InitCompileShader();
        }

        protected override void BindAttributes() { }   // VAO 레이아웃으로 지정

        protected override void GetAllUniformLocations()
        {
            _locWMin = GetUniformLocation("uWMin");
            _locWMax = GetUniformLocation("uWMax");
            _locHeightMap = GetUniformLocation("gHeightMap");
            _locTessMin = GetUniformLocation("uTessMin");
            _locTessMax = GetUniformLocation("uTessMax");
            _locDistMin = GetUniformLocation("uDistMin");
            _locDistMax = GetUniformLocation("uDistMax");
        }

        // ── 테셀레이션 파라미터 (본 렌더 패스와 동일한 값 전달)
        public void LoadTessParams(float tessMin, float tessMax,
                                   float distMin, float distMax)
        {
            LoadUniform1f(_locTessMin, tessMin);
            LoadUniform1f(_locTessMax, tessMax);
            LoadUniform1f(_locDistMin, distMin);
            LoadUniform1f(_locDistMax, distMax);
        }

        /// <summary>
        /// 타일 월드 AABB를 설정한다.
        /// TCS 코너 계산과 TES 월드 좌표 복원 모두 이 값을 사용한다.
        /// </summary>
        public void LoadWorldBounds(float minX, float minY, float minZ,
                                    float maxX, float maxY, float maxZ)
        {
            Gl.Uniform3f(_locWMin, 1, new Vertex3f(minX, minY, minZ));
            Gl.Uniform3f(_locWMax, 1, new Vertex3f(maxX, maxY, maxZ));
        }

        /// <summary>높이맵 텍스처를 바인딩한다.</summary>
        public void LoadHeightMap(TextureUnit textureUnit, uint textureId)
        {
            int slot = (int)(textureUnit - TextureUnit.Texture0);
            LoadUniform1i(_locHeightMap, slot);
            Gl.ActiveTexture(textureUnit);
            Gl.BindTexture(TextureTarget.Texture2d, textureId);
        }
    }
}