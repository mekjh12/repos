using Common;
using OpenGL;

namespace Animate
{
    /// <summary>
    /// 여러 사람을 한 번에 그리는 스키닝 셰이더. `CrowdRenderer` 가 쓴다
    /// > 뼈와 물감은 버퍼에서 읽는다. `Load*` 는 `Bind()` 한 상태에서 부른다
    /// </summary>
    public sealed class CrowdShader : ShaderProgramBase
    {
        private const string VERTEX_FILE = @"\Animate\Shader\crowd.vert";      // 정점 셰이더 경로
        private const string FRAGMENT_FILE = @"\Animate\Shader\crowd.frag";    // 프래그먼트 셰이더 경로

        private int _locVP;             // mat4 vp
        private int _locFirstPart;      // int firstPart
        private int _locDiffuseMap;     // sampler2D diffuseMap

        /// <summary>셰이더를 읽고 컴파일한다 (GL 컨텍스트 필요)</summary>
        /// <param name="projectPath">솔루션 폴더</param>
        public CrowdShader(string projectPath) : base()
        {
            _name = GetType().Name;
            VertFileName = projectPath + VERTEX_FILE;
            FragFileName = projectPath + FRAGMENT_FILE;
            InitCompileShader();
        }

        /// <summary>뷰-투영 행렬</summary>
        public void LoadVPMatrix(in Matrix4x4f vp) => LoadUniformMatrix4(_locVP, vp);

        /// <summary>이번에 그리는 첫 조각의 번호</summary>
        public void LoadFirstPart(int index) => LoadUniform1i(_locFirstPart, index);

        /// <summary>그림을 0번 유닛에 묶는다.</summary>
        public void LoadDiffuseMap(uint textureId)
        {
            Gl.ActiveTexture(TextureUnit.Texture0);
            Gl.BindTexture(TextureTarget.Texture2d, textureId);
            LoadUniform1i(_locDiffuseMap, 0);
        }

        protected override void GetAllUniformLocations()
        {
            _locVP = GetUniformLocation("vp");
            _locFirstPart = GetUniformLocation("firstPart");
            _locDiffuseMap = GetUniformLocation("diffuseMap");
        }

        protected override void BindAttributes()
        {
            BindAttribute(0, "in_position");
            BindAttribute(1, "in_textureCoords");
            BindAttribute(2, "in_normal");
            BindAttribute(4, "in_jointIndices");
            BindAttribute(5, "in_weights");
        }
    }
}
