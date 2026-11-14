using Common;
using OpenGL;
using System.IO;

namespace Foliage
{
    /// <summary>
    /// GPU-driven 숲 컬링 컴퓨트 셰이더 (TreeForestCull.comp).
    ///
    /// SSBO 바인딩
    ///   0 Instances (읽기)   1 Visible (쓰기)   2 Species (읽기)
    ///   3 Groups (읽기)      4 Commands (atomic) 5 Stats (atomic)
    /// </summary>
    public class TreeForestCullShader : ShaderProgramBase
    {
        /// <summary>셰이더의 local_size_x 와 같아야 한다.</summary>
        public const int LOCAL_SIZE = 64;

        public const uint BINDING_INSTANCES = 0;
        public const uint BINDING_VISIBLE = 1;
        public const uint BINDING_SPECIES = 2;
        public const uint BINDING_GROUPS = 3;
        public const uint BINDING_COMMANDS = 4;
        public const uint BINDING_STATS = 5;

        private int _locVP;
        private int _locCamPos;
        private int _locInstanceCount;
        private int _locBoundScale;
        private int _locForcedLod;

        public TreeForestCullShader(string projectPath)
        {
            _name = "TreeForestCull";
            _compFilename = Path.Combine(projectPath, @"Foliage\Shader\TreeForestCull.comp");

            InitCompileShader();
        }

        protected override void BindAttributes() { }

        protected override void GetAllUniformLocations()
        {
            _locVP = GetUniformLocation("uVP");
            _locCamPos = GetUniformLocation("uCamPos");
            _locInstanceCount = GetUniformLocation("uInstanceCount");
            _locBoundScale = GetUniformLocation("uBoundScale");
            _locForcedLod = GetUniformLocation("uForcedLod");
        }

        public void UploadVP(Matrix4x4f vp) => LoadUniformMatrix4(_locVP, vp);
        public void UploadCamPos(Vertex3f pos) => LoadUniform3f(_locCamPos, pos);
        public void UploadInstanceCount(int count) => LoadUniform1i(_locInstanceCount, count);
        public void UploadBoundScale(float scale) => LoadUniform1f(_locBoundScale, scale);
        /// <summary>-1 = 거리로 LOD 선택, 0 이상 = 모든 나무를 이 LOD로 고정.</summary>
        public void UploadForcedLod(int lod) => LoadUniform1i(_locForcedLod, lod);

        /// <summary>인스턴스 수에 맞는 작업 그룹 수.</summary>
        public static uint GroupCount(int instanceCount)
            => (uint)((instanceCount + LOCAL_SIZE - 1) / LOCAL_SIZE);
    }
}