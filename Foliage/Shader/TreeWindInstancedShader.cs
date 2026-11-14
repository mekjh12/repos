using Common;
using OpenGL;
using System.IO;

namespace Foliage
{
    /// <summary>GPU-driven 숲의 드로우 버킷.</summary>
    public enum TreeForestPass
    {
        /// <summary>줄기·가지 (불투명, early-Z 유지)</summary>
        Bark = 0,
        /// <summary>잎 (알파 테스트)</summary>
        Leaf = 1,
    }

    /// <summary>
    /// GPU-driven 숲 드로우 셰이더.
    ///   Vertex  : TreeWindInstanced.vert            (두 버킷 공용)
    ///   Fragment: TreeWindInstancedBark.frag (줄기) / TreeWindInstanced.frag (잎)
    ///
    /// 인스턴스 데이터는 SSBO(binding 0, 2), 인스턴스 번호는 location 8 (divisor 1).
    /// 텍스처: 줄기 = 유닛 0, 잎 = 유닛 1 (Texture2dArray, 셰이더에 binding 고정).
    ///
    /// 바이너리 캐시가 _name 을 키로 쓰므로 버킷마다 이름이 다르다.
    /// </summary>
    public class TreeWindInstancedShader : ShaderProgramBase
    {
        public const int BARK_TEXTURE_UNIT = 0;
        public const int LEAF_TEXTURE_UNIT = 1;

        private readonly TreeForestPass _pass;

        private int _locVP;
        private int _locTime;
        private int _locWindDir;
        private int _locWindStrength;
        private int _locSunDir;
        private int _locCamPos;
        private int _locView;
        private int _locLeafPass;
        private int _locAlphaToCoverage;
        private int _locMipAlphaScale;
        private int _locDebugLodColor;

        public TreeForestPass Pass => _pass;

        public TreeWindInstancedShader(string projectPath, TreeForestPass pass)
        {
            _pass = pass;
            _name = pass == TreeForestPass.Bark ? "TreeWindInstancedBark" : "TreeWindInstancedLeaf";
            _vertFilename = Path.Combine(projectPath, @"Foliage\Shader\TreeWindInstanced.vert");
            _fragFilename = Path.Combine(projectPath, pass == TreeForestPass.Bark
                ? @"Foliage\Shader\TreeWindInstancedBark.frag"
                : @"Foliage\Shader\TreeWindInstanced.frag");

            InitCompileShader();
        }

        protected override void BindAttributes()
        {
            // 셰이더에 layout(location) 이 있지만 기존 셰이더들과 같은 방식으로 이름도 연결
            BindAttribute(0, "aPosition");
            BindAttribute(1, "aNormal");
            BindAttribute(2, "aPivot");
            BindAttribute(3, "aBranchDir");
            BindAttribute(4, "aWind");
            BindAttribute(5, "aPivot2");
            BindAttribute(6, "aBranchDir2");
            BindAttribute(7, "aTexCoord");
            BindAttribute(8, "aInstanceIndex");
        }

        protected override void GetAllUniformLocations()
        {
            _locVP = GetUniformLocation("uVP");
            _locTime = GetUniformLocation("uTime");
            _locWindDir = GetUniformLocation("uWindDir");
            _locWindStrength = GetUniformLocation("uWindStrength");
            _locSunDir = GetUniformLocation("uSunDir");
            _locCamPos = GetUniformLocation("uCamPos");
            _locView = GetUniformLocation("uView");
            _locLeafPass = GetUniformLocation("uLeafPass");
            _locAlphaToCoverage = GetUniformLocation("uAlphaToCoverage");
            _locMipAlphaScale = GetUniformLocation("uMipAlphaScale");
            _locDebugLodColor = GetUniformLocation("uDebugLodColor");
        }

        // ── 업로드 ───────────────────────────────────────────────────
        /// <summary>camera.VPMatrix (모델 행렬은 셰이더에서 인스턴스로 만든다)</summary>
        public void UploadVP(Matrix4x4f vp) => LoadUniformMatrix4(_locVP, vp);

        public void UploadTime(float time) => LoadUniform1f(_locTime, time);

        /// <summary>월드 기준 바람 방향과 세기. 인스턴스 회전 보정은 셰이더가 한다.</summary>
        public void UploadWind(float dx, float dy, float strength)
        {
            LoadUniform2f(_locWindDir, new Vertex2f(dx, dy));
            LoadUniform1f(_locWindStrength, strength);
        }

        /// <summary>G버퍼 출력 후로는 셰이더가 쓰지 않는다 (조명은 디퍼드 셰이더). 위치 -1 → 무시.</summary>
        public void UploadSunDir(Vertex3f dir) => LoadUniform3f(_locSunDir, dir);

        /// <summary>카메라 위치. 지금 셰이더는 쓰지 않는다 (위치 -1 → 무시). 거리 기반 효과용 예약.</summary>
        public void UploadCamPos(Vertex3f pos) => LoadUniform3f(_locCamPos, pos);

        /// <summary>camera.ViewMatrix. G버퍼 선형 깊이 (뷰 공간 깊이 / 10km) 에 쓴다.</summary>
        public void UploadView(Matrix4x4f view) => LoadUniformMatrix4(_locView, view);

        /// <summary>버킷 상수 (버텍스 셰이더의 UV·레이어 분기). Bind 직후 한 번.</summary>
        public void UploadPass() => LoadUniform1i(_locLeafPass, _pass == TreeForestPass.Leaf ? 1 : 0);

        /// <summary>잎 버킷 전용. 줄기 셰이더에는 유니폼이 없어 자동으로 무시된다.</summary>
        public void UploadAlphaToCoverage(bool enable) => LoadUniform1i(_locAlphaToCoverage, enable ? 1 : 0);

        /// <summary>잎 버킷 전용. 밉 레벨 하나당 알파 증가율 (0 = 보정 없음).</summary>
        public void UploadMipAlphaScale(float scale) => LoadUniform1f(_locMipAlphaScale, scale);

        /// <summary>두 버킷 공용 (버텍스 셰이더). LOD0 초록, 1 노랑, 2 빨강, 3 파랑으로 물들인다.</summary>
        public void UploadDebugLodColor(bool enable) => LoadUniform1i(_locDebugLodColor, enable ? 1 : 0);
    }
}