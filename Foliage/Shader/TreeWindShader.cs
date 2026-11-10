using Common;
using OpenGL;
using System.IO;

namespace Foliage
{
    public class TreeWindShader : ShaderProgramBase
    {
        // ── 유니폼 위치 캐시 ─────────────────────────────────────────
        private int _locMVP;
        private int _locModel;
        private int _locTime;
        private int _locWindDir;
        private int _locWindStrength;
        private int _locSunDir;
        private int _locTreeHeight;

        public TreeWindShader(string projectPath)
        {
            _name = "TreeWind";
            _vertFilename = Path.Combine(projectPath, @"Foliage\Shader\TreeWind.vert");
            _fragFilename = Path.Combine(projectPath, @"Foliage\Shader\TreeWind.frag");

            InitCompileShader();
        }

        // ── ShaderProgramBase 추상 메서드 구현 ───────────────────────
        protected override void BindAttributes()
        {
            BindAttribute(0, "aPosition");
            BindAttribute(1, "aNormal");
            BindAttribute(2, "aPivot");
            BindAttribute(3, "aBranchDir");
            BindAttribute(4, "aWind");
        }

        protected override void GetAllUniformLocations()
        {
            _locMVP = GetUniformLocation("uMVP");
            _locModel = GetUniformLocation("uModel");
            _locTime = GetUniformLocation("uTime");
            _locWindDir = GetUniformLocation("uWindDir");
            _locWindStrength = GetUniformLocation("uWindStrength");
            _locSunDir = GetUniformLocation("uSunDir");
            _locTreeHeight = GetUniformLocation("uTreeHeight");
        }

        // ── 업로드 헬퍼 ─────────────────────────────────────────────
        public void UploadMVP(Matrix4x4f mvp)
            => LoadUniformMatrix4(_locMVP, mvp);

        public void UploadModel(Matrix4x4f model)
            => LoadUniformMatrix4(_locModel, model);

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