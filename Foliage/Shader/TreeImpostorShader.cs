using Common;
using OpenGL;
using System.IO;

namespace Foliage
{
    /// <summary>
    /// 숲 LOD3 임포스터 셰이더 (TreeImpostor.vert / .frag). 섀도맵용은 깊이만 쓰는 TreeShadowImpostor.frag 를 붙인다.
    ///   속성: location 0 = 사각형 모서리 (vec2), location 8 = visible 버퍼 (uint, divisor 1)
    ///   SSBO: binding 0 = 인스턴스, 2 = 수종
    ///   텍스처: 유닛 2 = 기본색 배열, 유닛 3 = 법선·깊이 배열 (Texture2DArray, 셰이더에 binding 고정)
    /// </summary>
    public class TreeImpostorShader : ShaderProgramBase
    {
        public const int ALBEDO_TEXTURE_UNIT = 2;
        public const int NORMAL_TEXTURE_UNIT = 3;

        private int _locVP;
        private int _locClipDepth;
        private int _locCamPos;
        private int _locView;
        private int _locSunDir;
        private int _locDebugLodColor;
        private int _locYawCount;
        private int _locPitchCount;
        private int _locPitchMin;
        private int _locPitchMax;
        private int _locAlphaToCoverage;
        private int _locMipAlphaScale;
        private int _locShadowPush;

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="projectPath">프로젝트 폴더 (`StrRes.PROJECT_PATH`)</param>
        /// <param name="shadow">섀도맵에 깊이만 쓰는 것인가</param>
        public TreeImpostorShader(string projectPath, bool shadow = false)
        {
            _name = shadow ? "TreeShadowImpostor" : "TreeImpostor";
            _vertFilename = Path.Combine(projectPath, @"Foliage\Shader\TreeImpostor.vert");
            _fragFilename = Path.Combine(projectPath, @"Foliage\Shader\" + _name + ".frag");

            InitCompileShader();
        }

        protected override void BindAttributes()
        {
            BindAttribute(0, "aCorner");
            BindAttribute(8, "aInstanceIndex");
        }

        protected override void GetAllUniformLocations()
        {
            _locVP = GetUniformLocation("uVP");
            _locClipDepth = GetUniformLocation("uClipDepth");
            _locCamPos = GetUniformLocation("uCamPos");
            _locView = GetUniformLocation("uView");
            _locSunDir = GetUniformLocation("uSunDir");
            _locDebugLodColor = GetUniformLocation("uDebugLodColor");
            _locYawCount = GetUniformLocation("uYawCount");
            _locPitchCount = GetUniformLocation("uPitchCount");
            _locPitchMin = GetUniformLocation("uPitchMinDeg");
            _locPitchMax = GetUniformLocation("uPitchMaxDeg");
            _locAlphaToCoverage = GetUniformLocation("uAlphaToCoverage");
            _locMipAlphaScale = GetUniformLocation("uMipAlphaScale");
            _locShadowPush = GetUniformLocation("uShadowPush");
        }

        public void UploadVP(Matrix4x4f vp) => LoadUniformMatrix4(_locVP, vp);

        /// <summary>깊이를 땅과 같은 식으로 구하는 두 값 (`Camera.ClipDepth`). 섀도맵에서는 부르지 않는다</summary>
        public void UploadClipDepth(Vertex2f clipDepth) => LoadUniform2f(_locClipDepth, clipDepth);

        public void UploadCamPos(Vertex3f pos) => LoadUniform3f(_locCamPos, pos);
        /// <summary>camera.ViewMatrix. G버퍼 선형 깊이 (뷰 공간 깊이 / 10km) 에 쓴다.</summary>
        public void UploadView(Matrix4x4f view) => LoadUniformMatrix4(_locView, view);
        public void UploadSunDir(Vertex3f dir) => LoadUniform3f(_locSunDir, dir);
        public void UploadDebugLodColor(bool enable) => LoadUniform1i(_locDebugLodColor, enable ? 1 : 0);
        public void UploadAlphaToCoverage(bool enable) => LoadUniform1i(_locAlphaToCoverage, enable ? 1 : 0);
        public void UploadMipAlphaScale(float scale) => LoadUniform1f(_locMipAlphaScale, scale);
        /// <summary>섀도맵에서 판을 빛이 나아가는 쪽으로 미는 거리 (바운딩 구 중심 높이의 배수).</summary>
        public void UploadShadowPush(float heights) => LoadUniform1f(_locShadowPush, heights);

        /// <summary>아틀라스 배치 (BillBoard.ImpostorSettings 와 같은 값).</summary>
        public void UploadLayout(int yawCount, int pitchCount, float pitchMinDeg, float pitchMaxDeg)
        {
            LoadUniform1i(_locYawCount, yawCount);
            LoadUniform1i(_locPitchCount, pitchCount);
            LoadUniform1f(_locPitchMin, pitchMinDeg);
            LoadUniform1f(_locPitchMax, pitchMaxDeg);
        }
    }
}