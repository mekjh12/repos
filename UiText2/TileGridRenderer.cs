using Common;
using OpenGL;
using System;

namespace UiText2
{
    /// <summary>
    /// 임의의 Rect(0~1, Y top-down) 영역에 n×n 격자를 그린다.
    ///
    /// ── 와인딩 규약 ─────────────────────────────────────────────────────
    ///  정점은 CCW. (좌,상) → (좌,하) → (우,하) / (우,하) → (우,상) → (좌,상)
    ///  CW 로 감으면 GL_CULL_FACE 가 켜진 씬에서 쿼드가 통째로 사라진다.
    ///
    /// ── UV 규약 ─────────────────────────────────────────────────────────
    ///  v = 0 이 격자의 아래쪽. 즉 row 0 = 아래쪽 행.
    ///  (원본이 gl_FragCoord.y 기준이었으므로 행 순서를 그대로 유지한다)
    ///
    /// ── GC ──────────────────────────────────────────────────────────────
    ///  버텍스 배열은 필드로 재사용하고, 셀 배열은 호출자가 소유한다.
    /// </summary>
    internal sealed class TileGridRenderer : IDisposable
    {
        // ── 공용 인스턴스 ────────────────────────────────────────────────
        private static TileGridRenderer _shared;

        /// <summary>프로세스 공용 인스턴스. 호출자가 Dispose 하지 말 것.</summary>
        public static TileGridRenderer Shared => _shared ?? (_shared = new TileGridRenderer());

        /// <summary>앱 종료 시 한 번만 호출.</summary>
        public static void DisposeShared()
        {
            _shared?.Dispose();
            _shared = null;
        }

        // ── 인스턴스 ─────────────────────────────────────────────────────
        private uint _vao, _vbo;
        private readonly TileGridShader _shader;

        // 버텍스 6개 × (x, y, u, v) = 24 float — 재사용
        private readonly float[] _verts = new float[24];
        private readonly uint[] _handle = new uint[1];

        private bool _cullWasOn, _depthWasOn, _blendWasOn;

        public TileGridRenderer()
        {
            if (!ShaderManager.Instance.HasShader(nameof(TileGridShader)))
                ShaderManager.Instance.AddShader(new TileGridShader(TextGLConfig.ProjectPath));

            _shader = ShaderManager.Instance.GetShader<TileGridShader>();
            if (_shader == null)
                Console.WriteLine("[TextGL] TileGridShader 를 가져오지 못했습니다. 격자가 그려지지 않습니다.");

            int stride = 4 * sizeof(float);

            _vao = Gl.GenVertexArray();
            Gl.BindVertexArray(_vao);

            _vbo = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.ArrayBuffer, _vbo);
            Gl.BufferData(BufferTarget.ArrayBuffer, (uint)(_verts.Length * sizeof(float)),
                IntPtr.Zero, BufferUsage.DynamicDraw);

            // layout(location=0) position (x, y)  — NDC
            Gl.EnableVertexAttribArray(0);
            Gl.VertexAttribPointer(0, 2, VertexAttribType.Float, false, stride, IntPtr.Zero);

            // layout(location=1) texCoord (u, v)  — 0~1
            Gl.EnableVertexAttribArray(1);
            Gl.VertexAttribPointer(1, 2, VertexAttribType.Float, false, stride,
                                   (IntPtr)(2 * sizeof(float)));

            Gl.BindVertexArray(0);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, 0);
        }

        // ── 그리기 ───────────────────────────────────────────────────────

        /// <summary>
        /// rect 영역에 division×division 격자를 그린다.
        /// </summary>
        /// <param name="rect">0~1 정규화 영역 (Y top-down)</param>
        /// <param name="cells">셀 색상 인덱스. 길이 division*division 이상.</param>
        /// <param name="division">분할 수 n</param>
        public void Draw(Rect rect, int[] cells, int division)
        {
            if (_shader == null || cells == null) return;
            if (division <= 0 || division > TileGridShader.MAX_DIVISION) return;
            if (rect.W <= 0f || rect.H <= 0f) return;

            int cellCount = division * division;
            if (cells.Length < cellCount) return;

            // 0~1 (Y top-down) → NDC
            float x0 = rect.X * 2f - 1f;
            float x1 = (rect.X + rect.W) * 2f - 1f;
            float y0 = 1f - rect.Y * 2f;                 // 위쪽 (큰 값)
            float y1 = 1f - (rect.Y + rect.H) * 2f;      // 아래쪽 (작은 값)

            // CCW. v 는 아래쪽이 0.
            SetVertex(0, x0, y0, 0f, 1f);   // 좌상
            SetVertex(1, x0, y1, 0f, 0f);   // 좌하
            SetVertex(2, x1, y1, 1f, 0f);   // 우하
            SetVertex(3, x1, y1, 1f, 0f);   // 우하
            SetVertex(4, x1, y0, 1f, 1f);   // 우상
            SetVertex(5, x0, y0, 0f, 1f);   // 좌상

            BeginState();

            _shader.Bind();
            _shader.LoadDivision(division);
            _shader.LoadCellColors(cells, cellCount);

            Gl.BindVertexArray(_vao);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, _vbo);
            Gl.BufferSubData(BufferTarget.ArrayBuffer, IntPtr.Zero,
                (uint)(_verts.Length * sizeof(float)), _verts);

            Gl.DrawArrays(PrimitiveType.Triangles, 0, 6);

            Gl.BindVertexArray(0);
            _shader.Unbind();

            EndState();
        }

        // ── 내부 ─────────────────────────────────────────────────────────

        private void SetVertex(int index, float x, float y, float u, float v)
        {
            int o = index * 4;
            _verts[o + 0] = x;
            _verts[o + 1] = y;
            _verts[o + 2] = u;
            _verts[o + 3] = v;
        }

        /// <summary>
        /// UI 는 화면 정렬 2D 쿼드이므로 컬링·깊이 테스트를 끄고 그린다.
        /// 원래 상태는 EndState 에서 복원한다.
        /// </summary>
        private void BeginState()
        {
            _cullWasOn = Gl.IsEnabled(EnableCap.CullFace);
            _depthWasOn = Gl.IsEnabled(EnableCap.DepthTest);
            _blendWasOn = Gl.IsEnabled(EnableCap.Blend);

            if (_cullWasOn) Gl.Disable(EnableCap.CullFace);
            if (_depthWasOn) Gl.Disable(EnableCap.DepthTest);
            if (!_blendWasOn) Gl.Enable(EnableCap.Blend);

            Gl.BlendEquation(BlendEquationMode.FuncAdd);
            Gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
        }

        private void EndState()
        {
            if (_cullWasOn) Gl.Enable(EnableCap.CullFace);
            if (_depthWasOn) Gl.Enable(EnableCap.DepthTest);
            if (!_blendWasOn) Gl.Disable(EnableCap.Blend);
        }

        public void Dispose()
        {
            if (_vao != 0)
            {
                _handle[0] = _vao;
                Gl.DeleteVertexArrays(_handle);
                _vao = 0;
            }
            if (_vbo != 0)
            {
                _handle[0] = _vbo;
                Gl.DeleteBuffers(_handle);
                _vbo = 0;
            }
        }
    }
}