using OpenGL;
using System;

namespace UiText2
{
    /// <summary>
    /// 고정 길이 문자 버퍼와 GPU 버퍼를 소유하는 텍스트 객체.
    /// 생성 시 maxChars를 결정하며, 이후 SetText 호출만으로 힙 할당 없이 갱신된다.
    /// </summary>
    public class Text : IDisposable
    {
        // ── 식별 / 설정 ──────────────────────────────────────────────
        private readonly string _name;
        private string _value;
        private readonly int _maxChars;
        private float _fontSize;
        private FontFamily _fontFamily;
        private Vertex4f _color = new Vertex4f(1f, 1f, 0f, 1f);

        // ── 고정 버퍼 (힙 1회 할당) ──────────────────────────────────
        // 문자 1개 = 삼각형 2개 = 버텍스 6개, stride = (x,y,tx,ty) = 4 float
        internal readonly char[] CharBuffer;   // 최대 maxChars 문자
        internal readonly float[] VertexData;   // maxChars * 6 * 4 floats (interleaved)
        internal int CharCount;     // 실제 사용 중인 문자 수
        internal int ActiveVertexCount; // 실제 렌더링할 버텍스 수

        // ── GPU 리소스 ────────────────────────────────────────────────
        private uint _vao;
        private uint _vbo;
        private bool _vaoCreated;
        private readonly uint[] _handle = new uint[1];   // Delete* 용 재사용 배열

        // ── 바운딩 박스 ───────────────────────────────────────────────
        private float _width;
        private float _height;

        // ── 속성 ─────────────────────────────────────────────────────
        public string Name => _name;
        public int MaxChars => _maxChars;
        public float FontSize { get => _fontSize; set => _fontSize = value; }
        public FontFamily FontFamily { get => _fontFamily; set => _fontFamily = value; }
        public Vertex4f Color { get => _color; set => _color = value; }
        public float Width => _width;
        public float Height => _height;
        public uint VAO => _vao;
        public Vertex2f Position { get; set; } = new Vertex2f(0f, 0f);
        public bool IsVisible { get; set; } = true;
        public float Alpha { get; set; } = 1.0f;

        /// <summary>
        /// 마지막으로 string 으로 설정된 값.
        /// char[] 오버로드로 갱신한 경우에는 최신이 아닐 수 있다. (string 할당 회피)
        /// </summary>
        public string Value { get => _value; set => _value = value; }

        // ─────────────────────────────────────────────────────────────
        //  생성자: 여기서 maxChars를 확정하고 버퍼를 단 한 번 할당한다.
        // ─────────────────────────────────────────────────────────────
        public Text(string name, int maxChars = 64, float fontSize = 1.0f)
        {
            _name = name;
            _maxChars = maxChars;
            _fontSize = fontSize;
            _value = "";
            CharBuffer = new char[maxChars];
            VertexData = new float[maxChars * 6 * 4]; // 6 verts × stride 4
        }

        // ─────────────────────────────────────────────────────────────
        //  문자열 설정 (힙 할당 없음)
        // ─────────────────────────────────────────────────────────────

        /// <summary>
        /// string을 받아 내부 char[] 버퍼에 복사하고 메시를 다시 만든다.
        /// boundsH 는 소속 컨트롤의 높이 비율. 미지정 시 화면 전체(1.0) 기준.
        /// </summary>
        public void SetText(string text, float boundsH = 1.0f)
        {
            if (text == null) text = string.Empty;

            int len = Math.Min(text.Length, _maxChars);
            if (len > 0) text.CopyTo(0, CharBuffer, 0, len);
            CharCount = len;
            _value = text;

            _fontFamily?.Apply(this, boundsH);
        }

        /// <summary>
        /// char[] 를 직접 받아 갱신한다. string 을 만들지 않으므로
        /// 매 프레임 바뀌는 숫자 라벨 등에 쓰기 좋다. (완전 무할당)
        /// </summary>
        public void SetText(char[] source, int length, float boundsH = 1.0f)
        {
            if (source == null) return;

            int len = length < 0 ? 0 : Math.Min(length, _maxChars);
            if (len > 0) Array.Copy(source, 0, CharBuffer, 0, len);
            CharCount = len;
            // _value 는 의도적으로 갱신하지 않는다 (string 할당 회피)

            _fontFamily?.Apply(this, boundsH);
        }

        // TextMeshCreator가 설정
        internal float BoundsWidth { set => _width = value; }
        internal float BoundsHeight { set => _height = value; }

        // ─────────────────────────────────────────────────────────────
        //  GPU 업로드: VAO/VBO 최초 1회 생성, 이후엔 SubData만 호출
        // ─────────────────────────────────────────────────────────────
        public void UploadToGPU()
        {
            if (ActiveVertexCount == 0) return;

            int stride = 4 * sizeof(float);
            uint dataSize = (uint)(ActiveVertexCount * 4 * sizeof(float));

            if (!_vaoCreated)
            {
                // ── VAO / VBO 생성 (최초 1회) ──
                _vao = Gl.GenVertexArray();
                Gl.BindVertexArray(_vao);

                _vbo = Gl.GenBuffer();
                Gl.BindBuffer(BufferTarget.ArrayBuffer, _vbo);

                // 최대 크기로 버퍼 공간을 먼저 예약한다 (DynamicDraw).
                Gl.BufferData(BufferTarget.ArrayBuffer,
                              (uint)(VertexData.Length * sizeof(float)),
                              IntPtr.Zero,
                              BufferUsage.DynamicDraw);

                // layout(location=0) position  (x, y)
                Gl.EnableVertexAttribArray(0);
                Gl.VertexAttribPointer(0, 2, VertexAttribType.Float, false, stride, IntPtr.Zero);

                // layout(location=1) texCoords (tx, ty)
                Gl.EnableVertexAttribArray(1);
                Gl.VertexAttribPointer(1, 2, VertexAttribType.Float, false, stride,
                                       (IntPtr)(2 * sizeof(float)));

                Gl.BindVertexArray(0);
                _vaoCreated = true;
            }

            // ── 데이터만 갱신 (재할당 없음) ──
            Gl.BindBuffer(BufferTarget.ArrayBuffer, _vbo);
            Gl.BufferSubData(BufferTarget.ArrayBuffer, IntPtr.Zero, dataSize, VertexData);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, 0);
        }

        // ─────────────────────────────────────────────────────────────
        //  정리
        // ─────────────────────────────────────────────────────────────
        public void Dispose()
        {
            if (!_vaoCreated) return;

            _handle[0] = _vao;
            Gl.DeleteVertexArrays(_handle);

            _handle[0] = _vbo;
            Gl.DeleteBuffers(_handle);

            _vao = 0;
            _vbo = 0;
            _vaoCreated = false;
        }
    }
}