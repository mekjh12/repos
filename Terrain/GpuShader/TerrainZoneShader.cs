using Common;
using OpenGL;
using System;

namespace Terrain
{
    /// <summary>
    /// 고해상도 존(Zone) 지형 렌더링 전용 셰이더 래퍼.
    /// <para>
    /// GPU Driven 방식인 <see cref="TerrainRenderShader"/>와 달리,
    /// SSBO 인스턴싱 없이 존 하나씩 루프하며 아래 유니폼을 드로우콜마다 직접 업로드한다.
    /// </para>
    /// <list type="bullet">
    ///   <item><description><c>uWMin / uWMax</c> — 존 AABB</description></item>
    ///   <item><description><c>uHeightHandle</c> — Bindless 높이맵 핸들</description></item>
    ///   <item><description><c>uNormalHandle</c> — Bindless 법선맵 핸들</description></item>
    ///   <item><description><c>uFeatureHandle</c> — Bindless 피처맵 핸들 (없으면 0)</description></item>
    /// </list>
    /// 공통 지형 텍스처(ground0~4, rock, fault 등)는
    /// <see cref="TerrainTextureSet"/>의 UBO(binding 7)를 통해 자동으로 공유된다.
    /// </summary>
    public class TerrainZoneShader : ShaderProgramBase, IRenderShader
    {
        // ── 셰이더 파일 경로 ─────────────────────────────────────
        private const string VERT = @"\Terrain\GpuShader\terrain_zone.vert";
        private const string TCS = @"\Terrain\GpuShader\terrain_zone.tcs";
        private const string TES = @"\Terrain\GpuShader\terrain_zone.tes";
        private const string FRAG = @"\Terrain\GpuShader\terrain_zone.frag";

        // ── 유니폼 로케이션 캐시 ─────────────────────────────────
        // TCS
        private int _locTessMin;
        private int _locTessMax;
        private int _locDistMin;
        private int _locDistMax;

        // VERT / TES — 존 AABB
        private int _locWMin;
        private int _locWMax;
        private int _locHeightHandle;

        // FRAG — 존별 핸들
        private int _locNormalHandle;
        private int _locFeatureHandle;
        private int _locCurvHandle;
        private int _locTileWorldSize;

        // FRAG — 공통 파라미터 (TerrainRenderShader와 동일한 이름)
        private int _locDebugMode;
        private int _locColorTexcoordScaling;
        private int _locSlopeBlendEdge0;
        private int _locSlopeBlendEdge1;
        private int _locFaultMapScale;
        private int _locFaultDisplacementScale;
        private int _locFaultZoneWidth;
        private int _locFaultZoneIntensity;
        private int _locRiverEdgeDist;
        private int _locIsDetailMap;
        private int _locShowGridLines;
        private int _locHeight0, _locHeight1, _locHeight2, _locHeight3, _locHeight4;

        private int loc_blendFactor;    // float : 저해상도 ↔ 고해상도 블렌딩 계수
        private int loc_lowElevHandle;  // ulong : 저해상도 고도맵 핸들
        private int loc_lowWorldMin;
        private int loc_lowWorldSize;
        private int loc_outerBlendStart;  // float : 엣지 블렌딩 시작 비율
        private int loc_isOuterZone;      // int   : 1=최외곽존, 0=나머지

        private int loc_lowNormalHandle;
        private int loc_lowElevHandleFrag;
        private int loc_lowWorldMinFrag;
        private int loc_lowWorldSizeFrag;

        private int loc_windowMin;
        private int loc_windowMax;
        private int loc_outerBlendWidth;

        private int loc_prevWindowMin;
        private int loc_prevWindowMax;
        private int loc_windowLerp;

        private int _locTime;
        private int _locWaterNormalStrength;

        // ── 생성자 ───────────────────────────────────────────────
        public TerrainZoneShader(string projectPath) : base()
        {
            _name = GetType().Name;
            VertFileName = projectPath + VERT;
            TcsFileName = projectPath + TCS;
            TesFileName = projectPath + TES;
            FragFileName = projectPath + FRAG;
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
            _locDistMin = GetUniformLocation("uDistMin");
            _locDistMax = GetUniformLocation("uDistMax");

            // VERT / TES
            _locWMin = GetUniformLocation("uWMin");
            _locWMax = GetUniformLocation("uWMax");
            _locHeightHandle = GetUniformLocation("uHeightHandle");

            // FRAG — 존별 핸들
            _locNormalHandle = GetUniformLocation("uNormalHandle");
            _locFeatureHandle = GetUniformLocation("uFeatureHandle");
            _locCurvHandle = GetUniformLocation("uCurvHandle");
            _locTileWorldSize = GetUniformLocation("uTileWorldSize");

            // FRAG — 공통
            _locDebugMode = GetUniformLocation("uDebugMode");
            _locColorTexcoordScaling = GetUniformLocation("gColorTexcoordScaling");
            _locSlopeBlendEdge0 = GetUniformLocation("gSlopeBlendEdge0");
            _locSlopeBlendEdge1 = GetUniformLocation("gSlopeBlendEdge1");
            _locFaultMapScale = GetUniformLocation("gFaultMapScale");
            _locFaultDisplacementScale = GetUniformLocation("gFaultDisplacementScale");
            _locFaultZoneWidth = GetUniformLocation("gFaultZoneWidth");
            _locFaultZoneIntensity = GetUniformLocation("gFaultZoneIntensity");
            _locRiverEdgeDist = GetUniformLocation("gRiverEdgeDist");
            _locIsDetailMap = GetUniformLocation("gIsDetailMap");
            _locShowGridLines = GetUniformLocation("gShowGridLines");
            _locHeight0 = GetUniformLocation("gHeight0");
            _locHeight1 = GetUniformLocation("gHeight1");
            _locHeight2 = GetUniformLocation("gHeight2");
            _locHeight3 = GetUniformLocation("gHeight3");
            _locHeight4 = GetUniformLocation("gHeight4");

            // FRAG — 저해상도 ↔ 고해상도 블렌딩
            loc_blendFactor = GetUniformLocation("uBlendFactor");
            loc_lowElevHandle = GetUniformLocation("uLowElevHandle");
            loc_lowWorldMin = GetUniformLocation("uLowWorldMin");
            loc_lowWorldSize = GetUniformLocation("uLowWorldSize");
            loc_outerBlendStart = GetUniformLocation("uOuterBlendStart");
            loc_isOuterZone = GetUniformLocation("uIsOuterZone");

            // FRAG — 저해상도 핸들 (저해상도 렌더링 시 사용)
            loc_lowNormalHandle = GetUniformLocation("uLowNormalHandle");
            loc_lowElevHandleFrag = GetUniformLocation("uLowElevHandleFrag");
            loc_lowWorldMinFrag = GetUniformLocation("uLowWorldMinFrag");
            loc_lowWorldSizeFrag = GetUniformLocation("uLowWorldSizeFrag");

            loc_windowMin = GetUniformLocation("uWindowMin");
            loc_windowMax = GetUniformLocation("uWindowMax");
            loc_outerBlendWidth = GetUniformLocation("uOuterBlendWidth");

            loc_prevWindowMin = GetUniformLocation("uPrevWindowMin");
            loc_prevWindowMax = GetUniformLocation("uPrevWindowMax");
            loc_windowLerp = GetUniformLocation("uWindowLerp");

            _locTime = GetUniformLocation("gTime");
            _locWaterNormalStrength = GetUniformLocation("gWaterNormalStrength");
        }

        // ── 공개 Load 메서드 ──────────────────────────────────────

        public void LoadShowGridLines(bool show)
            => LoadUniform1i(_locShowGridLines, show ? 1 : 0);

        /// <summary>물 애니메이션 시간 (초) — 프레임마다 호출.</summary>
        public void LoadTime(float time)
            => LoadUniform1f(_locTime, time);

        /// <summary>물결 법선 노이즈 진폭 (기본 0.04).</summary>
        public void LoadWaterNormalStrength(float strength)
            => LoadUniform1f(_locWaterNormalStrength, strength);

        public void LoadPrevWindowBounds(float minX, float minY, float maxX, float maxY)
        {
            Gl.Uniform2f(loc_prevWindowMin, 1, new Vertex2f(minX, minY));
            Gl.Uniform2f(loc_prevWindowMax, 1, new Vertex2f(maxX, maxY));
        }

        /// <summary>윈도우 전환 보간 계수 (0 = 이전 윈도우, 1 = 현재 윈도우)</summary>
        public void LoadWindowLerp(float t)
            => Gl.Uniform1(loc_windowLerp, t);

        public void LoadCurvHandle(ulong handle)
            => Gl.Uniform2ui(_locCurvHandle, 1, handle);

        public void LoadWindowBounds(float minX, float minY, float maxX, float maxY)
        {
            Gl.Uniform2f(loc_windowMin, 1, new Vertex2f(minX, minY));
            Gl.Uniform2f(loc_windowMax, 1, new Vertex2f(maxX, maxY));
        }

        public void LoadOuterBlendWidth(float meters)
            => Gl.Uniform1(loc_outerBlendWidth, meters);

        /// <summary>저해상도 법선맵 bindless 핸들 (최외곽존 엣지 블렌딩용)</summary>
        public void LoadLowNormalHandle(ulong handle)
        {
            if (loc_lowNormalHandle >= 0)
                Gl.Uniform2ui(loc_lowNormalHandle, 1, handle);
        }

        /// <summary>frag 용 저해상도 고도/월드 범위 (최외곽존 알베도 블렌딩용)</summary>
        public void LoadLowFragBounds(ulong elevHandle,
            float minX, float minY, float sizeX, float sizeY)
        {
            if (loc_lowElevHandleFrag >= 0)
                Gl.Uniform2ui(loc_lowElevHandleFrag, 1, elevHandle);
            Gl.Uniform2f(loc_lowWorldMinFrag, 1, new Vertex2f(minX, minY));
            Gl.Uniform2f(loc_lowWorldSizeFrag, 1, new Vertex2f(sizeX, sizeY));
        }

        /// <summary>
        /// 최외곽존 엣지 블렌딩 시작 비율.
        /// 0.6 = 존 안쪽 40% 지점부터 FarTerrain 과 블렌딩 시작.
        /// 내곽존은 0.0 전달.
        /// </summary>
        public void LoadOuterBlendStart(float blendStart)
            => Gl.Uniform1(loc_outerBlendStart, blendStart);

        /// <summary>최외곽존 여부. 1 = Normal 링, 0 = Critical/High.</summary>
        public void LoadIsOuterZone(int isOuter)
            => Gl.Uniform1(loc_isOuterZone, isOuter);

        public void LoadLowWorldBounds(float minX, float minY, float sizeX, float sizeY)
        {
            Gl.Uniform2f(loc_lowWorldMin, 1, new Vertex2f(minX, minY));
            Gl.Uniform2f(loc_lowWorldSize, 1, new Vertex2f(sizeX, sizeY));
        }

        /// <summary>저해상도 ↔ 고해상도 블렌딩 계수 (0=저해상도, 1=고해상도)</summary>
        public void LoadBlendFactor(float blendFactor)
            => Gl.Uniform1(loc_blendFactor, blendFactor);

        /// <summary>저해상도 고도맵 bindless 핸들</summary>
        public void LoadLowElevHandle(ulong handle)
        {
            if (loc_lowElevHandle >= 0)
                Gl.Uniform2ui(loc_lowElevHandle, 1, handle);
        }

        /// <summary>테셀레이션 파라미터 (TCS 공통, 매 드로우콜 전 1회만 호출).</summary>
        public void LoadTessParams(float tessMin, float tessMax, float distMin, float distMax)
        {
            LoadUniform1f(_locTessMin, tessMin);
            LoadUniform1f(_locTessMax, tessMax);
            LoadUniform1f(_locDistMin, distMin);
            LoadUniform1f(_locDistMax, distMax);
        }

        /// <summary>타일 월드 크기(미터) — 드로우콜마다 호출.</summary>
        public void LoadTileWorldSize(float widthMeters, float heightMeters)
            => Gl.Uniform2f(_locTileWorldSize, 1, new Vertex2f(widthMeters, heightMeters));

        /// <summary>존 AABB — 드로우콜마다 호출.</summary>
        public void LoadWorldBounds(float minX, float minY, float minZ,
                                    float maxX, float maxY, float maxZ)
        {
            Gl.Uniform3f(_locWMin, 1, new Vertex3f(minX, minY, minZ));
            Gl.Uniform3f(_locWMax, 1, new Vertex3f(maxX, maxY, maxZ));
        }

        /// <summary>Bindless 높이맵 핸들 — 드로우콜마다 호출.</summary>
        public void LoadHeightHandle(ulong handle)
            => Gl.Uniform2ui(_locHeightHandle, 1, handle);

        /// <summary>Bindless 법선맵 핸들 — 드로우콜마다 호출. 없으면 0 전달.</summary>
        public void LoadNormalHandle(ulong handle)
            => Gl.Uniform2ui(_locNormalHandle, 1, handle);

        /// <summary>Bindless 피처맵 핸들 — 드로우콜마다 호출. 없으면 0 전달.</summary>
        public void LoadFeatureHandle(ulong handle)
            => Gl.Uniform2ui(_locFeatureHandle, 1, handle);

        // ── 공통 파라미터 (프레임당 1회) ──────────────────────────

        public void LoadDebugMode(TerrainRenderShader.DebugMode mode)
            => LoadUniform1i(_locDebugMode, (int)mode);

        public void LoadColorTexcoordScaling(float value)
            => LoadUniform1f(_locColorTexcoordScaling, value);

        public void LoadSlopeBlendEdges(float edge0, float edge1)
        {
            LoadUniform1f(_locSlopeBlendEdge0, edge0);
            LoadUniform1f(_locSlopeBlendEdge1, edge1);
        }

        public void LoadFaultParams(float mapScale, float displacement,
                                    float zoneWidth, float intensity)
        {
            LoadUniform1f(_locFaultMapScale, mapScale);
            LoadUniform1f(_locFaultDisplacementScale, displacement);
            LoadUniform1f(_locFaultZoneWidth, zoneWidth);
            LoadUniform1f(_locFaultZoneIntensity, intensity);
        }

        public void LoadRiverEdgeDist(int dist)
            => LoadUniform1i(_locRiverEdgeDist, dist);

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
    }
}