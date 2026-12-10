using OpenGL;
using System;

namespace UiText2
{
    /// <summary>
    /// 텍스처 아틀라스 ID 와 TextMeshCreator 를 묶는다.
    /// </summary>
    public class FontFamily : IDisposable
    {
        // ── 멤버변수 ─────────────────────────────────────────────────
        private uint _textureAtlas;                        // GL 텍스처 핸들
        private readonly TextMeshCreator _textMeshCreator; // 글리프 → 메시 변환기
        private readonly uint[] _handle = new uint[1];     // Delete* 용 재사용 배열

        // ── 속성 ─────────────────────────────────────────────────────

        /// <summary>GL 텍스처 핸들. 0 이면 유효하지 않다.</summary>
        public uint TextureAtlas => _textureAtlas;

        /// <summary>폰트가 정상적으로 로드되어 그릴 수 있는지 여부</summary>
        public bool IsValid => _textureAtlas != 0 && _textMeshCreator.IsValid;

        // ── 생성자 ───────────────────────────────────────────────────

        /// <summary>aspectRatio 는 호환을 위해 받기만 하고 쓰지 않는다.</summary>
        public FontFamily(uint textureAtlas, string fontMetaFile, float aspectRatio)
        {
            _textureAtlas = textureAtlas;
            _textMeshCreator = new TextMeshCreator(fontMetaFile, aspectRatio);
        }

        // ── 공개함수 ─────────────────────────────────────────────────

        /// <summary>text 의 메시를 만들고 GPU 에 업로드한다. Text.EnsureMesh 가 호출한다.</summary>
        internal void BuildMesh(Text text)
        {
            _textMeshCreator.FillText(text);
            text.UploadToGPU();
        }

        /// <summary>[호환] 메시를 다시 만들도록 표시만 한다. 실제 생성은 렌더 직전에 일어난다.</summary>
        [Obsolete("Text.EnsureMesh 가 렌더 직전에 처리합니다. 호출할 필요가 없습니다.")]
        public void Apply(Text text, float boundsH = 1.0f)
        {
            if (text != null) text.MarkDirty();
        }

        public void Dispose()
        {
            if (_textureAtlas == 0) return;
            _handle[0] = _textureAtlas;
            Gl.DeleteTextures(_handle);
            _textureAtlas = 0;
        }
    }
}