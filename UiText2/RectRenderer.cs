using Common;
using OpenGL;
using System;

namespace UiText2
{
    /// <summary>
    /// 화면 정규화 좌표(0~1, Y 는 top-down) 기준으로 색상 사각형을 그린다.
    ///
    /// ── 와인딩 규약 (중요) ──────────────────────────────────────────────
    ///  정점은 반드시 CCW(반시계) 순서로 기록한다.
    ///      (좌,상) → (좌,하) → (우,하) / (우,하) → (우,상) → (좌,상)
    ///  OpenGL 기본값이 glFrontFace(GL_CCW) + glCullFace(GL_BACK) 이므로
    ///  CW 로 감으면 GL_CULL_FACE 가 켜진 씬에서 사각형이 통째로 사라진다.
    ///  (TextMeshCreator 의 글리프 쿼드와 동일한 순서)
    ///
    /// ── GC 주의사항 ─────────────────────────────────────────────────────
    ///  - 버텍스 배열은 필드로 재사용한다. (매 프레임 float[12] 할당 금지)
    ///  - 디버그 출력은 [Conditional] 로 분리한다. 문자열 보간은 매 호출마다
    ///    string + 박싱 쓰레기를 만들고 Console 은 동기 I/O 라 프레임을 잡아먹는다.
    ///  - 인스턴스는 Shared 하나로 공유한다. (컨트롤마다 VAO/VBO 를 만들지 않는다)
    /// </summary>
    internal sealed class RectRenderer : IDisposable
    {
        // ── 공용 인스턴스 ────────────────────────────────────────────────
        private static RectRenderer _shared;

        /// <summary>프로세스 공용 인스턴스. 호출자가 Dispose 하지 말 것.</summary>
        public static RectRenderer Shared => _shared ?? (_shared = new RectRenderer());

        /// <summary>앱 종료 시 한 번만 호출.</summary>
        public static void DisposeShared()
        {
            _shared?.Dispose();
            _shared = null;
        }

        // ── 인스턴스 ─────────────────────────────────────────────────────
        private uint _vao, _vbo;
        private readonly RectShader _shader;

        // 재사용 버퍼 (힙 할당 없음)
        private readonly float[] _verts = new float[12];
        private readonly uint[] _handle = new uint[1];

        // 상태 저장/복원용
        private bool _cullWasOn, _depthWasOn, _blendWasOn;

        public RectRenderer()
        {
            if (!ShaderManager.Instance.HasShader(nameof(RectShader)))
                ShaderManager.Instance.AddShader(new RectShader(TextGLConfig.ProjectPath));

            _shader = ShaderManager.Instance.GetShader<RectShader>();
            if (_shader == null)
                Console.WriteLine("[TextGL] RectShader 를 가져오지 못했습니다. 사각형이 그려지지 않습니다.");

            _vao = Gl.GenVertexArray();
            Gl.BindVertexArray(_vao);
            _vbo = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.ArrayBuffer, _vbo);
            // 사각형 = 삼각형 2개 = 버텍스 6개 × (x,y) = 12 float
            Gl.BufferData(BufferTarget.ArrayBuffer, 12 * sizeof(float),
                IntPtr.Zero, BufferUsage.DynamicDraw);
            Gl.EnableVertexAttribArray(0);
            Gl.VertexAttribPointer(0, 2, VertexAttribType.Float, false,
                2 * sizeof(float), IntPtr.Zero);
            Gl.BindVertexArray(0);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, 0);
        }

        // ── 그리기 ───────────────────────────────────────────────────────

        public void Draw(Rect rect, Vertex4f color)
        {
            if (_shader == null) return;
            if (color.w <= 0f) return;          // 완전 투명이면 드로우콜 자체를 생략
            if (rect.W <= 0f || rect.H <= 0f) return;

            ToNdc(rect, out float x0, out float y0, out float x1, out float y1);

            BeginState();
            _shader.Bind();
            _shader.LoadColor(color);
            Gl.BindVertexArray(_vao);

            DrawQuad(x0, y0, x1, y1);

            Gl.BindVertexArray(0);
            _shader.Unbind();
            EndState();
        }

        public void DrawOutline(Rect rect, Vertex4f color, float thickness = 0.001f)
        {
            if (_shader == null) return;
            if (color.w <= 0f) return;
            if (rect.W <= 0f || rect.H <= 0f) return;

            ToNdc(rect, out float x0, out float y0, out float x1, out float y1);
            float t = thickness * 2f;

            // 셰이더/VAO 는 4개 변을 통틀어 한 번만 바인딩한다.
            BeginState();
            _shader.Bind();
            _shader.LoadColor(color);
            Gl.BindVertexArray(_vao);

            DrawQuad(x0, y0, x1, y0 - t);   // 상단
            DrawQuad(x0, y1 + t, x1, y1);   // 하단
            DrawQuad(x0, y0, x0 + t, y1);   // 좌측
            DrawQuad(x1 - t, y0, x1, y1);   // 우측

            Gl.BindVertexArray(0);
            _shader.Unbind();
            EndState();
        }

        // ── 내부 ─────────────────────────────────────────────────────────

        /// <summary>0~1 (Y top-down) → NDC</summary>
        private static void ToNdc(Rect r, out float x0, out float y0, out float x1, out float y1)
        {
            x0 = r.X * 2f - 1f;
            x1 = (r.X + r.W) * 2f - 1f;
            y0 = 1f - r.Y * 2f;                 // 위쪽 (큰 값)
            y1 = 1f - (r.Y + r.H) * 2f;         // 아래쪽 (작은 값)
        }

        /// <summary>
        /// 셰이더·VAO 가 이미 바인딩된 상태에서 사각형 1개를 그린다.
        /// 정점 순서는 CCW — 클래스 주석의 와인딩 규약 참고.
        /// </summary>
        private void DrawQuad(float x0, float y0, float x1, float y1)
        {
            float[] v = _verts;

            // 삼각형 1: (좌,상) → (좌,하) → (우,하)
            v[0] = x0; v[1] = y0;
            v[2] = x0; v[3] = y1;
            v[4] = x1; v[5] = y1;

            // 삼각형 2: (우,하) → (우,상) → (좌,상)
            v[6] = x1; v[7] = y1;
            v[8] = x1; v[9] = y0;
            v[10] = x0; v[11] = y0;

            Gl.BindBuffer(BufferTarget.ArrayBuffer, _vbo);
            Gl.BufferSubData(BufferTarget.ArrayBuffer, IntPtr.Zero,
                (uint)(v.Length * sizeof(float)), v);

            Gl.DrawArrays(PrimitiveType.Triangles, 0, 6);
        }

        /// <summary>
        /// UI 는 화면 정렬 2D 쿼드이므로 컬링·깊이 테스트를 끄고 그린다.
        /// 3D 패스가 켜 둔 상태를 그대로 물려받으면 사각형이 잘려 사라진다.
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