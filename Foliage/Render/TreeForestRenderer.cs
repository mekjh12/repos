using BillBoard;
using Foliage.LSystem;
using OpenGL;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Foliage
{
    /// <summary>숲에 심을 수종 하나.</summary>
    public sealed class TreeSpeciesSource
    {
        /// <summary>LOD 메시. [0] = 가장 자세한 메시. 최대 4개.</summary>
        public TreeMeshData[] Lods;
        /// <summary>LOD 전환 거리 (Lods.Length - 1 개: 0→1, 1→2, 2→3). null 이면 LOD0 만.</summary>
        public float[] LodDistances;
        /// <summary>이 거리 밖은 그리지 않음. 0 = 무제한.</summary>
        public float MaxDistance;
        public string BarkTexturePath;
        public string LeafTexturePath;
        public float BarkTileU = 1f;
        public float BarkTileV = 10f;
        public float AlphaCutoff = 0.15f;
        /// <summary>LOD3 임포스터 (LOD0 을 구운 것). null 이면 메시 LOD 까지만.</summary>
        public ImpostorData Impostor;
        /// <summary>줄기 밑동 반지름 [메시 단위, 인스턴스 스케일 곱하기 전]. 0 이면 측정 실패 (충돌 없음).</summary>
        public float TrunkRadius;
        /// <summary>줄기 중심의 X 오프셋 [메시 단위]. 중심이 반지름의 10% 이내면 0.</summary>
        public float TrunkOffsetX;
        /// <summary>줄기 중심의 Y 오프셋 [메시 단위].</summary>
        public float TrunkOffsetY;
        /// <summary>나무 높이 [메시 단위] (LOD0 TreeMeshData.TreeHeight).</summary>
        public float TreeHeight;
    }

    /// <summary>
    /// GPU-driven 숲 렌더러.
    ///
    /// 파일 구성
    ///   TreeForestRenderer.cs        본체: 상수 · 멤버변수 · 속성 · 생성자 · Dispose, GPU 구조체, 버퍼 헬퍼
    ///   TreeForestRenderer.Setup.cs  수종·슬롯 설정 (SetTree · SetSpecies · SetSpeciesStreaming · UploadSlot), 데모 배치
    ///   TreeForestRenderer.Render.cs LOD 전환 거리 (SetViewport), 컬링, 그리기
    ///
    /// 매 프레임
    ///   ① 간접 명령의 instanceCount 를 0 으로 초기화 (작은 BufferSubData)
    ///   ② 컴퓨트 1회: 프러스텀 컬링 → (수종, LOD) 그룹 구간에 인스턴스 번호 압축
    ///   ③ MultiDrawElementsIndirect 2회 (+ 임포스터가 있으면 1회)
    ///        줄기 버킷 (불투명, early-Z)  — 모든 수종 × 메시 LOD
    ///        잎 버킷   (알파 테스트) — 모든 수종 × 메시 LOD
    ///        임포스터  (알파 테스트) — 모든 수종, 사각형 하나 (LOD3)
    ///   ④ 2프레임 전 통계(보이는 나무 수, LOD별 개수) 읽기. StatsEnabled 기본값은 false.
    ///      false 면(기본) 통계 원자 연산 · 초기화 · 리드백을 모두 건너뛴다 — 이 리드백이 CPU-GPU 를 직렬화해 프레임을 깎기 때문.
    ///      true 로 켜도 섀도 패스는 통계를 모으지 않는다 (화면 패스가 다시 지우므로).
    ///
    /// 간접 명령 배열: [0, G) 줄기, [G, 2G) 잎, [2G, 2G + S) 임포스터 (수종마다 하나)
    /// 수종·LOD 가 늘어도 드로우 호출은 2~3회 고정.
    /// 인스턴스 번호는 명령의 baseInstance + divisor 1 속성(location 8)으로 전달 (GL 4.3).
    /// visible 값 = 인스턴스 번호 (하위 28비트) | LOD 번호 (상위 4비트) — LOD 색 디버그용.
    ///
    /// 버퍼 사용 힌트 (중요): 매 프레임 GPU 가 읽거나 원자 연산하는 버퍼(인스턴스·명령·통계)는
    ///   StaticDraw / DynamicCopy 로 만든다. DynamicDraw / DynamicRead 로 만들면 AMD OpenGL 드라이버가
    ///   시스템 메모리에 두어, 컬링 컴퓨트가 PCIe 로 읽고 원자 연산해서 고정 비용이 약 5ms 들었다 (RX 580).
    ///
    /// LOD 선택: 화면에 보이는 나무 높이(px)가 LodScreenPixels 보다 작아지면 다음 LOD.
    ///   SetViewport(focalLength, 높이) 가 투영이 바뀔 때만 전환 거리를 다시 계산한다.
    ///   ForcedLod >= 0 이면 거리와 상관없이 고정 (디버그).
    /// </summary>
    public sealed partial class TreeForestRenderer : IDisposable
    {
        // =================================================================
        //  상수
        // =================================================================

        // ── 배치 설정 (데모 배치: GRID_SIDE × GRID_SIDE 그루, 그릇 모양) ──
        public const int GRID_SIDE = 164;                  // 데모 격자 한 변의 그루 수 (SetSpecies 경로에서만 사용)
        private const int FOREST_SEED = 7;                 // 데모 배치 난수 시드 (같은 시드면 같은 배치)
        private const float SPACING_RATIO = 2.5f;          // 간격 = 가장 넓은 수관 반지름 × 이 값
        private const float MIN_SPACING = 2f;              // 간격 하한 [m]
        private const float JITTER_RATIO = 0.35f;          // 격자 칸 안에서 흔들리는 범위 (간격 비율)
        private const float SCALE_MIN = 0.8f;              // 데모 배치 스케일 최솟값
        private const float SCALE_MAX = 1.2f;              // 데모 배치 스케일 최댓값

        // ── 렌더 설정 ────────────────────────────────────────────────
        private const int MAX_LODS = 4;                    // 수종당 LOD 최대 개수 (LOD3 = 임포스터 단계 포함)
        private const float BOUND_SCALE = 1.15f;           // 바람으로 흔들리는 만큼 바운딩 구 여유
        private const float MIP_ALPHA_SCALE = 0.25f;       // 밉 레벨당 잎 알파 증가율
        private const float SHADOW_IMPOSTOR_SUN = 100000f;  // 그림자용 임포스터가 바라볼 점까지의 거리 [m]. 해처럼 멀어야 모든 판이 같은 쪽을 본다
        private const float SHADOW_IMPOSTOR_PUSH = 0.8f;   // 그림자용 임포스터를 빛이 나아가는 쪽으로 미는 거리 (바운딩 구 중심 높이의 배수). 1 을 넘으면 해가 높을 때 판이 땅 밑으로 들어가 그림자가 사라진다
        private const int STATS_RING = 3;                  // 통계 리드백 지연 프레임 수 (링 버퍼 개수)
        private const int STATS_COUNT = 1 + MAX_LODS;      // 통계 칸 수: [0] = 전체, [1 + lod] = LOD별
        private const float NO_LOD = 1e30f;                // 해당 LOD 전환 없음을 뜻하는 거리 값

        // ── 임포스터 사각형 ──────────────────────────────────────────
        private const uint QUAD_INSTANCE_LOCATION = 8;     // visible 버퍼를 연결하는 정점 속성 위치
        private const int QUAD_INDEX_COUNT = 6;            // 사각형 인덱스 수 (삼각형 2개)

        // GL_SAMPLE_ALPHA_TO_COVERAGE (0x809E). OpenGL.Net 0.8.4 의 EnableCap 에 이 이름이 없어 값으로 지정 (SampleAlphaToMaskExt 로만 들어 있음)
        private const EnableCap SAMPLE_ALPHA_TO_COVERAGE = (EnableCap)0x809E;

        // =================================================================
        //  멤버변수
        // =================================================================

        // ── 셰이더 ───────────────────────────────────────────────────
        private readonly TreeForestCullShader _cullShader;             // 프러스텀 컬링 컴퓨트
        private readonly TreeWindInstancedShader _barkShader;          // 줄기 (화면)
        private readonly TreeWindInstancedShader _leafShader;          // 잎 (화면, 알파 테스트)
        private readonly TreeWindInstancedShader _barkShadowShader;    // 줄기 (섀도맵 깊이 전용)
        private readonly TreeWindInstancedShader _leafShadowShader;    // 잎 (섀도맵 깊이 전용)

        // ── GPU 리소스 ───────────────────────────────────────────────
        private readonly TreeMeshAtlas _atlas = new TreeMeshAtlas();   // 모든 수종 × LOD 메시를 합친 메가 VBO/IBO/VAO
        private readonly TreeTextureArray _barkArray = new TreeTextureArray(repeat: true, alphaCutout: false);   // 줄기 텍스처 배열 (수종마다 한 층)
        private readonly TreeTextureArray _leafArray = new TreeTextureArray(repeat: false, alphaCutout: true);   // 잎 텍스처 배열 (수종마다 한 층)

        // ── 임포스터 (LOD3) ──────────────────────────────────────────
        private readonly TreeImpostorShader _impostorShader;           // null 이면 임포스터 사용 안 함
        private readonly TreeImpostorShader _impostorShadowShader;     // 임포스터 (섀도맵 깊이 전용)
        private readonly ImpostorAtlasArray _impostorArray = new ImpostorAtlasArray();   // 수종별 임포스터 텍스처 배열
        private uint _quadVao;                                         // 임포스터 사각형 VAO
        private uint _quadVbo;                                         // 사각형 모서리 정점 버퍼
        private uint _quadIbo;                                         // 사각형 인덱스 버퍼

        // ── GPU 버퍼 ─────────────────────────────────────────────────
        private uint _instanceBuffer;                                  // 나무 인스턴스 (GpuInstance 배열)
        private uint _visibleBuffer;                                   // 컬링 통과한 인스턴스 번호 (그룹 구간별로 압축)
        private uint _speciesBuffer;                                   // 수종 테이블 (GpuSpecies 배열)
        private uint _groupBuffer;                                     // (수종, LOD) 그룹 테이블 (GpuGroup 배열)
        private uint _commandBuffer;                                   // 간접 드로우 명령 (줄기 · 잎 · 임포스터)
        private readonly uint[] _statsBuffers = new uint[STATS_RING];  // 통계 링 버퍼 (보이는 나무 수 등)

        // ── CPU 측 ───────────────────────────────────────────────────
        private GpuInstance[] _instances = new GpuInstance[0];         // 인스턴스 CPU 사본 (GPU 버퍼와 같게 유지)
        private DrawElementsIndirectCommand[] _commandTemplate = new DrawElementsIndirectCommand[0];   // 매 프레임 명령 버퍼를 되돌리는 원본
        private int _speciesCount;                                     // 수종 수
        private int _groupCount;                                       // (수종, LOD) 그룹 수 G
        private int _frame;                                            // Render 호출 횟수 (통계 링 슬롯 계산 기준)
        private bool _isReady;                                         // 그릴 준비가 되었는가
        private bool _msaaChecked;                                     // MSAA 여부를 이미 판단했는가 (첫 Render 에서 한 번)
        private int _culledFrame = -1;                                 // Cull() 을 부른 프레임 (Render 에서 다시 하지 않게)
        private uint _hiZTexture;                                      // 이번 프레임의 HiZ (SetHiZ)
        private int _hiZLevels;                                        // HiZ 의 밉 수. 0 이면 HiZ 가 없다

        // ── 스트리밍 슬롯 (타일 하나 = 슬롯 하나, 고정 용량) ──────────
        private int _slotCount;                                        // 슬롯 수. 0 이면 스트리밍 모드 아님
        private int _slotSize;                                         // 슬롯 하나의 나무 칸 수
        private GpuInstance[] _slotScratch;                            // UploadSlot 이 쓰는 슬롯 크기 임시 배열

        // ── 통계 리드백 ──────────────────────────────────────────────
        private readonly uint[] _statsZero = new uint[STATS_COUNT];    // 통계 버퍼를 0 으로 되돌리는 원본
        private readonly uint[] _statsRead = new uint[STATS_COUNT];    // 통계 읽기용 임시 배열
        private bool _statsEnabled = false;                            // 통계 수집 여부 (StatsEnabled). 기본 꺼짐: 리드백이 CPU-GPU 를 직렬화해 프레임을 깎는다 (실측 약 +20fps)
        private int _statsWarmup;                                      // 통계를 (다시) 켠 뒤 지난 Render 수 (STATS_RING-1 이상이어야 링 슬롯 값이 유효)

        // ── LOD 전환 거리 (화면 픽셀 기준) ─────────────────────────────
        private GpuSpecies[] _species = new GpuSpecies[0];             // GPU 수종 테이블의 CPU 사본 (전환 거리 갱신용)
        private bool[] _speciesFixedDistance = new bool[0];            // LodDistances 를 직접 준 수종은 픽셀 기준 계산 안 함
        private float _lastFocalLength = -1f;                          // 마지막으로 전환 거리를 계산한 focalLength (바뀌었는지 비교용)
        private int _lastViewportHeight = -1;                          // 마지막 뷰포트 높이 [px]
        private readonly float[] _lastScreenPixels = new float[MAX_LODS - 1];   // 마지막으로 반영한 LodScreenPixels 사본

        // =================================================================
        //  속성
        // =================================================================

        /// <summary>그릴 준비가 되었는가</summary>
        public bool IsReady => _isReady;

        /// <summary>지형과 건물에 가려진 나무를 HiZ 로 거르는가. SetHiZ 로 HiZ 를 넘겨야 거른다. 그림자는 거르지 않는다</summary>
        public bool IsHiZCulled { get; set; } = true;

        /// <summary>스트리밍 슬롯 수 (0 이면 스트리밍 모드 아님)</summary>
        public int SlotCount => _slotCount;

        /// <summary>슬롯 하나의 나무 칸 수</summary>
        public int SlotSize => _slotSize;

        /// <summary>스트리밍 모드인가</summary>
        public bool IsStreaming => _slotCount > 0;

        /// <summary>인스턴스 칸 수 (빈 칸 포함)</summary>
        public int InstanceCount => _instances.Length;

        /// <summary>보이는 나무 수 (STATS_RING-1 프레임 전 값). StatsEnabled 가 false 면 0.</summary>
        public int VisibleCount { get; private set; }

        /// <summary>
        /// 통계 수집 (보이는 나무 수 · LOD별 개수). 기본 false (꺼짐).
        /// true 로 켜면 컬링 컴퓨트의 통계 원자 연산, 통계 버퍼 초기화, GPU 리드백(GetBufferSubData)을 한다.
        /// 리드백은 아직 GPU 가 쓰는 중인 버퍼를 읽는 CPU-GPU 동기 지점이라, 이 프로젝트처럼 V-Sync·프레임 제한이 없는
        /// 루프에서는 켜 두는 것만으로 프레임이 크게 떨어진다 (실측 약 20fps). 나무 수를 확인할 때만 켠다.
        /// 끄면 VisibleCount · LodVisibleCounts 가 0 이 되고, 켜면 STATS_RING-1 프레임 뒤부터 값이 나온다.
        /// </summary>
        public bool StatsEnabled
        {
            get => _statsEnabled;
            set
            {
                if (_statsEnabled == value) return;
                _statsEnabled = value;
                _statsWarmup = 0;   // 다시 켰을 때 예전 링 슬롯의 낡은 값을 읽지 않게
                VisibleCount = 0;
                Array.Clear(LodVisibleCounts, 0, LodVisibleCounts.Length);
            }
        }

        /// <summary>MSAA 가 있으면 true (첫 Render 에서 판단).</summary>
        public bool AlphaToCoverage { get; private set; }

        /// <summary>프레임당 드로우 호출 수 (줄기 + 잎, 임포스터가 있으면 +1)</summary>
        public int DrawCallsPerFrame => _isReady ? (HasImpostor ? 3 : 2) : 0;

        /// <summary>임포스터(LOD3)를 그릴 수 있는지 (셰이더 + 하나 이상의 수종에 임포스터).</summary>
        public bool HasImpostor { get; private set; }

        /// <summary>데모 배치의 나무 간격 [m] (스트리밍 모드는 0)</summary>
        public float Spacing { get; private set; }

        /// <summary>수종별 그루 수 (SetSpecies 목록 순서). 혼합 숲 HUD 용.</summary>
        public int[] SpeciesInstanceCounts { get; private set; } = new int[0];

        /// <summary>
        /// 그릇(U자) 배치: 변 가운데 높이 = 숲 반폭 × 이 값 (모서리는 2배). 0 = 평지.
        /// 가운데에서 바라볼 때 먼 나무가 앞 나무에 가리지 않아 LOD 전환을 관찰하기 좋다.
        /// 바꾸면 다음 SetTree / SetSpecies 때 반영된다.
        /// </summary>
        public float BowlHeightRatio { get; set; } = 0.15f;

        /// <summary>현재 배치의 변 가운데 높이 [m] (로그·HUD 용).</summary>
        public float BowlEdgeHeight { get; private set; }

        /// <summary>
        /// LOD 강제 (디버그). -1 = 거리로 선택, 0 이상 = 모든 나무를 이 LOD로.
        /// 수종이 가진 LOD 수보다 크면 셰이더에서 마지막 LOD로 맞춘다.
        /// </summary>
        public int ForcedLod { get; set; } = -1;

        /// <summary>첫 수종의 LOD 개수 (1수종 단계용 HUD 표시).</summary>
        public int LodCount { get; private set; }

        /// <summary>LOD별 보이는 나무 수 (STATS_RING-1 프레임 전 값). [lod]. StatsEnabled 가 false 면 0.</summary>
        public int[] LodVisibleCounts { get; } = new int[MAX_LODS];

        /// <summary>화면에 그릴 때 깊이를 구하는 두 값 (`Camera.ClipDepth`). 땅과 같은 식으로 구해 카메라를 돌려도 앞뒤가 바뀌지 않게 한다. 0 이면 행렬의 깊이를 그대로 쓴다</summary>
        public Vertex2f ClipDepth { get; set; }

        /// <summary>LOD별 색으로 물들이기 (0 초록, 1 노랑, 2 빨강, 3 파랑).</summary>
        public bool DebugLodColor { get; set; }

        /// <summary>
        /// 바람을 받는 LOD 마스크 (비트 n = LOD n). 컬링 컴퓨트·줄기·잎·섀도 셰이더에 같은 값을 올린다.
        /// 기본 3 = LOD 0, 1 만 흔들린다 (셰이더 기본값과 같다). 15 = 전부, 0 = 바람 없음.
        /// </summary>
        public int WindLodMask { get; set; } = 3;

        /// <summary>
        /// 숲 내용이 바뀔 때마다 1 증가 (타일 슬롯 올리기·비우기, 수종 다시 만들기, LOD 전환 거리 갱신).
        /// 그림자 캐시가 "다시 그려야 하는가" 를 판단하는 데 쓴다.
        /// </summary>
        public int ContentVersion { get; private set; }

        /// <summary>
        /// LOD 전환 기준: 나무가 화면에서 이 높이(px)보다 작아지면 다음 LOD로.
        /// [0] = LOD0→1, [1] = LOD1→2, [2] = LOD2→3. 0 이하 = 전환 없음.
        /// 값을 바꾸면 다음 SetViewport 에서 다시 계산된다. 작게 할수록 그 LOD 를 더 멀리까지 쓴다 (전환 거리는 이 값에 반비례).
        /// [0] 은 실제 잎과 가지인 LOD0 의 거리다. 200 까지는 바뀔 때의 잎 면적이 맞는다. 더 낮추면 잎이 픽셀보다 작아져 깜빡이고 무거워진다.
        /// </summary>
        public float[] LodScreenPixels { get; } = { 250f, 150f, 60f };

        /// <summary>첫 수종의 현재 전환 거리 [m] (스케일 1 기준). [0] = LOD0→1, [1] = 1→2, [2] = 2→3. 전환 없음 = +∞.</summary>
        public float[] LodSwitchDistances { get; } = { float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity };

        // =================================================================
        //  생성자
        // =================================================================

        public TreeForestRenderer(string projectPath)
        {
            _cullShader = new TreeForestCullShader(projectPath);
            _barkShader = new TreeWindInstancedShader(projectPath, TreeForestPass.Bark);
            _leafShader = new TreeWindInstancedShader(projectPath, TreeForestPass.Leaf);
            _barkShadowShader = new TreeWindInstancedShader(projectPath, TreeForestPass.Bark, shadow: true);
            _leafShadowShader = new TreeWindInstancedShader(projectPath, TreeForestPass.Leaf, shadow: true);

            _instanceBuffer = Gl.GenBuffer();
            _visibleBuffer = Gl.GenBuffer();
            _speciesBuffer = Gl.GenBuffer();
            _groupBuffer = Gl.GenBuffer();
            _commandBuffer = Gl.GenBuffer();

            // visible 버퍼는 VAO 속성으로 먼저 연결되므로 최소 크기로 미리 만든다
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _visibleBuffer);
            GlBuffers.Allocate(BufferTarget.ShaderStorageBuffer, sizeof(uint), BufferUsage.DynamicCopy);

            for (int i = 0; i < STATS_RING; i++)
            {
                _statsBuffers[i] = Gl.GenBuffer();
                Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _statsBuffers[i]);
                // DynamicCopy: GPU 가 원자 연산으로 쓰고 가끔 읽는 버퍼 → VRAM 에 둔다.
                // (DynamicRead 이면 AMD 드라이버가 시스템 메모리에 두어 원자 연산마다 PCIe 왕복)
                GlBuffers.Data(BufferTarget.ShaderStorageBuffer, _statsZero, STATS_COUNT, BufferUsage.DynamicCopy);
            }
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);

            // 임포스터: 셰이더가 실패해도 메시 LOD 숲은 동작
            try
            {
                _impostorShader = new TreeImpostorShader(projectPath);
                _impostorShadowShader = new TreeImpostorShader(projectPath, shadow: true);
                CreateQuad();
            }
            catch (Exception ex)
            {
                _impostorShader = null;
                Console.WriteLine($"[TreeForest] 임포스터 셰이더 초기화 실패 (LOD3 사용 안 함): {ex.Message}");
            }
        }

        // =================================================================
        //  공개함수
        // =================================================================

        public void Dispose()
        {
            _isReady = false;

            _cullShader?.Dispose();
            _barkShader?.Dispose();
            _leafShader?.Dispose();
            _barkShadowShader?.Dispose();
            _leafShadowShader?.Dispose();

            _atlas.Dispose();
            _barkArray.Dispose();
            _leafArray.Dispose();

            _impostorShader?.Dispose();
            _impostorShadowShader?.Dispose();
            _impostorArray.Dispose();
            if (_quadVao != 0) { Gl.DeleteVertexArrays(_quadVao); _quadVao = 0; }
            DeleteBuffer(ref _quadVbo);
            DeleteBuffer(ref _quadIbo);
            HasImpostor = false;

            DeleteBuffer(ref _instanceBuffer);
            DeleteBuffer(ref _visibleBuffer);
            DeleteBuffer(ref _speciesBuffer);
            DeleteBuffer(ref _groupBuffer);
            DeleteBuffer(ref _commandBuffer);
            for (int i = 0; i < STATS_RING; i++) DeleteBuffer(ref _statsBuffers[i]);
        }

        // =================================================================
        //  정적함수
        // =================================================================

        private static void DeleteBuffer(ref uint buffer)
        {
            if (buffer == 0) return;
            Gl.DeleteBuffers(buffer);
            buffer = 0;
        }
    }

    // =====================================================================
    //  GPU 구조체 (std430 과 1:1. 필드 순서·크기를 셰이더와 함께 바꿀 것)
    // =====================================================================

    /// <summary>32 B — TreeInstance</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct GpuInstance   // 변경: internal → public (ForestTileBinder 에서 슬롯 데이터를 만들기 위해)
    {
        public float X, Y, Z, Scale;                        // posScale
        public float RotZ, TimeOffset, WindScale, Species;  // params (Species 는 float 로 저장)
    }

    /// <summary>96 B — TreeSpecies (comp · TreeWindInstanced.vert · TreeImpostor.vert 와 같게)</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    internal struct GpuSpecies
    {
        public float TreeHeight, BarkTileU, BarkTileV, AlphaCutoff;   // shape
        public int BarkLayer, LeafLayer, FirstGroup, LodCount;        // layers
        public float Lod1, Lod2, Lod3, MaxDistance;                   // lodDist
        public float ImpCx, ImpCy, ImpCz, ImpRadius;                  // impSphere (모델 공간)
        public int ImpLayer, ImpCmd, ImpVisibleOffset, ImpCapacity;   // impInfo (레이어 -1 = 없음)
        public float CrownCx, CrownCy, CrownCz, CrownRadius;          // crownSphere (모델 공간, 잎 노말 블렌딩용)
    }

    /// <summary>48 B — TreeDrawGroup (TreeForestCull.comp 와 같게)</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    internal struct GpuGroup
    {
        public float Cx, Cy, Cz, Radius;                              // sphere
        public uint BarkCmd, LeafCmd, VisibleOffset, Capacity;        // info
        public float ColumnRadius, ColumnMinZ, ColumnMaxZ, Unused;    // column (나무를 감싸는 원기둥)
    }

    /// <summary>20 B — GL 표준 DrawElementsIndirectCommand</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    internal struct DrawElementsIndirectCommand
    {
        public uint Count;
        public uint InstanceCount;
        public uint FirstIndex;
        public int BaseVertex;
        public uint BaseInstance;
    }

    /// <summary>현재 바인딩된 버퍼에 배열을 올리고 읽는 헬퍼 (배열을 고정해서 넘긴다).</summary>
    internal static class GlBuffers
    {
        public static void Allocate(BufferTarget target, int bytes, BufferUsage usage)
            => Gl.BufferData(target, (uint)Math.Max(4, bytes), IntPtr.Zero, usage);

        public static void Data<T>(BufferTarget target, T[] data, int count, BufferUsage usage) where T : struct
        {
            int bytes = count * Marshal.SizeOf(typeof(T));
            if (bytes <= 0) { Allocate(target, 4, usage); return; }

            GCHandle h = GCHandle.Alloc(data, GCHandleType.Pinned);
            try { Gl.BufferData(target, (uint)bytes, h.AddrOfPinnedObject(), usage); }
            finally { h.Free(); }
        }

        public static void SubData<T>(BufferTarget target, T[] data, int count, int byteOffset = 0) where T : struct
        {
            int bytes = count * Marshal.SizeOf(typeof(T));
            if (bytes <= 0) return;

            GCHandle h = GCHandle.Alloc(data, GCHandleType.Pinned);
            try { Gl.BufferSubData(target, new IntPtr(byteOffset), (uint)bytes, h.AddrOfPinnedObject()); }
            finally { h.Free(); }
        }

        public static void Read<T>(BufferTarget target, T[] dst, int count, int byteOffset = 0) where T : struct
        {
            int bytes = count * Marshal.SizeOf(typeof(T));
            if (bytes <= 0) return;

            GCHandle h = GCHandle.Alloc(dst, GCHandleType.Pinned);
            try { Gl.GetBufferSubData(target, new IntPtr(byteOffset), (uint)bytes, h.AddrOfPinnedObject()); }
            finally { h.Free(); }
        }
    }
}