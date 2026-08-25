using Common;
using OpenGL;

namespace Renderer
{
    public class GaussianBlurShader : ShaderProgramBase
    {
        const string VERT = @"\Renderer\Atmosphere\cloudComposite.vert"; // 기존 vert 재사용
        const string FRAG = @"\Renderer\Atmosphere\gaussianBlur.frag";

        private int loc_cloudTex;
        private int loc_texelSize;
        private int loc_horizontal;

        public GaussianBlurShader(string projectPath) : base()
        {
            _name = nameof(GaussianBlurShader);
            VertFileName = projectPath + VERT;
            FragFileName = projectPath + FRAG;
            InitCompileShader();
        }

        protected override void BindAttributes() { }

        protected override void GetAllUniformLocations()
        {
            loc_cloudTex = GetUniformLocation("uCloudTex");
            loc_texelSize = GetUniformLocation("uTexelSize");
            loc_horizontal = GetUniformLocation("uHorizontal");
        }

        public void LoadCloudTex(uint texId)
        {
            Gl.Uniform1(loc_cloudTex, 0);
            Gl.ActiveTexture(TextureUnit.Texture0);
            Gl.BindTexture(TextureTarget.Texture2d, texId);
        }

        public void LoadTexelSize(float w, float h)
        {
            Gl.Uniform2(loc_texelSize, 1.0f / w, 1.0f / h);
        }

        public void LoadHorizontal(bool horizontal)
        {
            Gl.Uniform1(loc_horizontal, horizontal ? 1 : 0);
        }
    }
}