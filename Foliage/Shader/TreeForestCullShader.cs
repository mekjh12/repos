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

        private const int HIZ_TEXTURE_UNIT = 4;          // HiZ 의 텍스처 유닛. 0 ~ 3 은 줄기, 잎, 임포스터가 쓴다

        private readonly int[] _locPlane = new int[6];   // uPlane0..5 (정규화된 프러스텀 평면)
        private int _locViewProj;
        private int _locHiZ;
        private int _locHiZLevels;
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
        private int _locCollectStats;
        private int _locShadowLodBias;

        public TreeForestCullShader(string projectPath)
        {
            _name = "TreeForestCull";
            _compFilename = Path.Combine(projectPath, @"Foliage\Shader\TreeForestCull.comp");

            InitCompileShader();
        }

        protected override void BindAttributes() { }

        protected override void GetAllUniformLocations()
        {
            for (int i = 0; i < 6; i++) _locPlane[i] = GetUniformLocation("uPlane" + i);
            _locViewProj = GetUniformLocation("uViewProj");
            _locHiZ = GetUniformLocation("uHiZ");
            _locHiZLevels = GetUniformLocation("uHiZLevels");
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
            _locCollectStats = GetUniformLocation("uCollectStats");
            _locShadowLodBias = GetUniformLocation("uShadowLodBias");
        }

        /// <summary>
        /// VP 행렬에서 프러스텀 평면 6개(좌, 우, 하, 상, 근, 원)를 뽑아 정규화해 올린다 (Gribb-Hartmann).
        /// 예전에는 컴퓨트 스레드마다 같은 계산을 했다. 호출 전에 이 셰이더가 Bind 되어 있어야 한다.
        /// 행렬 원소는 셰이더의 m[열][행] 과 같은 순서(vp[열, 행])로 읽는다.
        /// </summary>
        public void UploadFrustum(Matrix4x4f vp)
        {
            // 행 r = (vp[0,r], vp[1,r], vp[2,r], vp[3,r])
            float[][] row = new float[4][];
            for (uint r = 0; r < 4; r++)
                row[r] = new float[] { vp[0, r], vp[1, r], vp[2, r], vp[3, r] };

            for (int i = 0; i < 6; i++)
            {
                int axis = i / 2;                    // 0 = x(좌우), 1 = y(하상), 2 = z(근원)
                float sign = (i % 2 == 0) ? 1f : -1f;
                float x = row[3][0] + sign * row[axis][0];
                float y = row[3][1] + sign * row[axis][1];
                float z = row[3][2] + sign * row[axis][2];
                float w = row[3][3] + sign * row[axis][3];

                float len = (float)System.Math.Sqrt(x * x + y * y + z * z);
                float inv = len > 1e-12f ? 1f / len : 1f;
                Gl.Uniform4(_locPlane[i], x * inv, y * inv, z * inv, w * inv);
            }
        }
        /// <summary>투영 × 뷰 행렬 (나무를 감싸는 원기둥을 화면에 놓는 데 쓴다).</summary>
        public void UploadViewProj(Matrix4x4f vp) => LoadUniformMatrix4(_locViewProj, vp);

        /// <summary>가려진 나무를 거를 HiZ (inc_hiz_test.glsl). levels 가 0 이면 거르지 않는다.</summary>
        public void UploadHiZ(uint texture, int levels)
        {
            LoadUniform1i(_locHiZ, HIZ_TEXTURE_UNIT);
            LoadUniform1i(_locHiZLevels, levels);
            if (levels == 0) return;

            Gl.ActiveTexture(TextureUnit.Texture0 + HIZ_TEXTURE_UNIT);
            Gl.BindTexture(TextureTarget.Texture2d, texture);
            Gl.ActiveTexture(TextureUnit.Texture0);
        }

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

        /// <summary>true = 통계(보이는 나무 수 · LOD별 개수) 원자 연산을 한다, false = 건너뜀. 셰이더 기본값 true.</summary>
        public void UploadCollectStats(bool collect) => LoadUniform1i(_locCollectStats, collect ? 1 : 0);

        /// <summary>섀도 패스 전용: 거리로 고른 LOD 에 더할 값 (0 = 추가 없음). 캐스케이드가 멀수록 크게 주면 그림자 쪽만 더 거친 LOD 를 쓴다. 셰이더 기본값 0.</summary>
        public void UploadShadowLodBias(int bias) => LoadUniform1i(_locShadowLodBias, bias);

        /// <summary>인스턴스 수에 맞는 작업 그룹 수.</summary>
        public static uint GroupCount(int instanceCount)
            => (uint)((instanceCount + LOCAL_SIZE - 1) / LOCAL_SIZE);
    }
}