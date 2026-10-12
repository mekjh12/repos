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
    /// Vertex Shader가 originX/Y + tileRadius로 청크 월드 위치를 직접 계산한다.
    /// </summary>
    public class TerrainRenderShader : ShaderProgramBase, IRenderShader
    {
        private const string VERT = @"\Terrain\GpuShader\terrain_gpu.vert";
        private const string TCS  = @"\Terrain\GpuShader\terrain_gpu.tcs";
        private const string TES  = @"\Terrain\GpuShader\terrain_gpu.tes";
        private const string FRAG = @"\Terrain\GpuShader\terrain_gpu.frag";

        /// <summary>프래그먼트 셰이더 렌더링 / 디버그 출력 모드</summary>
        public enum DebugMode
        {
            Checker      = 0,   // 체커보드 — 테셀레이션 UV 확인
            PatchRough   = 1,   // 패치 거칠기 (subPatchCurvature)
            NormalRaw    = 2,   // 법선맵 원본 RGB — 마젠타면 핸들 미장착
            NormalWorld  = 3,   // 디코딩된 월드 법선 — 평지가 푸르면 정상
            FeatureMap   = 4,   // 피처맵 디코딩 — 강=파랑, 도로=종류별 색
            TileIndex    = 5,   // 타일 인덱스 해시 색 — 타일 경계 확인
            Lit          = 6,   // 실제 법선 + 무채색 알베도 — 디퍼드 라이팅 검증
            Normal       = 7,   // 실제 지형 렌더링 (기본값)
        }

        /// <summary>모드 개수 — NextDebugMode 순환에 사용</summary>
        public const int DEBUG_MODE_COUNT = 8;

        private int _locTessMin;
        private int _locTessMax;
        private int _locDistMin;
        private int _locDistMax;
        private int _locDebugMode;
        private int _locUseCellCulling;
        private int _locUseCellHiZCulling;
        private int _locMinTileX;
        private int _locMinTileY;
        private int _locDepthRange;
        private int _locHiZMipCount;
        private int _locHiZNew;

        private int _locFeatureHandle;

        private int _locCurrentTime;
        private int _locFadeStartTime;
        private int _locFadeDuration;
        private int _locFarHeightHandle;
        private int _locFarWorldOrigin;
        private int _locFarWorldSize;
        private int _locFarNormalHandle;
        private int _locOuterBlendStart;

        private int _locMidElevHandle;
        private int _locMidNormalHandle;
        private int _locMidWorldOrigin;
        private int _locMidWorldSize;

        // uHiZMaps[16] 유니폼 로케이션 배열
        private int[] _locHiZMaps = new int[16];

        public TerrainRenderShader(string projectPath) : base()
        {
            _name = GetType().Name;
            VertFileName = projectPath + VERT;
            TcsFileName  = projectPath + TCS;
            TesFileName  = projectPath + TES;
            FragFileName = projectPath + FRAG;
            InitCompileShader();
        }

        protected override void BindAttributes()
            => BindAttribute(0, "aPos");

        protected override void GetAllUniformLocations()
        {
            _locTessMin   = GetUniformLocation("uTessMin");
            _locTessMax   = GetUniformLocation("uTessMax");
            _locDistMin   = GetUniformLocation("uDistMin");
            _locDistMax   = GetUniformLocation("uDistMax");
            _locDebugMode = GetUniformLocation("uDebugMode");
            _locUseCellCulling = GetUniformLocation("uUseCellCulling");
            _locUseCellHiZCulling = GetUniformLocation("uUseCellHiZCulling");
            _locMinTileX = GetUniformLocation("uMinTileX");
            _locMinTileY = GetUniformLocation("uMinTileY");
            _locDepthRange = GetUniformLocation("uDepthRange");
            _locHiZMipCount = GetUniformLocation("uHiZMipCount");
            _locHiZNew = GetUniformLocation("uHiZ");

            _locFeatureHandle = GetUniformLocation("uFeatureHandle");
            _locMidElevHandle = GetUniformLocation("uMidElevHandle");
            _locMidNormalHandle = GetUniformLocation("uMidNormalHandle");
            _locMidWorldOrigin = GetUniformLocation("uMidWorldOrigin");
            _locMidWorldSize = GetUniformLocation("uMidWorldSize");
            _locCurrentTime = GetUniformLocation("uCurrentTime");
            _locFadeStartTime = GetUniformLocation("uFadeStartTime");
            _locFadeDuration = GetUniformLocation("uFadeDuration");
            _locFarHeightHandle = GetUniformLocation("uFarHeightHandle");
            _locFarWorldOrigin = GetUniformLocation("uFarWorldOrigin");
            _locFarWorldSize = GetUniformLocation("uFarWorldSize");
            _locFarNormalHandle = GetUniformLocation("uFarNormalHandle");
            _locOuterBlendStart = GetUniformLocation("uOuterBlendStart");

            // uHiZMaps 샘플러 배열 유니폼 로케이션 캐싱
            for (int i = 0; i < 16; i++)
                _locHiZMaps[i] = GetUniformLocation($"uHiZMaps[{i}]");

        }

        /// <summary>
        /// 시작 TextureUnit 기반 연속 바인딩 헬퍼 (예: Texture0부터 count개)
        /// </summary>
        public void LoadHiZMaps(TextureUnit startUnit, int count)
        {
            int baseSlot = (int)startUnit - (int)TextureUnit.Texture0;
            int total = Math.Min(count, 16);
            for (int i = 0; i < total; i++)
            {
                Gl.Uniform1(_locHiZMaps[i], baseSlot + i);
            }
        }

        public void LoadMidWorldBounds(float originX, float originY, float size)
        {
            Gl.Uniform2(_locMidWorldOrigin, originX, originY);
            Gl.Uniform2(_locMidWorldSize, size, size);
        }

        public void LoadMidElevHandle(ulong handle)
            => Gl.Uniform2ui(_locMidElevHandle, 1, handle);

        public void LoadMidNormalHandle(ulong handle)
            => Gl.Uniform2ui(_locMidNormalHandle, 1, handle);

        public void LoadFeatureHandle(ulong handle)
            => Gl.Uniform2ui(_locFeatureHandle, 1, handle);

        public void LoadFarNormalHandle(ulong handle)
            => Gl.Uniform2ui(_locFarNormalHandle, 1, handle);

        public void LoadCurrentTime(float t)
            => LoadUniform1f(_locCurrentTime, t);

        public void LoadFadeStartTime(float t)
            => LoadUniform1f(_locFadeStartTime, t);

        public void LoadFadeDuration(float d)
            => LoadUniform1f(_locFadeDuration, d);

        public void LoadFarHeightHandle(ulong handle)
        {
            Gl.Uniform2ui(_locFarHeightHandle, 1, handle);
        }

        /// <summary>
        /// 외곽 링 블렌딩 시작 비율.
        /// 0.6 = 타일 엣지 안쪽 40% 지점부터 Far와 블렌딩 시작.
        /// </summary>
        public void LoadOuterBlendStart(float blendStart)
            => LoadUniform1f(_locOuterBlendStart, blendStart);

        public void LoadFarWorldParam(float originX, float originY, float sizeX, float sizeY)
        {
            Gl.Uniform2f(_locFarWorldOrigin, 1, new Vertex2f(originX, originY));
            Gl.Uniform2f(_locFarWorldSize, 1, new Vertex2f(sizeX, sizeY));
        }

        public void LoadHiZNew(int unit)
        {
            LoadUniform1i(_locHiZNew, unit);
        }

        public void LoadHiZMipCount(int mipCount)
        {
            LoadUniform1i(_locHiZMipCount, mipCount);
        }

        public void LoadDepthRange(float depthRange)
        {
            LoadUniform1f(_locDepthRange, depthRange);
        }

        public void LoadMinTile(int minTileX, int minTileY)
        {
            LoadUniform1i(_locMinTileX, minTileX);
            LoadUniform1i(_locMinTileY, minTileY);
        }

        public void LoadUseCellCulling(bool use)
        {
            LoadUniform1i(_locUseCellCulling, use ? 1 : 0);
        }

        public void LoadUseCellHiZCulling(bool use)
        {
            LoadUniform1i(_locUseCellHiZCulling, use ? 1 : 0);
        } 

        public void LoadTessParams(float tessMin, float tessMax, float distMin, float distMax)
        {
            LoadUniform1f(_locTessMin, tessMin);
            LoadUniform1f(_locTessMax, tessMax);
            LoadUniform1f(_locDistMin, distMin);
            LoadUniform1f(_locDistMax, distMax);
        }

        /// <summary>
        /// 렌더링 / 디버그 출력 모드를 설정한다.
        /// <see cref="DebugMode.Normal"/> 이 실제 렌더링 경로이고,
        /// 나머지는 진단용이다.
        /// </summary>
        public void LoadDebugMode(DebugMode mode)
        {
            LoadUniform1i(_locDebugMode, (int)mode);
        }

        public void LoadColorTexcoordScaling(float value)
            => Gl.Uniform1(GetUniformLocation("gColorTexcoordScaling"), value);

        public void LoadSlopeBlendEdges(float edge0, float edge1)
        {
            Gl.Uniform1(GetUniformLocation("gSlopeBlendEdge0"), edge0);
            Gl.Uniform1(GetUniformLocation("gSlopeBlendEdge1"), edge1);
        }

        public void LoadFaultParams(float mapScale, float displacement, float zoneWidth, float intensity)
        {
            Gl.Uniform1(GetUniformLocation("gFaultMapScale"), mapScale);
            Gl.Uniform1(GetUniformLocation("gFaultDisplacementScale"), displacement);
            Gl.Uniform1(GetUniformLocation("gFaultZoneWidth"), zoneWidth);
            Gl.Uniform1(GetUniformLocation("gFaultZoneIntensity"), intensity);
        }

        public void LoadRiverEdgeDist(int dist)
            => Gl.Uniform1(GetUniformLocation("gRiverEdgeDist"), dist);

        public void LoadIsDetailMap(bool value)
            => Gl.Uniform1(GetUniformLocation("gIsDetailMap"), value ? 1 : 0);

        public void LoadHeightThresholds(float h0, float h1, float h2, float h3, float h4)
        {
            Gl.Uniform1(GetUniformLocation("gHeight0"), h0);
            Gl.Uniform1(GetUniformLocation("gHeight1"), h1);
            Gl.Uniform1(GetUniformLocation("gHeight2"), h2);
            Gl.Uniform1(GetUniformLocation("gHeight3"), h3);
            Gl.Uniform1(GetUniformLocation("gHeight4"), h4);
        }
    }
}