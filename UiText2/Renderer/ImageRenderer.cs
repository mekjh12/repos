using Common;
using OpenGL;
using System;

namespace UiText2
{
    /// <summary>
    /// 화면 정규화 좌표(0~1, Y top-down) 기준으로 텍스처 사각형을 그린다. RectRenderer 와 같은 구조.
    /// 정점은 CCW 순서(RectRenderer 와 동일), 버텍스 배열·핸들 배열은 필드로 재사용(할당 없음).
    /// 인스턴스는 Shared 하나로 공유한다. 텍스처 바인딩은 복원하지 않는다.
    /// UV 는 위쪽이 v=0 (LoaderFont.LoadTexture 가 비트맵 첫 줄을 첫 행으로 올린다).
    /// </summary>
    internal sealed class ImageRenderer : IDisposable
    {
        // ── 상수 ──
        private const int FLOATS_PER_VERTEX = 4; // x, y, u, v
        private const int VERTEX_COUNT = 6;      // 삼각형 2개

        // ── 멤버변수 ──
        private static ImageRenderer _shared;                                           // 공용 인스턴스
        private uint _vao;                                                              // 정점 배열 객체
        private uint _vbo;                                                              // 정점 버퍼
        private readonly ImageShader _shader;                                           // 이미지 셰이더 (ShaderManager 소유)
        private readonly float[] _verts = new float[VERTEX_COUNT * FLOATS_PER_VERTEX];  // 재사용 버텍스 버퍼
        private readonly uint[] _handle = new uint[1];                                  // 삭제용 재사용 배열

        // ── 속성 ──

        /// <summary>프로세스 공용 인스턴스. 호출자가 Dispose 하지 말 것.</summary>
        public static ImageRenderer Shared { get { return _shared ?? (_shared = new ImageRenderer()); } }

        // ── 생성자 ──
        public ImageRenderer()
        {
            if (!ShaderManager.Instance.HasShader(nameof(ImageShader)))
                ShaderManager.Instance.AddShader(new ImageShader(TextGLConfig.ProjectPath));

            _shader = ShaderManager.Instance.GetShader<ImageShader>();
            if (_shader == null)
                Console.WriteLine("[TextGL] ImageShader 를 가져오지 못했습니다. 이미지가 그려지지 않습니다.");

            int stride = FLOATS_PER_VERTEX * sizeof(float);

            _vao = Gl.GenVertexArray();
            Gl.BindVertexArray(_vao);
            _vbo = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.ArrayBuffer, _vbo);
            Gl.BufferData(BufferTarget.ArrayBuffer, (uint)(VERTEX_COUNT * stride),
                IntPtr.Zero, BufferUsage.DynamicDraw);

            // 0: in_position (x, y)
            Gl.EnableVertexAttribArray(0);
            Gl.VertexAttribPointer(0, 2, VertexAttribType.Float, false, stride, IntPtr.Zero);
            // 1: in_uv (u, v)
            Gl.EnableVertexAttribArray(1);
            Gl.VertexAttribPointer(1, 2, VertexAttribType.Float, false, stride, new IntPtr(2 * sizeof(float)));

            Gl.BindVertexArray(0);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, 0);
        }

        // ── 공개함수 ──

        /// <summary>texture 를 rect(0~1) 에 tint 를 곱해 그린다. texture 0, 완전 투명, 크기 0 이면 생략.</summary>
        public void Draw(Rect rect, uint texture, Vertex4f tint)
        {
            if (_shader == null) return;
            if (texture == 0) return;
            if (tint.w <= 0f) return;
            if (rect.W <= 0f || rect.H <= 0f) return;

            float x0, y0, x1, y1;
            ToNdc(rect, out x0, out y0, out x1, out y1);

            bool ownState = !UiRenderState.IsActive;
            if (ownState) UiRenderState.Begin();

            _shader.Bind();
            _shader.LoadTextureUnit(0);
            _shader.LoadTint(tint);

            Gl.ActiveTexture(TextureUnit.Texture0);
            Gl.BindTexture(TextureTarget.Texture2d, texture);
            Gl.BindVertexArray(_vao);

            DrawQuad(x0, y0, x1, y1);

            Gl.BindVertexArray(0);
            _shader.Unbind();

            if (ownState) UiRenderState.End();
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

        // ── 비공개함수 ──

        /// <summary>셰이더·VAO·텍스처가 바인딩된 상태에서 사각형 1개를 그린다. 정점 순서는 CCW.</summary>
        private void DrawQuad(float x0, float y0, float x1, float y1)
        {
            float[] v = _verts;

            // 삼각형 1: (좌,상) → (좌,하) → (우,하)
            v[0] = x0; v[1] = y0; v[2] = 0f; v[3] = 0f;
            v[4] = x0; v[5] = y1; v[6] = 0f; v[7] = 1f;
            v[8] = x1; v[9] = y1; v[10] = 1f; v[11] = 1f;

            // 삼각형 2: (우,하) → (우,상) → (좌,상)
            v[12] = x1; v[13] = y1; v[14] = 1f; v[15] = 1f;
            v[16] = x1; v[17] = y0; v[18] = 1f; v[19] = 0f;
            v[20] = x0; v[21] = y0; v[22] = 0f; v[23] = 0f;

            Gl.BindBuffer(BufferTarget.ArrayBuffer, _vbo);
            Gl.BufferSubData(BufferTarget.ArrayBuffer, IntPtr.Zero,
                (uint)(v.Length * sizeof(float)), v);

            UiDebugStats.CountDrawCall();
            Gl.DrawArrays(PrimitiveType.Triangles, 0, VERTEX_COUNT);
        }

        // ── 정적함수 ──

        /// <summary>앱 종료 시 한 번만 호출.</summary>
        public static void DisposeShared()
        {
            if (_shared != null)
                _shared.Dispose();
            _shared = null;
        }

        /// <summary>0~1 (Y top-down) → NDC</summary>
        private static void ToNdc(Rect r, out float x0, out float y0, out float x1, out float y1)
        {
            x0 = r.X * 2f - 1f;
            x1 = (r.X + r.W) * 2f - 1f;
            y0 = 1f - r.Y * 2f;                 // 위쪽 (큰 값)
            y1 = 1f - (r.Y + r.H) * 2f;         // 아래쪽 (작은 값)
        }
    }
}