using Common;
using OpenGL;

namespace Renderer
{
    /// <summary>
    /// 저해상도 구름을 화면의 하늘 픽셀에 덮는 셰이더.
    /// ! 구름색에는 알파가 이미 곱해져 있다. 블렌딩은 `One, OneMinusSrcAlpha` 로 한다
    /// </summary>
    public class CloudCompositeShader : ShaderProgramBase
    {
        const string VERT = @"\Renderer\Atmosphere\cloudComposite.vert";
        const string FRAG = @"\Renderer\Atmosphere\cloudComposite.frag";

        private int loc_cloudTex;           // uCloudTex
        private int loc_sceneDepth;         // uSceneDepth
        private int loc_oversampleFactor;   // uOversampleFactor

        public CloudCompositeShader(string projectPath) : base()
        {
            _name = nameof(CloudCompositeShader);
            VertFileName = projectPath + VERT;
            FragFileName = projectPath + FRAG;
            InitCompileShader();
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

        public void LoadSceneDepth(uint texId)
        {
            Gl.Uniform1(loc_sceneDepth, 1);
            Gl.ActiveTexture(TextureUnit.Texture1);
            Gl.BindTexture(TextureTarget.Texture2d, texId);
        }

        protected override void BindAttributes() { }

        protected override void GetAllUniformLocations()
        {
            loc_cloudTex = GetUniformLocation("uCloudTex");
            loc_sceneDepth = GetUniformLocation("uSceneDepth");
            loc_oversampleFactor = GetUniformLocation("uOversampleFactor");
        }
    }
}