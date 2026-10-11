using Common;
using OpenGL;

namespace Terrain
{
    /// <summary>
    /// 타일 격자 시각화를 위한 셰이더입니다.
    /// 지정한 영역(x, y, w, h)을 n×n 셀로 분할하여
    /// GPU에 전달할 수 있도록 유니폼을 제공합니다.
    /// </summary>
    public class TileGridDebugShader : ShaderProgramBase
    {
        const string VERTEX_FILE = @"\Terrain\Debug\tile_grid.vert";
        const string FRAGMENT_FILE = @"\Terrain\Debug\tile_grid.frag";

        // ─── 유니폼 로케이션 ─────────────────────────────────────
        private int loc_origin;       // vec2  : 격자 좌측-하단 월드 좌표 (x, y)
        private int loc_cellSize;     // vec2  : 셀 하나의 크기 (w/n, h/n)
        private int loc_gridDivision; // int   : 분할 수 n  (n×n 격자)
        private int loc_cellColors;   // int[] : 셀별 색상 인덱스 (최대 MAX_CELLS)

        private const int MAX_CELLS = 1024; // n 최대값² — 셰이더 배열 크기와 맞춤

        // 셀 색상 스크래치 버퍼 (Zero-allocation)
        private readonly int[] _cellColorScratch = new int[MAX_CELLS];

        private int[] loc_cellColorArray = null;

        public TileGridDebugShader(string projectPath) : base()
        {
            _name = this.GetType().Name;
            VertFileName = projectPath + VERTEX_FILE;
            FragFileName = projectPath + FRAGMENT_FILE;
            InitCompileShader();
        }

        protected override void BindAttributes()
        {
            base.BindAttribute(0, "position");
            base.BindAttribute(1, "texCoord");
        }

        protected override void GetAllUniformLocations()
        {
            loc_origin = GetUniformLocation("uOrigin");
            loc_cellSize = GetUniformLocation("uCellSize");
            loc_gridDivision = GetUniformLocation("uGridDivision");

            // 셀별 색상: uCellColor[0] ~ uCellColor[MAX_CELLS-1]
            loc_cellColorArray = new int[MAX_CELLS];
            for (int i = 0; i < MAX_CELLS; i++)
                loc_cellColorArray[i] = GetUniformLocation($"uCellColor[{i}]");
        }

        // ─── Load 메서드 ─────────────────────────────────────────

        /// <summary>
        /// 격자의 기준점(좌측-하단)과 전체 크기를 설정합니다.
        /// 내부적으로 셀 크기(w/n, h/n)를 계산해 GPU에 전달합니다.
        /// </summary>
        /// <param name="x">격자 좌측 월드 X</param>
        /// <param name="y">격자 하단 월드 Y</param>
        /// <param name="w">격자 전체 너비</param>
        /// <param name="h">격자 전체 높이</param>
        /// <param name="n">분할 수 (n×n 셀)</param>
        public void LoadGrid(float x, float y, float w, float h, int n)
        {
            Gl.Uniform2(loc_origin, x, y);
            Gl.Uniform2(loc_cellSize, w / n, h / n);
            Gl.Uniform1(loc_gridDivision, n);
        }

        /// <summary>
        /// 셀별 색상 인덱스를 GPU에 업로드합니다.
        /// 인덱스 0=비활성, 1=고해상도(하이라이트), 2=저해상도 타입별 색상
        /// </summary>
        /// <param name="cellColors">셀 인덱스→색상 인덱스 배열 (길이 n*n)</param>
        /// <param name="count">유효한 셀 수</param>
        public void LoadCellColors(int[] cellColors, int count)
        {
            int safe = System.Math.Min(count, MAX_CELLS);
            for (int i = 0; i < safe; i++)
            {
                if (loc_cellColorArray[i] >= 0)
                    Gl.Uniform1(loc_cellColorArray[i], cellColors[i]);
            }
        }
    }
}