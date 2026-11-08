using Common;
using OpenGL;
using System.IO;

namespace csgl3d
{
    /// <summary>
    /// TreeMeshBuilder2(2단계 분기)용 셰이더. 버텍스는 TreeWind2.vert, 프래그먼트는 TreeWind.frag 공용.
    /// </summary>
    public class TreeWindShader2 : ShaderProgramBase
    {
        private int _locMVP;
        private int _locModel;
        private int _locTime;
        private int _locWindDir;
        private int _locWindStrength;
        private int _locSunDir;
        private int _locTreeHeight;

        public TreeWindShader2(string projectPath)
        {
            _name = "TreeWind2";
            _vertFilename = Path.Combine(projectPath, @"Foliage\Shader\TreeWind2.vert");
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

        public void UploadMVP(Matrix4x4f mvp) => LoadUniformMatrix4(_locMVP, mvp);
        public void UploadModel(Matrix4x4f model) => LoadUniformMatrix4(_locModel, model);
        public void UploadTime(float time) => LoadUniform1f(_locTime, time);
        public void UploadSunDir(Vertex3f dir) => LoadUniform3f(_locSunDir, dir);
        public void UploadTreeHeight(float h) => LoadUniform1f(_locTreeHeight, h);

        public void UploadWind(float dx, float dy, float strength)
        {
            LoadUniform2f(_locWindDir, new Vertex2f(dx, dy));
            LoadUniform1f(_locWindStrength, strength);
        }
    }
}