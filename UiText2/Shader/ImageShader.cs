using Common;
using OpenGL;

namespace UiText2
{
    /// <summary>텍스처 사각형 셰이더. image(샘플러) × tint(색)를 출력한다.</summary>
    public class ImageShader : ShaderProgramBase
    {
        // ── 상수 ──
        private const string VERTEX_FILE = @"UiText2\Shader\image.vert";   // 버텍스 셰이더 경로
        private const string FRAGMENT_FILE = @"UiText2\Shader\image.frag"; // 프래그먼트 셰이더 경로

        // ── 멤버변수 ──
        private int _location_image; // sampler2D image
        private int _location_tint;  // vec4 tint

        // ── 생성자 ──
        public ImageShader(string projectPath) : base()
        {
            _name = nameof(ImageShader);
            VertFileName = projectPath + VERTEX_FILE;
            FragFileName = projectPath + FRAGMENT_FILE;
            InitCompileShader();
        }

        // ── 공개함수 ──

        /// <summary>샘플러가 읽을 텍스처 유닛 번호를 지정한다(기본 0).</summary>
        public void LoadTextureUnit(int unit)
            => LoadUniform1i(_location_image, unit);

        /// <summary>텍스처에 곱할 색(알파 포함).</summary>
        public void LoadTint(Vertex4f tint)
            => LoadUniform4f(_location_tint, tint);

        // ── 비공개함수 ──

        protected override void BindAttributes()
        {
            BindAttribute(0, "in_position");
            BindAttribute(1, "in_uv");
        }

        protected override void GetAllUniformLocations()
        {
            _location_image = GetUniformLocation("image");
            _location_tint = GetUniformLocation("tint");
        }
    }
}