using Common;
using OpenGL;

namespace UiText2
{
    /// <summary>
    /// 단색 사각형 셰이더. color uniform 하나만 받는다.
    /// </summary>
    public class RectShader : ShaderProgramBase
    {
        private const string VERTEX_FILE = @"UiText2\Shader\rect.vert";     // 버텍스 셰이더 경로
        private const string FRAGMENT_FILE = @"UiText2\Shader\rect.frag";   // 프래그먼트 셰이더 경로

        private int _location_color;   // vec4 color

        public RectShader(string projectPath) : base()
        {
            _name = nameof(RectShader);
            VertFileName = projectPath + VERTEX_FILE;
            FragFileName = projectPath + FRAGMENT_FILE;
            InitCompileShader();
        }

        public void LoadColor(Vertex4f color)
            => LoadUniform4f(_location_color, color);

        protected override void BindAttributes()
        {
            BindAttribute(0, "in_position");
        }

        protected override void GetAllUniformLocations()
        {
            _location_color = GetUniformLocation("color");
        }
    }
}