using Camera3d;
using Common;
using Common.Abstractions;
using OpenGL;
using System;
using System.Collections.Generic;
using Terrain.Streamer;

namespace Terrain.Grass
{
    /// <summary>
    /// 근거리(존) 지형 위 풀 렌더링.
    /// <para>
    /// 흐름 : 명령 버퍼 리셋 → 존 컴퓨트 디스패치(풀잎 생성 + LOD 분류) → 배리어 → LOD 버킷마다 간접 드로우
    /// </para>
    /// <para>
    /// 존 루프 구조는 <see cref="NearTerrainRenderer"/> 와 같다.
    /// 컴퓨트가 존 고도맵·mid 타일 고도맵을 읽어 terrain_near.tes 와 똑같은 체인으로
    /// 뿌리 높이를 구하므로, 두 곳의 유니폼은 반드시 같은 값을 올려야 한다.
    /// </para>
    /// <para>
    /// 버킷 : 거리 고리마다 버킷으로 나누고 가까운 버킷부터 그린다 (앞 → 뒤, Early-Z). 버킷마다 마디 5 / 3 / 1 중 하나.
    ///   - 간접 드로우 명령 최대 BUCKET_MAX 개 (20B 씩, binding 12)
    ///   - 블레이드 버퍼를 버킷별 구역(용량은 고리 면적으로 어림해 배분)으로 나눈다 (binding 13)
    ///   - 공용 IBO 에 세 메시의 인덱스를 이어 붙이고 명령의 firstIndex 로 구분한다
    ///   - 드로우는 버킷마다 1회. 구역 시작과 마디 수는 유니폼으로 넘긴다 (GL 4.5, 확장 불필요)
    /// </para>
    /// <para>
    /// 밀도 / 풀밭 지면색 : 마스크 파라미터는 <see cref="GrassMaskBlock"/> UBO 로 올린다.
    /// near·mid 지형 프래그먼트가 같은 블록으로 지면을 풀밭 색으로 칠하므로
    /// <b>지형을 그리기 전에 <see cref="PrepareFrame"/> 을 호출해야 한다.</b>
    /// </para>
    /// <para>
    /// 측정 : <see cref="Profiler"/> 가 생성/드로우 GPU 시간과 버킷별 풀잎 수를 콘솔에 찍는다.
    /// </para>
    /// </summary>
    public class GrassRenderer : IDisposable
    {
        // ── 풀잎 메시 (마디 5 / 3 / 1) ──────────────────────────────
        public const int LOD_COUNT = 3;
        private static readonly int[] LOD_SEGS = { 5, 3, 1 };   // inc_grass_common.glsl 의 표와 동일

        /// <summary>이전 방식(LOD 버킷 3개)의 버킷당 용량.</summary>
        public const uint MAX_PER_LOD = 131072;

        // ── 거리 버킷 ────────────────────────────────────────────────
        /// <summary>버킷 최대 개수. inc_grass_common.glsl 의 GRASS_BUCKET_MAX 와 같아야 한다.</summary>
        public const int BUCKET_MAX = 8;

        /// <summary>블레이드 버퍼 전체 용량 (모든 버킷 합). 3 × 131072 × 48B ≈ 18MB — 이전과 같은 크기.</summary>
        public const uint TOTAL_CAPACITY = MAX_PER_LOD * LOD_COUNT;

        /// <summary>버킷 하나의 최소 용량 (추정이 작게 나와도 이만큼은 둔다).</summary>
        private const uint MIN_BUCKET_CAP = 4096;

        // ── 풀잎 묶음 ────────────────────────────────────────────────
        /// <summary>
        /// 인스턴스 하나에 담을 수 있는 풀잎 최대 수. inc_grass_common.glsl 의 GRASS_GROUP_MAX 와 같아야 한다.
        /// 공용 IBO 에 메시마다 이만큼의 풀잎 인덱스를 미리 이어 붙인다 (LOD0 : 정점 352개 → ushort 로 충분).
        /// </summary>
        public const int GROUP_MAX = 32;

        private const int CMD_UINTS = 5;                        // DrawElementsIndirectCommand
        private const int CMD_BYTES = CMD_UINTS * sizeof(uint); // 20 — std430 배열 스트라이드와 동일
        // 명령 버퍼 = 명령 BUCKET_MAX 개 + 버킷별 풀잎 수 BUCKET_MAX 개 (inc_grass_common.glsl 의 GrassCmdBuf)
        private const int COUNT_OFFSET = CMD_BYTES * BUCKET_MAX;                    // 160
        private const int CMD_BUFFER_BYTES = COUNT_OFFSET + sizeof(uint) * BUCKET_MAX; // 192
        private const uint BLADE_BYTES = 48;                    // 레코드 vec4 ×3 (GRASS_STRIDE = 3)

        private const float OUTER_BLEND_WIDTH = 160.0f;         // NearTerrainRenderer 와 동일해야 한다
        private const int R = ZoneStreamer.RADIUS_NORMAL;       // 3×3 윈도우
        private const int ZONES_PER_TILE = Constants.TERRAIN_TILE_SIZE / Constants.TERRAIN_ZONE_SIZE;

        private const int SSBO_CMD = 12;
        private const int SSBO_BLADES = 13;
        private const int GRASS_CELL_DIM = 16;   // 존 = 16×16 셀 (inc_grass_common.glsl 과 동일)
        private const float GRASS_CELL_SIZE_M = (float)Constants.TERRAIN_ZONE_SIZE / GRASS_CELL_DIM;   // 16m

        // ── 런타임 조절값 ────────────────────────────────────────────
        public float MaxDistance { get; set; } = 200.0f;
        public int PerCellSide { get; set; } = 40;     // 40² = 1600장/셀 ≈ 6.25/m²
        public float Sink { get; set; } = 0.05f;       // 뿌리를 묻는 깊이 (m)
        public float BladeHeight { get; set; } = 3.50f;
        public float BladeWidth { get; set; } = 0.15f;
        public bool Enabled { get; set; } = true;
        public bool FrustumCull { get; set; } = true;
        // ── 거리 솎아내기 : keep = max(ThinMin, (d0 / d)^ThinPower), d0 = MaxDistance × ThinStart ──
        public float ThinStart { get; set; } = 0.2f;     // 이 거리(최대 거리 비율)까지 100% 유지 → 100m 면 20m
        public float ThinPower { get; set; } = 2.0f;     // 2 = 화면 픽셀당 풀잎 수 일정. 낮출수록 먼 곳이 빽빽·비쌈
        public float ThinMin { get; set; } = 0.04f;      // 하한
        public float WidthCompMax { get; set; } = 2.0f;  // 솎아낸 만큼 폭 넓히기 상한 (빈틈은 지면색이 채움)

        // ── P5 LOD ───────────────────────────────────────────────────
        public float Lod1Distance { get; set; } = 30f;   // 이 거리(m)부터 마디 3
        public float Lod2Distance { get; set; } = 100f;   // 이 거리(m)부터 삼각형 1장
        public float LodDither { get; set; } = 3f;       // LOD 경계 흔들기 (m) — 경계선 숨김
        public float ShrinkStart { get; set; } = 0.8f;   // 최대 거리의 이 비율부터 높이 → 0 (1 = 끔)
        public bool DebugLod { get; set; } = false;      // LOD 색 보기 (초록 5 / 노랑 3 / 빨강 1)

        // ── P3 밀도 마스크 ───────────────────────────────────────────
        /// <summary>
        /// 지면 레이어 0~4 별 풀 밀도. GroundColor() 의 고도 구간(uHeight0~4)과 같은 순서다.
        /// 바이옴 텍스처에서 풀 텍스처가 깔리는 레이어만 1 로 두면 텍스처 경계와 풀 경계가 일치한다.
        /// </summary>
        public float[] LayerWeights { get; set; } = { 1f, 1f, 1f, 0.5f, 0f };
        public float MinZ { get; set; } = 1.5f;          // 바다
        public float SlopeShift { get; set; } = 0.0f;    // + 면 바위보다 먼저 풀이 줄어듦
        public float FeatureJitter { get; set; } = 0.8f; // 도로·물 경계 지터 (m)
        public float BankClear { get; set; } = 1.0f;     // 강변 풀 제거 강도
        public float PathKeep { get; set; } = 0.0f;      // 소로 위 풀 비율
        public float ClumpScale { get; set; } = 0.08f;   // 군락 주파수 (1/m) → 약 12m
        public float ClumpStrength { get; set; } = 0.7f; // 0 = 균일

        // ── P5 풀밭 지면색 ───────────────────────────────────────────
        /// <summary>near 지형을 풀 밀도만큼 풀밭 색으로 칠한다 (풀잎이 꺼져 있어도 동작).</summary>
        public bool GroundTint { get; set; } = true;
        /// <summary>
        /// 풀밭 지면색 (선형). 멀리서 본 풀밭 = 풀잎 중간~끝 색의 평균.
        /// grass.frag 의 풀잎 색을 바꾸면 이 값도 맞출 것.
        /// </summary>
        public Vertex3f GroundColor { get; set; } = new Vertex3f(0.17f, 0.27f, 0.06f);
        /// <summary>풀잎이 있는 거리의 칠 강도. 풀잎 사이 빈틈을 채운다 (1 이면 흙이 전혀 안 보임).</summary>
        public float GroundNear { get; set; } = 0.6f;
        /// <summary>풀잎이 가라앉은 뒤(최대 거리 밖)의 칠 강도.</summary>
        public float GroundFar { get; set; } = 1.0f;
        /// <summary>
        /// 이 거리(m)부터 지면 칠을 빼기 시작한다. 몇 km 밖 산비탈까지 초록이면 원거리 톤이 바뀌므로 상한을 둔다.
        /// </summary>
        public float GroundFadeStart { get; set; } = 800f;
        /// <summary>이 거리(m)에서 지면 칠이 완전히 빠진다. mid 7×7 타일 반경(약 3.5km) 안쪽으로 둘 것.</summary>
        public float GroundFadeEnd { get; set; } = 2000f;

        // ── P4 바람 ──────────────────────────────────────────────────
        public float WindDirectionDeg { get; set; } = 30f;   // 바람이 불어 가는 방향 (도, +X 기준 반시계)
        public float WindStrength { get; set; } = 0.9f;      // 돌풍 세기 (0 = 무풍)
        public float WindSpeed { get; set; } = 3.0f;         // 돌풍 무늬 흐름 속도 (m/s)
        public float WindScale { get; set; } = 0.06f;        // 바람장 주파수 (1/m) → 약 16m 폭 돌풍
        public float WindFlutter { get; set; } = 0.08f;      // 개별 떨림

        // ── P6 셰이딩 ────────────────────────────────────────────────
        public Vertex3f MidColor { get; set; } = new Vertex3f(0.16f, 0.27f, 0.06f);   // 몸통 (V1 : 0.12, 0.22, 0.045 에서 밝힘)
        public Vertex3f TipColor { get; set; } = new Vertex3f(0.32f, 0.45f, 0.11f);   // 끝   (V1 : 0.28, 0.40, 0.09 에서 밝힘)
        public Vertex3f DryColor { get; set; } = new Vertex3f(0.42f, 0.37f, 0.17f);   // 마른 풀
        public float RootAO { get; set; } = 0.4f;          // 뿌리 AO 강도 (0 = 끔, V1 : 0.7 에서 낮춤)

        // ── V1 조명 맞추기 ───────────────────────────────────────────
        /// <summary>
        /// 풀잎 법선을 위쪽으로 섞는 비율 (0 = 그대로, 1 = 완전히 위쪽).
        /// 서 있는 풀잎은 법선이 옆을 향해 지면보다 어둡게 조명된다. 섞을수록 풀밭이 지면과 같은 밝기로 이어진다.
        /// </summary>
        public float NormalUp { get; set; } = 0.5f;

        // 토글 비교용 : 켜면 V1 값, 끄면 이전 값 (법선 섞기 없음 + AO 0.7)
        private float _v1NormalUp = 0.5f;
        private float _v1RootAO = 0.4f;

        /// <summary>
        /// V1 조명 맞추기를 켜고 끈다. 끄면 이전 값(법선 섞기 0, 뿌리 AO 0.7)으로 돌아간다.
        /// 색(MidColor, TipColor)은 토글하지 않는다.
        /// </summary>
        public bool ToggleNormalUp()
        {
            if (NormalUp > 0f)
            {
                _v1NormalUp = NormalUp;
                _v1RootAO = RootAO;
                NormalUp = 0f;
                RootAO = 0.7f;
                return false;
            }
            NormalUp = _v1NormalUp > 0f ? _v1NormalUp : 0.5f;
            RootAO = _v1RootAO;
            return true;
        }
        public float RootInherit { get; set; } = 1.0f;     // 뿌리 지면색 상속 (0 = 끔)
        public float DryAmount { get; set; } = 1.0f;       // 마른 풀 비중 (0 = 전부 싱싱)
        /// <summary>
        /// 투과 세기 (0 = 끔). G버퍼 gNormal.a = 2 + 투과 세기 로 넘기고 deferred_shading.frag 가 역광 발광을 더한다.
        /// </summary>
        public float Translucency { get; set; } = 0.6f;

        public bool ToggleTranslucency()
        {
            Translucency = Translucency > 0f ? 0f : 0.6f;
            return Translucency > 0f;
        }

        /// <summary>
        /// 뎁스 프리패스. 뎁스만 먼저 그리고 본 패스를 GL_EQUAL 로 그려
        /// 겹친 풀잎의 G버퍼(MRT 5장) 쓰기를 맨 앞 한 번으로 줄인다.
        /// (측정상 이득이 작아 기본은 끔)
        /// </summary>
        public bool DepthPrepass { get; set; } = false;

        /// <summary>
        /// Draw() 가 끝난 뒤 되돌릴 깊이 함수.
        /// ※ 상태 조회(glGet)는 동기화를 유발할 수 있어 쓰지 않는다. 프로젝트 기본값이 다르면 바꿀 것.
        /// </summary>
        public DepthFunction RestoreDepthFunc { get; set; } = DepthFunction.Less;

        // ── 앞 → 뒤 그리기 ───────────────────────────────────────────
        /// <summary>
        /// 켜면 거리 고리 버킷 + 가까운 존부터 디스패치. 끄면 이전 방식(LOD 버킷 3개, 존 고정 순서).
        /// 가까운 풀잎이 먼저 깊이를 써서 뒤 풀잎의 프래그먼트가 Early-Z 로 걸러진다.
        /// </summary>
        public bool FrontToBack { get; set; } = true;

        /// <summary>
        /// LOD0 구간(Lod1Distance 안쪽)을 나누는 고리 끝 거리 (m). 가까울수록 좁게 둔다 —
        /// 눈앞 풀잎은 화면에서 크기 때문에 같은 고리 안에서 순서가 섞여도 손해가 작게.
        /// Lod1Distance 보다 크거나 같은 값은 무시된다. 최대 BUCKET_MAX - 3 개.
        /// </summary>
        public float[] RingEnds { get; set; } = { 3f, 7f, 14f };

        public bool ToggleFrontToBack() { FrontToBack = !FrontToBack; return FrontToBack; }

        /// <summary>
        /// 인스턴스 하나에 담는 풀잎 수 (1 ~ GROUP_MAX). 1 이면 이전 방식(풀잎마다 인스턴스).
        /// 정점 3~11개짜리 인스턴스가 수만 개면 AMD GCN 에서 인스턴스마다 정점 웨이브·앞단 비용이 따로 들어
        /// 풀잎 수에 비례해 느려진다. 묶으면 인스턴스 수가 1/BladeGroup 로 준다.
        /// </summary>
        public uint BladeGroup { get; set; } = GROUP_MAX;

        // ── 측정용 토글 ──────────────────────────────────────────────
        /// <summary>
        /// 측정용 : 생성은 하고 드로우 호출만 건너뛴다 (프로파일러 타임스탬프는 그대로 찍는다).
        /// 이때 "드로우" 구간이 줄지 않으면 그 시간은 그리기가 아니라 컴퓨트가 끝나길 기다린 시간이다.
        /// </summary>
        public bool SkipDraw { get; set; } = false;

        /// <summary>
        /// 측정용 : 한 번 생성한 뒤로는 생성을 건너뛰고 지난 버퍼를 계속 그린다 (바람이 멈추고 카메라를 따라오지 않는다).
        /// 이때의 "드로우" 시간이 컴퓨트와 섞이지 않은 순수 그리기 비용이다.
        /// 켜 둔 동안 묶음 크기·앞→뒤 토글은 바꾸지 말 것 (명령 버퍼가 지난 표 기준이다).
        /// </summary>
        public bool FreezeGenerate { get; set; } = false;

        private bool _generatedOnce;

        public bool ToggleSkipDraw() { SkipDraw = !SkipDraw; return SkipDraw; }
        public bool ToggleFreezeGenerate() { FreezeGenerate = !FreezeGenerate; return FreezeGenerate; }

        /// <summary>
        /// 측정용 : 풀을 그릴 때 G-buffer 5장 중 알베도(0)·법선(2)만 출력한다.
        /// 위치(1)·선형 깊이(3)·구조(4)는 glDrawBuffers 에서 GL_NONE 으로 빼서 프래그먼트 출력 자체를 없앤다.
        /// 풀 픽셀의 조명·안개가 틀려 보이는 것은 정상이다 (밑에 깔린 지형 값을 읽는다).
        /// 생성 멈춤(FreezeGenerate) 상태에서 켜고 끄며 드로우 시간을 비교한다.
        ///   크게 줄면 → 프래그먼트 출력(MRT 대역폭·ROP) 이 병목
        ///   그대로면 → 정점 셰이더·래스터 쪽이 병목
        /// </summary>
        public bool ReducedMrt { get; set; } = false;

        public bool ToggleReducedMrt() { ReducedMrt = !ReducedMrt; return ReducedMrt; }

        // G-buffer 출력 목록 (GBuffer : 0 알베도, 1 위치, 2 법선, 3 선형 깊이, 4 구조)
        // GL_COLOR_ATTACHMENT0 = 0x8CE0, GL_NONE = 0 — OpenGL.Net 열거형 이름 차이를 피하려고 값으로 쓴다
        private const int GL_COLOR_ATTACHMENT0 = 0x8CE0;
        private const int GL_NONE = 0;
        private static readonly int[] MRT_FULL =
            { GL_COLOR_ATTACHMENT0, GL_COLOR_ATTACHMENT0 + 1, GL_COLOR_ATTACHMENT0 + 2, GL_COLOR_ATTACHMENT0 + 3, GL_COLOR_ATTACHMENT0 + 4 };
        private static readonly int[] MRT_REDUCED =
            { GL_COLOR_ATTACHMENT0, GL_NONE, GL_COLOR_ATTACHMENT0 + 2, GL_NONE, GL_NONE };

        // 풀 기본 출력 : 구조(4) 를 뺀 4장. grass.frag 에 gStructure 출력이 없으므로
        // 이 첨부를 목록에 남겨 두면 풀 픽셀 값이 정의되지 않는다 → 반드시 GL_NONE 으로 뺀다.
        private static readonly int[] MRT_GRASS =
            { GL_COLOR_ATTACHMENT0, GL_COLOR_ATTACHMENT0 + 1, GL_COLOR_ATTACHMENT0 + 2, GL_COLOR_ATTACHMENT0 + 3, GL_NONE };

        /// <summary>풀잎 묶음 1 ↔ GROUP_MAX 전환 (비교용). 반환 = 현재 묶음 크기.</summary>
        public uint ToggleBladeGroup()
        {
            BladeGroup = BladeGroup > 1 ? 1u : (uint)GROUP_MAX;
            return BladeGroup;
        }

        public bool ToggleEnabled() { Enabled = !Enabled; return Enabled; }
        public bool ToggleFrustumCull() { FrustumCull = !FrustumCull; return FrustumCull; }
        public bool ToggleDepthPrepass() { DepthPrepass = !DepthPrepass; return DepthPrepass; }
        public bool ToggleDebugLod() { DebugLod = !DebugLod; return DebugLod; }
        public bool ToggleGroundTint() { GroundTint = !GroundTint; return GroundTint; }

        /// <summary>GPU/CPU 시간 측정 (콘솔 출력). Profiler.Enabled 로 끈다.</summary>
        public GrassProfiler Profiler => _profiler;

        // ── 리소스 ───────────────────────────────────────────────────
        private readonly GrassComputeShader _genShader;
        private readonly GrassDrawShader _drawShader;
        private readonly GrassDepthShader _depthShader;
        private readonly TerrainStreamingManager2 _streamingManager;
        private readonly GrassProfiler _profiler;
        private readonly GrassMaskBlock _maskBlock;

        private uint _cmdBuffer;
        private uint _bladeBuffer;
        private uint _indexBuffer;
        private uint _vao;

        private Vertex3f _cameraPos;

        // mid 타일 uniform 캐시
        private bool _lowTileValid;
        private int _lowTileX, _lowTileY;
        private ulong _lowElev, _lowNormal;

        // 공용 IBO 안의 메시 위치 (마디 5 / 3 / 1)
        private readonly int[] _meshFirstIndex = new int[LOD_COUNT];
        private readonly int[] _meshIndexCount = new int[LOD_COUNT];

        // 거리 버킷 표 (UpdateBuckets 가 채운다)
        private int _bkCount;
        private readonly float[] _bkEnd = new float[BUCKET_MAX];
        private readonly int[] _bkSegs = new int[BUCKET_MAX];
        private readonly int[] _bkMesh = new int[BUCKET_MAX];
        private readonly uint[] _bkBase = new uint[BUCKET_MAX];
        private readonly uint[] _bkCap = new uint[BUCKET_MAX];
        private readonly string[] _bkLabel = new string[BUCKET_MAX];
        private int _bkKey;                                  // 표가 바뀌었는지 비교용 (해시)
        private bool _bkKeyValid;
        private readonly float[] _tmpEst = new float[BUCKET_MAX];
        private readonly uint[] _cmdInit = new uint[CMD_UINTS * BUCKET_MAX + BUCKET_MAX];   // 명령 + 풀잎 수

        // 존 디스패치 순서 (가까운 순 정렬용, 매 프레임 할당 없음)
        private const int ZONE_COUNT = (2 * R + 1) * (2 * R + 1);
        private readonly int[] _zoneDx = new int[ZONE_COUNT];
        private readonly int[] _zoneDy = new int[ZONE_COUNT];
        private readonly float[] _zoneDist = new float[ZONE_COUNT];

        // ── 생성자 ───────────────────────────────────────────────────
        public GrassRenderer(TerrainStreamingManager2 streamingManager)
        {
            _streamingManager = streamingManager;

            _genShader = new GrassComputeShader(StrRes.PROJECT_PATH);
            _drawShader = new GrassDrawShader(StrRes.PROJECT_PATH);
            _depthShader = new GrassDepthShader(StrRes.PROJECT_PATH);
            _profiler = new GrassProfiler(BUCKET_MAX);
            _maskBlock = new GrassMaskBlock();

            CreateBuffers();
        }

        private void CreateBuffers()
        {
            // ── 공용 IBO : 마디 5 / 3 / 1 메시 인덱스를 이어 붙인다 ─────
            var indices = new List<ushort>(64);
            // 메시마다 풀잎 GROUP_MAX 장분을 이어 붙인다. k 번째 풀잎의 정점 번호는 k × (2S+1) 만큼 민다.
            // 묶음 크기 G 로 그릴 때는 앞에서부터 (풀잎당 인덱스 수 × G) 개만 쓴다.
            for (int lod = 0; lod < LOD_COUNT; lod++)
            {
                int segs = LOD_SEGS[lod];
                _meshFirstIndex[lod] = indices.Count;
                for (int k = 0; k < GROUP_MAX; k++)
                {
                    int before = indices.Count;
                    AppendBladeIndices(indices, segs, k * (2 * segs + 1));
                    if (k == 0) _meshIndexCount[lod] = indices.Count - before;   // 풀잎당 27 / 15 / 3
                }
            }

            // ── 간접 드로우 명령 × BUCKET_MAX (count, instanceCount, firstIndex, baseVertex, baseInstance) ──
            // count·firstIndex 는 버킷 표가 바뀔 때만 UpdateBuckets 가 다시 쓴다.
            // 매 프레임 CPU 는 instanceCount 만 GPU 명령(ClearBufferSubData)으로 지운다.
            _cmdBuffer = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _cmdBuffer);
            Gl.BufferData(BufferTarget.ShaderStorageBuffer, (uint)CMD_BUFFER_BYTES,
                          _cmdInit, BufferUsage.DynamicDraw);

            // ── 블레이드 (버킷별 구역 × 48B, 전체 TOTAL_CAPACITY 장) ──────
            _bladeBuffer = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _bladeBuffer);
            Gl.BufferData(BufferTarget.ShaderStorageBuffer, TOTAL_CAPACITY * BLADE_BYTES,
                          IntPtr.Zero, BufferUsage.DynamicDraw);

            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);

            // ── VAO : 정점 속성 없음 (gl_VertexID 로만 그린다). 인덱스 버퍼만 묶어 둔다 ──
            ushort[] idx = indices.ToArray();
            _indexBuffer = Gl.GenBuffer();
            _vao = Gl.GenVertexArray();
            Gl.BindVertexArray(_vao);
            Gl.BindBuffer(BufferTarget.ElementArrayBuffer, _indexBuffer);
            Gl.BufferData(BufferTarget.ElementArrayBuffer, sizeof(ushort) * (uint)idx.Length,
                          idx, BufferUsage.StaticDraw);
            Gl.BindVertexArray(0);
        }

        /// <summary>
        /// 마디 segs 개 블레이드의 인덱스를 추가한다.
        /// 정점 id = row×2 + (0 왼쪽 / 1 오른쪽), 끝점 = 2×segs (grass.vert 와 같은 규칙).
        /// </summary>
        private static void AppendBladeIndices(List<ushort> dst, int segs, int vertexOffset)
        {
            int o = vertexOffset;
            for (int q = 0; q < segs - 1; q++)
            {
                ushort a = (ushort)(o + q * 2);            // (row q,   왼쪽)
                ushort b = (ushort)(o + q * 2 + 1);        // (row q,   오른쪽)
                ushort c = (ushort)(o + (q + 1) * 2);      // (row q+1, 왼쪽)
                ushort d = (ushort)(o + (q + 1) * 2 + 1);  // (row q+1, 오른쪽)
                dst.Add(a); dst.Add(b); dst.Add(c);
                dst.Add(c); dst.Add(b); dst.Add(d);
            }
            // 끝 삼각형 : 마지막 마디 좌우 + 끝점
            dst.Add((ushort)(o + (segs - 1) * 2));
            dst.Add((ushort)(o + (segs - 1) * 2 + 1));
            dst.Add((ushort)(o + segs * 2));
        }

        // ── 0. 프레임 준비 ───────────────────────────────────────────
        /// <summary>
        /// 밀도·지면색 UBO 를 갱신(바뀐 경우만)하고 바인딩한다.
        /// <para>
        /// <b>지형을 그리기 전에</b> 매 프레임 호출할 것 — terrain_near.frag / terrain_mid.frag 가
        /// 이 블록으로 풀밭 지면색을 칠한다. Enabled(풀잎)·IsRenderNearTerrain 과 무관하다.
        /// </para>
        /// </summary>
        public void PrepareFrame()
        {
            _maskBlock.SetMask(LayerWeights, MinZ, SlopeShift, BankClear,
                               PathKeep, ClumpScale, ClumpStrength, FeatureJitter);
            _maskBlock.SetGround(GroundTint, GroundColor.x, GroundColor.y, GroundColor.z,
                                 GroundNear, GroundFar, MaxDistance, ShrinkStart,
                                 GroundFadeStart, GroundFadeEnd);
            _maskBlock.Upload();
            _maskBlock.Bind();
        }

        // ── 1. 생성 패스 ─────────────────────────────────────────────
        /// <summary>
        /// 근거리 지형을 그린 직후, 같은 클립 범위·같은 카메라 UBO 상태에서 호출한다.
        /// </summary>
        public void Generate(Camera camera)
        {
            if (!Enabled) return;

            _profiler.BeginGenerate();

            _cameraPos = camera.Position;

            // 측정용 : 생성 멈춤 — 지난 프레임 버퍼와 명령을 그대로 둔다 (UBO 는 지형이 쓰므로 계속 바인딩)
            if (FreezeGenerate && _generatedOnce)
            {
                PrepareFrame();
                _profiler.EndGenerate();
                return;
            }

            UpdateBuckets();     // 표가 바뀐 경우에만 명령 버퍼의 count·firstIndex 를 다시 쓴다
            ResetCommand();

            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, SSBO_CMD, _cmdBuffer);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, SSBO_BLADES, _bladeBuffer);

            _genShader.Bind();

            int cx = _streamingManager.CurrentZoneX;
            int cy = _streamingManager.CurrentZoneY;

            var streamer = _streamingManager.NearZoneStreamer;
            int px = streamer.PrevZoneX;
            int py = streamer.PrevZoneY;
            float rawT = streamer.WindowLerp;
            float t = rawT * rawT * (3f - 2f * rawT);   // NearTerrainRenderer 와 같은 이징

            float zs = Constants.TERRAIN_ZONE_SIZE;
            _genShader.LoadWindowBounds(
                (cx - R) * zs, (cy - R) * zs,
                (cx + R + 1) * zs, (cy + R + 1) * zs);
            _genShader.LoadPrevWindowBounds(
                (px - R) * zs, (py - R) * zs,
                (px + R + 1) * zs, (py + R + 1) * zs);
            _genShader.LoadWindowLerp(t);
            _genShader.LoadOuterBlendWidth(OUTER_BLEND_WIDTH);
            _genShader.LoadGrassParams(MaxDistance, PerCellSide, Sink, MAX_PER_LOD,
                                       BladeHeight, BladeWidth);
            _genShader.LoadFrustumCull(FrustumCull);
            _genShader.LoadThinParams(ThinStart, ThinPower, ThinMin, WidthCompMax);
            _genShader.LoadLodParams(LodDither, ShrinkStart);
            _genShader.LoadBuckets(_bkCount, _bkEnd, _bkBase, _bkCap);
            _genShader.LoadGroup(BladeGroup);
            // 밀도 UBO 갱신 + 바인딩. PrepareFrame 을 빠뜨렸거나 그 사이에 다른 코드가
            // 바인딩 5 를 바꿨어도 컴퓨트는 항상 올바른 값을 읽는다 (값이 그대로면 업로드는 생략된다).
            PrepareFrame();
            _genShader.LoadWind(WindDirectionDeg * (float)(Math.PI / 180.0),
                                WindStrength, WindSpeed, WindScale, WindFlutter);

            _lowTileValid = false;

            // 존 순서 : 앞 → 뒤 모드면 카메라에서 가까운 존부터.
            // 먼저 디스패치한 존의 워크그룹이 대체로 먼저 끝나 버킷의 앞자리를 받으므로,
            // 같은 고리 안에서도 가까운 풀잎이 먼저 그려지는 경향이 생긴다 (정확한 정렬은 아니다).
            int n = 0;
            for (int dy = -R; dy <= R; dy++)
                for (int dx = -R; dx <= R; dx++)
                {
                    _zoneDx[n] = dx;
                    _zoneDy[n] = dy;
                    _zoneDist[n] = FrontToBack ? ZoneDistanceXY(cx + dx, cy + dy, zs) : n;
                    n++;
                }
            SortZones(n);

            for (int i = 0; i < n; i++)
                DispatchZone(cx + _zoneDx[i], cy + _zoneDy[i]);

            _genShader.Unbind();

            Gl.MemoryBarrier(MemoryBarrierMask.ShaderStorageBarrierBit |
                             MemoryBarrierMask.CommandBarrierBit);

            _generatedOnce = true;
            _profiler.EndGenerate();
        }

        private void DispatchZone(int zx, int zy)
        {
            ulong elevHandle = _streamingManager.GetZoneElevHandle(zx, zy);
            if (elevHandle == 0) return;

            float blendFactor = _streamingManager.GetZoneBlendFactor(zx, zy);
            if (blendFactor <= 0f) return;

            AABB3f aabb = _streamingManager.GetZoneAABB(zx, zy);

            // ── 존 단위 거리 컬링 (CPU) ─────────────────────────────
            if (ZoneDistanceXY(aabb) > MaxDistance) return;

            _genShader.LoadWorldBounds(
                aabb.Min.x, aabb.Min.y, aabb.Min.z,
                aabb.Max.x, aabb.Max.y, aabb.Max.z);
            _genShader.LoadHeightHandle(elevHandle);
            _genShader.LoadBlendFactor(blendFactor);

            // 밀도 마스크 입력 — NearTerrainRenderer.RenderZone 과 같은 출처
            _genShader.LoadZoneMaskHandles(
                _streamingManager.NearZoneStreamer.GetFeatureHandle(zx, zy),
                _streamingManager.GetZoneNormalHandle(zx, zy));

            UploadLowTile(FloorDiv(zx, ZONES_PER_TILE), FloorDiv(zy, ZONES_PER_TILE));

            // 워크그룹 하나 = 셀 하나 (16×16 = 256 워크그룹, 각 64 스레드)
            Gl.DispatchCompute(GRASS_CELL_DIM, GRASS_CELL_DIM, 1);
        }

        private void UploadLowTile(int tileX, int tileY)
        {
            ulong elev = _streamingManager.GetElevHandle(tileX, tileY);
            ulong normal = _streamingManager.GetNormalHandle(tileX, tileY);

            if (_lowTileValid
                && _lowTileX == tileX && _lowTileY == tileY
                && _lowElev == elev && _lowNormal == normal)
                return;

            AABB3f lowAabb = _streamingManager.GetTileAABB(tileX, tileY);
            _genShader.LoadLowTile(
                elev, normal,
                lowAabb.Min.x, lowAabb.Min.y,
                lowAabb.Max.x - lowAabb.Min.x,
                lowAabb.Max.y - lowAabb.Min.y);

            _lowTileValid = true;
            _lowTileX = tileX;
            _lowTileY = tileY;
            _lowElev = elev;
            _lowNormal = normal;
        }

        // ── 2. 드로우 패스 ───────────────────────────────────────────
        /// <summary>
        /// 풀잎을 그린다. LOD 버킷마다 간접 드로우 1회 (명령 오프셋 lod × 20B).
        /// <para>
        /// DepthPrepass = true 일 때
        ///   ① 뎁스 프리패스 : 컬러 마스크 off, 뎁스 쓰기 on, LESS  — 빈 프래그먼트
        ///   ② 본 패스       : 컬러 마스크 on,  뎁스 쓰기 off, EQUAL — 맨 앞 풀잎 픽셀에서만 G버퍼 기록
        /// 스텐실(STENCIL_HIGH Replace)은 두 패스 모두 같은 값을 쓰므로 건드리지 않는다.
        /// </para>
        /// </summary>
        public void Draw()
        {
            if (!Enabled) return;

            // 측정용 : 드로우 호출만 건너뛴다. 타임스탬프와 풀잎 수 복사는 그대로 한다.
            if (SkipDraw)
            {
                _profiler.EndDraw(_cmdBuffer);
                return;
            }

            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, SSBO_BLADES, _bladeBuffer);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, SSBO_CMD, _cmdBuffer);   // 정점 셰이더가 버킷 풀잎 수를 읽는다
            Gl.BindVertexArray(_vao);
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, _cmdBuffer);

            // 풀잎은 양면이라 컬링을 끈다
            Gl.Disable(EnableCap.CullFace);

            // 출력 첨부 : 기본은 구조(4) 를 뺀 4장, 측정용 ReducedMrt 면 알베도·법선 2장.
            // G-buffer FBO 가 바인딩된 상태여야 한다. 그리기 끝에서 5장으로 되돌린다.
            Gl.DrawBuffers(ReducedMrt ? MRT_REDUCED : MRT_GRASS);

            // ── ① 뎁스 프리패스 ─────────────────────────────────────
            if (DepthPrepass)
            {
                _depthShader.Bind();

                Gl.ColorMask(false, false, false, false);   // MRT 전체 차단
                Gl.DepthMask(true);
                Gl.DepthFunc(DepthFunction.Less);

                for (int b = 0; b < _bkCount; b++)
                {
                    _depthShader.LoadMaxPerLod(_bkCap[b]);
                    _depthShader.LoadLod(_bkBase[b], _bkSegs[b]);
                    _depthShader.LoadGroup(BladeGroup, b);
                    Gl.DrawElementsIndirect(PrimitiveType.Triangles,
                                            DrawElementsType.UnsignedShort, (IntPtr)(b * CMD_BYTES));
                }

                _depthShader.Unbind();

                Gl.ColorMask(true, true, true, true);
                Gl.DepthMask(false);                        // 이미 기록됨 — 다시 쓸 필요 없음
                Gl.DepthFunc(DepthFunction.Equal);          // 맨 앞 풀잎 픽셀만 통과
            }

            // ── ② 본 패스 ───────────────────────────────────────────
            _drawShader.Bind();
            _drawShader.LoadDebugLod(DebugLod);
            _drawShader.LoadShading(MidColor, TipColor, DryColor,
                                    RootAO, RootInherit, DryAmount, Translucency);
            _drawShader.LoadNormalUp(NormalUp);

            // 버킷 0 (가장 가까움) 부터 차례로 — 앞 풀잎이 깊이를 먼저 써서 뒤 풀잎을 Early-Z 로 거른다
            for (int b = 0; b < _bkCount; b++)
            {
                _drawShader.LoadMaxPerLod(_bkCap[b]);
                _drawShader.LoadLod(_bkBase[b], _bkSegs[b]);
                _drawShader.LoadGroup(BladeGroup, b);
                Gl.DrawElementsIndirect(PrimitiveType.Triangles,
                                        DrawElementsType.UnsignedShort, (IntPtr)(b * CMD_BYTES));
            }

            _drawShader.Unbind();

            // ── 상태 복원 ───────────────────────────────────────────
            if (DepthPrepass)
            {
                Gl.DepthMask(true);
                Gl.DepthFunc(RestoreDepthFunc);
            }
            Gl.Enable(EnableCap.CullFace);
            Gl.DrawBuffers(MRT_FULL);    // G-buffer 출력 5장 복원 (뒤에 그리는 지형·나무는 구조 버퍼를 쓴다)

            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, 0);
            Gl.BindVertexArray(0);

            _profiler.EndDraw(_cmdBuffer);
        }

        // ── 내부 ─────────────────────────────────────────────────────
        /// <summary>
        /// 쓰는 버킷의 instanceCount 만 0으로 지운다 (오프셋 b × 20 + 4).
        /// ※ BufferSubData 를 쓰면 CPU 가 이전 프레임 GPU 작업을 기다린다 (전체 동기화).
        ///   ClearBufferSubData 는 GPU 명령 큐에 들어가므로 기다리지 않는다.
        /// </summary>
        private void ResetCommand()
        {
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _cmdBuffer);
            for (int b = 0; b < _bkCount; b++)
            {
                Gl.ClearBufferSubData((int)BufferTarget.ShaderStorageBuffer,
                                      InternalFormat.R32ui,
                                      (IntPtr)(b * CMD_BYTES + sizeof(uint)),   // instanceCount 필드
                                      sizeof(uint),
                                      PixelFormat.RedInteger,
                                      PixelType.UnsignedInt,
                                      IntPtr.Zero);
            }
            // 버킷별 풀잎 수 (명령 뒤 BUCKET_MAX × 4B) — 한 번에 지운다
            Gl.ClearBufferSubData((int)BufferTarget.ShaderStorageBuffer,
                                  InternalFormat.R32ui,
                                  (IntPtr)COUNT_OFFSET,
                                  sizeof(uint) * BUCKET_MAX,
                                  PixelFormat.RedInteger,
                                  PixelType.UnsignedInt,
                                  IntPtr.Zero);
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);

            Gl.MemoryBarrier(MemoryBarrierMask.ShaderStorageBarrierBit);
        }

        // ── 거리 버킷 표 ─────────────────────────────────────────────
        /// <summary>
        /// 버킷 경계·마디 수·용량을 정한다. 표가 바뀌었을 때만 명령 버퍼의 count·firstIndex 를 다시 쓴다
        /// (토글, LOD 거리·밀도 변경 때 한 번 — 매 프레임 BufferSubData 를 하지 않는다).
        /// <para>
        /// 앞 → 뒤 : [RingEnds 중 Lod1 미만] , Lod1 (마디 5) / Lod2 (마디 3) / 그 너머 (마디 1)
        /// 이전 방식 : Lod1 (마디 5) / Lod2 (마디 3) / 그 너머 (마디 1), 버킷당 MAX_PER_LOD
        /// </para>
        /// </summary>
        private void UpdateBuckets()
        {
            int n = 0;
            if (FrontToBack && RingEnds != null)
            {
                float prev = 0f;
                foreach (float e in RingEnds)
                {
                    if (n >= BUCKET_MAX - 3) break;
                    if (e <= prev || e >= Lod1Distance - 0.5f) continue;
                    _bkEnd[n] = e; _bkMesh[n] = 0; n++;
                    prev = e;
                }
            }
            _bkEnd[n] = Lod1Distance; _bkMesh[n] = 0; n++;
            _bkEnd[n] = Lod2Distance; _bkMesh[n] = 1; n++;
            _bkEnd[n] = 1e9f; _bkMesh[n] = 2; n++;
            _bkCount = n;
            for (int b = n; b < BUCKET_MAX; b++) { _bkEnd[b] = 1e9f; _bkMesh[b] = 2; }

            // ── 용량 : 고리 면적 × 밀도 × 솎아내기로 어림하고 전체 용량을 비례 배분 ──
            if (FrontToBack)
            {
                float sum = 0f, start = 0f;
                for (int b = 0; b < n; b++)
                {
                    float end = Math.Min(_bkEnd[b], MaxDistance + LodDither);
                    _tmpEst[b] = EstimateBlades(start, end);
                    sum += _tmpEst[b];
                    start = _bkEnd[b];
                }
                uint used = 0;
                int largest = 0;
                for (int b = 0; b < n; b++)
                {
                    uint cap = sum > 0f ? (uint)(TOTAL_CAPACITY * (_tmpEst[b] / sum)) : TOTAL_CAPACITY / (uint)n;
                    _bkCap[b] = Math.Max(cap, MIN_BUCKET_CAP);
                    used += _bkCap[b];
                    if (_bkCap[b] > _bkCap[largest]) largest = b;
                }
                if (used > TOTAL_CAPACITY) _bkCap[largest] -= used - TOTAL_CAPACITY;   // 최소 용량 보정분을 가장 큰 버킷에서 뺀다
            }
            else
            {
                for (int b = 0; b < n; b++) _bkCap[b] = MAX_PER_LOD;
            }

            uint baseRec = 0;
            for (int b = 0; b < BUCKET_MAX; b++)
            {
                _bkBase[b] = b < n ? baseRec : 0u;
                if (b >= n) _bkCap[b] = 0u;
                baseRec += b < n ? _bkCap[b] : 0u;
                _bkSegs[b] = LOD_SEGS[_bkMesh[b]];
            }

            // ── 바뀌었을 때만 명령 버퍼 갱신 ────────────────────────
            // 매 프레임 호출되므로 문자열 대신 정수 해시로 비교한다 (할당 없음)
            if (BladeGroup < 1) BladeGroup = 1;
            if (BladeGroup > GROUP_MAX) BladeGroup = GROUP_MAX;
            int k = n * 131 + (int)BladeGroup;
            unchecked
            {
                for (int b = 0; b < n; b++)
                {
                    k = k * 31 + (int)(Math.Min(_bkEnd[b], 1e6f) * 100f);   // cm 단위
                    k = k * 31 + (int)_bkCap[b];
                }
            }
            if (_bkKeyValid && k == _bkKey) return;
            _bkKey = k;
            _bkKeyValid = true;

            for (int b = 0; b < BUCKET_MAX; b++)
            {
                int m = _bkMesh[b];
                _cmdInit[b * CMD_UINTS + 0] = (uint)_meshIndexCount[m] * BladeGroup;   // 묶음 하나의 인덱스 수
                _cmdInit[b * CMD_UINTS + 1] = 0u;
                _cmdInit[b * CMD_UINTS + 2] = (uint)_meshFirstIndex[m];
                _cmdInit[b * CMD_UINTS + 3] = 0u;
                _cmdInit[b * CMD_UINTS + 4] = 0u;
            }
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _cmdBuffer);
            Gl.BufferSubData(BufferTarget.ShaderStorageBuffer, IntPtr.Zero,
                             (uint)CMD_BUFFER_BYTES, _cmdInit);
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);

            // 프로파일러 표시 이름
            float s0 = 0f;
            for (int b = 0; b < n; b++)
            {
                string range = b == n - 1 ? $"{s0:0}m~" : $"{s0:0}~{_bkEnd[b]:0}m";
                _bkLabel[b] = $"{range}(마디{_bkSegs[b]})";
                s0 = _bkEnd[b];
            }
            _profiler.SetBuckets(n, _bkCap, _bkLabel);

            Console.WriteLine($"[Grass] 버킷 {(FrontToBack ? "앞→뒤 고리" : "이전 LOD 3개")}, 묶음 {BladeGroup}장 : " +
                              string.Join(" / ", BucketSummary(n)));
        }

        private IEnumerable<string> BucketSummary(int n)
        {
            for (int b = 0; b < n; b++) yield return $"{_bkLabel[b]} 용량 {_bkCap[b]:N0}";
        }

        /// <summary>
        /// 거리 [a, b) 고리의 풀잎 수 어림 (프러스텀 미적용 = 원 전체라 넉넉하다).
        /// 밀도 = (PerCellSide / 16m)², 솎아내기 keep = max(ThinMin, (d0 / max(r, d0))^ThinPower) — grass_gen.comp 와 같은 식.
        /// </summary>
        private float EstimateBlades(float a, float b)
        {
            if (b <= a) return 0f;
            float density = (PerCellSide / (float)GRASS_CELL_SIZE_M) * (PerCellSide / (float)GRASS_CELL_SIZE_M);
            float d0 = Math.Max(MaxDistance * ThinStart, 1f);
            const int STEPS = 32;
            float dr = (b - a) / STEPS, sum = 0f;
            for (int i = 0; i < STEPS; i++)
            {
                float r = a + (i + 0.5f) * dr;
                float keep = Math.Max(ThinMin, (float)Math.Pow(d0 / Math.Max(r, d0), ThinPower));
                sum += 2f * (float)Math.PI * r * keep * dr;
            }
            return sum * density;
        }

        // ── 존 정렬 ──────────────────────────────────────────────────
        /// <summary>_zoneDist 오름차순 삽입 정렬 (9개라 충분, 할당 없음).</summary>
        private void SortZones(int n)
        {
            for (int i = 1; i < n; i++)
            {
                float d = _zoneDist[i]; int x = _zoneDx[i], y = _zoneDy[i];
                int j = i - 1;
                while (j >= 0 && _zoneDist[j] > d)
                {
                    _zoneDist[j + 1] = _zoneDist[j]; _zoneDx[j + 1] = _zoneDx[j]; _zoneDy[j + 1] = _zoneDy[j];
                    j--;
                }
                _zoneDist[j + 1] = d; _zoneDx[j + 1] = x; _zoneDy[j + 1] = y;
            }
        }

        /// <summary>카메라에서 존 (zx, zy) 사각형(XY)까지의 최단 거리. 존 원점 = 존 번호 × 존 크기.</summary>
        private float ZoneDistanceXY(int zx, int zy, float zs)
        {
            var p = _cameraPos;
            float minX = zx * zs, minY = zy * zs;
            float dx = Math.Max(Math.Max(minX - p.x, 0f), p.x - (minX + zs));
            float dy = Math.Max(Math.Max(minY - p.y, 0f), p.y - (minY + zs));
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }

        /// <summary>카메라에서 존 사각형(XY)까지의 최단 거리.</summary>
        private float ZoneDistanceXY(AABB3f aabb)
        {
            var p = _cameraPos;
            float dx = Math.Max(Math.Max(aabb.Min.x - p.x, 0f), p.x - aabb.Max.x);
            float dy = Math.Max(Math.Max(aabb.Min.y - p.y, 0f), p.y - aabb.Max.y);
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }

        private static int FloorDiv(int a, int b)
            => a >= 0 ? a / b : (a - b + 1) / b;

        public void Dispose()
        {
            if (_cmdBuffer != 0) Gl.DeleteBuffers(_cmdBuffer);
            if (_bladeBuffer != 0) Gl.DeleteBuffers(_bladeBuffer);
            if (_indexBuffer != 0) Gl.DeleteBuffers(_indexBuffer);
            if (_vao != 0) Gl.DeleteVertexArrays(_vao);

            _profiler?.Dispose();
            _maskBlock?.Dispose();
            _genShader?.Dispose();
            _drawShader?.Dispose();
            _depthShader?.Dispose();
        }
    }
}