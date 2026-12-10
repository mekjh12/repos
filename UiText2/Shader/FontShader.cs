using Common;
using OpenGL;

namespace UiText2
{
    /// <summary>
    /// 글자 렌더링 셰이더.
    /// translation(텍스트 원점, 0~1 화면 좌표)과 scale(em 당 화면 크기), colour 를 uniform 으로 받는다.
    /// </summary>
    public class FontShader : ShaderProgramBase
    {
        private const string VERTEX_FILE = @"UiText2\Shader\font.vert";     // 버텍스 셰이더 경로
        private const string FRAGMENT_FILE = @"UiText2\Shader\font.frag";   // 프래그먼트 셰이더 경로

        private int _location_colour;        // vec4 colour
        private int _location_translation;   // vec2 translation
        private int _location_scale;         // vec2 scale

        public FontShader(string projectPath) : base()
        {
            _name = nameof(FontShader);
            VertFileName = projectPath + VERTEX_FILE;
            FragFileName = projectPath + FRAGMENT_FILE;
            InitCompileShader();
        }

        public void LoadColour(Vertex4f colour)
            => LoadUniform4f(_location_colour, colour);

        public void LoadTranslation(Vertex2f translation)
            => LoadUniform2f(_location_translation, translation);

        public void LoadScale(Vertex2f scale)
            => LoadUniform2f(_location_scale, scale);

        protected override void BindAttributes()
        {
            BindAttribute(0, "in_position");
            BindAttribute(1, "textureCoords");
        }

        protected override void GetAllUniformLocations()
        {
            _location_colour = GetUniformLocation("colour");
            _location_translation = GetUniformLocation("translation");
            _location_scale = GetUniformLocation("scale");
        }
    }
}