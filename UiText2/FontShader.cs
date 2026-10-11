using Common;
using OpenGL;
using System;

namespace UiText2
{
    public class FontShader : ShaderProgram<Enum>
    {
        private const string VERTEX_FILE = @"UiText2\font.vert";
        private const string FRAGMENT_FILE = @"UiText2\font.frag";

        private int _location_colour;
        private int _location_translation;

        public FontShader(string projectPath) : base()
        {
            _name = nameof(FontShader);
            VertFileName = projectPath + VERTEX_FILE;
            FragFilename = projectPath + FRAGMENT_FILE;
            InitCompileShader();
        }

        public void LoadColour(Vertex4f colour)
            => base.LoadVector(_location_colour, colour);

        public void LoadTranslation(Vertex2f translation)
            => base.LoadVector(_location_translation, translation);

        protected override void BindAttributes()
        {
            base.BindAttribute(0, "in_position");
            base.BindAttribute(1, "textureCoords");
        }

        protected override void GetAllUniformLocations()
        {
            _location_colour = base.GetUniformLocation("colour");
            _location_translation = base.GetUniformLocation("translation");
        }
    }
}