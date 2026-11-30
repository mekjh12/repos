using BillBoard;
using Foliage.LSystem;
using OpenGL;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Foliage
{
    // =====================================================================
    //  GPU-driven 숲 렌더러
    //
    //  매 프레임
    //    ① 간접 명령의 instanceCount 를 0 으로 초기화 (작은 BufferSubData)
    //    ② 컴퓨트 1회: 프러스텀 컬링 → (수종, LOD) 그룹 구간에 인스턴스 번호 압축
    //    ③ MultiDrawElementsIndirect 2회 (+ 임포스터가 있으면 1회)
    //         줄기 버킷 (불투명, early-Z)  — 모든 수종 × 메시 LOD
    //         잎 버킷   (알파 테스트) — 모든 수종 × 메시 LOD
    //         임포스터  (알파 테스트) — 모든 수종, 사각형 하나 (LOD3)
    //    ④ 2프레임 전 통계(보이는 나무 수, LOD별 개수) 읽기 → GPU 대기 없음
    //
    //  간접 명령 배열: [0, G) 줄기, [G, 2G) 잎, [2G, 2G + S) 임포스터 (수종마다 하나)
    //  수종·LOD 가 늘어도 드로우 호출은 2~3회 고정.
    //  인스턴스 번호는 명령의 baseInstance + divisor 1 속성(location 8)으로 전달 (GL 4.3).
    //  visible 값 = 인스턴스 번호 (하위 28비트) | LOD 번호 (상위 4비트) — LOD 색 디버그용.
    //
    //  버퍼 사용 힌트 (중요): 매 프레임 GPU 가 읽거나 원자 연산하는 버퍼(인스턴스·명령·통계)는
    //    StaticDraw / DynamicCopy 로 만든다. DynamicDraw / DynamicRead 로 만들면 AMD OpenGL 드라이버가
    //    시스템 메모리에 두어, 컬링 컴퓨트가 PCIe 로 읽고 원자 연산해서 고정 비용이 약 5ms 들었다 (RX 580).
    //
    //  LOD 선택: 화면에 보이는 나무 높이(px)가 LodScreenPixels 보다 작아지면 다음 LOD.
    //    SetViewport(focalLength, 높이) 가 투영이 바뀔 때만 전환 거리를 다시 계산한다.
    //    ForcedLod >= 0 이면 거리와 상관없이 고정 (디버그).
    // =====================================================================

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
    }

    public sealed class TreeForestRenderer : IDisposable
    {
        // ── 배치 설정 (64×64 = 4,096 그루, 그릇 모양: BowlHeightRatio) ──
        public const int GRID_SIDE = 164;
        private const int FOREST_SEED = 7;
        private const float SPACING_RATIO = 2.5f;    // 간격 = 가장 넓은 수관 반지름 × 이 값
        private const float MIN_SPACING = 2f;
        private const float JITTER_RATIO = 0.35f;    // 격자 칸 안에서 흔들리는 범위
        private const float SCALE_MIN = 0.8f, SCALE_MAX = 1.2f;

        // ── 렌더 설정 ────────────────────────────────────────────────
        private const int MAX_LODS = 4;
        private const float BOUND_SCALE = 1.15f;     // 바람으로 흔들리는 만큼 바운딩 구 여유
        private const float MIP_ALPHA_SCALE = 0.25f; // 밉 레벨당 잎 알파 증가율
        private const int STATS_RING = 3;            // 통계 리드백 지연 프레임 수
        private const int STATS_COUNT = 1 + MAX_LODS; // [0] = 전체, [1 + lod] = LOD별
        private const float NO_LOD = 1e30f;

        /// <summary>
        /// GL_SAMPLE_ALPHA_TO_COVERAGE (0x809E). OpenGL.Net 0.8.4 의 EnableCap 에는 이 이름이 없어서
        /// 값으로 지정한다 (같은 값이 SampleAlphaToMaskExt 로만 들어 있음).
        /// </summary>
        private const EnableCap SAMPLE_ALPHA_TO_COVERAGE = (EnableCap)0x809E;

        // ── 셰이더 ───────────────────────────────────────────────────
        private readonly TreeForestCullShader _cullShader;
        private readonly TreeWindInstancedShader _barkShader;
        private readonly TreeWindInstancedShader _leafShader;
        private readonly TreeWindInstancedShader _barkShadowShader;   // 섀도맵 깊이 전용
        private readonly TreeWindInstancedShader _leafShadowShader;

        // ── GPU 리소스 ───────────────────────────────────────────────
        private readonly TreeMeshAtlas _atlas = new TreeMeshAtlas();
        private readonly TreeTextureArray _barkArray = new TreeTextureArray(repeat: true, alphaCutout: false);
        private readonly TreeTextureArray _leafArray = new TreeTextureArray(repeat: false, alphaCutout: true);

        // ── 임포스터 (LOD3) ──────────────────────────────────────────
        private readonly TreeImpostorShader _impostorShader;          // null 이면 임포스터 사용 안 함
        private readonly ImpostorAtlasArray _impostorArray = new ImpostorAtlasArray();
        private uint _quadVao, _quadVbo, _quadIbo;
        private int _speciesCount;

        private uint _instanceBuffer;
        private uint _visibleBuffer;
        private uint _speciesBuffer;
        private uint _groupBuffer;
        private uint _commandBuffer;
        private readonly uint[] _statsBuffers = new uint[STATS_RING];

        // ── CPU 측 ───────────────────────────────────────────────────
        private GpuInstance[] _instances = new GpuInstance[0];
        private DrawElementsIndirectCommand[] _commandTemplate = new DrawElementsIndirectCommand[0];
        private int _groupCount;
        private int _frame;
        private bool _isReady;
        private bool _msaaChecked;
        private int _culledFrame = -1;   // Cull() 을 부른 프레임 (Render 에서 다시 하지 않게)

        // ── 스트리밍 슬롯 (변경: 타일 하나 = 슬롯 하나, 고정 용량) ─────
        private int _slotCount, _slotSize;
        private GpuInstance[] _slotScratch;

        private readonly uint[] _statsZero = new uint[STATS_COUNT];
        private readonly uint[] _statsRead = new uint[STATS_COUNT];

        // ── LOD 전환 거리 (화면 픽셀 기준) ─────────────────────────────
        private GpuSpecies[] _species = new GpuSpecies[0];   // GPU 수종 테이블의 CPU 사본 (전환 거리 갱신용)
        private bool[] _speciesFixedDistance = new bool[0];  // LodDistances 를 직접 준 수종은 픽셀 기준 계산 안 함
        private float _lastFocalLength = -1f;
        private int _lastViewportHeight = -1;
        private readonly float[] _lastScreenPixels = new float[MAX_LODS - 1];

        // ── 상태 ─────────────────────────────────────────────────────
        public bool IsReady => _isReady;
        // 변경: 스트리밍 슬롯 속성
        public int SlotCount => _slotCount;
        public int SlotSize => _slotSize;
        public bool IsStreaming => _slotCount > 0;
        public int InstanceCount => _instances.Length;
        /// <summary>보이는 나무 수 (STATS_RING-1 프레임 전 값).</summary>
        public int VisibleCount { get; private set; }
        /// <summary>MSAA 가 있으면 true (첫 Render 에서 판단).</summary>
        public bool AlphaToCoverage { get; private set; }
        public int DrawCallsPerFrame => _isReady ? (HasImpostor ? 3 : 2) : 0;
        /// <summary>임포스터(LOD3)를 그릴 수 있는지 (셰이더 + 하나 이상의 수종에 임포스터).</summary>
        public bool HasImpostor { get; private set; }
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

        /// <summary>true 면 임포스터(LOD3) 구간의 먼 나무도 그림자를 드린다 (마지막 메시 LOD). 기본 false = 생략.</summary>
        public bool ShadowImpostor { get; set; } = false;
        /// <summary>첫 수종의 LOD 개수 (1수종 단계용 HUD 표시).</summary>
        public int LodCount { get; private set; }

        /// <summary>LOD별 보이는 나무 수 (STATS_RING-1 프레임 전 값). [lod]</summary>
        public int[] LodVisibleCounts { get; } = new int[MAX_LODS];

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
        /// 값을 바꾸면 다음 SetViewport 에서 다시 계산된다.
        /// </summary>
        public float[] LodScreenPixels { get; } = { 400f, 150f, 60f };

        /// <summary>첫 수종의 현재 전환 거리 [m] (스케일 1 기준). [0] = LOD0→1, [1] = 1→2, [2] = 2→3. 전환 없음 = +∞.</summary>
        public float[] LodSwitchDistances { get; } = { float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity };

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
                CreateQuad();
            }
            catch (Exception ex)
            {
                _impostorShader = null;
                Console.WriteLine($"[TreeForest] 임포스터 셰이더 초기화 실패 (LOD3 사용 안 함): {ex.Message}");
            }
        }

        /// <summary>
        /// 임포스터 사각형 VAO: location 0 = 모서리 (-1~1), location 8 = visible 버퍼 (divisor 1).
        /// visible 버퍼는 크기가 바뀌어도 이름이 같으므로 연결이 유지된다.
        /// </summary>
        private void CreateQuad()
        {
            float[] corners = { -1f, -1f, 1f, -1f, 1f, 1f, -1f, 1f };
            uint[] indices = { 0, 1, 2, 0, 2, 3 };

            _quadVao = Gl.GenVertexArray();
            Gl.BindVertexArray(_quadVao);

            _quadVbo = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.ArrayBuffer, _quadVbo);
            GlBuffers.Data(BufferTarget.ArrayBuffer, corners, corners.Length, BufferUsage.StaticDraw);
            Gl.EnableVertexAttribArray(0);
            Gl.VertexAttribPointer(0, 2, VertexAttribType.Float, false, 2 * sizeof(float), IntPtr.Zero);

            _quadIbo = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.ElementArrayBuffer, _quadIbo);   // VAO 에 기록됨
            GlBuffers.Data(BufferTarget.ElementArrayBuffer, indices, indices.Length, BufferUsage.StaticDraw);

            Gl.BindBuffer(BufferTarget.ArrayBuffer, _visibleBuffer);
            Gl.EnableVertexAttribArray(QUAD_INSTANCE_LOCATION);
            Gl.VertexAttribIPointer(QUAD_INSTANCE_LOCATION, 1, VertexAttribType.UnsignedInt, sizeof(uint), IntPtr.Zero);
            Gl.VertexAttribDivisor(QUAD_INSTANCE_LOCATION, 1);

            Gl.BindVertexArray(0);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, 0);
            Gl.BindBuffer(BufferTarget.ElementArrayBuffer, 0);
        }

        private const uint QUAD_INSTANCE_LOCATION = 8;
        private const int QUAD_INDEX_COUNT = 6;

        // =================================================================
        //  설정
        // =================================================================

        /// <summary>수종 1개 · LOD 1단계.</summary>
        public void SetTree(TreeMeshData mesh, string barkTexturePath, string leafTexturePath,
            float barkTileU, float barkTileV)
            => SetTree(new[] { mesh }, barkTexturePath, leafTexturePath, barkTileU, barkTileV);

        /// <summary>
        /// 수종 1개 · LOD 여러 개. lods[0] = 가장 자세한 메시.
        /// 앞에서부터 null 이 아닌 메시만 쓴다 (LOD1·2 생성에 실패하면 LOD0만).
        /// lodDistances 가 null 이면 화면 픽셀 기준(LodScreenPixels)으로 SetViewport 가 계산한다.
        /// impostor 가 있으면 LOD3 으로 쓴다.
        /// </summary>
        public void SetTree(IList<TreeMeshData> lods, string barkTexturePath, string leafTexturePath,
            float barkTileU, float barkTileV, float[] lodDistances = null, ImpostorData impostor = null)
        {
            var valid = new List<TreeMeshData>();
            if (lods != null)
            {
                foreach (TreeMeshData m in lods)
                {
                    if (m == null) break;
                    valid.Add(m);
                    if (valid.Count == MAX_LODS) break;
                }
            }
            if (valid.Count == 0) { _isReady = false; return; }

            SetSpecies(new[]
            {
                new TreeSpeciesSource
                {
                    Lods = valid.ToArray(),
                    LodDistances = lodDistances,
                    BarkTexturePath = barkTexturePath,
                    LeafTexturePath = leafTexturePath,
                    BarkTileU = barkTileU,
                    BarkTileV = barkTileV,
                    Impostor = impostor,
                }
            });
        }

        /// <summary>수종 목록으로 메시·텍스처·테이블·배치를 모두 다시 만든다.</summary>
        public void SetSpecies(IList<TreeSpeciesSource> list)
        {
            _isReady = false;
            LodCount = 0;
            _slotCount = 0;     // 변경: 데모 배치 경로는 스트리밍 모드 해제
            _slotSize = 0;
            _slotScratch = null;
            if (list == null || list.Count == 0) return;

            BuildAtlas(list);   // 변경: ① 은 BuildAtlas 로 분리 (간격 계산이 아틀라스 반지름을 쓰므로 BuildCore 앞에 필요)

            // ── ③ 배치 (간격 = 가장 넓은 수종 기준) ────────────────────
            float maxXY = 0f;
            int entry = 0;
            foreach (TreeSpeciesSource src in list)
            {
                maxXY = Math.Max(maxXY, _atlas.Entries[entry].XYRadius);
                entry += src.Lods.Length;
            }
            Spacing = Math.Max(MIN_SPACING, maxXY * SPACING_RATIO);
            int[] perSpecies = BuildLayout(list.Count, Spacing);
            SpeciesInstanceCounts = perSpecies;

            BuildCore(list, perSpecies, BufferUsage.StaticDraw);   // 변경: ②④⑤ 공용 처리
        }

        /// <summary>변경: 검증 + ① 메시 아틀라스 (SetSpecies · SetSpeciesStreaming 공용).</summary>
        private void BuildAtlas(IList<TreeSpeciesSource> list)
        {
            // ── ① 메시 아틀라스 (수종 순서 × LOD 순서) ─────────────────
            var meshes = new List<TreeMeshData>();
            foreach (TreeSpeciesSource src in list)
            {
                if (src.Lods == null || src.Lods.Length == 0)
                    throw new ArgumentException("수종에 LOD 메시가 없습니다.");
                if (src.Lods.Length > MAX_LODS)
                    throw new ArgumentException($"LOD 는 최대 {MAX_LODS}개입니다.");
                meshes.AddRange(src.Lods);
            }
            _atlas.Build(meshes, _visibleBuffer);
        }

        /// <summary>
        /// 변경: ② 텍스처 배열 · ④ 수종/그룹/명령 템플릿 · ⑤ 업로드 (SetSpecies · SetSpeciesStreaming 공용).
        /// 아틀라스(BuildAtlas)가 먼저 만들어져 있어야 한다.
        /// </summary>
        /// <param name="capacityPerSpecies">수종별 그룹·임포스터 visible 용량 (그루 수)</param>
        /// <param name="instanceUsage">인스턴스 버퍼 사용 힌트 (GPU 가 매 프레임 읽으므로 StaticDraw 권장)</param>
        private void BuildCore(IList<TreeSpeciesSource> list, int[] capacityPerSpecies, BufferUsage instanceUsage)
        {
            // ── ② 텍스처 배열 ───────────────────────────────────────────
            var barkPaths = new List<string>();
            var leafPaths = new List<string>();
            foreach (TreeSpeciesSource src in list)
            {
                barkPaths.Add(src.BarkTexturePath);
                leafPaths.Add(src.LeafTexturePath);
            }
            int[] barkLayers = _barkArray.Build(barkPaths);
            int[] leafLayers = _leafArray.Build(leafPaths);
            int[] impostorLayers = BuildImpostorArray(list);

            // ── ④ 수종 · 그룹 · 간접 명령 템플릿 ──────────────────────
            var species = new GpuSpecies[list.Count];
            var fixedDistance = new bool[list.Count];
            var groups = new List<GpuGroup>();
            var groupEntries = new List<TreeMeshEntry>();
            var groupCapacity = new List<int>();
            int entry = 0;

            for (int s = 0; s < list.Count; s++)
            {
                TreeSpeciesSource src = list[s];
                TreeMeshEntry lod0 = _atlas.Entries[entry];
                float[] d = src.LodDistances ?? new float[0];
                fixedDistance[s] = src.LodDistances != null;   // null 이면 SetViewport 가 픽셀 기준으로 채운다

                species[s] = new GpuSpecies
                {
                    TreeHeight = lod0.TreeHeight,
                    BarkTileU = src.BarkTileU,
                    BarkTileV = src.BarkTileV,
                    AlphaCutoff = src.AlphaCutoff,
                    BarkLayer = barkLayers[s],
                    LeafLayer = leafLayers[s],
                    FirstGroup = groups.Count,
                    LodCount = src.Lods.Length,
                    Lod1 = d.Length > 0 ? d[0] : NO_LOD,
                    Lod2 = d.Length > 1 ? d[1] : NO_LOD,
                    Lod3 = d.Length > 2 ? d[2] : NO_LOD,
                    MaxDistance = Math.Max(0f, src.MaxDistance),
                    ImpLayer = impostorLayers[s],              // 명령 번호·visible 구간은 아래에서
                    CrownCx = lod0.CrownSphere.x,              // 수관 구는 LOD0 기준 (LOD 사이 음영이 같게)
                    CrownCy = lod0.CrownSphere.y,
                    CrownCz = lod0.CrownSphere.z,
                    CrownRadius = lod0.CrownSphere.w,
                };
                if (impostorLayers[s] >= 0)
                {
                    ImpostorData imp = src.Impostor;
                    species[s].ImpCx = imp.CenterX;
                    species[s].ImpCy = imp.CenterY;
                    species[s].ImpCz = imp.CenterZ;
                    species[s].ImpRadius = imp.Radius;
                }

                for (int lod = 0; lod < src.Lods.Length; lod++, entry++)
                {
                    TreeMeshEntry e = _atlas.Entries[entry];
                    groupEntries.Add(e);
                    groupCapacity.Add(capacityPerSpecies[s]);   // 변경: perSpecies → capacityPerSpecies
                    groups.Add(new GpuGroup
                    {
                        Cx = e.BoundSphere.x,
                        Cy = e.BoundSphere.y,
                        Cz = e.BoundSphere.z,
                        Radius = e.BoundSphere.w,
                    });
                }
            }

            _groupCount = groups.Count;
            _speciesCount = list.Count;
            _commandTemplate = new DrawElementsIndirectCommand[_groupCount * 2 + _speciesCount];
            var groupArray = groups.ToArray();
            uint visibleOffset = 0;

            for (int g = 0; g < _groupCount; g++)
            {
                TreeMeshEntry e = groupEntries[g];
                uint capacity = (uint)groupCapacity[g];

                // [0, G) = 줄기 명령, [G, 2G) = 잎 명령
                _commandTemplate[g] = new DrawElementsIndirectCommand
                {
                    Count = (uint)e.StemIndexCount,
                    InstanceCount = 0,
                    FirstIndex = (uint)e.FirstIndexStem,
                    BaseVertex = e.BaseVertex,
                    BaseInstance = visibleOffset,
                };
                _commandTemplate[_groupCount + g] = new DrawElementsIndirectCommand
                {
                    Count = (uint)e.LeafIndexCount,
                    InstanceCount = 0,
                    FirstIndex = (uint)e.FirstIndexLeaf,
                    BaseVertex = e.BaseVertex,
                    BaseInstance = visibleOffset,
                };

                groupArray[g].BarkCmd = (uint)g;
                groupArray[g].LeafCmd = (uint)(_groupCount + g);
                groupArray[g].VisibleOffset = visibleOffset;
                groupArray[g].Capacity = capacity;

                visibleOffset += capacity;
            }

            // [2G, 2G + S) = 임포스터 명령 (수종마다 사각형 하나). 임포스터가 없는 수종은 구간 0.
            for (int s = 0; s < _speciesCount; s++)
            {
                uint capacity = species[s].ImpLayer >= 0 ? (uint)capacityPerSpecies[s] : 0u;   // 변경
                int cmd = _groupCount * 2 + s;
                _commandTemplate[cmd] = new DrawElementsIndirectCommand
                {
                    Count = QUAD_INDEX_COUNT,
                    InstanceCount = 0,
                    FirstIndex = 0,
                    BaseVertex = 0,
                    BaseInstance = visibleOffset,
                };
                species[s].ImpCmd = cmd;
                species[s].ImpVisibleOffset = (int)visibleOffset;
                species[s].ImpCapacity = (int)capacity;
                visibleOffset += capacity;
            }

            // ── ⑤ 업로드 ────────────────────────────────────────────────
            BufferTarget ssbo = BufferTarget.ShaderStorageBuffer;

            Gl.BindBuffer(ssbo, _instanceBuffer);
            GlBuffers.Data(ssbo, _instances, _instances.Length, instanceUsage);   // 변경: 사용 힌트 인자화

            Gl.BindBuffer(ssbo, _speciesBuffer);
            GlBuffers.Data(ssbo, species, species.Length, BufferUsage.StaticDraw);

            Gl.BindBuffer(ssbo, _groupBuffer);
            GlBuffers.Data(ssbo, groupArray, groupArray.Length, BufferUsage.StaticDraw);

            // StaticDraw: 매 프레임 작은 SubData 로 초기화하지만 컴퓨트가 원자 연산하고 간접 드로우가 읽으므로 VRAM 에 둔다.
            // (DynamicDraw 이면 AMD 드라이버가 시스템 메모리에 둘 수 있다 → 컬링 고정 비용 약 5ms 였음)
            Gl.BindBuffer(ssbo, _commandBuffer);
            GlBuffers.Data(ssbo, _commandTemplate, _commandTemplate.Length, BufferUsage.StaticDraw);

            Gl.BindBuffer(ssbo, _visibleBuffer);   // 이름이 같으므로 VAO 연결은 유지된다
            GlBuffers.Allocate(ssbo, (int)Math.Max(1u, visibleOffset) * sizeof(uint), BufferUsage.DynamicCopy);

            Gl.BindBuffer(ssbo, 0);

            VisibleCount = 0;
            Array.Clear(LodVisibleCounts, 0, LodVisibleCounts.Length);
            _frame = 0;
            _culledFrame = -1;
            LodCount = list[0].Lods.Length;

            // 전환 거리는 다음 SetViewport 에서 계산 (강제로 다시 계산하게 캐시 무효화)
            _species = species;
            _speciesFixedDistance = fixedDistance;
            _lastFocalLength = -1f;
            _lastViewportHeight = -1;
            UpdateSwitchDistanceReadout();
            ContentVersion++;
            _isReady = _instances.Length > 0;

            Console.WriteLine($"[TreeForest] 수종 {list.Count}  그룹 {_groupCount}  명령 {_commandTemplate.Length}  " +
                              $"나무 {_instances.Length}  visible {visibleOffset:N0}칸  간격 {Spacing:F1}m  그릇 높이 {BowlEdgeHeight:F1}m  " +
                              $"정점 {_atlas.TotalVertexCount:N0}  인덱스 {_atlas.TotalIndexCount:N0}  " +
                              $"임포스터 {(HasImpostor ? $"{_impostorArray.LayerCount}장 ({_impostorArray.Width}x{_impostorArray.Height})" : "없음")}");
        }

        // =================================================================
        //  스트리밍 모드 (변경: 타일 슬롯)
        // =================================================================

        /// <summary>
        /// 스트리밍 숲 준비: 인스턴스 버퍼를 slotCount × slotSize 칸으로 만들고 전부 비운다 (Scale 0 = 빈 칸).
        /// 수종·LOD·임포스터 테이블은 SetSpecies 와 동일하며, 그룹 용량은 전체 칸 수.
        /// 타일 데이터는 UploadSlot / ClearSlot 으로 올린다.
        /// </summary>
        public void SetSpeciesStreaming(IList<TreeSpeciesSource> list, int slotCount, int slotSize)
        {
            _isReady = false;
            LodCount = 0;
            _slotCount = 0;
            _slotSize = 0;
            _slotScratch = null;
            if (list == null || list.Count == 0) return;
            if (slotCount <= 0 || slotSize <= 0)
                throw new ArgumentOutOfRangeException(nameof(slotCount), "슬롯 수·크기는 1 이상이어야 합니다.");

            BuildAtlas(list);

            int total = slotCount * slotSize;
            _instances = new GpuInstance[total];   // 전부 0 → Scale 0 = 빈 칸 (컴퓨트가 건너뜀)
            Spacing = 0f;
            BowlEdgeHeight = 0f;

            var capacity = new int[list.Count];
            for (int s = 0; s < capacity.Length; s++) capacity[s] = total;
            SpeciesInstanceCounts = capacity;

            // 인스턴스 버퍼는 타일이 바뀔 때만 UploadSlot 으로 갱신하고, 컬링 컴퓨트는 매 프레임 전체를 읽는다
            // → StaticDraw 로 VRAM 에 둔다 (DynamicDraw 이면 시스템 메모리에 놓여 매 프레임 4.8MB 를 PCIe 로 읽었음)
            BuildCore(list, capacity, BufferUsage.StaticDraw);

            _slotScratch = new GpuInstance[slotSize];
            _slotCount = slotCount;
            _slotSize = slotSize;
        }

        /// <summary>슬롯 하나에 나무 count 그루를 올린다. 나머지 칸은 0 (빈 칸)으로 지운다.</summary>
        public void UploadSlot(int slot, GpuInstance[] data, int count)
        {
            if (_slotCount <= 0 || (uint)slot >= (uint)_slotCount)
                throw new ArgumentOutOfRangeException(nameof(slot));
            if (count < 0 || count > _slotSize)
                throw new ArgumentOutOfRangeException(nameof(count));
            if (count > 0 && (data == null || data.Length < count))
                throw new ArgumentOutOfRangeException(nameof(data));

            if (count > 0) Array.Copy(data, 0, _slotScratch, 0, count);
            Array.Clear(_slotScratch, count, _slotSize - count);

            int stride = Marshal.SizeOf(typeof(GpuInstance));
            BufferTarget ssbo = BufferTarget.ShaderStorageBuffer;
            Gl.BindBuffer(ssbo, _instanceBuffer);
            GlBuffers.SubData(ssbo, _slotScratch, _slotSize, slot * _slotSize * stride);
            Gl.BindBuffer(ssbo, 0);

            // CPU 사본도 같게 유지
            Array.Copy(_slotScratch, 0, _instances, slot * _slotSize, _slotSize);
            ContentVersion++;
        }

        /// <summary>슬롯을 비운다.</summary>
        public void ClearSlot(int slot) => UploadSlot(slot, null, 0);

        /// <summary>
        /// 수종들의 임포스터를 Texture2DArray 로 올린다. 반환값[s] = 레이어 (-1 = 없음).
        /// 셰이더가 없거나 설정이 서로 다르면 (배열 생성 실패) 모두 -1.
        /// </summary>
        private int[] BuildImpostorArray(IList<TreeSpeciesSource> list)
        {
            var layers = new int[list.Count];
            for (int s = 0; s < layers.Length; s++) layers[s] = -1;
            HasImpostor = false;

            if (_impostorShader == null) { _impostorArray.Build(null); return layers; }

            var items = new ImpostorData[list.Count];
            bool any = false;
            for (int s = 0; s < list.Count; s++)
            {
                items[s] = list[s].Impostor;
                any |= items[s] != null;
            }

            try
            {
                int[] built = _impostorArray.Build(any ? items : null);
                if (built.Length == layers.Length) layers = built;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[TreeForest] 임포스터 배열 생성 실패 (LOD3 사용 안 함): {ex.Message}");
                _impostorArray.Build(null);
                return layers;
            }

            foreach (int l in layers) HasImpostor |= l >= 0;
            return layers;
        }

        /// <summary>지터 격자 배치. 반환값[s] = 수종 s 의 그루 수.</summary>
        private int[] BuildLayout(int speciesCount, float spacing)
        {
            var rnd = new Random(FOREST_SEED);
            int side = GRID_SIDE;
            float half = (side - 1) * 0.5f * spacing;
            float jitter = spacing * JITTER_RATIO;
            int[] perSpecies = new int[speciesCount];

            _instances = new GpuInstance[side * side];
            for (int iy = 0, k = 0; iy < side; iy++)
            {
                for (int ix = 0; ix < side; ix++, k++)
                {
                    int sid = speciesCount == 1 ? 0 : rnd.Next(speciesCount);
                    perSpecies[sid]++;

                    // 난수 순서는 그대로 (x → y → 스케일 → …) — 같은 시드면 같은 배치
                    float x = ix * spacing - half + Signed(rnd) * jitter;
                    float y = iy * spacing - half + Signed(rnd) * jitter;

                    _instances[k] = new GpuInstance
                    {
                        X = x,
                        Y = y,
                        Z = BowlHeight(x, y, half),
                        Scale = SCALE_MIN + (float)rnd.NextDouble() * (SCALE_MAX - SCALE_MIN),
                        RotZ = (float)(rnd.NextDouble() * Math.PI * 2.0),
                        TimeOffset = (float)rnd.NextDouble() * 10f,
                        WindScale = 0.85f + (float)rnd.NextDouble() * 0.3f,
                        Species = sid,
                    };
                }
            }
            BowlEdgeHeight = BowlHeight(half, 0f, half);
            return perSpecies;
        }

        /// <summary>
        /// 그릇(U자) 모양 지면 높이: 가운데 0, 거리의 제곱에 비례해 올라간다.
        ///   z = BowlHeightRatio × r² ÷ half   → 변 가운데(r = half)에서 half × 비율, 모서리는 그 2배
        /// </summary>
        private float BowlHeight(float x, float y, float half)
            => half > 0f ? BowlHeightRatio * (x * x + y * y) / half : 0f;

        private static float Signed(Random rnd) => (float)(rnd.NextDouble() * 2.0 - 1.0);

        // =================================================================
        //  LOD 전환 거리 (화면 픽셀 기준)
        // =================================================================

        /// <summary>
        /// 카메라 투영이 바뀌었으면 수종별 LOD 전환 거리를 다시 계산해 GPU 수종 테이블에 올린다.
        /// 매 프레임 Render 전에 불러도 된다 (값이 같으면 아무것도 하지 않음).
        ///
        ///   화면 높이(px) = 나무높이 ÷ 거리 × focalLength × (viewportHeight ÷ 2)
        ///   ⇒ 전환 거리 = 나무높이 × focalLength × viewportHeight ÷ (2 × 기준 px)
        ///
        /// 인스턴스 스케일은 셰이더가 (거리 ÷ 스케일) 로 반영한다.
        /// </summary>
        /// <param name="focalLength">1 / tan(수직 FOV / 2)  (Camera.FocalLength)</param>
        /// <param name="viewportHeight">뷰포트 높이 px  (Camera.Height)</param>
        public void SetViewport(float focalLength, int viewportHeight)
        {
            if (!_isReady || viewportHeight <= 0 || focalLength <= 0f) return;

            bool pixelsChanged = false;
            for (int k = 0; k < _lastScreenPixels.Length; k++)
            {
                float px = k < LodScreenPixels.Length ? LodScreenPixels[k] : 0f;
                if (px != _lastScreenPixels[k]) { _lastScreenPixels[k] = px; pixelsChanged = true; }
            }
            if (!pixelsChanged && focalLength == _lastFocalLength && viewportHeight == _lastViewportHeight)
                return;

            _lastFocalLength = focalLength;
            _lastViewportHeight = viewportHeight;

            for (int s = 0; s < _species.Length; s++)
            {
                if (_speciesFixedDistance[s]) continue;

                float h = _species[s].TreeHeight;
                _species[s].Lod1 = SwitchDistance(h, focalLength, viewportHeight, _lastScreenPixels[0]);
                _species[s].Lod2 = SwitchDistance(h, focalLength, viewportHeight, _lastScreenPixels[1]);
                _species[s].Lod3 = SwitchDistance(h, focalLength, viewportHeight, _lastScreenPixels[2]);
            }

            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _speciesBuffer);
            GlBuffers.SubData(BufferTarget.ShaderStorageBuffer, _species, _species.Length);
            ContentVersion++;   // LOD 전환 거리가 바뀌었다
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);

            UpdateSwitchDistanceReadout();
            Console.WriteLine($"[TreeForest] LOD 전환 거리 (기준 {_lastScreenPixels[0]:F0}/{_lastScreenPixels[1]:F0}px, " +
                              $"화면 {viewportHeight}px): {FormatDistance(LodSwitchDistances[0])} / {FormatDistance(LodSwitchDistances[1])}");
        }

        private static float SwitchDistance(float treeHeight, float focalLength, int viewportHeight, float pixels)
            => pixels > 0f ? treeHeight * focalLength * viewportHeight / (2f * pixels) : NO_LOD;

        /// <summary>첫 수종의 전환 거리를 HUD 표시용 속성으로 복사 (NO_LOD → +∞).</summary>
        private void UpdateSwitchDistanceReadout()
        {
            bool has = _species.Length > 0;
            LodSwitchDistances[0] = has && _species[0].Lod1 < NO_LOD ? _species[0].Lod1 : float.PositiveInfinity;
            LodSwitchDistances[1] = has && _species[0].Lod2 < NO_LOD ? _species[0].Lod2 : float.PositiveInfinity;
            LodSwitchDistances[2] = has && _species[0].Lod3 < NO_LOD ? _species[0].Lod3 : float.PositiveInfinity;
        }

        private static string FormatDistance(float d) => float.IsInfinity(d) ? "∞" : $"{d:F1}m";

        // =================================================================
        //  렌더
        // =================================================================

        /// <summary>
        /// ① 명령·통계 초기화 + ② 컬링 컴퓨트.
        /// Render 가 알아서 부르지만, 그리기 전에 따로 불러도 된다 (같은 프레임이면 Render 에서 다시 하지 않는다).
        /// </summary>
        public void Cull(Matrix4x4f vp, Vertex3f camPos) => CullCore(vp, camPos, false);

        private void CullCore(Matrix4x4f vp, Vertex3f camPos, bool shadow,
            TreeShadowFilter filter = TreeShadowFilter.All, int groupCount = 1, int group = 0)
        {
            if (!_isReady) return;

            BufferTarget ssbo = BufferTarget.ShaderStorageBuffer;
            int slot = _frame % STATS_RING;

            // ── ① 명령 · 통계 초기화 ──────────────────────────────────
            Gl.BindBuffer(ssbo, _commandBuffer);
            GlBuffers.SubData(ssbo, _commandTemplate, _commandTemplate.Length);
            Gl.BindBuffer(ssbo, _statsBuffers[slot]);
            GlBuffers.SubData(ssbo, _statsZero, STATS_COUNT);
            Gl.BindBuffer(ssbo, 0);

            // ── ② 컬링 (컴퓨트 1회) ───────────────────────────────────
            BindAllSsbo(slot);

            _cullShader.Bind();
            _cullShader.UploadVP(vp);
            _cullShader.UploadCamPos(camPos);
            _cullShader.UploadInstanceCount(_instances.Length);
            _cullShader.UploadBoundScale(BOUND_SCALE);
            _cullShader.UploadForcedLod(ForcedLod);
            _cullShader.UploadShadowPass(shadow);
            _cullShader.UploadWindLodMask(WindLodMask);
            _cullShader.UploadShadowImpostor(ShadowImpostor);
            _cullShader.UploadShadowFilter(filter);
            _cullShader.UploadGroup(groupCount, group);
            Gl.DispatchCompute(TreeForestCullShader.GroupCount(_instances.Length), 1, 1);

            // 컴퓨트 결과 → 간접 명령 / 정점 속성 / 다음 프레임 BufferSubData·리드백
            Gl.MemoryBarrier(MemoryBarrierMask.CommandBarrierBit
                           | MemoryBarrierMask.VertexAttribArrayBarrierBit
                           | MemoryBarrierMask.ShaderStorageBarrierBit
                           | MemoryBarrierMask.BufferUpdateBarrierBit);

            _culledFrame = shadow ? -1 : _frame;   // 섀도 컬링 결과는 화면 패스가 쓰지 못하므로 Render 에서 다시 컬링하게 한다
        }

        private void BindAllSsbo(int slot)
        {
            BufferTarget ssbo = BufferTarget.ShaderStorageBuffer;
            Gl.BindBufferBase(ssbo, TreeForestCullShader.BINDING_INSTANCES, _instanceBuffer);
            Gl.BindBufferBase(ssbo, TreeForestCullShader.BINDING_VISIBLE, _visibleBuffer);
            Gl.BindBufferBase(ssbo, TreeForestCullShader.BINDING_SPECIES, _speciesBuffer);
            Gl.BindBufferBase(ssbo, TreeForestCullShader.BINDING_GROUPS, _groupBuffer);
            Gl.BindBufferBase(ssbo, TreeForestCullShader.BINDING_COMMANDS, _commandBuffer);
            Gl.BindBufferBase(ssbo, TreeForestCullShader.BINDING_STATS, _statsBuffers[slot]);
        }

        /// <summary>
        /// 섀도맵 캐스케이드 한 장에 나무 깊이를 그린다 (줄기 + 잎 알파 테스트, 임포스터 없음).
        /// 컬링은 광원 VP 로 하고 LOD 는 실제 카메라 거리로 고른다 (화면과 같은 LOD).
        /// 컬링 결과가 화면 패스와 같은 버퍼를 쓰므로 끝에서 _culledFrame 을 무효화해
        /// 이어지는 Render() 가 카메라 기준으로 다시 컬링하게 한다.
        /// 호출 전에 대상 FBO·뷰포트·깊이 클리어, 깊이 테스트 켬, 블렌드·컬링 끔이 되어 있어야 한다.
        /// </summary>
        /// <param name="filter">All = 전부, StaticOnly = 바람 안 받는 LOD 만, DynamicOnly = 바람 받는 LOD 만 (WindLodMask 기준)</param>
        /// <param name="groupCount">DynamicOnly 에서 인스턴스를 나눌 묶음 수 (1 = 나누지 않음)</param>
        /// <param name="group">이번에 그릴 묶음 번호 (인스턴스 번호 % groupCount)</param>
        public void RenderShadow(Matrix4x4f lightVP, Vertex3f camPos, float time,
            float windX, float windY, float windStrength,
            TreeShadowFilter filter = TreeShadowFilter.All, int groupCount = 1, int group = 0)
        {
            if (!_isReady) return;

            CullCore(lightVP, camPos, shadow: true, filter: filter, groupCount: groupCount, group: group);
            BindAllSsbo(_frame % STATS_RING);

            Gl.BindVertexArray(_atlas.VAO);
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, _commandBuffer);

            Gl.ActiveTexture(TextureUnit.Texture0 + TreeWindInstancedShader.LEAF_TEXTURE_UNIT);
            Gl.BindTexture(TextureTarget.Texture2dArray, _leafArray.TextureId);

            int cmdSize = Marshal.SizeOf(typeof(DrawElementsIndirectCommand));

            // 줄기: [0, G)
            _barkShadowShader.Bind();
            _barkShadowShader.UploadPass();
            _barkShadowShader.UploadVP(lightVP);
            _barkShadowShader.UploadTime(time);
            _barkShadowShader.UploadWind(windX, windY, windStrength);
            _barkShadowShader.UploadWindLodMask(WindLodMask);
            Gl.MultiDrawElementsIndirect(PrimitiveType.Triangles, DrawElementsType.UnsignedInt,
                IntPtr.Zero, _groupCount, cmdSize);

            // 잎: [G, 2G) — 알파 테스트
            _leafShadowShader.Bind();
            _leafShadowShader.UploadPass();
            _leafShadowShader.UploadVP(lightVP);
            _leafShadowShader.UploadTime(time);
            _leafShadowShader.UploadWind(windX, windY, windStrength);
            _leafShadowShader.UploadWindLodMask(WindLodMask);
            _leafShadowShader.UploadMipAlphaScale(MIP_ALPHA_SCALE);
            Gl.MultiDrawElementsIndirect(PrimitiveType.Triangles, DrawElementsType.UnsignedInt,
                new IntPtr(_groupCount * cmdSize), _groupCount, cmdSize);
            _leafShadowShader.Unbind();

            Gl.BindVertexArray(0);
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, 0);
            Gl.BindTexture(TextureTarget.Texture2dArray, 0);
            Gl.ActiveTexture(TextureUnit.Texture0);
        }

        /// <summary>
        /// 숲을 그린다. 상태: DepthTest 켬, Blend 끔, CullFace 끔 (호출 측에서 복구).
        /// </summary>
        public void Render(Matrix4x4f vp, Matrix4x4f view, Vertex3f camPos, float time,
            float windX, float windY, float windStrength, Vertex3f sunDir)
        {
            if (!_isReady) return;

            if (!_msaaChecked)
            {
                // G버퍼 출력: A2C 사용 안 함.
                //   MRT 에서 A2C 는 location 0 (albedo) 의 알파를 덮임으로 쓰는데, 그 자리는 금속도(0)라
                //   켜면 잎이 전부 사라진다. 셰이더에서도 A2C 분기를 뺐다 (알파 테스트만).
                Gl.Get(GetPName.Samples, out int samples);
                AlphaToCoverage = false;
                _msaaChecked = true;
                Console.WriteLine($"[TreeForest] MSAA samples = {samples} → G버퍼 출력이라 Alpha-to-Coverage 미사용");
            }

            BufferTarget ssbo = BufferTarget.ShaderStorageBuffer;

            // ── ①② 초기화 + 컬링 (이번 프레임에 Cull() 을 이미 불렀으면 건너뜀) ──
            if (_culledFrame != _frame) Cull(vp, camPos);

            // 드로우도 SSBO(0 인스턴스, 2 수종 …)를 쓴다. Cull 과 Render 사이에 다른 패스(지형 등)가
            // 바인딩을 바꿨을 수 있으므로 다시 묶는다.
            BindAllSsbo(_frame % STATS_RING);

            // ── ③ 드로우 (MDI 2회) ────────────────────────────────────
            Gl.Enable(EnableCap.DepthTest);
            Gl.Disable(EnableCap.Blend);
            Gl.Disable(EnableCap.CullFace);     // 잎 양면 · 기존 한 그루 모드와 동일

            Gl.BindVertexArray(_atlas.VAO);
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, _commandBuffer);

            Gl.ActiveTexture(TextureUnit.Texture0 + TreeWindInstancedShader.BARK_TEXTURE_UNIT);
            Gl.BindTexture(TextureTarget.Texture2dArray, _barkArray.TextureId);
            Gl.ActiveTexture(TextureUnit.Texture0 + TreeWindInstancedShader.LEAF_TEXTURE_UNIT);
            Gl.BindTexture(TextureTarget.Texture2dArray, _leafArray.TextureId);

            int cmdSize = Marshal.SizeOf(typeof(DrawElementsIndirectCommand));   // 20

            // 줄기 버킷: [0, G)
            _barkShader.Bind();
            UploadCommon(_barkShader, vp, view, camPos, time, windX, windY, windStrength, sunDir, DebugLodColor);
            Gl.MultiDrawElementsIndirect(PrimitiveType.Triangles, DrawElementsType.UnsignedInt,
                IntPtr.Zero, _groupCount, cmdSize);

            // 잎 버킷: [G, 2G)
            if (AlphaToCoverage) Gl.Enable(SAMPLE_ALPHA_TO_COVERAGE);
            _leafShader.Bind();
            UploadCommon(_leafShader, vp, view, camPos, time, windX, windY, windStrength, sunDir, DebugLodColor);
            _leafShader.UploadAlphaToCoverage(AlphaToCoverage);
            _leafShader.UploadMipAlphaScale(MIP_ALPHA_SCALE);
            Gl.MultiDrawElementsIndirect(PrimitiveType.Triangles, DrawElementsType.UnsignedInt,
                new IntPtr(_groupCount * cmdSize), _groupCount, cmdSize);
            _leafShader.Unbind();

            // 임포스터 버킷: [2G, 2G + S) — 사각형 VAO, 잎과 같은 알파 처리
            if (HasImpostor)
                DrawImpostors(vp, view, camPos, sunDir, cmdSize);

            if (AlphaToCoverage) Gl.Disable(SAMPLE_ALPHA_TO_COVERAGE);

            // ── 정리 ─────────────────────────────────────────────────
            Gl.BindVertexArray(0);
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, 0);
            Gl.ActiveTexture(TextureUnit.Texture0 + TreeWindInstancedShader.LEAF_TEXTURE_UNIT);
            Gl.BindTexture(TextureTarget.Texture2dArray, 0);
            Gl.ActiveTexture(TextureUnit.Texture0 + TreeWindInstancedShader.BARK_TEXTURE_UNIT);
            Gl.BindTexture(TextureTarget.Texture2dArray, 0);
            Gl.ActiveTexture(TextureUnit.Texture0);

            // ── ④ 통계: STATS_RING-1 프레임 전에 쓴 버퍼 읽기 ──────────
            if (_frame >= STATS_RING - 1)
            {
                int readSlot = (_frame + 1) % STATS_RING;
                Gl.BindBuffer(ssbo, _statsBuffers[readSlot]);
                GlBuffers.Read(ssbo, _statsRead, STATS_COUNT);
                Gl.BindBuffer(ssbo, 0);
                VisibleCount = (int)_statsRead[0];
                for (int l = 0; l < MAX_LODS; l++) LodVisibleCounts[l] = (int)_statsRead[1 + l];
            }
            _frame++;
        }

        /// <summary>LOD3 임포스터 그리기. DrawIndirectBuffer · SSBO(0, 2) 는 이미 바인딩된 상태.</summary>
        private void DrawImpostors(Matrix4x4f vp, Matrix4x4f view, Vertex3f camPos, Vertex3f sunDir, int cmdSize)
        {
            ImpostorSettings layout = _impostorArray.Settings;

            Gl.BindVertexArray(_quadVao);
            Gl.ActiveTexture(TextureUnit.Texture0 + TreeImpostorShader.ALBEDO_TEXTURE_UNIT);
            Gl.BindTexture(TextureTarget.Texture2dArray, _impostorArray.AlbedoTexture);
            Gl.ActiveTexture(TextureUnit.Texture0 + TreeImpostorShader.NORMAL_TEXTURE_UNIT);
            Gl.BindTexture(TextureTarget.Texture2dArray, _impostorArray.NormalDepthTexture);

            _impostorShader.Bind();
            _impostorShader.UploadVP(vp);
            _impostorShader.UploadCamPos(camPos);
            _impostorShader.UploadView(view);
            _impostorShader.UploadSunDir(sunDir);
            _impostorShader.UploadDebugLodColor(DebugLodColor);
            _impostorShader.UploadAlphaToCoverage(AlphaToCoverage);
            _impostorShader.UploadMipAlphaScale(MIP_ALPHA_SCALE);
            _impostorShader.UploadLayout(layout.YawCount, layout.PitchCount, layout.PitchMinDeg, layout.PitchMaxDeg);

            Gl.MultiDrawElementsIndirect(PrimitiveType.Triangles, DrawElementsType.UnsignedInt,
                new IntPtr(_groupCount * 2 * cmdSize), _speciesCount, cmdSize);

            _impostorShader.Unbind();
            Gl.ActiveTexture(TextureUnit.Texture0 + TreeImpostorShader.NORMAL_TEXTURE_UNIT);
            Gl.BindTexture(TextureTarget.Texture2dArray, 0);
            Gl.ActiveTexture(TextureUnit.Texture0 + TreeImpostorShader.ALBEDO_TEXTURE_UNIT);
            Gl.BindTexture(TextureTarget.Texture2dArray, 0);
        }

        private void UploadCommon(TreeWindInstancedShader shader, Matrix4x4f vp, Matrix4x4f view, Vertex3f camPos, float time,
            float windX, float windY, float windStrength, Vertex3f sunDir, bool debugLodColor)
        {
            shader.UploadPass();
            shader.UploadVP(vp);
            shader.UploadCamPos(camPos);
            shader.UploadView(view);
            shader.UploadTime(time);
            shader.UploadWind(windX, windY, windStrength);
            shader.UploadSunDir(sunDir);
            shader.UploadDebugLodColor(debugLodColor);
            shader.UploadWindLodMask(WindLodMask);
        }

        // =================================================================
        //  정리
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

    /// <summary>32 B — TreeDrawGroup</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    internal struct GpuGroup
    {
        public float Cx, Cy, Cz, Radius;                              // sphere
        public uint BarkCmd, LeafCmd, VisibleOffset, Capacity;        // info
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