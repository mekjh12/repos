using OpenGL;
using System;
using System.Runtime.InteropServices;
using System.Text;

namespace ZetaExt
{
    /// <summary>
    /// 성능 HUD 그래프 5개를 그린다 (모두 3선): 0 = CPU 시간, 1 = GPU 시간 (Update/Render/Blit), 2 = GC 수집 횟수 (Gen0/Gen1/Gen2),
    /// 3 = 프로세스 메모리 MB (Private/작업집합/관리 힙), 4 = 프로세스 CPU % (합계/User/Kernel).
    ///
    /// 성능·GC 원칙
    ///  - 샘플은 HUD 가 갱신될 때(0.5초)만 한 점씩 추가한다. 매 프레임 계산하지 않는다.
    ///  - 정점 배열·히스토리 배열은 생성 시 한 번만 할당한다. SetValue / Commit / Render 에서 할당이 없다.
    ///  - 정점 배열은 고정(pinned)해 두고 BufferSubData 에 포인터로 바로 넘긴다 (임시 배열·박싱 없음).
    ///  - 정점은 화면 좌표(NDC)로 CPU 에서 미리 계산하므로 셰이더에 uniform 이 없다. 매 프레임은 DrawArrays 뿐이다.
    ///  - ShaderManager / ShaderProgram 에 의존하지 않는 독립 셰이더다 (GLSL 을 코드에 포함).
    ///
    /// Y축: CPU / GPU 그래프는 같은 ms 눈금을 공유하고(140 / 60 FPS 한계 가로선 포함), 나머지 그래프는 각자의 눈금을 쓴다.
    /// 값은 SetValue(그래프, 선, 값) 로 채우고 Commit() 으로 한 점을 확정한다.
    ///
    /// 호출 규칙: 모든 메서드는 GL 컨텍스트가 현재인 스레드에서 호출한다.
    /// Render 는 블렌딩이 켜지고 깊이 테스트·컬링이 꺼진 2D UI 상태에서 부른다.
    /// </summary>
    public sealed class PerfGraphHud : IDisposable
    {
        /// <summary>화면 비율(0~1, 왼쪽 위 기준, y 는 아래로 증가) 로 나타낸 그래프 영역.</summary>
        public readonly struct GraphRect
        {
            public readonly float Left, Top, Width, Height;

            public GraphRect(float left, float top, float width, float height)
            {
                Left = left; Top = top; Width = width; Height = height;
            }
        }

        // ── 구성 ──────────────────────────────────────────────────────
        /// <summary>그래프에 쌓는 점 개수. HUD 갱신 간격이 0.5초면 약 60초 분량.</summary>
        public const int HISTORY = 120;

        private const int SERIES = 3;          // 그래프마다 선 3개
        private const int GRAPHS = 5;

        public const int GRAPH_CPU = 0;        // Update / Render / Blit (ms)
        public const int GRAPH_GPU = 1;
        public const int GRAPH_GC = 2;         // Gen0 / Gen1 / Gen2 (횟수)
        public const int GRAPH_MEM = 3;        // Private / 작업 집합 / 관리 힙 (MB)
        public const int GRAPH_PROC = 4;       // 합계 / User / Kernel (%)

        // 그래프별 Y축: 최소 최대값 / 눈금 단위 / 상한. (CPU 와 GPU 는 같은 값을 공유)
        private static readonly float[] MIN_Y_MAX = { 20f, 20f, 4f, 128f, 10f };   // ms 는 60FPS 한계 16.67ms 가 항상 보이도록
        private static readonly float[] Y_STEP = { 5f, 5f, 2f, 64f, 10f };
        private static readonly float[] Y_CAP = { float.MaxValue, float.MaxValue, float.MaxValue, float.MaxValue, 100f };

        private const float Y_HEADROOM = 1.1f;

        // ── 정점 레이아웃: (x, y, r, g, b, a) ─────────────────────────
        private const int FLOATS_PER_VERTEX = 6;
        private const int STRIDE = FLOATS_PER_VERTEX * sizeof(float);

        private const int BG_OFF = 0; private const int BG_COUNT = 6;       // 배경 (삼각형 2개)
        private const int BORDER_OFF = 6; private const int BORDER_COUNT = 5;   // 테두리 (라인 스트립)
        private const int GUIDE_OFF = 11; private const int GUIDE_COUNT = 4;    // 140 / 60 FPS 한계선 (라인 2개, CPU/GPU 그래프만)
        private const int STRIP_OFF = 15;                                          // 시리즈별 라인 스트립 (HISTORY 개씩)
        private const int VERTS_PER_GRAPH = STRIP_OFF + SERIES * HISTORY;

        // 범례 색 견본: 그래프 정점 뒤에 이어 붙인다.
        // 0~2 = Update/Render/Blit 선 색, 3 = 높은 FPS 한계선, 4 = 낮은 FPS 한계선, 5~7 = GC Gen0/Gen1/Gen2 선 색,
        // 8~10 = 메모리 Private/작업 집합/관리 힙, 11~13 = 프로세스 CPU 합계/User/Kernel.
        private const int LEGEND_MAX = 14;
        private const int LEGEND_OFF = GRAPHS * VERTS_PER_GRAPH;
        private const int VERTS_PER_SWATCH = 6;   // 사각형 = 삼각형 2개

        // ── 색 ────────────────────────────────────────────────────────
        private static readonly float[][] SERIES_COLORS =
        {
            new[] { 0.30f, 1.00f, 0.30f },   // Update : 녹색
            new[] { 1.00f, 0.55f, 0.10f },   // Render : 주황
            new[] { 0.30f, 0.80f, 1.00f },   // Blit   : 하늘색
        };
        private static readonly float[][] GC_COLORS =
        {
            new[] { 0.25f, 0.60f, 1.00f },   // Gen0 : 파랑
            new[] { 1.00f, 0.90f, 0.10f },   // Gen1 : 노랑
            new[] { 1.00f, 0.15f, 0.15f },   // Gen2 : 빨강 (가장 비싼 수집)
        };
        private static readonly float[][] MEM_COLORS =
        {
            new[] { 0.90f, 0.90f, 0.90f },   // Private   : 흰색
            new[] { 1.00f, 0.55f, 0.10f },   // 작업 집합 : 주황
            new[] { 0.30f, 1.00f, 0.30f },   // 관리 힙   : 녹색
        };
        private static readonly float[][] PROC_COLORS =
        {
            new[] { 0.90f, 0.90f, 0.90f },   // 합계   : 흰색
            new[] { 0.30f, 1.00f, 0.30f },   // User   : 녹색
            new[] { 1.00f, 0.30f, 0.30f },   // Kernel : 빨강
        };
        private static readonly float[] BG_COLOR = { 0f, 0f, 0f };
        private static readonly float[] BORDER_COLOR = { 1f, 1f, 1f };
        private static readonly float[] GUIDE_HIGH_COLOR = { 1.0f, 1.0f, 0.2f };   // 140FPS 한계
        private static readonly float[] GUIDE_LOW_COLOR = { 1.0f, 0.3f, 0.3f };    // 60FPS 한계

        private static readonly float[][][] GRAPH_COLORS = { SERIES_COLORS, SERIES_COLORS, GC_COLORS, MEM_COLORS, PROC_COLORS };

        // 범례 번호 -> 색 (SetLegend 의 번호 규칙과 같다)
        private static readonly float[][] LEGEND_COLORS =
        {
            SERIES_COLORS[0], SERIES_COLORS[1], SERIES_COLORS[2],
            GUIDE_HIGH_COLOR, GUIDE_LOW_COLOR,
            GC_COLORS[0], GC_COLORS[1], GC_COLORS[2],
            MEM_COLORS[0], MEM_COLORS[1], MEM_COLORS[2],
            PROC_COLORS[0], PROC_COLORS[1], PROC_COLORS[2],
        };

        // ── GLSL (uniform 없음: 좌표는 이미 NDC) ─────────────────────
        private const string VERT_SRC =
            "#version 430\n" +
            "layout(location = 0) in vec2 position;\n" +
            "layout(location = 1) in vec4 color;\n" +
            "out vec4 vColor;\n" +
            "void main(void)\n" +
            "{\n" +
            "    vColor = color;\n" +
            "    gl_Position = vec4(position, 0.0, 1.0);\n" +
            "}\n";

        private const string FRAG_SRC =
            "#version 430\n" +
            "in vec4 vColor;\n" +
            "out vec4 fragColor;\n" +
            "void main(void)\n" +
            "{\n" +
            "    fragColor = vColor;\n" +
            "}\n";

        // ── 상태 ──────────────────────────────────────────────────────
        private readonly GraphRect[] _rects = new GraphRect[GRAPHS];
        private readonly float _budgetHighMs;
        private readonly float _budgetLowMs;

        private readonly float[,,] _hist = new float[GRAPHS, SERIES, HISTORY];   // [그래프, 시리즈, 링 버퍼]
        private int _head;     // 다음에 쓸 링 버퍼 위치
        private int _count;    // 쌓인 점 개수 (최대 HISTORY)

        private readonly float[] _verts = new float[(GRAPHS * VERTS_PER_GRAPH + LEGEND_MAX * VERTS_PER_SWATCH) * FLOATS_PER_VERTEX];
        private int _legendVerts;   // 범례 정점 개수 (SetLegend 로 정해진다)
        private GCHandle _vertsHandle;
        private IntPtr _vertsPtr;
        private int _w;        // _verts 쓰기 위치(float 인덱스)

        private uint _program, _vao, _vbo;
        private bool _ok;
        private readonly float[] _yMax = new float[GRAPHS];

        /// <summary>false 면 Render 가 아무것도 그리지 않는다 (Ctrl+H 토글용).</summary>
        public bool Visible { get; set; } = false;

        /// <summary>그래프 하나의 현재 Y축 최대값 (CPU 와 GPU 는 같은 값).</summary>
        public float GetYMax(int graph) { return _yMax[graph]; }

        // ─────────────────────────────────────────────────────────────
        public PerfGraphHud(float budgetHighMs, float budgetLowMs, GraphRect[] rects)
        {
            if (rects == null || rects.Length != GRAPHS)
                throw new ArgumentException("그래프 영역은 정확히 " + GRAPHS + "개여야 한다.", nameof(rects));

            _budgetHighMs = budgetHighMs;
            _budgetLowMs = budgetLowMs;
            for (int g = 0; g < GRAPHS; g++)
            {
                _rects[g] = rects[g];
                _yMax[g] = MIN_Y_MAX[g];
            }

            _vertsHandle = GCHandle.Alloc(_verts, GCHandleType.Pinned);
            _vertsPtr = _vertsHandle.AddrOfPinnedObject();

            try
            {
                CreateGlObjects();
                _ok = true;
            }
            catch (Exception ex)
            {
                // 그래프가 안 그려질 뿐 앱은 계속 돌아가야 한다
                Console.WriteLine($"[PerfGraphHud] 초기화 실패: {ex.Message}");
                _ok = false;
            }
        }

        // ── GL 객체 ───────────────────────────────────────────────────
        private void CreateGlObjects()
        {
            uint vs = CompileShader(ShaderType.VertexShader, VERT_SRC);
            uint fs = CompileShader(ShaderType.FragmentShader, FRAG_SRC);

            _program = Gl.CreateProgram();
            Gl.AttachShader(_program, vs);
            Gl.AttachShader(_program, fs);
            Gl.LinkProgram(_program);

            Gl.GetProgram(_program, ProgramProperty.LinkStatus, out int linked);
            if (linked == 0)
            {
                StringBuilder log = new StringBuilder(1024);
                Gl.GetProgramInfoLog(_program, 1024, out int len, log);
                throw new InvalidOperationException("링크 실패: " + log);
            }

            Gl.DeleteShader(vs);
            Gl.DeleteShader(fs);

            _vao = Gl.GenVertexArray();
            _vbo = Gl.GenBuffer();

            Gl.BindVertexArray(_vao);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, _vbo);
            Gl.BufferData(BufferTarget.ArrayBuffer, (uint)(_verts.Length * sizeof(float)), IntPtr.Zero, BufferUsage.DynamicDraw);

            Gl.EnableVertexAttribArray(0);
            Gl.VertexAttribPointer(0, 2, VertexAttribType.Float, false, STRIDE, IntPtr.Zero);
            Gl.EnableVertexAttribArray(1);
            Gl.VertexAttribPointer(1, 4, VertexAttribType.Float, false, STRIDE, (IntPtr)(2 * sizeof(float)));

            Gl.BindVertexArray(0);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, 0);
        }

        private static uint CompileShader(ShaderType type, string source)
        {
            uint id = Gl.CreateShader(type);
            Gl.ShaderSource(id, new[] { source });
            Gl.CompileShader(id);

            Gl.GetShader(id, ShaderParameterName.CompileStatus, out int ok);
            if (ok == 0)
            {
                StringBuilder log = new StringBuilder(1024);
                Gl.GetShaderInfoLog(id, 1024, out int len, log);
                Gl.DeleteShader(id);
                throw new InvalidOperationException(type + " 컴파일 실패: " + log);
            }
            return id;
        }

        // ── 샘플 추가 (HUD 갱신 때만 호출) ────────────────────────────
        /// <summary>이번에 확정할 점의 한 값을 정한다. 한 점에 필요한 값(그래프 5개 x 3선)을 모두 채운 뒤 Commit() 을 부른다. 할당 없음.</summary>
        public void SetValue(int graph, int series, float value)
        {
            _hist[graph, series, _head] = value;
        }

        /// <summary>SetValue 로 채운 값을 한 점으로 확정하고 정점을 다시 만들어 GPU 로 올린다. 할당 없음.</summary>
        public void Commit()
        {
            _head = (_head + 1) % HISTORY;
            if (_count < HISTORY) _count++;

            // CPU / GPU 는 같은 ms 눈금을 공유한다
            float ms = ComputeYMax(GRAPH_CPU, GRAPH_GPU, GRAPH_CPU);
            _yMax[GRAPH_CPU] = ms;
            _yMax[GRAPH_GPU] = ms;
            for (int g = GRAPH_GC; g < GRAPHS; g++)
                _yMax[g] = ComputeYMax(g, g, g);

            if (!_ok) return;

            RebuildVertices();
            Upload();
        }

        private void Upload()
        {
            Gl.BindBuffer(BufferTarget.ArrayBuffer, _vbo);
            Gl.BufferSubData(BufferTarget.ArrayBuffer, IntPtr.Zero, (uint)(_verts.Length * sizeof(float)), _vertsPtr);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, 0);
        }

        /// <summary>
        /// 범례 색 견본(채워진 사각형, 화면 비율 좌표)을 정한다. 색은 그래프 선·한계선과 같다.
        /// 0~2 = Update / Render / Blit, 3 = 높은 FPS 한계선, 4 = 낮은 FPS 한계선, 5~7 = GC Gen0 / Gen1 / Gen2,
        /// 8~10 = 메모리 Private / 작업 집합 / 관리 힙, 11~13 = 프로세스 CPU 합계 / User / Kernel.
        /// 정적이라 한 번만 부르면 되고, 그래프에 샘플이 없어도 그려진다.
        /// </summary>
        public void SetLegend(GraphRect[] swatches)
        {
            int n = Math.Min(swatches.Length, LEGEND_MAX);
            _w = LEGEND_OFF * FLOATS_PER_VERTEX;

            for (int i = 0; i < n; i++)
            {
                float[] c = LegendColor(i);
                GraphRect r = swatches[i];
                Vtx(r, 0, 0, c, 1f);
                Vtx(r, 1, 0, c, 1f);
                Vtx(r, 1, 1, c, 1f);
                Vtx(r, 0, 0, c, 1f);
                Vtx(r, 1, 1, c, 1f);
                Vtx(r, 0, 1, c, 1f);
            }

            _legendVerts = n * VERTS_PER_SWATCH;
            if (_ok) Upload();
        }

        private static float[] LegendColor(int index)
        {
            return LEGEND_COLORS[Math.Min(index, LEGEND_COLORS.Length - 1)];
        }

        /// <summary>그래프 firstGraph~lastGraph 가 공유하는 Y축 최대값 (눈금 설정은 cfg 그래프 것). 쌓인 값의 최댓값에 맞추고, 값이 줄면 다시 내려온다.</summary>
        private float ComputeYMax(int firstGraph, int lastGraph, int cfg)
        {
            float max = 0f;
            for (int g = firstGraph; g <= lastGraph; g++)
                for (int s = 0; s < SERIES; s++)
                    for (int i = 0; i < _count; i++)
                        if (_hist[g, s, i] > max) max = _hist[g, s, i];

            float needed = max * Y_HEADROOM;
            float result = needed <= MIN_Y_MAX[cfg]
                ? MIN_Y_MAX[cfg]
                : (float)Math.Ceiling(needed / Y_STEP[cfg]) * Y_STEP[cfg];
            return Math.Min(result, Y_CAP[cfg]);
        }

        // ── 정점 생성 ─────────────────────────────────────────────────
        private void RebuildVertices()
        {
            for (int g = 0; g < GRAPHS; g++)
            {
                GraphRect rc = _rects[g];
                int baseVertex = g * VERTS_PER_GRAPH;
                bool hasGuides = g <= GRAPH_GPU;
                float yMax = _yMax[g];
                float[][] colors = GRAPH_COLORS[g];

                // 배경 (삼각형 2개)
                _w = (baseVertex + BG_OFF) * FLOATS_PER_VERTEX;
                Vtx(rc, 0, 0, BG_COLOR, 0.45f);
                Vtx(rc, 1, 0, BG_COLOR, 0.45f);
                Vtx(rc, 1, 1, BG_COLOR, 0.45f);
                Vtx(rc, 0, 0, BG_COLOR, 0.45f);
                Vtx(rc, 1, 1, BG_COLOR, 0.45f);
                Vtx(rc, 0, 1, BG_COLOR, 0.45f);

                // 테두리 (라인 스트립)
                _w = (baseVertex + BORDER_OFF) * FLOATS_PER_VERTEX;
                Vtx(rc, 0, 0, BORDER_COLOR, 0.5f);
                Vtx(rc, 1, 0, BORDER_COLOR, 0.5f);
                Vtx(rc, 1, 1, BORDER_COLOR, 0.5f);
                Vtx(rc, 0, 1, BORDER_COLOR, 0.5f);
                Vtx(rc, 0, 0, BORDER_COLOR, 0.5f);

                // 140FPS / 60FPS 한계선 (GL_LINES: 2개). ms 그래프에만 있다.
                if (hasGuides)
                {
                    _w = (baseVertex + GUIDE_OFF) * FLOATS_PER_VERTEX;
                    float vHigh = Math.Min(_budgetHighMs / yMax, 1f);
                    float vLow = Math.Min(_budgetLowMs / yMax, 1f);
                    Vtx(rc, 0, vHigh, GUIDE_HIGH_COLOR, 0.7f);
                    Vtx(rc, 1, vHigh, GUIDE_HIGH_COLOR, 0.7f);
                    Vtx(rc, 0, vLow, GUIDE_LOW_COLOR, 0.7f);
                    Vtx(rc, 1, vLow, GUIDE_LOW_COLOR, 0.7f);
                }

                // 시리즈별 라인 스트립: 가장 오래된 점부터, 오른쪽 끝이 최신
                int oldest = (_head - _count + HISTORY) % HISTORY;
                for (int s = 0; s < SERIES; s++)
                {
                    _w = (baseVertex + STRIP_OFF + s * HISTORY) * FLOATS_PER_VERTEX;
                    float[] color = colors[s];

                    for (int k = 0; k < _count; k++)
                    {
                        int idx = (oldest + k) % HISTORY;
                        float u = (HISTORY - _count + k) / (float)(HISTORY - 1);
                        float v = _hist[g, s, idx] / yMax;
                        if (v < 0f) v = 0f; else if (v > 1f) v = 1f;
                        Vtx(rc, u, v, color, 1f);
                    }
                }
            }
        }

        /// <summary>그래프 좌표(u, v: 0~1, v 는 위로 증가)를 NDC 로 바꿔 정점 하나를 쓴다.</summary>
        private void Vtx(GraphRect rc, float u, float v, float[] color, float alpha)
        {
            float sx = rc.Left + u * rc.Width;
            float sy = rc.Top + (1f - v) * rc.Height;

            _verts[_w++] = sx * 2f - 1f;
            _verts[_w++] = 1f - sy * 2f;
            _verts[_w++] = color[0];
            _verts[_w++] = color[1];
            _verts[_w++] = color[2];
            _verts[_w++] = alpha;
        }

        // ── 그리기 (매 프레임) ────────────────────────────────────────
        public void Render()
        {
            if (!_ok || !Visible) return;

            Gl.UseProgram(_program);
            Gl.BindVertexArray(_vao);

            // 범례 색 견본 (샘플이 없어도 표시)
            if (_legendVerts > 0)
                Gl.DrawArrays(PrimitiveType.Triangles, LEGEND_OFF, _legendVerts);

            for (int g = 0; g < GRAPHS && _count > 0; g++)
            {
                int baseVertex = g * VERTS_PER_GRAPH;

                Gl.DrawArrays(PrimitiveType.Triangles, baseVertex + BG_OFF, BG_COUNT);
                Gl.DrawArrays(PrimitiveType.LineStrip, baseVertex + BORDER_OFF, BORDER_COUNT);

                if (g <= GRAPH_GPU)
                    Gl.DrawArrays(PrimitiveType.Lines, baseVertex + GUIDE_OFF, GUIDE_COUNT);

                if (_count >= 2)
                {
                    for (int s = 0; s < SERIES; s++)
                        Gl.DrawArrays(PrimitiveType.LineStrip, baseVertex + STRIP_OFF + s * HISTORY, _count);
                }
            }

            Gl.BindVertexArray(0);
            Gl.UseProgram(0);
        }

        // ─────────────────────────────────────────────────────────────
        public void Dispose()
        {
            if (_ok)
            {
                Gl.DeleteProgram(_program);
                Gl.DeleteBuffers(new[] { _vbo });
                Gl.DeleteVertexArrays(new[] { _vao });
                _ok = false;
            }

            if (_vertsHandle.IsAllocated)
                _vertsHandle.Free();
        }
    }
}