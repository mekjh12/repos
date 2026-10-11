using OpenGL;
using System;

namespace UiText2
{
    /// <summary>
    /// 텍스처 아틀라스 ID 와 TextMeshCreator 를 묶는다.
    /// </summary>
    public class FontFamily : IDisposable
    {
        private uint _textureAtlas;
        private readonly TextMeshCreator _textMeshCreator;
        private readonly uint[] _handle = new uint[1];

        /// <summary>GL 텍스처 핸들. 0 이면 유효하지 않다.</summary>
        public uint TextureAtlas => _textureAtlas;

        public FontFamily(uint textureAtlas, string fontMetaFile, float aspectRatio)
        {
            _textureAtlas = textureAtlas;
            _textMeshCreator = new TextMeshCreator(fontMetaFile, aspectRatio);
        }

        /// <summary>
        /// Text 의 CharBuffer 를 읽어 VertexData 를 채우고 GPU 에 업로드한다.
        /// SetText 로 내용을 바꾼 후 이 메서드를 호출하면 된다. (힙 할당 없음)
        /// </summary>
        public void Apply(Text text, float boundsH = 1.0f)
        {
            _textMeshCreator.FillText(text, boundsH);
            text.UploadToGPU();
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