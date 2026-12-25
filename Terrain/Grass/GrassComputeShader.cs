using Common;
using OpenGL;

namespace Terrain.Grass
{
    /// <summary>
    /// 풀잎 생성 컴퓨트 셰이더 래퍼.
    /// <para>
    /// 존 하나당 <c>DispatchCompute(16, 16, 1)</c> — 워크그룹 하나가 셀(16m) 하나를 맡는다.
    /// 유니폼 이름은 terrain_near.vert / .tes 와 일부러 동일하게 맞춰
    /// <see cref="TerrainZoneShader"/> 가 올리는 값을 그대로 복사해 쓸 수 있게 했다.
    /// </para>
    /// <para>
    /// ※ <c>ComputeFileName</c> 은 TerrainCullComputeShader 가 쓰는 프로퍼티명에 맞출 것.
    /// </para>
    /// </summary>
    public class GrassComputeShader : ShaderProgramBase
    {
        private const string COMP = @"\Terrain\Grass\grass_gen.comp";

        // 존
        private int _locWMin;
        private int _locWMax;
        private int _locHeightHandle;

        // 저해상도(mid 타일)
        private int _locLowElevHandle;
        private int _locLowNormalHandle;
        private int _locLowWorldMin;
        private int _locLowWorldSize;

        // 블렌딩 / 윈도우
        private int _locBlendFactor;
        private int _locWindowMin;
        private int _locWindowMax;
        private int _locPrevWindowMin;
        private int _locPrevWindowMax;
        private int _locWindowLerp;
        private int _locOuterBlendWidth;

        // 풀 파라미터
        private int _locGrassMaxDist;
        private int _locGrassPerCellSide;
        private int _locGrassSink;
        private int _locGrassMaxPerLod;
        private int _locBladeH;
        private int _locBladeW;
        private int _locFrustumCull;
        private int _locThinStart;
        private int _locThinPower;
        private int _locThinMin;
        private int _locWidthCompMax;

        // P3 밀도 마스크 : 존별 핸들만 유니폼. 마스크 파라미터는 GrassMaskBlock UBO (지형 셰이더와 공유)
        private int _locNormalHandle;
        private int _locZoneFeatureHandle;
        private int _locYardMaskHandle;     // 마당 마스크 (존마다)
        private int _locEditMaskHandle;     // 지형 편집 마스크 (존마다)

        // 거리 버킷 (앞 → 뒤 그리기 + LOD)
        private const int BUCKET_MAX = 8;                       // GRASS_BUCKET_MAX 와 같아야 한다
        private int _locBucketCount;
        private int _locGroup;
        private readonly int[] _locBucketEnd = new int[BUCKET_MAX];    // 배열 원소마다 위치를 따로 받는다
        private readonly int[] _locBucketBase = new int[BUCKET_MAX];
        private readonly int[] _locBucketCap = new int[BUCKET_MAX];
        private int _locLodDither;
        private int _locShrinkStart;

        // P4 바람
        private int _locWindAngle;
        private int _locWindStrength;
        private int _locWindSpeed;
        private int _locWindScale;
        private int _locWindFlutter;

        private int _locViewLean;
        private int _locActor;                                  // vec3 uGrassActor
        private int _locCenter;                                 // vec3 uGrassCenter
        private int _locClearCount;                             // int uGrassClearCount


        public GrassComputeShader(string projectPath) : base()
        {
            _name = GetType().Name;
            ComputeFileName = projectPath + COMP;
            InitCompileShader();
        }

        protected override void BindAttributes() { }

        protected override void GetAllUniformLocations()
        {
            _locWMin = GetUniformLocation("uWMin");
            _locWMax = GetUniformLocation("uWMax");
            _locHeightHandle = GetUniformLocation("uHeightHandle");

            _locLowElevHandle = GetUniformLocation("uLowElevHandle");
            _locLowNormalHandle = GetUniformLocation("uLowNormalHandle");
            _locLowWorldMin = GetUniformLocation("uLowWorldMin");
            _locLowWorldSize = GetUniformLocation("uLowWorldSize");

            _locBlendFactor = GetUniformLocation("uBlendFactor");
            _locWindowMin = GetUniformLocation("uWindowMin");
            _locWindowMax = GetUniformLocation("uWindowMax");
            _locPrevWindowMin = GetUniformLocation("uPrevWindowMin");
            _locPrevWindowMax = GetUniformLocation("uPrevWindowMax");
            _locWindowLerp = GetUniformLocation("uWindowLerp");
            _locOuterBlendWidth = GetUniformLocation("uOuterBlendWidth");

            _locGrassMaxDist = GetUniformLocation("uGrassMaxDist");
            _locGrassPerCellSide = GetUniformLocation("uGrassPerCellSide");
            _locGrassSink = GetUniformLocation("uGrassSink");
            _locGrassMaxPerLod = GetUniformLocation("uGrassMaxPerLod");
            _locBladeH = GetUniformLocation("uBladeH");
            _locBladeW = GetUniformLocation("uBladeW");
            _locFrustumCull = GetUniformLocation("uGrassFrustumCull");
            _locThinStart = GetUniformLocation("uGrassThinStart");
            _locThinPower = GetUniformLocation("uGrassThinPower");
            _locWidthCompMax = GetUniformLocation("uGrassWidthCompMax");
            _locThinMin = GetUniformLocation("uGrassThinMin");

            // P3
            _locNormalHandle = GetUniformLocation("uNormalHandle");
            _locZoneFeatureHandle = GetUniformLocation("uZoneFeatureHandle");
            _locYardMaskHandle = GetUniformLocation("uYardMaskHandle");
            _locEditMaskHandle = GetUniformLocation("uEditMaskHandle");

            // 거리 버킷 — OpenGL.Net 의 Uniform1f<T> / Uniform1ui<T> 는 배열을 받지 못하므로
            // 원소마다 위치를 받아 하나씩 올린다 (버킷 8개 × 3 = 24회, 프레임당 비용 무시 가능)
            _locBucketCount = GetUniformLocation("uGrassBucketCount");
            _locGroup = GetUniformLocation("uGrassGroup");
            for (int i = 0; i < BUCKET_MAX; i++)
            {
                _locBucketEnd[i] = GetUniformLocation($"uGrassBucketEnd[{i}]");
                _locBucketBase[i] = GetUniformLocation($"uGrassBucketBase[{i}]");
                _locBucketCap[i] = GetUniformLocation($"uGrassBucketCap[{i}]");
            }
            _locLodDither = GetUniformLocation("uGrassLodDither");
            _locShrinkStart = GetUniformLocation("uGrassShrinkStart");

            // P4
            _locWindAngle = GetUniformLocation("uWindAngle");
            _locWindStrength = GetUniformLocation("uWindStrength");
            _locWindSpeed = GetUniformLocation("uWindSpeed");
            _locWindScale = GetUniformLocation("uWindScale");
            _locWindFlutter = GetUniformLocation("uWindFlutter");

            _locViewLean = GetUniformLocation("uGrassViewLean");
            _locActor = GetUniformLocation("uGrassActor");
            _locCenter = GetUniformLocation("uGrassCenter");
            _locClearCount = GetUniformLocation("uGrassClearCount");

        }

        /// <summary>캐릭터 주변의 풀을 비운다 (프레임당 1회). radius 0 = 끔.</summary>
        public void LoadActor(float x, float y, float radius)
        {
            if (_locActor >= 0) Gl.Uniform3f(_locActor, 1, new Vertex3f(x, y, radius));
        }

        /// <summary>풀 거리 기준 중심 (프레임당 1회). 카메라와 가까운 쪽 거리를 쓴다.</summary>
        public void LoadCenter(Vertex3f center)
        {
            if (_locCenter >= 0) Gl.Uniform3f(_locCenter, 1, center);
        }

        /// <summary>풀을 비울 구조물 자리의 수 (프레임당 1회). 0 = 없음.</summary>
        public void LoadClearCount(int count) => LoadUniform1i(_locClearCount, count);

        // ── 거리 버킷 / LOD ──────────────────────────────────────
        public void LoadViewLean(float amount) => LoadUniform1f(_locViewLean, amount);

        /// <summary>
        /// 버킷 경계 흔들기와 높이 축소 (프레임당 1회).
        /// </summary>
        /// <param name="dither">버킷 경계를 풀잎마다 ±이 값(m)만큼 흔든다</param>
        /// <param name="shrinkStart">최대 거리의 이 비율부터 높이를 0 까지 줄인다 (1 = 끔)</param>
        public void LoadLodParams(float dither, float shrinkStart)
        {
            LoadUniform1f(_locLodDither, dither);
            LoadUniform1f(_locShrinkStart, shrinkStart);
        }

        /// <summary>
        /// 거리 버킷 표 (프레임당 1회). 배열 길이는 GRASS_BUCKET_MAX(8) 이상이어야 한다.
        /// </summary>
        /// <param name="count">쓰는 버킷 수</param>
        /// <param name="ends">버킷 끝 거리 (m). 마지막 버킷은 무시된다 (그 너머 전부)</param>
        /// <param name="bases">버킷 구역의 첫 레코드</param>
        /// <param name="caps">버킷 용량</param>
        /// <summary>인스턴스 하나에 담는 풀잎 수 (1 = 풀잎마다 인스턴스). 드로우 셰이더와 같은 값이어야 한다.</summary>
        public void LoadGroup(uint group)
        {
            if (_locGroup >= 0) Gl.Uniform1ui(_locGroup, 1, group);
        }

        public void LoadBuckets(int count, float[] ends, uint[] bases, uint[] caps)
        {
            LoadUniform1i(_locBucketCount, count);
            for (int i = 0; i < BUCKET_MAX; i++)
            {
                LoadUniform1f(_locBucketEnd[i], ends[i]);
                if (_locBucketBase[i] >= 0) Gl.Uniform1ui(_locBucketBase[i], 1, bases[i]);
                if (_locBucketCap[i] >= 0) Gl.Uniform1ui(_locBucketCap[i], 1, caps[i]);
            }
        }

        // ── P4 바람 ──────────────────────────────────────────────

        /// <summary>
        /// 바람 파라미터 (프레임당 1회). 시간은 카메라 UBO 의 time 을 쓴다.
        /// </summary>
        /// <param name="angleRad">바람이 불어 가는 방향 (라디안, +X 기준 반시계)</param>
        /// <param name="strength">돌풍 세기 (끝점 가로 이동량 / 풀 높이)</param>
        /// <param name="speed">돌풍 무늬 흐름 속도 (m/s)</param>
        /// <param name="scale">바람장 주파수 (1/m)</param>
        /// <param name="flutter">개별 떨림 세기</param>
        public void LoadWind(float angleRad, float strength, float speed, float scale, float flutter)
        {
            LoadUniform1f(_locWindAngle, angleRad);
            LoadUniform1f(_locWindStrength, strength);
            LoadUniform1f(_locWindSpeed, speed);
            LoadUniform1f(_locWindScale, scale);
            LoadUniform1f(_locWindFlutter, flutter);
        }

        // ── P3 밀도 마스크 ───────────────────────────────────────

        /// <summary>존 법선맵·피처맵 핸들 (존마다). 0 이면 해당 마스크를 건너뛴다.</summary>
        public void LoadZoneMaskHandles(ulong featureHandle, ulong normalHandle)
        {
            LoadUniformHandle(_locZoneFeatureHandle, featureHandle);
            LoadUniformHandle(_locNormalHandle, normalHandle);
        }

        /// <summary>지형 편집 마스크 핸들 (존마다). 0 이면 편집 없음.</summary>
        public void LoadEditMaskHandle(ulong handle)
            => LoadUniformHandle(_locEditMaskHandle, handle);

        /// <summary>마당 마스크 핸들 (존마다). 0 이면 흙바닥 없음.</summary>
        public void LoadYardMaskHandle(ulong handle)
            => LoadUniformHandle(_locYardMaskHandle, handle);

        // ── 프레임당 1회 ─────────────────────────────────────────

        public void LoadWindowBounds(float minX, float minY, float maxX, float maxY)
        {
            LoadUniform2f(_locWindowMin, new Vertex2f(minX, minY));
            LoadUniform2f(_locWindowMax, new Vertex2f(maxX, maxY));
        }

        public void LoadPrevWindowBounds(float minX, float minY, float maxX, float maxY)
        {
            LoadUniform2f(_locPrevWindowMin, new Vertex2f(minX, minY));
            LoadUniform2f(_locPrevWindowMax, new Vertex2f(maxX, maxY));
        }

        public void LoadWindowLerp(float t) => LoadUniform1f(_locWindowLerp, t);

        public void LoadOuterBlendWidth(float meters) => LoadUniform1f(_locOuterBlendWidth, meters);

        /// <summary>풀 생성 파라미터. 블레이드 크기도 컴퓨트에서 확정한다.</summary>
        /// <param name="maxPerLod">버킷(LOD)당 블레이드 용량</param>
        public void LoadGrassParams(float maxDist, int perCellSide, float sink, uint maxPerLod,
                                    float bladeHeight, float bladeWidth)
        {
            LoadUniform1f(_locGrassMaxDist, maxDist);
            LoadUniform1i(_locGrassPerCellSide, perCellSide);
            LoadUniform1f(_locGrassSink, sink);
            if (_locGrassMaxPerLod >= 0) Gl.Uniform1ui(_locGrassMaxPerLod, 1, maxPerLod);
            LoadUniform1f(_locBladeH, bladeHeight);
            LoadUniform1f(_locBladeW, bladeWidth);
        }

        /// <summary>셀 단위 프러스텀 컬링. 시야 가장자리에 구멍이 보이면 끄고 확인한다.</summary>
        public void LoadFrustumCull(bool enable)
            => LoadUniform1i(_locFrustumCull, enable ? 1 : 0);

        /// <summary>
        /// 거리별 솎아내기 파라미터.
        /// <para>
        /// keep = max(thinMin, (d0 / d)^thinPower),  d0 = 최대 거리 × thinStart.
        /// thinPower = 2 이면 화면 픽셀당 풀잎 수가 거리와 무관하게 일정하다.
        /// </para>
        /// </summary>
        /// <param name="thinStart">이 거리(최대 거리 비율)까지는 100% 유지</param>
        /// <param name="thinPower">감소 지수 (2 권장, 낮출수록 먼 곳이 빽빽하고 비싸다)</param>
        /// <param name="thinMin">하한</param>
        /// <param name="widthCompMax">솎아낸 만큼 폭을 넓히는 배율의 상한</param>
        public void LoadThinParams(float thinStart, float thinPower, float thinMin, float widthCompMax)
        {
            LoadUniform1f(_locThinStart, thinStart);
            LoadUniform1f(_locThinPower, thinPower);
            LoadUniform1f(_locThinMin, thinMin);
            LoadUniform1f(_locWidthCompMax, widthCompMax);
        }

        // ── 존마다 ───────────────────────────────────────────────

        public void LoadWorldBounds(float minX, float minY, float minZ,
                                    float maxX, float maxY, float maxZ)
        {
            if (_locWMin >= 0) Gl.Uniform3f(_locWMin, 1, new Vertex3f(minX, minY, minZ));
            if (_locWMax >= 0) Gl.Uniform3f(_locWMax, 1, new Vertex3f(maxX, maxY, maxZ));
        }

        public void LoadHeightHandle(ulong handle)
            => LoadUniformHandle(_locHeightHandle, handle);

        public void LoadBlendFactor(float blendFactor)
            => LoadUniform1f(_locBlendFactor, blendFactor);

        /// <summary>존이 속한 mid 타일. TerrainZoneShader.LoadLowTile 과 같은 값을 올린다.</summary>
        public void LoadLowTile(ulong elevHandle, ulong normalHandle,
                                float minX, float minY, float sizeX, float sizeY)
        {
            LoadUniformHandle(_locLowElevHandle, elevHandle);
            LoadUniformHandle(_locLowNormalHandle, normalHandle);
            LoadUniform2f(_locLowWorldMin, new Vertex2f(minX, minY));
            LoadUniform2f(_locLowWorldSize, new Vertex2f(sizeX, sizeY));
        }
    }
}