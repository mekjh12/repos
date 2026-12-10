using OpenGL;
using System;

namespace UiText2
{
    /// <summary>
    /// 고정 길이 문자 버퍼와 GPU 버퍼를 소유하는 텍스트 객체.
    /// SetText 는 버퍼 복사와 "다시 만들기" 표시만 한다. (GL 호출 없음)
    /// 메시 생성·업로드는 렌더 직전 EnsureMesh 에서 필요할 때만 일어난다.
    /// 메시는 em 단위(줄 높이 = 1.0)라 글자 크기·화면 비율이 바뀌어도 다시 만들지 않는다.
    /// </summary>
    public class Text : IDisposable
    {
        // ── 멤버변수 ─────────────────────────────────────────────────
        private readonly string _name;                 // 식별 이름
        private string _value;                         // 마지막으로 string 으로 설정된 값
        private readonly int _maxChars;                // 최대 문자 수 (생성 후 고정)
        private float _fontSize;                       // 글자 크기 배율
        private FontFamily _fontFamily;                // 지정한 폰트 (null 이면 Fallback)
        private FontFamily _builtFamily;               // 현재 메시를 만들 때 쓴 폰트 (텍스처 바인딩 기준)
        private Vertex4f _color = new Vertex4f(1f, 1f, 0f, 1f);   // 글자 색
        private bool _dirty = true;                    // true 면 EnsureMesh 가 메시를 다시 만든다
        private float _emWidth;                        // 문자열 advance 합 (em)
        private float _emHeight = 1f;                  // 줄 높이 (em, 1.0)

        internal readonly char[] CharBuffer;           // 최대 maxChars 문자
        internal readonly float[] VertexData;          // maxChars * 6 * 4 floats (x, y, tx, ty)
        internal int CharCount;                        // 실제 사용 중인 문자 수
        internal int ActiveVertexCount;                // 실제 렌더링할 버텍스 수

        private uint _vao;                             // GPU: VAO
        private uint _vbo;                             // GPU: VBO
        private bool _vaoCreated;                      // VAO/VBO 생성 여부
        private readonly uint[] _handle = new uint[1]; // Delete* 용 재사용 배열

        // ── 속성 ─────────────────────────────────────────────────────

        /// <summary>식별 이름</summary>
        public string Name => _name;

        /// <summary>최대 문자 수</summary>
        public int MaxChars => _maxChars;

        /// <summary>글자 크기 배율. uniform 으로 전달되므로 바꿔도 메시를 다시 만들지 않는다.</summary>
        public float FontSize { get => _fontSize; set => _fontSize = value; }

        /// <summary>지정한 폰트. 값이 바뀌면 메시를 다시 만든다. null 이면 FontFamilySet.Fallback 사용.</summary>
        public FontFamily FontFamily
        {
            get => _fontFamily;
            set
            {
                if (ReferenceEquals(_fontFamily, value)) return;
                _fontFamily = value;
                _dirty = true;
            }
        }

        /// <summary>글자 색</summary>
        public Vertex4f Color { get => _color; set => _color = value; }

        /// <summary>마지막으로 string 으로 설정된 값. char[] 로 갱신한 경우 최신이 아닐 수 있다.</summary>
        public string Value { get => _value; set => _value = value; }

        /// <summary>메시를 만들 때 쓴 폰트. 렌더러는 이 폰트의 텍스처를 바인딩한다.</summary>
        public FontFamily BuiltFamily => _builtFamily;

        /// <summary>문자열의 가로 길이 (em). 마지막 EnsureMesh 이후 유효.</summary>
        public float EmWidth { get => _emWidth; internal set => _emWidth = value; }

        /// <summary>줄 높이 (em). 항상 1.0.</summary>
        public float EmHeight { get => _emHeight; internal set => _emHeight = value; }

        /// <summary>메시를 다시 만들어야 하는지 여부</summary>
        public bool IsDirty => _dirty;

        /// <summary>GPU VAO 핸들 (EnsureMesh 이후 유효)</summary>
        public uint VAO => _vao;

        /// <summary>부모 영역 안에서의 위치 (0~1, Y top-down)</summary>
        public Vertex2f Position { get; set; } = new Vertex2f(0f, 0f);

        /// <summary>표시 여부</summary>
        public bool IsVisible { get; set; } = true;

        /// <summary>알파 배율 (색상 알파에 곱해진다)</summary>
        public float Alpha { get; set; } = 1.0f;

        /// <summary>[호환] 단위가 em 으로 바뀌었다. EmWidth 를 쓸 것.</summary>
        [Obsolete("EmWidth 를 사용하세요. 단위가 em 으로 바뀌었습니다.")]
        public float Width => _emWidth;

        /// <summary>[호환] 단위가 em 으로 바뀌었다. EmHeight 를 쓸 것.</summary>
        [Obsolete("EmHeight 를 사용하세요. 단위가 em 으로 바뀌었습니다.")]
        public float Height => _emHeight;

        // ── 생성자 ───────────────────────────────────────────────────

        /// <summary>maxChars 를 확정하고 문자·정점 버퍼를 단 한 번 할당한다.</summary>
        public Text(string name, int maxChars = 64, float fontSize = 1.0f)
        {
            _name = name;
            _maxChars = maxChars;
            _fontSize = fontSize;
            _value = "";
            CharBuffer = new char[maxChars];
            VertexData = new float[maxChars * 6 * 4];   // 6 verts × stride 4
        }

        // ── 공개함수 ─────────────────────────────────────────────────

        /// <summary>string 을 내부 char[] 버퍼에 복사하고 다시 만들기 표시를 한다. (GL 호출 없음)</summary>
        public void SetText(string text)
        {
            if (text == null) text = string.Empty;

            int len = Math.Min(text.Length, _maxChars);
            if (len > 0) text.CopyTo(0, CharBuffer, 0, len);
            CharCount = len;
            _value = text;
            _dirty = true;
        }

        /// <summary>char[] 를 내부 버퍼에 복사하고 다시 만들기 표시를 한다. string 할당 없음.</summary>
        public void SetText(char[] source, int length)
        {
            if (source == null) return;

            int len = length < 0 ? 0 : Math.Min(length, Math.Min(_maxChars, source.Length));
            if (len > 0) Array.Copy(source, 0, CharBuffer, 0, len);
            CharCount = len;
            // _value 는 의도적으로 갱신하지 않는다 (string 할당 회피)
            _dirty = true;
        }

        /// <summary>[호환] boundsH 는 무시한다. 크기는 렌더 시점의 기준 높이로 결정된다.</summary>
        [Obsolete("boundsH 는 더 이상 쓰지 않습니다. SetText(string) 을 사용하세요.")]
        public void SetText(string text, float boundsH)
        {
            SetText(text);
        }

        /// <summary>[호환] boundsH 는 무시한다.</summary>
        [Obsolete("boundsH 는 더 이상 쓰지 않습니다. SetText(char[], int) 를 사용하세요.")]
        public void SetText(char[] source, int length, float boundsH)
        {
            SetText(source, length);
        }

        /// <summary>CharBuffer 를 외부에서 직접 고친 경우 등에 메시를 다시 만들도록 표시한다.</summary>
        public void MarkDirty()
        {
            _dirty = true;
        }

        /// <summary>
        /// 그릴 수 있는 상태로 만든다. 다시 만들기 표시가 있거나 폰트가 바뀐 경우에만
        /// FillText 와 GPU 업로드를 수행한다. 그릴 정점이 있으면 true.
        /// 반드시 GL 스레드에서 호출한다.
        /// </summary>
        public bool EnsureMesh()
        {
            FontFamily family = _fontFamily ?? FontFamilySet.Fallback;
            if (family == null || !family.IsValid) return false;

            if (_dirty || !ReferenceEquals(family, _builtFamily))
            {
                family.BuildMesh(this);
                _builtFamily = family;
                _dirty = false;
                UiDebugStats.CountMeshRebuild();
            }

            return ActiveVertexCount > 0;
        }

        /// <summary>VAO/VBO 를 최초 1회 만들고 이후에는 BufferSubData 로 갱신한다.</summary>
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

                // layout(location=0) position  (x, y)  — em 단위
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
            _dirty = true;   // 다시 쓰면 VAO 부터 새로 만들도록
        }
    }
}