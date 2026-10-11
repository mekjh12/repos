using Common;
using OpenGL;

namespace UiText2
{
    public class RectShader : ShaderProgram<System.Enum>
    {
        private const string VERTEX_FILE = @"UiText2\rect.vert";
        private const string FRAGMENT_FILE = @"UiText2\rect.frag";

        private int _location_color;

        public RectShader(string projectPath) : base()
        {
            _name = nameof(RectShader);
            VertFileName = projectPath + VERTEX_FILE;
            FragFilename = projectPath + FRAGMENT_FILE;
            InitCompileShader();
        }

        public void LoadColor(Vertex4f color)
            => base.LoadVector(_location_color, color);

        protected override void BindAttributes()
        {
            base.BindAttribute(0, "in_position");
        }

        protected override void GetAllUniformLocations()
        {
            _location_color = base.GetUniformLocation("color");
        }
    }
}