using Common;
using OpenGL;

namespace Renderer
{
    public class CloudCompositeShader : ShaderProgramBase
    {
        const string VERT = @"\Renderer\Atmosphere\cloudComposite.vert";
        const string FRAG = @"\Renderer\Atmosphere\cloudComposite.frag";

        private int loc_cloudTex;
        private int loc_cloudDepthTex;  // ★ 추가
        private int loc_sceneDepth;
        private int loc_oversampleFactor;

        public CloudCompositeShader(string projectPath) : base()
        {
            _name = nameof(CloudCompositeShader);
            VertFileName = projectPath + VERT;
            FragFileName = projectPath + FRAG;
            InitCompileShader();
        }

        protected override void BindAttributes() { }

        protected override void GetAllUniformLocations()
        {
            loc_cloudTex = GetUniformLocation("uCloudTex");
            loc_cloudDepthTex = GetUniformLocation("uCloudDepthTex");  // ★
            loc_sceneDepth = GetUniformLocation("uSceneDepth");
            loc_oversampleFactor = GetUniformLocation("uOversampleFactor");
        }

        public void LoadOversampleFactor(float factor)
        {
            Gl.Uniform1(loc_oversampleFactor, factor);
        }

        public void LoadCloudTex(uint texId)
        {
            Gl.Uniform1(loc_cloudTex, 0);
            Gl.ActiveTexture(TextureUnit.Texture0);
            Gl.BindTexture(TextureTarget.Texture2d, texId);
        }

        public void LoadCloudDepthTex(uint texId)  // ★ 추가
        {
            Gl.Uniform1(loc_cloudDepthTex, 1);
            Gl.ActiveTexture(TextureUnit.Texture1);
            Gl.BindTexture(TextureTarget.Texture2d, texId);
        }

        public void LoadSceneDepth(uint texId)
        {
            Gl.Uniform1(loc_sceneDepth, 2);
            Gl.ActiveTexture(TextureUnit.Texture2);
            Gl.BindTexture(TextureTarget.Texture2d, texId);
        }
    }
}