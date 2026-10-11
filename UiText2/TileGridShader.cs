using Common;
using OpenGL;
using System;

namespace UiText2
{
    /// <summary>
    /// 타일 격자 시각화 셰이더.
    /// 격자 영역을 n×n 으로 나누고 셀별 색상 인덱스를 받아 칠한다.
    ///
    /// ※ MAX_CELLS 는 tile_grid.frag 의 #define MAX_CELLS 와 반드시 일치해야 한다.
    ///   값이 어긋나면 초과분 셀의 유니폼 로케이션이 -1 이 되어 조용히 사라진다.
    /// </summary>
    public class TileGridShader : ShaderProgram<Enum>
    {
        /// <summary>셰이더의 uCellColor 배열 크기. frag 의 #define 과 동일해야 한다.</summary>
        public const int MAX_CELLS = 256;

        /// <summary>MAX_CELLS 의 제곱근. 분할 수 n 의 상한.</summary>
        public const int MAX_DIVISION = 16;   // 16 * 16 == 256

        private const string VERTEX_FILE = @"UiText2\tile_grid.vert";
        private const string FRAGMENT_FILE = @"UiText2\tile_grid.frag";

        private int _location_division;
        private int _location_cellColor;   // uCellColor[0] 의 로케이션

        public TileGridShader(string projectPath) : base()
        {
            _name = nameof(TileGridShader);
            VertFileName = projectPath + VERTEX_FILE;
            FragFilename = projectPath + FRAGMENT_FILE;
            InitCompileShader();
        }

        protected override void BindAttributes()
        {
            base.BindAttribute(0, "position");
            base.BindAttribute(1, "texCoord");
        }

        protected override void GetAllUniformLocations()
        {
            _location_division = base.GetUniformLocation("uGridDivision");

            // 배열 유니폼은 첫 원소의 로케이션 하나만 있으면 된다.
            // 기존 코드처럼 MAX_CELLS 개를 전부 조회하면
            // 초기화 때 문자열 1024개를 만들고, 업로드 때 드라이버 호출이
            // 프레임당 n² 번 발생한다.
            _location_cellColor = base.GetUniformLocation("uCellColor[0]");
            if (_location_cellColor < 0)
                _location_cellColor = base.GetUniformLocation("uCellColor");

            if (_location_cellColor < 0)
                Console.WriteLine("[TextGL] uCellColor 유니폼을 찾지 못했습니다. 격자가 그려지지 않습니다.");
        }

        public void LoadDivision(int n)
        {
            if (_location_division < 0) return;
            Gl.Uniform1(_location_division, n);
        }

        /// <summary>
        /// 셀별 색상 인덱스를 배열 통째로 한 번에 업로드한다.
        /// </summary>
        /// <param name="cellColors">길이 n*n 이상인 배열 (앞에서부터 count 개 사용)</param>
        /// <param name="count">유효 셀 수 (n*n)</param>
        public void LoadCellColors(int[] cellColors, int count)
        {
            if (_location_cellColor < 0 || cellColors == null) return;

            int safe = Math.Min(count, Math.Min(MAX_CELLS, cellColors.Length));
            if (safe <= 0) return;

            // GLSL 사양상 유니폼 배열 원소의 로케이션은 연속으로 할당된다.
            // (uCellColor[i] 의 로케이션 == uCellColor[0] 의 로케이션 + i)
            // 따라서 첫 원소 로케이션 하나만 알면 나머지는 조회할 필요가 없다.
            //
            // ※ OpenGL.Net 이 glUniform1iv 를 노출한다면 아래 루프를
            //   호출 1회로 줄일 수 있다. 바인딩 버전에 따라 이름이 다르다:
            //       Gl.Uniform1i (_location_cellColor, safe, cellColors);
            //       Gl.Uniform1iv(_location_cellColor, safe, cellColors);
            //   Gl.Uniform1(location, count, ...) 의 3인수 오버로드는
            //   float* 전용이라 int[] 가 들어가지 않는다.
            int baseLoc = _location_cellColor;
            for (int i = 0; i < safe; i++)
                Gl.Uniform1(baseLoc + i, cellColors[i]);
        }
    }

    /// <summary>
    /// tile_grid.frag 의 indexToColor 와 1:1 대응하는 색상 인덱스.
    /// 매직 넘버 대신 이걸 쓰면 셰이더 팔레트와 어긋나는 걸 막을 수 있다.
    /// </summary>
    public static class TileGridColor
    {
        public const int None = 0;   // 투명 (discard)

        // 컬링 통과 — 불투명
        public const int HighRes = 1;   // 파랑
        public const int LowType0 = 2;   // 주황
        public const int LowType1 = 3;   // 초록
        public const int LowType2 = 4;   // 보라
        public const int LowType3 = 5;   // 노랑
        public const int LowType4 = 6;   // 빨강

        // 컬링 제거 — 반투명 + 어둡게
        public const int HighResCulled = 7;
        public const int LowType0Culled = 8;
        public const int LowType1Culled = 9;
        public const int LowType2Culled = 10;
        public const int LowType3Culled = 11;
        public const int LowType4Culled = 12;

        public const int Yellow = 13;
        public const int Green = 14;
        public const int Black = 15;

        // ── 존 스트리밍 디버그용 별칭 ────────────────────────────
        public const int Center = HighRes;          // 1  현재 존
        public const int Pending = LowType0;         // 2  파일 읽기 중
        public const int Retired = Yellow;           // 13 범위 밖 잔류
        public const int Cached = Green;            // 14 캐시됨
        public const int Unloaded = LowType0Culled;   // 8  미로드
    }
}