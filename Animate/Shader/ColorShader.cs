using Common;
using OpenGL;

namespace Animate
{
    /// <summary>
    /// 단색 셰이더 (점·선 등 디버그 도형용). uniform: mat4 mvp, vec4 color.
    /// ShaderProgramBase 방식: uniform 위치를 int 로 한 번만 캐시하고, 값은 Load* 메서드로 바로 올린다.
    /// (이전 ShaderProgram&lt;UNIFORM_NAME&gt; 방식은 열거형 키·행렬·색이 object 로 박싱되어 매 프레임 할당이 생겼다.)
    /// </summary>
    public class ColorShader : ShaderProgramBase
    {
        const string VERTEX_FILE = @"\Shader\ColorShader\color.vert";
        const string FRAGMENT_FILE = @"\Shader\ColorShader\color.frag";

        // ── uniform 위치 ─────────────────────────────────────
        private int loc_mvp;
        private int loc_color;

        public ColorShader(string projectPath) : base()
        {
            _name = this.GetType().Name;
            VertFileName = projectPath + VERTEX_FILE;
            FragFileName = projectPath + FRAGMENT_FILE;
            InitCompileShader();
        }

        protected override void GetAllUniformLocations()
        {
            loc_mvp = GetUniformLocation("mvp");
            loc_color = GetUniformLocation("color");
        }

        protected override void BindAttributes()
        {
            base.BindAttribute(0, "position");
        }

        /// <summary>mat4 mvp. 셰이더가 Bind() 된 상태에서 호출한다.</summary>
        public void LoadMvp(in Matrix4x4f mvp)
            => LoadUniformMatrix4(loc_mvp, mvp);

        /// <summary>vec4 color (RGBA).</summary>
        public void LoadColor(Vertex4f color)
            => LoadUniform4f(loc_color, color);
    }
}