using Common;
using OpenGL;
using System.IO;

namespace Foliage
{
    /// <summary>
    /// 나무 임포스터 굽기 셰이더 (TreeImpostorBake.vert / .frag).
    /// 출력: location 0 = 기본색 + 알파, location 1 = 모델 공간 법선 + 깊이.
    /// 텍스처: 유닛 0 (줄기 → 껍질, 잎 → 잎 텍스처를 번갈아 바인딩).
    /// </summary>
    public class TreeImpostorBakeShader : ShaderProgramBase
    {
        public const int TEXTURE_UNIT = 0;

        private int _locView;
        private int _locProj;
        private int _locDepthNear;
        private int _locDepthRange;
        private int _locTreeHeight;
        private int _locBarkTile;
        private int _locLeafPass;
        private int _locHasTex;
        private int _locAlphaCutoff;

        public TreeImpostorBakeShader(string projectPath)
        {
            _name = "TreeImpostorBake";
            _vertFilename = Path.Combine(projectPath, @"Foliage\Shader\TreeImpostorBake.vert");
            _fragFilename = Path.Combine(projectPath, @"Foliage\Shader\TreeImpostorBake.frag");

            InitCompileShader();
        }

        protected override void BindAttributes()
        {
            BindAttribute(0, "aPosition");
            BindAttribute(1, "aNormal");
            BindAttribute(7, "aTexCoord");
        }

        protected override void GetAllUniformLocations()
        {
            _locView = GetUniformLocation("uView");
            _locProj = GetUniformLocation("uProj");
            _locDepthNear = GetUniformLocation("uDepthNear");
            _locDepthRange = GetUniformLocation("uDepthRange");
            _locTreeHeight = GetUniformLocation("uTreeHeight");
            _locBarkTile = GetUniformLocation("uBarkTile");
            _locLeafPass = GetUniformLocation("uLeafPass");
            _locHasTex = GetUniformLocation("uHasTex");
            _locAlphaCutoff = GetUniformLocation("uAlphaCutoff");
        }

        public void UploadView(Matrix4x4f view, Matrix4x4f proj)
        {
            LoadUniformMatrix4(_locView, view);
            LoadUniformMatrix4(_locProj, proj);
        }

        public void UploadDepthRange(float near, float range)
        {
            LoadUniform1f(_locDepthNear, near);
            LoadUniform1f(_locDepthRange, range);
        }

        public void UploadTreeShape(float treeHeight, float barkTileU, float barkTileV)
        {
            LoadUniform1f(_locTreeHeight, treeHeight);
            LoadUniform2f(_locBarkTile, new Vertex2f(barkTileU, barkTileV));
        }

        public void UploadPass(bool leaf, bool hasTexture)
        {
            LoadUniform1i(_locLeafPass, leaf ? 1 : 0);
            LoadUniform1i(_locHasTex, hasTexture ? 1 : 0);
        }

        public void UploadAlphaCutoff(float cutoff) => LoadUniform1f(_locAlphaCutoff, cutoff);
    }
}
