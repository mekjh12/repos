using Common;
using OpenGL;
using System.IO;

namespace csgl3d
{
    /// <summary>
    /// TreeMeshBuilder2(2단계 분기)용 셰이더.
    /// 버텍스: TreeWind2.vert  /  프래그먼트: TreeWind.frag
    ///
    /// 텍스처 사용법:
    ///   1) Gl.ActiveTexture(TextureUnit.Texture0)
    ///   2) Gl.BindTexture(TextureTarget.Texture2d, barkOrLeafTextureId)
    ///   3) UploadTex(0, true)   ← 슬롯 번호와 활성화 여부
    ///   텍스처 ID가 0이면 UploadTex(0, false) 로 단색 fallback.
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
        private int _locTex;
        private int _locUseTex;
        private int _locBarkTile;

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
            BindAttribute(7, "aTexCoord");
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
            _locTex = GetUniformLocation("uTex");
            _locUseTex = GetUniformLocation("uUseTex");
            _locBarkTile = GetUniformLocation("uBarkTile");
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

        public void UploadBarkTile(float tileX, float tileY)
        {
            LoadUniform2f(_locBarkTile, new Vertex2f(tileX, tileY));
        }

        /// <summary>
        /// 텍스처 슬롯을 셰이더에 알린다.
        /// </summary>
        /// <param name="slot">GL 텍스처 슬롯 번호 (0 = Texture0)</param>
        /// <param name="use">true = 텍스처 샘플링, false = 단색 fallback</param>
        public void UploadTex(int slot, bool use)
        {
            LoadUniform1i(_locTex, slot);
            LoadUniform1i(_locUseTex, use ? 1 : 0);
        }
    }
}