using Common;
using OpenGL;

namespace Animate
{
    /// <summary>
    /// 좌표축 셰이더 (본의 로컬 축 등 디버그 표시용). uniform: mat4 mvp.
    /// 축 지오메트리는 AxisGeometry를 사용한다.
    /// </summary>
    public class AxisShader : ShaderProgramBase
    {
        const string VERTEX_FILE = @"\Shader\AxisShader\axis.vert"; // 정점 셰이더 경로
        const string FRAGMENT_FILE = @"\Shader\AxisShader\axis.frag"; // 프래그먼트 셰이더 경로
        const int HIGHLIGHT_INDEX = 8; // x축을 굵게 표시할 본 인덱스
        const float HIGHLIGHT_WIDTH = 5.0f; // 강조 본의 x축 두께
        const float XAXIS_WIDTH = 2.0f; // 일반 본의 x축 두께

        private int _locMvp; // mat4 mvp

        public AxisShader(string projectPath) : base()
        {
            _name = this.GetType().Name;
            VertFileName = projectPath + VERTEX_FILE;
            FragFileName = projectPath + FRAGMENT_FILE;
            InitCompileShader();
        }

        /// <summary>mat4 mvp. 셰이더가 Bind() 된 상태에서 호출한다.</summary>
        public void LoadMvp(in Matrix4x4f mvp)
            => LoadUniformMatrix4(_locMvp, mvp);

        /// <summary>좌표축 하나를 그린다. Bind/Unbind를 내부에서 처리한다.</summary>
        public void RenderAxes(Matrix4x4f model, Matrix4x4f boneTransform, Matrix4x4f viewProjection,
            float axisLength = 10.0f, float lineWidth = 1.0f)
        {
            BeginAxes();

            Matrix4x4f scale = Matrix4x4f.Scaled(axisLength, axisLength, axisLength);
            LoadMvp(viewProjection * model * boneTransform * scale);

            Gl.LineWidth(lineWidth);
            Gl.DrawArrays(PrimitiveType.Lines, 0, AxisGeometry.VertexCount);

            EndAxes();
        }

        /// <summary>여러 본의 좌표축을 한 번의 바인딩으로 그린다.</summary>
        public void RenderAxes(Matrix4x4f model, Matrix4x4f[] boneTransforms, Matrix4x4f viewProjection,
            float axisLength = 10.0f, float lineWidth = 1.0f)
        {
            if (boneTransforms == null || boneTransforms.Length == 0) return;

            BeginAxes();

            Matrix4x4f scale = Matrix4x4f.Scaled(axisLength, axisLength, axisLength);

            for (int i = 0; i < boneTransforms.Length; i++)
            {
                LoadMvp(viewProjection * model * boneTransforms[i] * scale);

                // x축(빨강)
                Gl.LineWidth(i == HIGHLIGHT_INDEX ? HIGHLIGHT_WIDTH : XAXIS_WIDTH);
                Gl.DrawArrays(PrimitiveType.Lines, 0, 2);

                // y축(초록), z축(파랑)
                Gl.LineWidth(lineWidth);
                Gl.DrawArrays(PrimitiveType.Lines, 2, 4);
            }

            EndAxes();
        }

        protected override void GetAllUniformLocations()
        {
            _locMvp = GetUniformLocation("mvp");
        }

        protected override void BindAttributes()
        {
            BindAttribute(0, "position");
            BindAttribute(1, "color");
        }

        private void BeginAxes()
        {
            Gl.Disable(EnableCap.DepthTest);
            Bind();
            Gl.BindVertexArray(AxisGeometry.VAO); // 속성 활성화 상태는 VAO에 저장되어 있음
        }

        private void EndAxes()
        {
            Gl.BindVertexArray(0);
            Unbind();
            Gl.Enable(EnableCap.DepthTest);
            Gl.LineWidth(1.0f);
        }
    }
}