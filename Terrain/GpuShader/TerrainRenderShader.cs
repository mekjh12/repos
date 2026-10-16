using System;
using Common;
using OpenGL;

namespace Terrain
{
    // ══════════════════════════════════════════════════════════════════
    // Render Shader 클래스
    // ══════════════════════════════════════════════════════════════════

    /// <summary>
    /// 지형 청크 렌더링 전용 Shader 래퍼.
    ///
    /// ※ 유니폼 로케이션이 -1(셰이더에 선언이 없거나 컴파일러가 제거)인 상태로
    ///   Gl.Uniform* 을 호출하면 드라이버/래퍼에 따라 즉시 크래시한다.
    ///   모든 Load* 는 ShaderProgramBase 의 가드된 헬퍼를 경유해야 한다.
    /// </summary>
    public class TerrainRenderShader : ShaderProgramBase, IRenderShader
    {
        private const string VERT = @"\Terrain\GpuShader\terrain_gpu.vert";
        private const string TCS = @"\Terrain\GpuShader\terrain_gpu.tcs";
        private const string TES = @"\Terrain\GpuShader\terrain_gpu.tes";
        private const string FRAG = @"\Terrain\GpuShader\terrain_gpu.frag";

        /// <summary>프래그먼트 셰이더 렌더링 / 디버그 출력 모드</summary>
        public enum DebugMode
        {
            Checker = 0,  // 체커보드 — 테셀레이션 UV 확인
            PatchRough = 1,  // 패치 거칠기 (subPatchCurvature)
            NormalRaw = 2,  // 법선맵 원본 RGB — 마젠타면 핸들 미장착
            NormalWorld = 3,  // 디코딩된 월드 법선 — 평지가 푸르면 정상
            FeatureMap = 4,  // 피처맵 SDF — 수계=파랑, 도로=종류별 색
            TileIndex = 5,  // 타일 인덱스 해시 색 — 타일 경계 확인
            Lit = 6,  // 실제 법선 + 무채색 알베도 — 디퍼드 라이팅 검증
            Normal = 7,  // 실제 지형 렌더링 (기본값)
        }

        /// <summary>모드 개수 — NextDebugMode 순환에 사용</summary>
        public const int DEBUG_MODE_COUNT = 8;

        /// <summary>true면 로케이션 -1인 유니폼 목록을 링크 직후 1회 출력</summary>
        public static bool DumpMissingUniforms = true;

        // ── TCS/TES 유니폼 ────────────────────────────────────────────
        private int _locTessMin;
        private int _locTessMax;
        private int _locDistMin;
        private int _locDistMax;
        private int _locUseCellCulling;
        private int _locUseCellHiZCulling;
        private int _locMinTileX;
        private int _locMinTileY;
        private int _locDepthRange;
        private int _locHiZMipCount;
        private int _locHiZNew;
        private int _locOuterBlendStart;

        // ── FS 공통 유니폼 ────────────────────────────────────────────
        private int _locDebugMode;
        private int _locShowGridLines;

        // ── 페이드 유니폼 ─────────────────────────────────────────────
        private int _locCurrentTime;
        private int _locFadeStartTime;
        private int _locFadeDuration;

        // ── 원거리 지형 핸들 ──────────────────────────────────────────
        private int _locFarHeightHandle;
        private int _locFarNormalHandle;
        private int _locFarWorldOrigin;
        private int _locFarWorldSize;

        // ── 중거리 지형 핸들 ──────────────────────────────────────────
        private int _locMidElevHandle;
        private int _locMidNormalHandle;
        private int _locMidWorldOrigin;
        private int _locMidWorldSize;

        // ── 지형 텍스처 파라미터 (u 접두사, 매 프레임 캐싱) ──────────
        private int _locColorTexcoordScaling;
        private int _locSlopeBlendEdge0;
        private int _locSlopeBlendEdge1;
        private int _locFaultMapScale;
        private int _locFaultDisplacementScale;
        private int _locFaultZoneWidth;
        private int _locFaultZoneIntensity;
        private int _locIsDetailMap;
        private int _locHeight0;
        private int _locHeight1;
        private int _locHeight2;
        private int _locHeight3;
        private int _locHeight4;

        // ── SDF ISO 파라미터 ──────────────────────────────────────────
        private int _locSdfRange;
        private int _locFeatureEdge;
        private int _locIsoWater;
        private int _locIsoMotorway;
        private int _locIsoRoad;
        private int _locIsoPath;
        private int _locRiverBankWidth;

        // ── uHiZMaps[16] 샘플러 배열 ─────────────────────────────────
        private int[] _locHiZMaps = new int[16];

        public TerrainRenderShader(string projectPath) : base()
        {
            _name = GetType().Name;
            VertFileName = projectPath + VERT;
            TcsFileName = projectPath + TCS;
            TesFileName = projectPath + TES;
            FragFileName = projectPath + FRAG;
            InitCompileShader();
        }

        protected override void BindAttributes()
            => BindAttribute(0, "aPos");

        protected override void GetAllUniformLocations()
        {
            // TCS/TES
            _locTessMin = GetUniformLocation("uTessMin");
            _locTessMax = GetUniformLocation("uTessMax");
            _locDistMin = GetUniformLocation("uDistMin");
            _locDistMax = GetUniformLocation("uDistMax");
            _locUseCellCulling = GetUniformLocation("uUseCellCulling");
            _locUseCellHiZCulling = GetUniformLocation("uUseCellHiZCulling");
            _locMinTileX = GetUniformLocation("uMinTileX");
            _locMinTileY = GetUniformLocation("uMinTileY");
            _locDepthRange = GetUniformLocation("uDepthRange");
            _locHiZMipCount = GetUniformLocation("uHiZMipCount");
            _locHiZNew = GetUniformLocation("uHiZ");
            _locOuterBlendStart = GetUniformLocation("uOuterBlendStart");

            // FS 공통
            _locDebugMode = GetUniformLocation("uDebugMode");
            _locShowGridLines = GetUniformLocation("uShowGridLines");

            // 페이드
            _locCurrentTime = GetUniformLocation("uCurrentTime");
            _locFadeStartTime = GetUniformLocation("uFadeStartTime");
            _locFadeDuration = GetUniformLocation("uFadeDuration");

            // 원거리
            _locFarHeightHandle = GetUniformLocation("uFarHeightHandle");
            _locFarNormalHandle = GetUniformLocation("uFarNormalHandle");
            _locFarWorldOrigin = GetUniformLocation("uFarWorldOrigin");
            _locFarWorldSize = GetUniformLocation("uFarWorldSize");

            // 중거리
            _locMidElevHandle = GetUniformLocation("uMidElevHandle");
            _locMidNormalHandle = GetUniformLocation("uMidNormalHandle");
            _locMidWorldOrigin = GetUniformLocation("uMidWorldOrigin");
            _locMidWorldSize = GetUniformLocation("uMidWorldSize");

            // 지형 텍스처 파라미터
            _locColorTexcoordScaling = GetUniformLocation("uColorTexcoordScaling");
            _locSlopeBlendEdge0 = GetUniformLocation("uSlopeBlendEdge0");
            _locSlopeBlendEdge1 = GetUniformLocation("uSlopeBlendEdge1");
            _locFaultMapScale = GetUniformLocation("uFaultMapScale");
            _locFaultDisplacementScale = GetUniformLocation("uFaultDisplacementScale");
            _locFaultZoneWidth = GetUniformLocation("uFaultZoneWidth");
            _locFaultZoneIntensity = GetUniformLocation("uFaultZoneIntensity");
            _locIsDetailMap = GetUniformLocation("uIsDetailMap");
            _locHeight0 = GetUniformLocation("uHeight0");
            _locHeight1 = GetUniformLocation("uHeight1");
            _locHeight2 = GetUniformLocation("uHeight2");
            _locHeight3 = GetUniformLocation("uHeight3");
            _locHeight4 = GetUniformLocation("uHeight4");

            // SDF ISO 파라미터
            _locSdfRange = GetUniformLocation("uSdfRange");
            _locFeatureEdge = GetUniformLocation("uFeatureEdge");
            _locIsoWater = GetUniformLocation("uIsoWater");
            _locIsoMotorway = GetUniformLocation("uIsoMotorway");
            _locIsoRoad = GetUniformLocation("uIsoRoad");
            _locIsoPath = GetUniformLocation("uIsoPath");
            _locRiverBankWidth = GetUniformLocation("uRiverBankWidth");

            // uHiZMaps 샘플러 배열
            for (int i = 0; i < 16; i++)
                _locHiZMaps[i] = GetUniformLocation($"uHiZMaps[{i}]");

            if (DumpMissingUniforms) ReportMissingUniforms();
        }

        /// <summary>
        /// 로케이션 -1인 유니폼을 한 번에 출력한다.
        /// 선언이 없거나 셰이더 안에서 실제로 쓰이지 않아 제거된 경우 -1이 된다.
        /// </summary>
        private void ReportMissingUniforms()
        {
            (string Name, int Loc)[] all =
            {
                ("uTessMin",                _locTessMin),
                ("uTessMax",                _locTessMax),
                ("uDistMin",                _locDistMin),
                ("uDistMax",                _locDistMax),
                ("uUseCellCulling",         _locUseCellCulling),
                ("uUseCellHiZCulling",      _locUseCellHiZCulling),
                ("uMinTileX",               _locMinTileX),
                ("uMinTileY",               _locMinTileY),
                ("uDepthRange",             _locDepthRange),
                ("uHiZMipCount",            _locHiZMipCount),
                ("uHiZ",                    _locHiZNew),
                ("uOuterBlendStart",        _locOuterBlendStart),
                ("uDebugMode",              _locDebugMode),
                ("uShowGridLines",          _locShowGridLines),
                ("uCurrentTime",            _locCurrentTime),
                ("uFadeStartTime",          _locFadeStartTime),
                ("uFadeDuration",           _locFadeDuration),
                ("uFarHeightHandle",        _locFarHeightHandle),
                ("uFarNormalHandle",        _locFarNormalHandle),
                ("uFarWorldOrigin",         _locFarWorldOrigin),
                ("uFarWorldSize",           _locFarWorldSize),
                ("uMidElevHandle",          _locMidElevHandle),
                ("uMidNormalHandle",        _locMidNormalHandle),
                ("uMidWorldOrigin",         _locMidWorldOrigin),
                ("uMidWorldSize",           _locMidWorldSize),
                ("uColorTexcoordScaling",   _locColorTexcoordScaling),
                ("uSlopeBlendEdge0",        _locSlopeBlendEdge0),
                ("uSlopeBlendEdge1",        _locSlopeBlendEdge1),
                ("uFaultMapScale",          _locFaultMapScale),
                ("uFaultDisplacementScale", _locFaultDisplacementScale),
                ("uFaultZoneWidth",         _locFaultZoneWidth),
                ("uFaultZoneIntensity",     _locFaultZoneIntensity),
                ("uIsDetailMap",            _locIsDetailMap),
                ("uHeight0",                _locHeight0),
                ("uHeight1",                _locHeight1),
                ("uHeight2",                _locHeight2),
                ("uHeight3",                _locHeight3),
                ("uHeight4",                _locHeight4),
                ("uSdfRange",               _locSdfRange),
                ("uFeatureEdge",            _locFeatureEdge),
                ("uIsoWater",               _locIsoWater),
                ("uIsoMotorway",            _locIsoMotorway),
                ("uIsoRoad",                _locIsoRoad),
                ("uIsoPath",                _locIsoPath),
                ("uRiverBankWidth",         _locRiverBankWidth),
            };

            var sb = new System.Text.StringBuilder();
            foreach (var u in all)
                if (u.Loc < 0) sb.Append(u.Name).Append(' ');

            if (sb.Length > 0)
                Console.WriteLine($"[{_name}] 미사용/미선언 유니폼(loc=-1): {sb}");
        }

        // ── Load 메서드 ───────────────────────────────────────────────

        public void LoadShowGridLines(bool show)
            => LoadUniform1i(_locShowGridLines, show ? 1 : 0);

        /// <summary>시작 TextureUnit 기반 연속 바인딩 헬퍼.</summary>
        public void LoadHiZMaps(TextureUnit startUnit, int count)
        {
            int baseSlot = (int)startUnit - (int)TextureUnit.Texture0;
            int total = Math.Min(count, 16);
            for (int i = 0; i < total; i++)
                LoadUniform1i(_locHiZMaps[i], baseSlot + i);
        }

        public void LoadMidWorldBounds(float originX, float originY, float size)
        {
            LoadUniform2f(_locMidWorldOrigin, new Vertex2f(originX, originY));
            LoadUniform2f(_locMidWorldSize, new Vertex2f(size, size));
        }

        public void LoadFarWorldParam(float originX, float originY, float sizeX, float sizeY)
        {
            LoadUniform2f(_locFarWorldOrigin, new Vertex2f(originX, originY));
            LoadUniform2f(_locFarWorldSize, new Vertex2f(sizeX, sizeY));
        }

        public void LoadMidElevHandle(ulong handle)
            => LoadUniformHandle(_locMidElevHandle, handle);

        public void LoadMidNormalHandle(ulong handle)
            => LoadUniformHandle(_locMidNormalHandle, handle);

        public void LoadFarNormalHandle(ulong handle)
            => LoadUniformHandle(_locFarNormalHandle, handle);

        public void LoadFarHeightHandle(ulong handle)
            => LoadUniformHandle(_locFarHeightHandle, handle);

        public void LoadCurrentTime(float t)
            => LoadUniform1f(_locCurrentTime, t);

        public void LoadFadeStartTime(float t)
            => LoadUniform1f(_locFadeStartTime, t);

        public void LoadFadeDuration(float d)
            => LoadUniform1f(_locFadeDuration, d);

        /// <summary>외곽 링 블렌딩 시작 비율 (0.6 = 타일 안쪽 40% 지점).</summary>
        public void LoadOuterBlendStart(float blendStart)
            => LoadUniform1f(_locOuterBlendStart, blendStart);

        public void LoadHiZNew(int unit)
            => LoadUniform1i(_locHiZNew, unit);

        public void LoadHiZMipCount(int mipCount)
            => LoadUniform1i(_locHiZMipCount, mipCount);

        public void LoadDepthRange(float depthRange)
            => LoadUniform1f(_locDepthRange, depthRange);

        public void LoadMinTile(int minTileX, int minTileY)
        {
            LoadUniform1i(_locMinTileX, minTileX);
            LoadUniform1i(_locMinTileY, minTileY);
        }

        public void LoadUseCellCulling(bool use)
            => LoadUniform1i(_locUseCellCulling, use ? 1 : 0);

        public void LoadUseCellHiZCulling(bool use)
            => LoadUniform1i(_locUseCellHiZCulling, use ? 1 : 0);

        public void LoadTessParams(float tessMin, float tessMax, float distMin, float distMax)
        {
            LoadUniform1f(_locTessMin, tessMin);
            LoadUniform1f(_locTessMax, tessMax);
            LoadUniform1f(_locDistMin, distMin);
            LoadUniform1f(_locDistMax, distMax);
        }

        /// <summary>렌더링 / 디버그 출력 모드.</summary>
        public void LoadDebugMode(DebugMode mode)
            => LoadUniform1i(_locDebugMode, (int)mode);

        public void LoadColorTexcoordScaling(float value)
            => LoadUniform1f(_locColorTexcoordScaling, value);

        public void LoadSlopeBlendEdges(float edge0, float edge1)
        {
            LoadUniform1f(_locSlopeBlendEdge0, edge0);
            LoadUniform1f(_locSlopeBlendEdge1, edge1);
        }

        public void LoadFaultParams(float mapScale, float displacement, float zoneWidth, float intensity)
        {
            LoadUniform1f(_locFaultMapScale, mapScale);
            LoadUniform1f(_locFaultDisplacementScale, displacement);
            LoadUniform1f(_locFaultZoneWidth, zoneWidth);
            LoadUniform1f(_locFaultZoneIntensity, intensity);
        }

        public void LoadIsDetailMap(bool value)
            => LoadUniform1i(_locIsDetailMap, value ? 1 : 0);

        public void LoadHeightThresholds(float h0, float h1, float h2, float h3, float h4)
        {
            LoadUniform1f(_locHeight0, h0);
            LoadUniform1f(_locHeight1, h1);
            LoadUniform1f(_locHeight2, h2);
            LoadUniform1f(_locHeight3, h3);
            LoadUniform1f(_locHeight4, h4);
        }

        /// <summary>
        /// SDF 피처 너비 파라미터 일괄 설정.
        /// ISO 값이 높을수록 피처가 좁아진다.
        /// 계산식: iso = 1.0f - (목표너비m / sdfRange)
        /// </summary>
        public void LoadSdfParams(
            float sdfRange,
            float featureEdge,
            float isoWater,
            float isoMotorway,
            float isoRoad,
            float isoPath,
            float riverBankWidth)
        {
            LoadUniform1f(_locSdfRange, sdfRange);
            LoadUniform1f(_locFeatureEdge, featureEdge);
            LoadUniform1f(_locIsoWater, isoWater);
            LoadUniform1f(_locIsoMotorway, isoMotorway);
            LoadUniform1f(_locIsoRoad, isoRoad);
            LoadUniform1f(_locIsoPath, isoPath);
            LoadUniform1f(_locRiverBankWidth, riverBankWidth);
        }
    }
}