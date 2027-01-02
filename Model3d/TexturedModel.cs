using Common.Abstractions;

namespace Model3d
{
    public class TexturedModel : RawModel3d
    {
        private Texture _texture;
        private Texture.TextureMapType _textureType;

        public Texture.TextureMapType TextureMapType
        {
            get => _textureType;
            set => _textureType = value;
        }

        /// <summary>모델 파일에 적힌 재질의 이름. 옷을 입었을 때 가릴 몸의 묶음을 고르는 데 쓴다 (null = 없음)</summary>
        public string MaterialName { get; set; }

        /// <summary>스키닝이 읽는 정점 속성을 이 VAO 에 이미 켜 두었는가. 그릴 때마다 다시 켜지 않으려는 것이다</summary>
        public bool IsSkinReady { get; set; }

        public Texture Texture
        {
            get => _texture;
        }

        public Texture.TextureMapType RemoveMap
        {
            set => _textureType &= ~value;
        }

        public Texture.TextureMapType AppendMap
        {
            set => _textureType |= value;
        }

        public Texture.TextureMapType AttachMap
        {
            set => _textureType = value;
        }

        public TexturedModel(RawModel3d model, Texture texture): base(model.VAO, model.Vertices)
        {
            _texture = texture;
            _ibo = model.IBO;
            _indexCount = model.IndexCount;
            _vertexCount = model.VertexCount;
            _obb = model.OBB;
            _aabb = model.AABB;

            if (texture != null)
                _textureType = texture.TextureType;
        }

        public void SetTexture(Texture texture)
        {
            _texture = texture;
        }
    }
}
