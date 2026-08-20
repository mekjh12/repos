using Common;
using OpenGL;

namespace Renderer
{
    /// <summary>
    /// 텍스처를 현재 뷰포트 전체에 출력하는 디버그용 셰이더.
    /// Gl.Viewport()로 영역을 지정한 뒤 DrawArrays(6)으로 호출.
    /// VAO 불필요 (gl_VertexID 사용).
    /// </summary>
    public class DebugTextureShader : ShaderProgramBase
    {
        const string VERT = @"\Renderer\Water\debug_texture.vert";
        const string FRAG = @"\Renderer\Water\debug_texture.frag";

        private int loc_tex;
        private int loc_alpha;

        public DebugTextureShader(string projectPath) : base()
        {
            _name = nameof(DebugTextureShader);
            VertFileName = projectPath + VERT;
            FragFileName = projectPath + FRAG;
            InitCompileShader();
        }

        protected override void BindAttributes() { }  // gl_VertexID 사용 → 불필요

        protected override void GetAllUniformLocations()
        {
            loc_tex = GetUniformLocation("uTex");
            loc_alpha = GetUniformLocation("uAlpha");
        }

        public void LoadTexture(uint texId, int unit = 0)
        {
            Gl.Uniform1(loc_tex, unit);
            Gl.ActiveTexture(TextureUnit.Texture0 + unit);
            Gl.BindTexture(TextureTarget.Texture2d, texId);
        }

        public void LoadAlpha(float alpha)
            => Gl.Uniform1(loc_alpha, alpha);
    }
}