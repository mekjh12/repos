using Common;
using OpenGL;

namespace Animate
{
    /// <summary>
    /// 스키닝 애니메이션 셰이더. 스킨 메시와 본에 붙는 강체 아이템을 함께 그린다.
    /// uniform: mat4 vp, model, pmodel, bool isSkinningEnabled, sampler2D diffuseMap. 본 행렬은 UBO(BoneMatrices).
    /// 모든 Load* 메서드는 셰이더가 Bind() 된 상태에서 호출한다.
    /// </summary>
    public class AnimateShader : ShaderProgramBase
    {
        const string VERTEX_FILE = @"\Animate\Shader\ani.vert"; // 정점 셰이더 경로
        const string FRAGMENT_FILE = @"\Animate\Shader\ani.frag"; // 프래그먼트 셰이더 경로

        private readonly BoneMatrixUBO _boneUBO = new BoneMatrixUBO(); // 본 행렬 버퍼
        private int _locVP; // mat4 vp
        private int _locModel; // mat4 model
        private int _locPModel; // mat4 pmodel (강체 아이템의 본 변환)
        private int _locIsSkinningEnabled; // bool isSkinningEnabled
        private int _locDiffuseMap; // sampler2D diffuseMap
        private int _locDye; // vec4 dye

        public AnimateShader(string projectPath) : base()
        {
            _name = this.GetType().Name;
            VertFileName = projectPath + VERTEX_FILE;
            FragFileName = projectPath + FRAGMENT_FILE;
            InitCompileShader();
        }

        /// <summary>mat4 vp (projection * view).</summary>
        public void LoadVPMatrix(in Matrix4x4f vp)
            => LoadUniformMatrix4(_locVP, vp);

        /// <summary>mat4 model.</summary>
        public void LoadModelMatrix(in Matrix4x4f model)
            => LoadUniformMatrix4(_locModel, model);

        /// <summary>mat4 pmodel. 스키닝을 끈 상태에서만 사용된다.</summary>
        public void LoadPMatrix(in Matrix4x4f pmodel)
            => LoadUniformMatrix4(_locPModel, pmodel);

        /// <summary>true: 본 가중치 스키닝, false: pmodel 강체 변환.</summary>
        public void LoadIsSkinningEnabled(bool isEnabled)
            => LoadUniformBool(_locIsSkinningEnabled, isEnabled);

        /// <summary>옷의 물감. rgb = 물들일 색 / 천의 밝기, w = 물드는 정도 (0 이면 그림 그대로).</summary>
        public void LoadDye(Vertex4f dye)
            => LoadUniform4f(_locDye, dye);

        /// <summary>본 행렬 배열을 UBO로 업로드한다.</summary>
        public void LoadAllBoneMatrices(Matrix4x4f[] matrices)
            => _boneUBO.UploadBoneMatrices(matrices);

        /// <summary>텍스처를 지정한 유닛에 바인딩하고 diffuseMap에 연결한다.</summary>
        public void LoadDiffuseMap(TextureUnit unit, uint textureID)
        {
            Gl.ActiveTexture(unit);
            Gl.BindTexture(TextureTarget.Texture2d, textureID);
            LoadUniform1i(_locDiffuseMap, (int)unit - (int)TextureUnit.Texture0);
        }

        public override void Dispose()
        {
            _boneUBO.Dispose();
            base.Dispose();
        }

        protected override void GetAllUniformLocations()
        {
            _locVP = GetUniformLocation("vp");
            _locModel = GetUniformLocation("model");
            _locPModel = GetUniformLocation("pmodel");
            _locIsSkinningEnabled = GetUniformLocation("isSkinningEnabled");
            _locDiffuseMap = GetUniformLocation("diffuseMap");
            _locDye = GetUniformLocation("dye");

            // 링크(또는 바이너리 로드) 직후마다 호출되므로 UBO를 여기서 연결한다.
            _boneUBO.Initialize();
            _boneUBO.BindToShader(_programID);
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