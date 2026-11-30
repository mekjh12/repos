using Common;
using OpenGL;
using System.IO;

namespace Foliage
{
    /// <summary>섀도 패스 컬링 필터 (uShadowFilter). 바람을 받는 LOD 는 uWindLodMask 로 정한다.</summary>
    public enum TreeShadowFilter
    {
        /// <summary>전부 (기존 동작)</summary>
        All = 0,
        /// <summary>바람을 받지 않는 LOD 만 (정적)</summary>
        StaticOnly = 1,
        /// <summary>바람을 받는 LOD 만 (동적)</summary>
        DynamicOnly = 2,
    }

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
        private int _locShadowPass;
        private int _locShadowFilter;
        private int _locShadowImpostor;
        private int _locWindLodMask;
        private int _locGroupCount;
        private int _locGroup;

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
            _locShadowPass = GetUniformLocation("uShadowPass");
            _locShadowFilter = GetUniformLocation("uShadowFilter");
            _locShadowImpostor = GetUniformLocation("uShadowImpostor");
            _locWindLodMask = GetUniformLocation("uWindLodMask");
            _locGroupCount = GetUniformLocation("uGroupCount");
            _locGroup = GetUniformLocation("uGroup");
        }

        public void UploadVP(Matrix4x4f vp) => LoadUniformMatrix4(_locVP, vp);
        public void UploadCamPos(Vertex3f pos) => LoadUniform3f(_locCamPos, pos);
        public void UploadInstanceCount(int count) => LoadUniform1i(_locInstanceCount, count);
        public void UploadBoundScale(float scale) => LoadUniform1f(_locBoundScale, scale);
        /// <summary>-1 = 거리로 LOD 선택, 0 이상 = 모든 나무를 이 LOD로 고정.</summary>
        public void UploadForcedLod(int lod) => LoadUniform1i(_locForcedLod, lod);

        /// <summary>true = 섀도맵 패스 (임포스터 대신 마지막 메시 LOD 를 고른다).</summary>
        public void UploadShadowPass(bool shadow) => LoadUniform1i(_locShadowPass, shadow ? 1 : 0);

        /// <summary>섀도 패스 전용: 정적(바람 안 받는 LOD)만 / 동적(바람 받는 LOD)만 / 전부. 셰이더 기본값 All.</summary>
        public void UploadShadowFilter(TreeShadowFilter filter) => LoadUniform1i(_locShadowFilter, (int)filter);

        /// <summary>섀도 패스 전용: true = 임포스터 구간 나무도 그림자를 드리움 (마지막 메시 LOD), false = 생략. 셰이더 기본값 false.</summary>
        public void UploadShadowImpostor(bool cast) => LoadUniform1i(_locShadowImpostor, cast ? 1 : 0);

        /// <summary>바람을 받는 LOD 마스크 (비트 n = LOD n). TreeWindInstancedShader.UploadWindLodMask 와 같은 값이어야 한다. 셰이더 기본값 3.</summary>
        public void UploadWindLodMask(int mask) => LoadUniform1i(_locWindLodMask, mask);

        /// <summary>동적만 모드: 인스턴스를 count 묶음으로 나누고 이번엔 group 번 묶음만 처리 (i % count == group). count 1 = 나누지 않음.</summary>
        public void UploadGroup(int count, int group)
        {
            LoadUniform1i(_locGroupCount, count);
            LoadUniform1i(_locGroup, group);
        }

        /// <summary>인스턴스 수에 맞는 작업 그룹 수.</summary>
        public static uint GroupCount(int instanceCount)
            => (uint)((instanceCount + LOCAL_SIZE - 1) / LOCAL_SIZE);
    }
}