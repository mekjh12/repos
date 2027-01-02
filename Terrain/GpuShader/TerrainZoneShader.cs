using Common;
using OpenGL;

namespace Terrain
{
    /// <summary>근거리 지형을 어디에 그리는가</summary>
    public enum TerrainZoneTarget
    {
        Screen,     // G-버퍼
        Shadow,     // 섀도맵
        HiZ,        // HiZ 의 깊이
    }

    /// <summary>
    /// 근거리(존) 지형 렌더링 셰이더 래퍼.
    /// <para>
    /// GPU Driven 방식인 <see cref="TerrainRenderShader"/>와 달리
    /// SSBO 인스턴싱 없이 존 하나씩 루프하며 존별 uniform 을 드로우콜마다 올린다.
    /// </para>
    /// <list type="bullet">
    ///   <item><description>공통 파라미터(높이 구간·경사·단층·법선 강도·디버그·격자선) → <see cref="TerrainParamBlock"/> UBO (binding 3)</description></item>
    ///   <item><description>공통 텍스처(ground0~4, rock, road, river, fault, detail) → <c>BindlessTerrainTextures</c> UBO (binding 7)</description></item>
    ///   <item><description>카메라 / 시간 → <c>CameraUBO</c> (binding 0)</description></item>
    /// </list>
    /// 따라서 이 클래스는 존·윈도우·테셀레이션 관련 uniform 만 다룬다.
    ///
    /// ※ 로케이션이 -1 인 uniform 에 Gl.Uniform* 을 호출하면 드라이버에 따라 크래시하므로
    ///   모든 Load* 는 가드된 헬퍼를 경유한다.
    /// </summary>
    public class TerrainZoneShader : ShaderProgramBase, IRenderShader
    {
        // ── 셰이더 파일 경로 ─────────────────────────────────────
        private const string VERT = @"\Terrain\GpuShader\terrain_near.vert";
        private const string TCS = @"\Terrain\GpuShader\terrain_zone.tcs";
        private const string TES = @"\Terrain\GpuShader\terrain_near.tes";
        private const string FRAG = @"\Terrain\GpuShader\terrain_near.frag";
        private const string FRAG_SHADOW = @"\Terrain\GpuShader\terrain_shadow.frag";   // 섀도맵: 깊이 전용 (본문 비어 있음)
        private const string FRAG_HIZ = @"\Terrain\GpuShader\terrain_hiz.frag";         // HiZ: 거리에 비례하는 깊이

        // ── TCS : 테셀레이션 / 컬링 ──────────────────────────────
        private int _locTessMin;
        private int _locTessMax;
        private int _locTessDistMin;
        private int _locTessDistMax;
        private int _locNearCellCulling;

        // ── VERT : 존 ────────────────────────────────────────────
        private int _locWMin;
        private int _locWMax;
        private int _locHeightHandle;
        private int _locCurvHandle;
        private int _locEdgeHandle;


        // ── 저해상도(mid 타일) : TCS / TES / FRAG 공용 ───────────
        private int _locLowElevHandle;
        private int _locLowNormalHandle;
        private int _locLowWorldMin;
        private int _locLowWorldSize;

        // ── TES : 블렌딩 / 윈도우 ────────────────────────────────
        private int _locBlendFactor;
        private int _locWindowMin;
        private int _locWindowMax;
        private int _locPrevWindowMin;
        private int _locPrevWindowMax;
        private int _locWindowLerp;
        private int _locOuterBlendWidth;

        // ── FRAG : 존별 핸들 ─────────────────────────────────────
        private int _locNormalHandle;
        private int _locSdfHandle;          // 존이 속한 mid 타일 SDF
        private int _locZoneFeatureHandle;  // 존 피처맵 (R8ui 비트플래그)
        private int _locYardMaskHandle;     // 존 마당 마스크 (R8, 마당과 고샅 = 다져진 흙)
        private int _locRoadHandle;         // 존 길 그림 (RGBA8, 놓은 길)
        private int _locFarmHandle;         // 존 논밭 그림 (RGBA8, 둘레까지의 거리와 논, 밭)
        private int _locFarmSoilHandle;     // 논밭의 흙 무늬 (inc_farm_ground.glsl)
        private int _locLandUseHandle;      // 먼 땅의 쓰임새 (inc_land_use.glsl)
        private int _locCropTerm;           // 절기 (inc_crop.glsl)
        private int _locEditMaskHandle;     // 존 편집 마스크 (R8, 파거나 올린 곳 = 흙색)
        private int _locTurfHandle;         // 땅의 풀 무늬 (inc_grass_turf.glsl)

        // ── FRAG : 근거리 피처 파라미터 (셰이더 //= 기본값 있음, 튜닝용) ──
        private int _locNearMotorwayHalfWM;
        private int _locNearPrimaryHalfWM;
        private int _locNearLowroadHalfWM;

        // ── 생성자 ───────────────────────────────────────────────
        /// <param name="target">무엇에 그리는가. 프래그먼트만 다르고 vert/tcs/tes 는 같아 메시가 일치한다</param>
        public TerrainZoneShader(string projectPath, TerrainZoneTarget target = TerrainZoneTarget.Screen) : base()
        {
            _name = target == TerrainZoneTarget.Screen ? GetType().Name : GetType().Name + "_" + target;
            VertFileName = projectPath + VERT;
            TcsFileName = projectPath + TCS;
            TesFileName = projectPath + TES;
            FragFileName = projectPath + (target == TerrainZoneTarget.Shadow ? FRAG_SHADOW : target == TerrainZoneTarget.HiZ ? FRAG_HIZ : FRAG);
            InitCompileShader();
        }

        // ── 어트리뷰트 바인딩 ─────────────────────────────────────
        protected override void BindAttributes()
            => BindAttribute(0, "aPos");

        // ── 유니폼 로케이션 초기화 ────────────────────────────────
        protected override void GetAllUniformLocations()
        {
            // TCS
            _locTessMin = GetUniformLocation("uTessMin");
            _locTessMax = GetUniformLocation("uTessMax");
            _locTessDistMin = GetUniformLocation("uTessDistMin");
            _locTessDistMax = GetUniformLocation("uTessDistMax");
            _locNearCellCulling = GetUniformLocation("uNearCellCulling");

            // VERT
            _locWMin = GetUniformLocation("uWMin");
            _locWMax = GetUniformLocation("uWMax");
            _locHeightHandle = GetUniformLocation("uHeightHandle");
            _locCurvHandle = GetUniformLocation("uCurvHandle");
            _locEdgeHandle = GetUniformLocation("uEdgeHandle");

            // 저해상도
            _locLowElevHandle = GetUniformLocation("uLowElevHandle");
            _locLowNormalHandle = GetUniformLocation("uLowNormalHandle");
            _locLowWorldMin = GetUniformLocation("uLowWorldMin");
            _locLowWorldSize = GetUniformLocation("uLowWorldSize");

            // TES
            _locBlendFactor = GetUniformLocation("uBlendFactor");
            _locWindowMin = GetUniformLocation("uWindowMin");
            _locWindowMax = GetUniformLocation("uWindowMax");
            _locPrevWindowMin = GetUniformLocation("uPrevWindowMin");
            _locPrevWindowMax = GetUniformLocation("uPrevWindowMax");
            _locWindowLerp = GetUniformLocation("uWindowLerp");
            _locOuterBlendWidth = GetUniformLocation("uOuterBlendWidth");

            // FRAG
            _locNormalHandle = GetUniformLocation("uNormalHandle");
            _locSdfHandle = GetUniformLocation("uSdfHandle");
            _locZoneFeatureHandle = GetUniformLocation("uZoneFeatureHandle");
            _locYardMaskHandle = GetUniformLocation("uYardMaskHandle");
            _locRoadHandle = GetUniformLocation("uRoadHandle");
            _locFarmHandle = GetUniformLocation("uFarmHandle");
            _locFarmSoilHandle = GetUniformLocation("uFarmSoilHandle");
            _locLandUseHandle = GetUniformLocation("uLandUseHandle");
            _locCropTerm = GetUniformLocation("uCropTerm");
            _locEditMaskHandle = GetUniformLocation("uEditMaskHandle");
            _locTurfHandle = GetUniformLocation("uTurfHandle");

            // FRAG 피처 파라미터
            _locNearMotorwayHalfWM = GetUniformLocation("uNearMotorwayHalfWM");
            _locNearPrimaryHalfWM = GetUniformLocation("uNearPrimaryHalfWM");
            _locNearLowroadHalfWM = GetUniformLocation("uNearLowroadHalfWM");
        }

        // ── 프레임당 1회 ─────────────────────────────────────────

        /// <summary>테셀레이션 파라미터 (TCS, inc_tess.glsl 이름과 동일).</summary>
        public void LoadTessParams(float tessMin, float tessMax, float distMin, float distMax)
        {
            LoadUniform1f(_locTessMin, tessMin);
            LoadUniform1f(_locTessMax, tessMax);
            LoadUniform1f(_locTessDistMin, distMin);
            LoadUniform1f(_locTessDistMax, distMax);
        }

        /// <summary>존 엣지 레벨 맵 핸들 (없으면 0 → Outer 하한 생략).</summary>
        public void LoadEdgeHandle(ulong handle)
            => LoadUniformHandle(_locEdgeHandle, handle);

        /// <summary>존 피처맵 핸들 (R8ui 비트플래그, WATER_DIST/WATER/ROAD).</summary>
        public void LoadZoneFeatureHandle(ulong handle)
            => LoadUniformHandle(_locZoneFeatureHandle, handle);

        /// <summary>존 편집 마스크 핸들 (없으면 0 → 흙색 없음).</summary>
        public void LoadEditMaskHandle(ulong handle)
            => LoadUniformHandle(_locEditMaskHandle, handle);

        /// <summary>존 마당 마스크 핸들. 0 이면 흙바닥 없음.</summary>
        public void LoadRoadHandle(ulong handle)
            => LoadUniformHandle(_locRoadHandle, handle);
        public void LoadYardMaskHandle(ulong handle)
            => LoadUniformHandle(_locYardMaskHandle, handle);

        /// <summary>존 논밭 그림 핸들. 0 이면 논밭 없음.</summary>
        public void LoadFarmHandle(ulong handle)
            => LoadUniformHandle(_locFarmHandle, handle);

        /// <summary>논밭의 흙 무늬 핸들. 모든 존이 함께 쓴다.</summary>
        public void LoadFarmSoil(ulong handle)
            => LoadUniformHandle(_locFarmSoilHandle, handle);

        /// <summary>먼 땅의 쓰임새 핸들 (`LandUseMap`). 0 이면 가장자리에서 논밭이 사라진다.</summary>
        public void LoadLandUse(ulong handle)
            => LoadUniformHandle(_locLandUseHandle, handle);

        /// <summary>절기 (0 ~ 24). 논의 땅색이 벼와 함께 바뀐다.</summary>
        public void LoadCropTerm(float term)
            => LoadUniform1f(_locCropTerm, term);

        /// <summary>풀 무늬 텍스처의 핸들. 0 이면 무늬 없이 풀밭 색만 칠한다.</summary>
        public void LoadTurf(ulong handle)
            => LoadUniformHandle(_locTurfHandle, handle);

        /// <summary>셀 단위 프러스텀 컬링 on/off. 구멍이 보이면 끈다.</summary>
        public void LoadCellCulling(bool enable)
            => LoadUniform1i(_locNearCellCulling, enable ? 1 : 0);

        /// <summary>현재 3×3 존 윈도우 월드 범위.</summary>
        public void LoadWindowBounds(float minX, float minY, float maxX, float maxY)
        {
            LoadUniform2f(_locWindowMin, new Vertex2f(minX, minY));
            LoadUniform2f(_locWindowMax, new Vertex2f(maxX, maxY));
        }

        /// <summary>이전 3×3 존 윈도우 월드 범위 (윈도우 전환 중 보간용).</summary>
        public void LoadPrevWindowBounds(float minX, float minY, float maxX, float maxY)
        {
            LoadUniform2f(_locPrevWindowMin, new Vertex2f(minX, minY));
            LoadUniform2f(_locPrevWindowMax, new Vertex2f(maxX, maxY));
        }

        /// <summary>윈도우 전환 보간 계수 (0 = 이전 윈도우, 1 = 현재 윈도우).</summary>
        public void LoadWindowLerp(float t)
            => LoadUniform1f(_locWindowLerp, t);

        /// <summary>윈도우 경계 블렌딩 폭 (m). 경계에서 mid 높이 → 안쪽으로 존 높이.</summary>
        public void LoadOuterBlendWidth(float meters)
            => LoadUniform1f(_locOuterBlendWidth, meters);

        /// <summary>
        /// 근거리 피처 폭 (m). 셰이더 기본값은 mid 의 iso × range 와 같다
        /// (고속도로 14.6 / 주요도로 14.9 / 소로 4.0).
        /// </summary>
        public void LoadFeatureHalfWidths(float motorway, float primary, float lowroad)
        {
            LoadUniform1f(_locNearMotorwayHalfWM, motorway);
            LoadUniform1f(_locNearPrimaryHalfWM, primary);
            LoadUniform1f(_locNearLowroadHalfWM, lowroad);
        }

        /// <summary>존 AABB.</summary>
        public void LoadWorldBounds(float minX, float minY, float minZ,
                                    float maxX, float maxY, float maxZ)
        {
            LoadUniform3fSafe(_locWMin, minX, minY, minZ);
            LoadUniform3fSafe(_locWMax, maxX, maxY, maxZ);
        }

        /// <summary>존 고도맵 핸들.</summary>
        public void LoadHeightHandle(ulong handle)
            => LoadUniformHandle(_locHeightHandle, handle);

        /// <summary>존 법선맵 핸들 (없으면 0 → mid 타일 법선 사용).</summary>
        public void LoadNormalHandle(ulong handle)
            => LoadUniformHandle(_locNormalHandle, handle);

        /// <summary>존 곡률맵 핸들 (없으면 0 → 곡률 보정 생략).</summary>
        public void LoadCurvHandle(ulong handle)
            => LoadUniformHandle(_locCurvHandle, handle);

        /// <summary>존 로딩 페이드 (0 = 저해상도, 1 = 고해상도).</summary>
        public void LoadBlendFactor(float blendFactor)
            => LoadUniform1f(_locBlendFactor, blendFactor);

        /// <summary>
        /// 존이 속한 mid 타일 정보. 같은 타일에 속한 존끼리는 값이 같다.
        /// </summary>
        /// <param name="elevHandle">mid 타일 고도맵</param>
        /// <param name="normalHandle">mid 타일 법선맵</param>
        /// <param name="sdfHandle">mid 타일 SDF (R=수계 G=고속도로 B=주요도로 A=소로)</param>
        public void LoadLowTile(ulong elevHandle, ulong normalHandle, ulong sdfHandle,
                                float minX, float minY, float sizeX, float sizeY)
        {
            LoadUniformHandle(_locLowElevHandle, elevHandle);
            LoadUniformHandle(_locLowNormalHandle, normalHandle);
            LoadUniformHandle(_locSdfHandle, sdfHandle);
            LoadUniform2f(_locLowWorldMin, new Vertex2f(minX, minY));
            LoadUniform2f(_locLowWorldSize, new Vertex2f(sizeX, sizeY));
        }

        // ── 내부 헬퍼 ────────────────────────────────────────────

        /// <summary>로케이션 가드가 있는 vec3 업로드.</summary>
        private static void LoadUniform3fSafe(int loc, float x, float y, float z)
        {
            if (loc < 0) return;
            Gl.Uniform3f(loc, 1, new Vertex3f(x, y, z));
        }
    }
}