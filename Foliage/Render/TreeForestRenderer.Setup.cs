using Common;
using BillBoard;
using Foliage.LSystem;
using OpenGL;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Foliage
{
    /// <summary>
    /// TreeForestRenderer 의 설정 쪽: 수종 · 메시 아틀라스 · 텍스처 · 테이블 만들기,
    /// 스트리밍 슬롯 올리기·비우기, 데모 배치.
    /// 상수·멤버변수·속성은 TreeForestRenderer.cs 에 있다.
    /// </summary>
    public sealed partial class TreeForestRenderer
    {
        // =================================================================
        //  공개함수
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

        // =================================================================
        //  비공개함수
        // =================================================================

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
            var groupLod = new List<int>();             // 그룹의 LOD 번호 (명령 순서 정렬용)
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
                    groupLod.Add(lod);
                    groups.Add(new GpuGroup
                    {
                        Cx = e.BoundSphere.x,
                        Cy = e.BoundSphere.y,
                        Cz = e.BoundSphere.z,
                        Radius = e.BoundSphere.w,
                        ColumnRadius = e.XYRadius,
                        ColumnMinZ = e.MinZ,
                        ColumnMaxZ = e.MaxZ,
                    });
                }
            }

            _groupCount = groups.Count;
            _speciesCount = list.Count;
            _commandTemplate = new DrawElementsIndirectCommand[_groupCount * 2 + _speciesCount];
            var groupArray = groups.ToArray();
            uint visibleOffset = 0;

            // 명령 순서 = LOD → 수종 (가까운 LOD 부터).
            //   MDI 는 명령 배열 순서대로 그리므로, 앞쪽(낮은 LOD) 나무가 먼저 깊이를 채우고
            //   뒤쪽 나무의 겹친 픽셀은 셰이딩 전에 계층형 Z 에서 버려진다 (잎이 discard 를 써도 타일 단위로 걸러짐).
            //   그룹 번호(수종 × LOD, 셰이더의 FirstGroup + lod)는 그대로 두고 명령 칸만 재배치한다.
            //   컬링 셰이더는 그룹의 BarkCmd/LeafCmd 로 명령을 찾으므로 셰이더 수정은 필요 없다.
            int[] drawOrder = new int[_groupCount];
            for (int g = 0; g < _groupCount; g++) drawOrder[g] = g;
            Array.Sort(drawOrder, (a, b) => groupLod[a] != groupLod[b]
                ? groupLod[a].CompareTo(groupLod[b])
                : a.CompareTo(b));

            for (int c = 0; c < _groupCount; c++)
            {
                int g = drawOrder[c];
                TreeMeshEntry e = groupEntries[g];
                uint capacity = (uint)groupCapacity[g];

                // [0, G) = 줄기 명령, [G, 2G) = 잎 명령 (둘 다 LOD → 수종 순)
                _commandTemplate[c] = new DrawElementsIndirectCommand
                {
                    Count = (uint)e.StemIndexCount,
                    InstanceCount = 0,
                    FirstIndex = (uint)e.FirstIndexStem,
                    BaseVertex = e.BaseVertex,
                    BaseInstance = visibleOffset,
                };
                _commandTemplate[_groupCount + c] = new DrawElementsIndirectCommand
                {
                    Count = (uint)e.LeafIndexCount,
                    InstanceCount = 0,
                    FirstIndex = (uint)e.FirstIndexLeaf,
                    BaseVertex = e.BaseVertex,
                    BaseInstance = visibleOffset,
                };

                groupArray[g].BarkCmd = (uint)c;
                groupArray[g].LeafCmd = (uint)(_groupCount + c);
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

            GlErrorLog.Check($"나무 인스턴스 버퍼 (visible {visibleOffset * sizeof(uint) / 1048576} MB)");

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

        // ── 데모 배치 (SetSpecies 경로) ──────────────────────────────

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

        // =================================================================
        //  정적함수
        // =================================================================

        private static float Signed(Random rnd) => (float)(rnd.NextDouble() * 2.0 - 1.0);
    }
}