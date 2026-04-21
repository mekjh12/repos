using Common;
using Common.Abstractions;
using OpenGL;

namespace Shader
{
    /// <summary>
    /// 정적 셰이더 프로그램을 관리하는 클래스입니다.
    /// MVP 변환과 다중 텍스처 렌더링을 지원하며, 조명/포그 계산은 수행하지 않습니다.
    /// </summary>
    public class StaticShader : ShaderProgramBase
    {
        const string VERTEX_FILE = @"\Shader\StaticShader\static.vert";
        const string FRAGMENT_FILE = @"\Shader\StaticShader\static.frag";

        private const int MAX_TEXTURES = 32;

        private int loc_mvp;
        private int loc_textureCount;
        private int[] loc_textures;

        public StaticShader(string projectPath) : base()
        {
            _name = this.GetType().Name;
            VertFileName = projectPath + VERTEX_FILE;
            FragFileName = projectPath + FRAGMENT_FILE;
            InitCompileShader();
        }

        protected override void BindAttributes()
        {
            BindAttribute(0, "position");
            BindAttribute(1, "textureCoords");
            BindAttribute(2, "normal");
            BindAttribute(3, "materialID");
        }

        protected override void GetAllUniformLocations()
        {
            loc_mvp = GetUniformLocation("mvp");
            loc_textureCount = GetUniformLocation("textureCount");

            loc_textures = new int[MAX_TEXTURES];
            for (int i = 0; i < MAX_TEXTURES; i++)
            {
                loc_textures[i] = GetUniformLocation($"textures[{i}]");
            }
        }

        /// <summary>MVP 행렬 로드</summary>
        public void LoadMVP(in Matrix4x4f matrix) => LoadUniformMatrix4(loc_mvp, matrix);

        /// <summary>
        /// 텍스처 배열을 GPU에 바인딩하고 유니폼에 로드합니다.
        /// </summary>
        /// <param name="textureIDs">바인딩할 텍스처 ID 배열</param>
        public void LoadTextureArray(uint[] textureIDs)
        {
            int count = System.Math.Min(textureIDs.Length, MAX_TEXTURES);
            Gl.Uniform1(loc_textureCount, count);

            for (int i = 0; i < count; i++)
            {
                Gl.ActiveTexture(TextureUnit.Texture0 + i);
                Gl.BindTexture(TextureTarget.Texture2d, textureIDs[i]);
                Gl.Uniform1(loc_textures[i], i);
            }
        }
    }
}