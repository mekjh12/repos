using Common;
using OpenGL;

namespace Terrain
{
    /// <summary>
    /// HiZ 오클루전 컬링 전용 Compute Shader 래퍼.
    /// AABB를 이전 프레임 HiZ 깊이 피라미드와 비교해 가려진 오브젝트의 커맨드를 마스킹한다.
    /// <para>담당: Shader 컴파일·링크, 유니폼 위치 캐싱, 공통 유니폼 업로드(VP, 오브젝트 수, HiZ 파라미터)</para>
    /// <para>비담당: 텍스처 유닛 바인딩·활성화, SSBO 바인딩, 도메인 전용 유니폼 → GpuHiZCommandBuilder.Bind()가 처리</para>
    /// </summary>
    public class HiZCullComputeShader : ShaderProgramBase
    {
        /// <summary>Compute Shader 소스 파일 경로.</summary>
        private const string COMP = @"\Terrain\hiz_cull.comp";

        /// <summary>지원하는 최대 HiZ 밉맵 레벨 수. 셰이더 배열 크기와 일치해야 한다.</summary>
        private const int MAX_HZB_LEVELS = 8;

        // ─────────────────────────────────────────────
        // 유니폼 위치 캐시
        // ─────────────────────────────────────────────

        private int _locVP;
        private int _locObjectCount;
        private int _locHZBLevels;
        private int _locHZBSize;

        /// <summary>
        /// HiZ 밉맵 레벨별 sampler2D 유니폼 위치. 인덱스 i → uHZB[i].
        /// </summary>
        private readonly int[] _locHZB = new int[MAX_HZB_LEVELS];

        // ─────────────────────────────────────────────
        // 생성자
        // ─────────────────────────────────────────────

        /// <summary>
        /// Compute Shader를 컴파일하고 유니폼 위치를 캐싱한다.
        /// </summary>
        /// <param name="projectPath">셰이더 파일 루트 경로</param>
        public HiZCullComputeShader(string projectPath) : base()
        {
            _name = GetType().Name;
            ComputeFileName = projectPath + COMP;
            InitCompileShader();
        }

        // ─────────────────────────────────────────────
        // ShaderProgramBase 구현
        // ─────────────────────────────────────────────

        /// <inheritdoc/>
        /// <remarks>Compute Shader는 버텍스 어트리뷰트가 없으므로 비워둔다.</remarks>
        protected override void BindAttributes() { }

        /// <inheritdoc/>
        protected override void GetAllUniformLocations()
        {
            _locVP = GetUniformLocation("uVP");
            _locObjectCount = GetUniformLocation("uObjectCount");
            _locHZBLevels = GetUniformLocation("uHZBLevels");
            _locHZBSize = GetUniformLocation("uHZBSize");

            for (int i = 0; i < MAX_HZB_LEVELS; i++)
                _locHZB[i] = GetUniformLocation($"uHZB[{i}]");
        }

        // ─────────────────────────────────────────────
        // 유니폼 업로드 메서드
        // ─────────────────────────────────────────────

        /// <summary>
        /// VP 행렬 업로드. AABB 클립 공간 변환 및 프러스텀 컬링 판정에 사용.
        /// </summary>
        public void LoadVP(Matrix4x4f vp)
            => LoadUniformMatrix4(_locVP, vp);

        /// <summary>
        /// 컬링 대상 오브젝트 수 업로드. 셰이더의 스레드 범위 검사에 사용.
        /// </summary>
        public void LoadObjectCount(int count)
            => LoadUniform1i(_locObjectCount, count);

        /// <summary>
        /// HiZ 밉맵 레벨 수와 기본 해상도 업로드.
        /// </summary>
        /// <param name="levels">HiZ 밉맵 레벨 수 (최대 MAX_HZB_LEVELS)</param>
        /// <param name="width">HiZ 레벨 0 너비 (픽셀)</param>
        /// <param name="height">HiZ 레벨 0 높이 (픽셀)</param>
        public void LoadHZBParams(int levels, int width, int height)
        {
            LoadUniform1i(_locHZBLevels, levels);
            LoadUniform2f(_locHZBSize, new Vertex2f(width, height));
        }

        /// <summary>
        /// HiZ sampler2D 배열에 텍스처 유닛 인덱스를 업로드한다.
        /// 주의: 텍스처 유닛 활성화·바인딩은 호출자(GpuHiZCommandBuilder)가 먼저 완료해야 한다.
        /// </summary>
        /// <param name="levels">바인딩할 레벨 수. MAX_HZB_LEVELS 이하여야 한다.</param>
        public void LoadHZBSamplers(int levels)
        {
            for (int i = 0; i < levels && i < MAX_HZB_LEVELS; i++)
                LoadUniform1i(_locHZB[i], i); // uHZB[i] = TextureUnit i
        }
    }
}