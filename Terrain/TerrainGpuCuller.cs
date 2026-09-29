using Common;
using Common.Abstractions;
using Occlusion;
using OpenGL;
using System;
using System.Runtime.InteropServices;

namespace Terrain
{
    public partial class TerrainGPUCuller :
        GPUDrivenRendererBase<TerrainGPUCuller.AABB, TerrainCullComputeShader, TerrainRenderShader>
    {
        private int _allocatedCapacity = 64; // 초기 버퍼 용량
        private const int HIZ_TEX_UNIT_BASE = 16;

        /// <summary>AABB 구조체 — GLSL std430 레이아웃과 일치 (48 bytes)</summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct AABB
        {
            public Vertex4f Min;       // xyz = 최솟값, w = padding
            public Vertex4f Max;       // xyz = 최댓값, w = padding
            public int HeightMapIndex; // 하이트맵 텍스처 ID
            public int TileX;          // 타일 좌표 X
            public int TileY;          // 타일 좌표 Y
            public int Padding;        // std430 16byte 정렬 맞춤

            public AABB(Vertex3f min, Vertex3f max, int heightMapIndex = 0, int tileX = 0, int tileY = 0)
            {
                Min = new Vertex4f(min.x, min.y, min.z, 0f);
                Max = new Vertex4f(max.x, max.y, max.z, 0f);
                HeightMapIndex = heightMapIndex;
                TileX = tileX;
                TileY = tileY;
                Padding = 0;
            }
        }

        /// <summary>
        /// <c>glDrawElementsIndirect</c>에 전달되는 간접 드로우 커맨드 구조체.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct DrawElementsIndirectCommand
        {
            public uint Count;          // 렌더링할 인덱스(Index)의 총 개수
            public uint InstanceCount;  // 그려질 인스턴스 개수 (Compute Shader에서 가시성 검사 후 개수 채움)
            public uint FirstIndex;     // 인덱스 버퍼(IBO)에서 읽기 시작할 첫 번째 인덱스 오프셋
            public int BaseVertex;      // 정점 버퍼(VBO)에서 인덱스 값을 참조할 때 더해줄 기본 정점 오프셋
            public uint BaseInstance;   // 인스턴스 버퍼 접근 시 적용할 기본 인스턴스 ID 오프셋 (gl_BaseInstance)
        }

        // Quad Patch VAO/VBO/EBO
        private uint _quadVao, _quadVbo, _quadEbo;

        // SSBO 핸들
        private uint _aabbSsbo;             // binding=0 : AABB 입력
        private uint _visibleIndexSsbo;     // binding=1 : 컬링 통과 인덱스
        private uint _drawCmdBuffer;        // binding=2 : DrawElementsIndirectCommand
        private uint _counterSsbo;          // binding=3 : 가시 카운터
        private uint _heightMapHandleSsbo;  // binding=4 : 타일 높이맵 핸들 (TES)
        private uint _normalMapHandleSsbo;  // binding=5 : 타일 법선맵 핸들 (FS)
        private uint _featureMapHandleSsbo; // binding=6 : 타일 피처맵 핸들 (FS)
        private uint _pyramidSsboId;        // binding=7 : 피라미드 LOD 정보 (FS)
        private uint _curvatureSsboId;      // binding=8 : 곡률 분류 16×16
        private uint _debugSsbo;            // binding=9 : 디버그 출력
        private uint _tileStateSsbo;        // binding=10 : 타일 상태 (0=기존, 1=새 타일)

        // Dispatch/Draw 파라미터
        private Plane[] _frustumPlanes;
        private Matrix4x4f _viewProj;
        private Matrix4x4f _view;

        private int _minTileX, _minTileY;
        private bool _useCellCulling = false;
        private bool _useCellHiZCulling = true;

        // 저해상도 높이맵과 원거리맵의 페이드 인-아웃
        private float _currentTime;
        private float _fadeStartTime;
        private float _fadeDuration = 0.3f;
        private ulong _farHeightHandle;

        // 원거리 지형 텍스처가 덮는 월드 범위 (9×9 리전, 리전 4가 월드 원점)
        private const float FAR_REGION_SIZE = 9216f;
        private const int FAR_REGION_COUNT = 9;
        private const float FAR_WORLD_ORIGIN = -(FAR_REGION_COUNT / 2) * FAR_REGION_SIZE;  // -36864
        private const float FAR_WORLD_SIZE = FAR_REGION_COUNT * FAR_REGION_SIZE;         //  82944
        private ulong _farNormalHandle;

        // Tess 엣지 Level 공유
        private const int VERTEX_LOD_BINDING = 11;
        private const int GRID = 7 * 16 + 1;          // 113
        private const float TESS_MIN = 1f, TESS_MAX = 16f, DIST_MIN = 20f, DIST_MAX = 1500f;
        private uint _vertexLodSsbo;                   // binding=11 : 전역 정점 LOD 113×113
        private TerrainSharedEdgeTessCompute _vertexLodShader;
        private bool _hasGridOrigin;
        private float _gridOriginX, _gridOriginY, _cellSize;

        private int _indexCount;

        public uint AabbSsbo => _aabbSsbo;
        public uint VisibleIndexSsbo => _visibleIndexSsbo;
        public uint HeightMapHandleSsbo => _heightMapHandleSsbo;
        public uint NormalMapHandleSsbo => _normalMapHandleSsbo;
        public uint FeatureMapHandleSsbo => _featureMapHandleSsbo;
        public uint PyramidSsboId => _pyramidSsboId;
        public uint DrawCmdBuffer => _drawCmdBuffer;
        public bool EnableHiZCulling { get; set; } = false;

        private HierarchyZBuffer _hiZBuffer;
        private Camera _camera;

        private TerrainCellShader _terrainCellShader;

        public void SetCurvatureSsboId(uint id) => _curvatureSsboId = id;

        public TerrainRenderShader.DebugMode DebugMode { get; set; }
            = TerrainRenderShader.DebugMode.Normal;

        public TerrainGPUCuller(TerrainCullComputeShader cs, TerrainRenderShader rs, HierarchyZBuffer hiZBuffer)
            : base(cs, rs)
        {
            _hiZBuffer = hiZBuffer;
            InitBuffers();

            _terrainCellShader = new TerrainCellShader(StrRes.PROJECT_PATH);
        }

        public void SetMinTile(int minTileX, int minTileY)
        {
            _minTileX = minTileX;
            _minTileY = minTileY;
        }

        public void SetCamera(Camera camera)
        {
            _camera = camera;
        }

        public void SetFadeParams(float currentTime, float fadeStartTime, float fadeDuration,
                          ulong farHeightHandle, ulong farNormalHandle)
        {
            _currentTime = currentTime;
            _fadeStartTime = fadeStartTime;
            _fadeDuration = fadeDuration;
            _farHeightHandle = farHeightHandle;
            _farNormalHandle = farNormalHandle;
        }

        private void CreateQuadPatchVAO(int divisions = 16)
        {
            if (_quadVao != 0) return;

            int vertCount = divisions + 1;   // divisions=16 → 17×17 = 289 정점

            // ── 정점 생성 (UV 좌표, 타일 [0,1] 정규화) ─────────────────────
            float[] verts = new float[vertCount * vertCount * 3];
            int vi = 0;
            for (int row = 0; row < vertCount; row++)
            {
                for (int col = 0; col < vertCount; col++)
                {
                    verts[vi++] = col / (float)divisions;   // x  [0,1]
                    verts[vi++] = row / (float)divisions;   // y  [0,1]
                    verts[vi++] = 0f;                        // z
                }
            }

            // ── 인덱스 생성 (패치당 4정점, 반시계 방향) ─────────────────────
            // divisions=16  →  16×16 = 256 패치,  256×4 = 1024 인덱스
            uint[] indices = new uint[divisions * divisions * 4];
            int ii = 0;
            for (int row = 0; row < divisions; row++)
            {
                for (int col = 0; col < divisions; col++)
                {
                    uint lb = (uint)(row * vertCount + col);             // left-bottom
                    uint rb = (uint)(row * vertCount + col + 1);         // right-bottom
                    uint rt = (uint)((row + 1) * vertCount + col + 1);  // right-top
                    uint lt = (uint)((row + 1) * vertCount + col);      // left-top

                    indices[ii++] = lb;
                    indices[ii++] = rb;
                    indices[ii++] = rt;
                    indices[ii++] = lt;
                }
            }

            // ── VAO / VBO / EBO 생성 ────────────────────────────────────────
            _quadVao = Gl.GenVertexArray();
            _quadVbo = Gl.GenBuffer();
            _quadEbo = Gl.GenBuffer();

            Gl.BindVertexArray(_quadVao);

            Gl.BindBuffer(BufferTarget.ArrayBuffer, _quadVbo);
            Gl.BufferData(BufferTarget.ArrayBuffer,
                (uint)(verts.Length * sizeof(float)), verts, BufferUsage.StaticDraw);

            Gl.BindBuffer(BufferTarget.ElementArrayBuffer, _quadEbo);
            Gl.BufferData(BufferTarget.ElementArrayBuffer,
                (uint)(indices.Length * sizeof(uint)), indices, BufferUsage.StaticDraw);

            Gl.EnableVertexAttribArray(0);
            Gl.VertexAttribPointer(0, 3, VertexAttribType.Float, false, 3 * sizeof(float), IntPtr.Zero);

            Gl.BindVertexArray(0);

            _indexCount = indices.Length;   // 1024
        }

        public void SetDispatchPlanes(Plane[] frustumPlanes) => _frustumPlanes = frustumPlanes;
        public void SetViewProjMatrix(Matrix4x4f viewProj) => _viewProj = viewProj;
        public void SetViewMatrix(Matrix4x4f view) => _view = view;
        public void SetPyramidSsboId(uint pyramidSsboId) => _pyramidSsboId = pyramidSsboId;
        public void SetUseCellCulling(bool useCellCulling) => _useCellCulling = useCellCulling;
        public void SetUseCellHiZCulling(bool useCellHiZCulling) => _useCellHiZCulling = useCellHiZCulling;

        public override void Upload()
        {
            if (_data == null || _activeCount == 0) return;

            // 용량 초과 시 SSBO 동적 확장
            if (_activeCount > _allocatedCapacity)
            {
                ReallocateCapacity(_activeCount);
            }

            UploadToSSBO(_aabbSsbo, _data, _activeCount);
            UpdateGridOrigin();
        }

        /// <summary>
        /// 윈도우 최소 타일의 AABB에서 그리드 원점과 셀 크기를 얻는다.
        /// VS가 TCS에 넘기는 wMin과 같은 값이므로 좌표가 비트 단위로 일치한다.
        /// </summary>
        private void UpdateGridOrigin()
        {
            _hasGridOrigin = false;
            for (int i = 0; i < _activeCount; i++)
            {
                ref AABB a = ref _data[i];
                if (a.TileX != _minTileX || a.TileY != _minTileY) continue;

                _gridOriginX = a.Min.x;
                _gridOriginY = a.Min.y;
                _cellSize = (a.Max.x - a.Min.x) / 16f;
                _hasGridOrigin = true;
                return;
            }
        }

        private void ReallocateCapacity(int newCapacity)
        {
            _allocatedCapacity = Math.Max(newCapacity, _allocatedCapacity * 2);

            CreateSSBOBuffer(ref _aabbSsbo, 0, (uint)(_allocatedCapacity * Marshal.SizeOf<AABB>()), BufferUsage.DynamicDraw);
            CreateSSBOBuffer(ref _visibleIndexSsbo, 1, (uint)(_allocatedCapacity * sizeof(uint)), BufferUsage.DynamicCopy);
            CreateSSBOBuffer(ref _heightMapHandleSsbo, 4, (uint)(_allocatedCapacity * sizeof(ulong)), BufferUsage.DynamicDraw);
            CreateSSBOBuffer(ref _normalMapHandleSsbo, 5, (uint)(_allocatedCapacity * sizeof(ulong)), BufferUsage.DynamicDraw);
            CreateSSBOBuffer(ref _featureMapHandleSsbo, 6, (uint)(_allocatedCapacity * sizeof(ulong)), BufferUsage.DynamicDraw);
            //CreateSSBOBuffer(ref _debugSsbo, 9, (uint)(_allocatedCapacity * 4 * sizeof(float)), BufferUsage.DynamicCopy);
            CreateSSBOBuffer(ref _tileStateSsbo, 10, (uint)(_allocatedCapacity * sizeof(int)), BufferUsage.DynamicDraw);
        }

        public void UploadTileStates(int[] states, int count)
        {
            if (_tileStateSsbo == 0 || states == null || count <= 0) return;
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _tileStateSsbo);
            unsafe
            {
                fixed (int* ptr = states)
                {
                    Gl.BufferSubData(BufferTarget.ShaderStorageBuffer,
                        IntPtr.Zero,
                        (uint)(count * sizeof(int)),
                        new IntPtr(ptr));
                }
            }
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
        }

        private static void UploadHandleBuffer(uint ssbo, ulong[] handles, int count)
        {
            if (ssbo == 0 || handles == null || count <= 0) return;

            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, ssbo);
            unsafe
            {
                fixed (ulong* ptr = handles)
                {
                    Gl.BufferSubData(BufferTarget.ShaderStorageBuffer,
                        IntPtr.Zero,
                        (uint)(count * sizeof(ulong)),
                        new IntPtr(ptr));
                }
            }
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
        }

        public void UploadHeightMapHandles(ulong[] handles, int count)
            => UploadHandleBuffer(_heightMapHandleSsbo, handles, count);

        public void UploadNormalMapHandles(ulong[] handles, int count)
            => UploadHandleBuffer(_normalMapHandleSsbo, handles, count);

        public void UploadFeatureMapHandles(ulong[] handles, int count)
            => UploadHandleBuffer(_featureMapHandleSsbo, handles, count);

        public override void Dispatch()
        {
            if (_activeCount == 0) return;

            ResetPerFrameBuffers();

            // ── 1. SSBO 바인딩 ──────────────────────────────────────────────
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 0, _aabbSsbo);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 1, _visibleIndexSsbo);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 2, _drawCmdBuffer);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 3, _counterSsbo);

            //bool useHiZ = _hiZBuffer != null;

            // ── 2. Compute Shader 바인딩 및 유니폼 설정 ───────────────────────
            ComputeShader.Bind();
            ComputeShader.LoadActiveCount(_activeCount);
            ComputeShader.LoadFrustumPlanes(_frustumPlanes);
            ComputeShader.LoadUseHiZ(EnableHiZCulling);

            int activeMipCount = 0;
            if (EnableHiZCulling)
            {
                activeMipCount = Math.Min(_hiZBuffer.Levels, 16);

                // HiZ 밉맵 텍스처들을 Texture0 ~ TextureN 슬롯에 연속 바인딩
                for (int mip = 0; mip < activeMipCount; mip++)
                {
                    Gl.ActiveTexture(TextureUnit.Texture0 + mip);
                    Gl.BindTexture(TextureTarget.Texture2d, _hiZBuffer.GetTexture(mip));
                }
                ComputeShader.LoadViewProj(_viewProj);
                ComputeShader.LoadView(_view);
                ComputeShader.LoadHiZMipCount(activeMipCount);
                ComputeShader.LoadDepthRange(100_000f);                              // 깊이 패스와 동일한 값
                ComputeShader.LoadHiZScreenSize(_hiZBuffer.Width, _hiZBuffer.Height);

                // 샘플러 배열 uHiZMaps[16] 유니폼 설정
                ComputeShader.LoadHiZMaps(TextureUnit.Texture0, activeMipCount);
            }

            // ── 3. Dispatch 실행 ───────────────────────────────────────────
            Gl.DispatchCompute((uint)((_activeCount + 63) / 64), 1u, 1u);
            ComputeShader.Unbind();

            // ── 4. 동기화 메모리 배리어 ─────────────────────────────────────
            Gl.MemoryBarrier(
                MemoryBarrierMask.CommandBarrierBit |
                MemoryBarrierMask.ShaderStorageBarrierBit);

            // ── 5. 리소스 언바인드 및 상태 복원 ─────────────────────────────
            if (EnableHiZCulling)
            {
                // 바인딩했던 모든 ActiveTexture 슬롯에 대해 텍스처 해제
                for (int mip = 0; mip < activeMipCount; mip++)
                {
                    Gl.ActiveTexture(TextureUnit.Texture0 + mip);
                    Gl.BindTexture(TextureTarget.Texture2d, 0);
                }
                // 기본 활성 텍스처 단위를 Texture0으로 복원
                Gl.ActiveTexture(TextureUnit.Texture0);
            }

            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 0, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 1, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 2, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 3, 0);

            /*
            //ReadbackDebug(_activeCount);
            // DrawIndirectBuffer에 기록된 인스턴스 개수 확인 (디버그용)
            Gl.MemoryBarrier(MemoryBarrierMask.CommandBarrierBit | MemoryBarrierMask.BufferUpdateBarrierBit);
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, _drawCmdBuffer);
            uint[] cmd = new uint[5];
            unsafe
            {
                fixed (uint* p = cmd)
                    Gl.GetBufferSubData(BufferTarget.DrawIndirectBuffer, IntPtr.Zero, 5 * sizeof(uint), new IntPtr(p));
            }
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, 0);
            Console.WriteLine($"visible = {cmd[1]} / {_activeCount}");
            */
        }

        public void ReadbackDebug(int count)
        {
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _debugSsbo);
            float[] data = new float[count * 4];
            unsafe
            {
                fixed (float* ptr = data)
                {
                    Gl.GetBufferSubData(BufferTarget.ShaderStorageBuffer,
                        IntPtr.Zero, (uint)(count * 4 * sizeof(float)), new IntPtr(ptr));
                }
            }
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);

            for (int i = 0; i < count; i++)
            {
                float minZ = data[i * 4 + 0];
                float hizMax = data[i * 4 + 1];
                float lod = data[i * 4 + 2];
                float visible = data[i * 4 + 3];

                Console.WriteLine(
                    $"[HiZ {i:D2}] minZ={minZ:F4}  hizMax={hizMax:F4}  lod={lod:F0}  visible={visible:F0}");
            }
        }

        private void PrecomputeSharedEdgeTess(uint cameraUbo)
        {
            _vertexLodShader.Bind();
            _vertexLodShader.LoadGrid(_gridOriginX, _gridOriginY, _cellSize);
            _vertexLodShader.LoadTessParams(TESS_MIN, TESS_MAX, DIST_MIN, DIST_MAX);

            Gl.BindBufferBase(BufferTarget.UniformBuffer, 0, cameraUbo);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 7, _pyramidSsboId);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, VERTEX_LOD_BINDING, _vertexLodSsbo);

            uint groups = (uint)((GRID + 7) / 8);   // 15
            Gl.DispatchCompute(groups, groups, 1u);

            // TCS가 SSBO를 읽기 전에 쓰기 완료 보장
            Gl.MemoryBarrier(MemoryBarrierMask.ShaderStorageBarrierBit);

            _vertexLodShader.Unbind();
        }

        public override void Draw(uint cameraUbo)
        {
            if (_activeCount == 0) return;

            // ── 0. 전역 정점 LOD 계산 (RenderShader 바인딩 전에 실행) ──────────
            PrecomputeSharedEdgeTess(cameraUbo);

            bool useHiZ = _hiZBuffer != null && _hiZBuffer.MipChain != 0;

            RenderShader.Bind();

            // ── 페이드 유니폼 (Bind 이후에만 유효) ──────────────────────────────
            RenderShader.LoadCurrentTime(_currentTime);
            RenderShader.LoadFadeStartTime(_fadeStartTime);
            RenderShader.LoadFadeDuration(_fadeDuration);
            RenderShader.LoadFarWorldParam(FAR_WORLD_ORIGIN, FAR_WORLD_ORIGIN, FAR_WORLD_SIZE, FAR_WORLD_SIZE);
            RenderShader.LoadFarHeightHandle(_farHeightHandle);
            RenderShader.LoadFarNormalHandle(_farNormalHandle);

            // ── HiZ 밉 체인 (슬롯 32) ────────────────────────────────────────────
            if (useHiZ)
            {
                Gl.ActiveTexture(TextureUnit.Texture0 + HIZ_TEX_UNIT_BASE + 16);
                Gl.BindTexture(TextureTarget.Texture2d, _hiZBuffer.MipChain);
                RenderShader.LoadHiZNew(HIZ_TEX_UNIT_BASE + 16);
            }
            RenderShader.LoadHiZMipCount(0);   // 셀 HiZ 컬링 비활성 (기존 동작 유지)

            // ── 테셀레이션 (compute 패스와 같은 상수 공유) ──────────────────────
            RenderShader.LoadTessParams(TESS_MIN, TESS_MAX, DIST_MIN, DIST_MAX);
            RenderShader.LoadDebugMode(DebugMode);
            RenderShader.LoadColorTexcoordScaling(800.0f);
            RenderShader.LoadSlopeBlendEdges(0.35f, 0.60f);
            RenderShader.LoadFaultParams(0.0001f, 80.0f, 0.05f, 0.7f);
            RenderShader.LoadRiverEdgeDist(14);
            RenderShader.LoadIsDetailMap(true);
            RenderShader.LoadHeightThresholds(100f, 300f, 500f, 800f, 1200f);
            RenderShader.LoadUseCellCulling(_useCellCulling);
            RenderShader.LoadUseCellHiZCulling(_useCellHiZCulling);
            RenderShader.LoadMinTile(_minTileX, _minTileY);
            RenderShader.LoadDepthRange(100_000f);

            // ── 버퍼 바인딩 ─────────────────────────────────────────────────────
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 0, _aabbSsbo);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 1, _visibleIndexSsbo);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 4, _heightMapHandleSsbo);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 5, _normalMapHandleSsbo);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 6, _featureMapHandleSsbo);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 7, _pyramidSsboId);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 8, _curvatureSsboId);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 10, _tileStateSsbo);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, VERTEX_LOD_BINDING, _vertexLodSsbo);

            Gl.BindBufferBase(BufferTarget.UniformBuffer, 0, cameraUbo);

            // ── 드로우 ──────────────────────────────────────────────────────────
            Gl.PatchParameter(PatchParameterName.PatchVertices, 4);

            Gl.BindVertexArray(_quadVao);
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, _drawCmdBuffer);
            Gl.DrawElementsIndirect(PrimitiveType.Patches, DrawElementsType.UnsignedInt, IntPtr.Zero);
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, 0);
            Gl.BindVertexArray(0);

            // ── 정리 ────────────────────────────────────────────────────────────
            if (useHiZ)
            {
                Gl.ActiveTexture(TextureUnit.Texture0 + HIZ_TEX_UNIT_BASE + 16);
                Gl.BindTexture(TextureTarget.Texture2d, 0);
            }
            Gl.ActiveTexture(TextureUnit.Texture0);

            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 0, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 1, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 4, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 5, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 6, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 7, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 8, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 10, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, VERTEX_LOD_BINDING, 0);

            RenderShader.Unbind();
        }



        public override void ResetPerFrameBuffers()
        {
            unsafe
            {
                uint zero = 0u;

                // Counter SSBO 리셋 (visibleCount = 0)
                Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _counterSsbo);
                Gl.BufferSubData(BufferTarget.ShaderStorageBuffer, IntPtr.Zero, sizeof(uint), new IntPtr(&zero));
                Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);

                // DrawIndirectCommand InstanceCount(offset=4)만 0으로 리셋
                Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, _drawCmdBuffer);
                Gl.BufferSubData(BufferTarget.DrawIndirectBuffer, new IntPtr(sizeof(uint)), sizeof(uint), new IntPtr(&zero));
                Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, 0);
            }
        }

        protected sealed override void InitBuffers()
        {
            // VAO를 먼저 생성해야 _indexCount가 올바르게 1024로 채워짐
            Console.WriteLine("[InitBuffers] 호출됨");
            CreateQuadPatchVAO();
            Console.WriteLine($"[InitBuffers] _indexCount = {_indexCount}");

            CreateSSBOBuffer(ref _aabbSsbo, 0, (uint)(_allocatedCapacity * Marshal.SizeOf<AABB>()), BufferUsage.DynamicDraw);
            CreateSSBOBuffer(ref _visibleIndexSsbo, 1, (uint)(_allocatedCapacity * sizeof(uint)), BufferUsage.DynamicCopy);
            CreateSSBOBuffer(ref _counterSsbo, 3, sizeof(uint), BufferUsage.DynamicDraw);
            CreateSSBOBuffer(ref _heightMapHandleSsbo, 4, (uint)(_allocatedCapacity * sizeof(ulong)), BufferUsage.DynamicDraw);
            CreateSSBOBuffer(ref _normalMapHandleSsbo, 5, (uint)(_allocatedCapacity * sizeof(ulong)), BufferUsage.DynamicDraw);
            CreateSSBOBuffer(ref _featureMapHandleSsbo, 6, (uint)(_allocatedCapacity * sizeof(ulong)), BufferUsage.DynamicDraw);

            CreateDrawCmdBuffer(ref _drawCmdBuffer);
            Console.WriteLine($"[InitBuffers] _drawCmdBuffer = {_drawCmdBuffer}");

            //CreateSSBOBuffer(ref _debugSsbo, 9, (uint)(_allocatedCapacity * 4 * sizeof(float)), BufferUsage.DynamicCopy);
            CreateSSBOBuffer(ref _tileStateSsbo, 10, (uint)(_allocatedCapacity * sizeof(int)), BufferUsage.DynamicDraw);

            _vertexLodShader = new TerrainSharedEdgeTessCompute(StrRes.PROJECT_PATH);
            CreateSSBOBuffer(ref _vertexLodSsbo, VERTEX_LOD_BINDING,
                             (uint)(GRID * GRID * sizeof(float)), BufferUsage.DynamicCopy);

        }

        protected sealed override void CreateDrawCmdBuffer(ref uint bufferId)
        {
            // DrawElementsIndirectCommand 구조체를 담을 DrawIndirectBuffer 생성
            if (bufferId == 0) bufferId = Gl.GenBuffer();

            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, bufferId);

            var cmd = new DrawElementsIndirectCommand { Count = (uint)_indexCount };

            // DrawElementsIndirectCommand 구조체를 unmanaged 메모리로 변환하여 GPU에 업로드
            int size = Marshal.SizeOf<DrawElementsIndirectCommand>();
            IntPtr ptr = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(cmd, ptr, false);
                Gl.BufferData(BufferTarget.DrawIndirectBuffer, (uint)size, ptr, BufferUsage.DynamicDraw);
            }
            finally
            {
                Marshal.FreeHGlobal(ptr);
                Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, 0);
            }

            // DrawIndirectBuffer에 업로드된 데이터를 확인 (디버그용)
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, bufferId);
            uint[] verify = new uint[5];
            unsafe
            {
                fixed (uint* verifyPtr = verify)
                {
                    Gl.GetBufferSubData(BufferTarget.DrawIndirectBuffer,
                        IntPtr.Zero, 5 * sizeof(uint), new IntPtr(verifyPtr));
                }
            }
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, 0);

            Console.WriteLine($"[CreateDrawCmd] count={verify[0]} instanceCount={verify[1]}");
        }

        public override void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            if (_quadVao != 0) Gl.DeleteVertexArrays(_quadVao);
            if (_quadVbo != 0) Gl.DeleteBuffers(_quadVbo);
            if (_quadEbo != 0) Gl.DeleteBuffers(_quadEbo);

            Gl.DeleteBuffers(
                _aabbSsbo,
                _visibleIndexSsbo,
                _drawCmdBuffer,
                _counterSsbo,
                _heightMapHandleSsbo,
                _normalMapHandleSsbo,
                _featureMapHandleSsbo,
                _debugSsbo
            );

            Gl.DeleteBuffers(
                _tileStateSsbo,
                _vertexLodSsbo
                );

            _terrainCellShader?.Dispose();
        }
    }
}