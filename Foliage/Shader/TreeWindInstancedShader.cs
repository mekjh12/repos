using Common;
using OpenGL;
using System.IO;

namespace Foliage
{
    /// <summary>
    /// GPU Instanced 나무 셰이더.
    /// Vertex : TreeWindInstanced.vert   (per-instance iModelMatrix, iWindOffset)
    /// Fragment: TreeWind.frag           (기존 그대로)
    ///
    /// uMVP 대신 uVP(View*Projection) 를 받고,
    /// 모델 행렬은 per-instance attribute 로 넘어온다.
    /// </summary>
    public class TreeWindInstancedShader : ShaderProgramBase
    {
        private int _locVP;
        private int _locTime;
        private int _locWindDir;
        private int _locWindStrength;
        private int _locSunDir;
        private int _locTreeHeight;

        public TreeWindInstancedShader(string projectPath)
        {
            _name = "TreeWindInstanced";
            _vertFilename = Path.Combine(projectPath, @"Foliage\Shader\TreeWindInstanced.vert");
            _fragFilename = Path.Combine(projectPath, @"Foliage\Shader\TreeWind.frag");

            InitCompileShader();
        }

        protected override void BindAttributes()
        {
            BindAttribute(0, "aPosition");
            BindAttribute(1, "aNormal");
            BindAttribute(2, "aPivot");
            BindAttribute(3, "aBranchDir");
            BindAttribute(4, "aWind");
            BindAttribute(5, "aPivot2");
            BindAttribute(6, "aBranchDir2");
            // loc 7~11 은 인스턴스 VBO에서 직접 바인딩 (VertexAttribDivisor)
            // BindAttribute 로 이름 연결만 해도 되고, VAO 쪽에서 위치로 처리해도 됨
            BindAttribute(7, "iModelRow0");
            BindAttribute(8, "iModelRow1");
            BindAttribute(9, "iModelRow2");
            BindAttribute(10, "iModelRow3");
            BindAttribute(11, "iWindOffset");
        }

        protected override void GetAllUniformLocations()
        {
            _locVP = GetUniformLocation("uVP");
            _locTime = GetUniformLocation("uTime");
            _locWindDir = GetUniformLocation("uWindDir");
            _locWindStrength = GetUniformLocation("uWindStrength");
            _locSunDir = GetUniformLocation("uSunDir");
            _locTreeHeight = GetUniformLocation("uTreeHeight");
        }

        // ── 업로드 ───────────────────────────────────────────────────
        /// <summary>camera.VPMatrix = ViewMatrix * ProjectionMatrix</summary>
        public void UploadVP(Matrix4x4f vp)
            => LoadUniformMatrix4(_locVP, vp);

        public void UploadTime(float time)
            => LoadUniform1f(_locTime, time);

        public void UploadWind(float dx, float dy, float strength)
        {
            LoadUniform2f(_locWindDir, new Vertex2f(dx, dy));
            LoadUniform1f(_locWindStrength, strength);
        }

        public void UploadSunDir(Vertex3f dir)
            => LoadUniform3f(_locSunDir, dir);

        public void UploadTreeHeight(float h)
            => LoadUniform1f(_locTreeHeight, h);
    }
}