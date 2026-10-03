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
        // ────────────────────────────────────────────────────────────────────
        //  상수
        // ────────────────────────────────────────────────────────────────────

        private const int HIZ_TEX_UNIT_BASE = 16;
        private const int HIZ_TEX_UNIT_CHAIN = 16;  // MipChain 텍스처 슬롯 오프셋 (BASE+CHAIN = 32)
        private const int GRID = 7 * 16 + 1;   // 113
        private const float TESS_MIN = 1f, TESS_MAX = 16f;
        private const float DIST_MIN = 20f, DIST_MAX = 1500f;

        // SSBO 바인딩 슬롯
        private const int BINDING_AABB = 0;
        private const int BINDING_VISIBLE_INDEX = 1;
        private const int BINDING_DRAW_CMD = 2;
        private const int BINDING_COUNTER = 3;
        private const int BINDING_HEIGHT_MAP_HANDLE = 4;
        private const int BINDING_NORMAL_MAP_HANDLE = 5;
        private const int BINDING_FEATURE_MAP_HANDLE = 6;
        private const int BINDING_PYRAMID = 7;
        private const int BINDING_CURVATURE = 8;
        private const int BINDING_DEBUG = 9;
        private const int BINDING_TILE_STATE = 10;
        private const int BINDING_VERTEX_LOD = 11;  // 구 VERTEX_LOD_BINDING

        // UBO 바인딩 슬롯
        private const int UBO_CAMERA = 0;

        // 원거리 지형 텍스처가 덮는 월드 범위 (9×9 리전, 리전 4가 월드 원점)
        private const float FAR_REGION_SIZE = 9216f;
        private const int FAR_REGION_COUNT = 9;
        private const float FAR_WORLD_ORIGIN = -(FAR_REGION_COUNT / 2) * FAR_REGION_SIZE;  // -36864
        private const float FAR_WORLD_SIZE = FAR_REGION_COUNT * FAR_REGION_SIZE;  //  82944

        // ────────────────────────────────────────────────────────────────────
        //  중첩 타입
        // ────────────────────────────────────────────────────────────────────

        /// <summary>AABB 구조체 — GLSL std430 레이아웃과 일치 (48 bytes)</summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct AABB
        {
            public Vertex4f Min;        // xyz = 최솟값, w = padding
            public Vertex4f Max;        // xyz = 최댓값, w = padding
            public int HeightMapIndex;  // 하이트맵 텍스처 ID
            public int TileX;           // 타일 좌표 X
            public int TileY;           // 타일 좌표 Y
            public int Padding;         // std430 16-byte 정렬

            public AABB(Vertex3f min, Vertex3f max,
                        int heightMapIndex = 0, int tileX = 0, int tileY = 0)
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
            public uint Count;          // 렌더링할 인덱스 총 개수
            public uint InstanceCount;  // Compute Shader가 채우는 가시 인스턴스 수
            public uint FirstIndex;     // IBO에서 읽기 시작할 인덱스 오프셋
            public int BaseVertex;     // VBO 인덱스 참조 시 더할 기본 정점 오프셋
            public uint BaseInstance;   // gl_BaseInstance 오프셋
        }

        // ────────────────────────────────────────────────────────────────────
        //  VAO / VBO / EBO
        // ────────────────────────────────────────────────────────────────────

        private uint _quadVao, _quadVbo, _quadEbo;
        private int _indexCount;

        // ────────────────────────────────────────────────────────────────────
        //  SSBO 핸들
        // ────────────────────────────────────────────────────────────────────

        private uint _aabbSsbo;             // BINDING_AABB              : AABB 입력
        private uint _visibleIndexSsbo;     // BINDING_VISIBLE_INDEX     : 컬링 통과 인덱스
        private uint _drawCmdBuffer;        // BINDING_DRAW_CMD          : DrawElementsIndirectCommand
        private uint _counterSsbo;          // BINDING_COUNTER           : 가시 카운터
        private uint _heightMapHandleSsbo;  // BINDING_HEIGHT_MAP_HANDLE : 타일 높이맵 핸들 (TES)
        private uint _normalMapHandleSsbo;  // BINDING_NORMAL_MAP_HANDLE : 타일 법선맵 핸들 (FS)
        private uint _featureMapHandleSsbo; // BINDING_FEATURE_MAP_HANDLE: 타일 피처맵 핸들 (FS)
        private uint _pyramidSsboId;        // BINDING_PYRAMID           : 피라미드 LOD 정보 (FS)
        private uint _curvatureSsboId;      // BINDING_CURVATURE         : 곡률 분류 16×16
        private uint _debugSsbo;            // BINDING_DEBUG             : 디버그 출력
        private uint _tileStateSsbo;        // BINDING_TILE_STATE        : 타일 상태 (0=기존, 1=새 타일)
        private uint _vertexLodSsbo;        // BINDING_VERTEX_LOD        : 전역 정점 LOD 113×113

        // ────────────────────────────────────────────────────────────────────
        //  Dispatch / Draw 파라미터
        // ────────────────────────────────────────────────────────────────────

        private Plane[] _frustumPlanes;
        private Matrix4x4f _viewProj;
        private Matrix4x4f _view;
        private int _minTileX, _minTileY;
        private bool _enableHiZCulling = false;     // 컴퓨터 세이더에서 타일 단위 컬링
        private bool _useCellCulling = false;       // 렌더링 TCS 세이더에서 셀 단위 컬링
        private bool _useCellHiZCulling = false;     // 렌더링 TCS 세이더에서 셀 단위 컬링

        // ────────────────────────────────────────────────────────────────────
        //  원거리 지형 페이드
        // ────────────────────────────────────────────────────────────────────

        private float _currentTime;
        private float _fadeStartTime;
        private float _fadeDuration = 0.3f;
        private ulong _farHeightHandle;
        private ulong _farNormalHandle;

        // ────────────────────────────────────────────────────────────────────
        //  공유 엣지 테셀레이션 LOD
        // ────────────────────────────────────────────────────────────────────

        private TerrainSharedEdgeTessCompute _vertexLodShader;
        private bool _hasGridOrigin;
        private float _gridOriginX, _gridOriginY, _cellSize;

        // ────────────────────────────────────────────────────────────────────
        //  기타 의존성
        // ────────────────────────────────────────────────────────────────────

        private int _allocatedCapacity = 64;
        private HierarchyZBuffer _hiZBuffer;
        private Camera _camera;
        private TerrainCellShader _terrainCellShader;

        // ────────────────────────────────────────────────────────────────────
        //  공개 프로퍼티
        // ────────────────────────────────────────────────────────────────────

        public uint QuadVao => _quadVao;
        public int IndexCount => _indexCount;
        public uint AabbSsbo => _aabbSsbo;
        public uint VisibleIndexSsbo => _visibleIndexSsbo;
        public uint HeightMapHandleSsbo => _heightMapHandleSsbo;
        public uint NormalMapHandleSsbo => _normalMapHandleSsbo;
        public uint FeatureMapHandleSsbo => _featureMapHandleSsbo;
        public uint PyramidSsboId => _pyramidSsboId;
        public uint DrawCmdBuffer => _drawCmdBuffer;
        public bool EnableHiZCulling { get => _enableHiZCulling; set => _enableHiZCulling = value; }

        public TerrainRenderShader.DebugMode DebugMode { get; set; }
            = TerrainRenderShader.DebugMode.Normal;

        // ────────────────────────────────────────────────────────────────────
        //  생성자
        // ────────────────────────────────────────────────────────────────────

        public TerrainGPUCuller(
            TerrainCullComputeShader cs,
            TerrainRenderShader rs,
            HierarchyZBuffer hiZBuffer)
            : base(cs, rs)
        {
            _hiZBuffer = hiZBuffer;
            InitBuffers();
            _terrainCellShader = new TerrainCellShader(StrRes.PROJECT_PATH);
        }

        // ────────────────────────────────────────────────────────────────────
        //  공개 설정 메서드
        // ────────────────────────────────────────────────────────────────────

        public void SetMinTile(int minTileX, int minTileY)
        {
            _minTileX = minTileX;
            _minTileY = minTileY;
        }

        public void SetCamera(Camera camera) => _camera = camera;
        public void SetCurvatureSsboId(uint id) => _curvatureSsboId = id;
        public void SetPyramidSsboId(uint pyramidSsboId) => _pyramidSsboId = pyramidSsboId;
        public void SetDispatchPlanes(Plane[] planes) => _frustumPlanes = planes;
        public void SetViewProjMatrix(Matrix4x4f vp) => _viewProj = vp;
        public void SetViewMatrix(Matrix4x4f v) => _view = v;
        public void SetUseCellCulling(bool v) => _useCellCulling = v;
        public void SetUseCellHiZCulling(bool v) => _useCellHiZCulling = v;

        public void SetFadeParams(
            float currentTime, float fadeStartTime, float fadeDuration,
            ulong farHeightHandle, ulong farNormalHandle)
        {
            _currentTime = currentTime;
            _fadeStartTime = fadeStartTime;
            _fadeDuration = fadeDuration;
            _farHeightHandle = farHeightHandle;
            _farNormalHandle = farNormalHandle;
        }

        // ────────────────────────────────────────────────────────────────────
        //  데이터 업로드
        // ────────────────────────────────────────────────────────────────────

        public override void Upload()
        {
            if (_data == null || _activeCount == 0) return;

            if (_activeCount > _allocatedCapacity)
                ReallocateCapacity(_activeCount);

            UploadToSSBO(_aabbSsbo, _data, _activeCount);
            UpdateGridOrigin();
        }

        public void UploadTileStates(int[] states, int count)
        {
            if (_tileStateSsbo == 0 || states == null || count <= 0) return;

            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _tileStateSsbo);
            unsafe
            {
                fixed (int* ptr = states)
                    Gl.BufferSubData(BufferTarget.ShaderStorageBuffer,
                        IntPtr.Zero, (uint)(count * sizeof(int)), new IntPtr(ptr));
            }
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
        }

        public void UploadHeightMapHandles(ulong[] handles, int count)
            => UploadHandleBuffer(_heightMapHandleSsbo, handles, count);

        public void UploadNormalMapHandles(ulong[] handles, int count)
            => UploadHandleBuffer(_normalMapHandleSsbo, handles, count);

        public void UploadFeatureMapHandles(ulong[] handles, int count)
            => UploadHandleBuffer(_featureMapHandleSsbo, handles, count);

        // ────────────────────────────────────────────────────────────────────
        //  Dispatch (Compute 컬링 패스)
        // ────────────────────────────────────────────────────────────────────

        public override void Dispatch()
        {
            if (_activeCount == 0) return;

            ResetPerFrameBuffers();

            // 1. SSBO 바인딩
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_AABB, _aabbSsbo);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_VISIBLE_INDEX, _visibleIndexSsbo);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_DRAW_CMD, _drawCmdBuffer);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_COUNTER, _counterSsbo);

            // 2. Compute Shader 설정
            ComputeShader.Bind();
            ComputeShader.LoadActiveCount(_activeCount);
            ComputeShader.LoadFrustumPlanes(_frustumPlanes);
            ComputeShader.LoadUseHiZ(_enableHiZCulling);
            ComputeShader.LoadViewProj(_viewProj);
            ComputeShader.LoadView(_view);
            ComputeShader.LoadDepthRange(100_000f);

            int activeMipCount = 0;
            if (_hiZBuffer != null && _enableHiZCulling)
            {
                activeMipCount = Math.Min(_hiZBuffer.Levels, 16);

                for (int mip = 0; mip < activeMipCount; mip++)
                {
                    Gl.ActiveTexture(TextureUnit.Texture0 + mip);
                    Gl.BindTexture(TextureTarget.Texture2d, _hiZBuffer.GetTexture(mip));
                }

                ComputeShader.LoadHiZMipCount(activeMipCount);
                ComputeShader.LoadHiZScreenSize(_hiZBuffer.Width, _hiZBuffer.Height);
                ComputeShader.LoadHiZMaps(TextureUnit.Texture0, activeMipCount);
            }

            // 3. Dispatch
            Gl.DispatchCompute((uint)((_activeCount + 63) / 64), 1u, 1u);
            ComputeShader.Unbind();

            // 4. 메모리 배리어
            Gl.MemoryBarrier(
                MemoryBarrierMask.CommandBarrierBit |
                MemoryBarrierMask.ShaderStorageBarrierBit);

            // 5. 정리
            if (_enableHiZCulling)
            {
                for (int mip = 0; mip < activeMipCount; mip++)
                {
                    Gl.ActiveTexture(TextureUnit.Texture0 + mip);
                    Gl.BindTexture(TextureTarget.Texture2d, 0);
                }
                Gl.ActiveTexture(TextureUnit.Texture0);
            }

            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_AABB, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_VISIBLE_INDEX, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_DRAW_CMD, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_COUNTER, 0);
        }

        // ────────────────────────────────────────────────────────────────────
        //  Draw (렌더 패스)
        // ────────────────────────────────────────────────────────────────────

        public override void Draw(uint cameraUbo)
        {
            if (_activeCount == 0) return;

            // 공유 엣지 테셀레이션 LOD 선계산
            PrecomputeSharedEdgeTess(cameraUbo);

            bool useHiZ = _hiZBuffer != null && _hiZBuffer.MipChain != 0;

            RenderShader.Bind();

            // 페이드 유니폼
            RenderShader.LoadCurrentTime(_currentTime);
            RenderShader.LoadFadeStartTime(_fadeStartTime);
            RenderShader.LoadFadeDuration(_fadeDuration);
            RenderShader.LoadFarWorldParam(FAR_WORLD_ORIGIN, FAR_WORLD_ORIGIN, FAR_WORLD_SIZE, FAR_WORLD_SIZE);
            RenderShader.LoadFarHeightHandle(_farHeightHandle);
            RenderShader.LoadFarNormalHandle(_farNormalHandle);

            // HiZ 밉 체인 (HIZ_TEX_UNIT_BASE + HIZ_TEX_UNIT_CHAIN = 32)
            if (useHiZ)
            {
                Gl.ActiveTexture(TextureUnit.Texture0 + HIZ_TEX_UNIT_BASE + HIZ_TEX_UNIT_CHAIN);
                Gl.BindTexture(TextureTarget.Texture2d, _hiZBuffer.MipChain);
                RenderShader.LoadHiZNew(HIZ_TEX_UNIT_BASE + HIZ_TEX_UNIT_CHAIN);
                int activeMipCount = Math.Min(_hiZBuffer.Levels, 16);
                RenderShader.LoadHiZMipCount(activeMipCount);
            }

            // 렌더 파라미터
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

            // 버퍼 바인딩
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_AABB, _aabbSsbo);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_VISIBLE_INDEX, _visibleIndexSsbo);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_HEIGHT_MAP_HANDLE, _heightMapHandleSsbo);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_NORMAL_MAP_HANDLE, _normalMapHandleSsbo);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_FEATURE_MAP_HANDLE, _featureMapHandleSsbo);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_PYRAMID, _pyramidSsboId);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_CURVATURE, _curvatureSsboId);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_TILE_STATE, _tileStateSsbo);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_VERTEX_LOD, _vertexLodSsbo);
            Gl.BindBufferBase(BufferTarget.UniformBuffer, UBO_CAMERA, cameraUbo);

            // 간접 드로우
            Gl.PatchParameter(PatchParameterName.PatchVertices, 4);
            Gl.BindVertexArray(_quadVao);
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, _drawCmdBuffer);
            Gl.DrawElementsIndirect(PrimitiveType.Patches, DrawElementsType.UnsignedInt, IntPtr.Zero);
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, 0);
            Gl.BindVertexArray(0);

            // 정리
            if (useHiZ)
            {
                Gl.ActiveTexture(TextureUnit.Texture0 + HIZ_TEX_UNIT_BASE + HIZ_TEX_UNIT_CHAIN);
                Gl.BindTexture(TextureTarget.Texture2d, 0);
            }
            Gl.ActiveTexture(TextureUnit.Texture0);

            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_AABB, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_VISIBLE_INDEX, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_HEIGHT_MAP_HANDLE, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_NORMAL_MAP_HANDLE, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_FEATURE_MAP_HANDLE, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_PYRAMID, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_CURVATURE, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_TILE_STATE, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_VERTEX_LOD, 0);

            RenderShader.Unbind();
        }

        // ────────────────────────────────────────────────────────────────────
        //  프레임 리셋
        // ────────────────────────────────────────────────────────────────────

        public override void ResetPerFrameBuffers()
        {
            unsafe
            {
                uint zero = 0u;

                // Counter SSBO: visibleCount = 0
                Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _counterSsbo);
                Gl.BufferSubData(BufferTarget.ShaderStorageBuffer,
                    IntPtr.Zero, sizeof(uint), new IntPtr(&zero));
                Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);

                // DrawIndirect: InstanceCount(offset 4) = 0
                Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, _drawCmdBuffer);
                Gl.BufferSubData(BufferTarget.DrawIndirectBuffer,
                    new IntPtr(sizeof(uint)), sizeof(uint), new IntPtr(&zero));
                Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, 0);
            }
        }

        // ────────────────────────────────────────────────────────────────────
        //  디버그
        // ────────────────────────────────────────────────────────────────────

        public void ReadbackDebug(int count)
        {
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _debugSsbo);
            float[] data = new float[count * 4];
            unsafe
            {
                fixed (float* ptr = data)
                    Gl.GetBufferSubData(BufferTarget.ShaderStorageBuffer,
                        IntPtr.Zero, (uint)(count * 4 * sizeof(float)), new IntPtr(ptr));
            }
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);

            for (int i = 0; i < count; i++)
            {
                Console.WriteLine(
                    $"[HiZ {i:D2}] minZ={data[i * 4 + 0]:F4}  hizMax={data[i * 4 + 1]:F4}" +
                    $"  lod={data[i * 4 + 2]:F0}  visible={data[i * 4 + 3]:F0}");
            }
        }

        // ────────────────────────────────────────────────────────────────────
        //  Dispose
        // ────────────────────────────────────────────────────────────────────

        public override void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            if (_quadVao != 0) Gl.DeleteVertexArrays(_quadVao);
            if (_quadVbo != 0) Gl.DeleteBuffers(_quadVbo);
            if (_quadEbo != 0) Gl.DeleteBuffers(_quadEbo);

            Gl.DeleteBuffers(
                _aabbSsbo, _visibleIndexSsbo, _drawCmdBuffer, _counterSsbo,
                _heightMapHandleSsbo, _normalMapHandleSsbo, _featureMapHandleSsbo,
                _debugSsbo, _tileStateSsbo, _vertexLodSsbo);

            _terrainCellShader?.Dispose();
        }

        // ────────────────────────────────────────────────────────────────────
        //  비공개 헬퍼
        // ────────────────────────────────────────────────────────────────────
        /// <summary>
        /// 윈도우 최소 타일의 AABB에서 그리드 원점과 셀 크기를 얻는다.
        /// VS → TCS 로 넘기는 wMin과 비트 단위로 동일한 값이다.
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

            CreateSSBOBuffer(ref _aabbSsbo, BINDING_AABB, (uint)(_allocatedCapacity * Marshal.SizeOf<AABB>()), BufferUsage.DynamicDraw);
            CreateSSBOBuffer(ref _visibleIndexSsbo, BINDING_VISIBLE_INDEX, (uint)(_allocatedCapacity * sizeof(uint)), BufferUsage.DynamicCopy);
            CreateSSBOBuffer(ref _heightMapHandleSsbo, BINDING_HEIGHT_MAP_HANDLE, (uint)(_allocatedCapacity * sizeof(ulong)), BufferUsage.DynamicDraw);
            CreateSSBOBuffer(ref _normalMapHandleSsbo, BINDING_NORMAL_MAP_HANDLE, (uint)(_allocatedCapacity * sizeof(ulong)), BufferUsage.DynamicDraw);
            CreateSSBOBuffer(ref _featureMapHandleSsbo, BINDING_FEATURE_MAP_HANDLE, (uint)(_allocatedCapacity * sizeof(ulong)), BufferUsage.DynamicDraw);
            CreateSSBOBuffer(ref _tileStateSsbo, BINDING_TILE_STATE, (uint)(_allocatedCapacity * sizeof(int)), BufferUsage.DynamicDraw);
        }

        private static void UploadHandleBuffer(uint ssbo, ulong[] handles, int count)
        {
            if (ssbo == 0 || handles == null || count <= 0) return;

            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, ssbo);
            unsafe
            {
                fixed (ulong* ptr = handles)
                    Gl.BufferSubData(BufferTarget.ShaderStorageBuffer,
                        IntPtr.Zero, (uint)(count * sizeof(ulong)), new IntPtr(ptr));
            }
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
        }

        private void PrecomputeSharedEdgeTess(uint cameraUbo)
        {
            _vertexLodShader.Bind();
            _vertexLodShader.LoadGrid(_gridOriginX, _gridOriginY, _cellSize);
            _vertexLodShader.LoadTessParams(TESS_MIN, TESS_MAX, DIST_MIN, DIST_MAX);

            Gl.BindBufferBase(BufferTarget.UniformBuffer, UBO_CAMERA, cameraUbo);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_PYRAMID, _pyramidSsboId);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_VERTEX_LOD, _vertexLodSsbo);

            uint groups = (uint)((GRID + 7) / 8);  // 15
            Gl.DispatchCompute(groups, groups, 1u);
            Gl.MemoryBarrier(MemoryBarrierMask.ShaderStorageBarrierBit);

            _vertexLodShader.Unbind();
        }

        protected sealed override void InitBuffers()
        {
            Console.WriteLine("[InitBuffers] 호출됨");
            TerrainQuadMesh.QuadPatchMesh(out uint quadVao, out uint quadEbo,out int indexCount);
            _quadVao = quadVao;
            _quadEbo = quadEbo;
            _indexCount = indexCount;

            Console.WriteLine($"[InitBuffers] quadVao={_quadVao}, quadEbo={_quadEbo}, indexCount = {_indexCount}");

            CreateSSBOBuffer(ref _aabbSsbo, BINDING_AABB, (uint)(_allocatedCapacity * Marshal.SizeOf<AABB>()), BufferUsage.DynamicDraw);
            CreateSSBOBuffer(ref _visibleIndexSsbo, BINDING_VISIBLE_INDEX, (uint)(_allocatedCapacity * sizeof(uint)), BufferUsage.DynamicCopy);
            CreateSSBOBuffer(ref _counterSsbo, BINDING_COUNTER, sizeof(uint), BufferUsage.DynamicDraw);
            CreateSSBOBuffer(ref _heightMapHandleSsbo, BINDING_HEIGHT_MAP_HANDLE, (uint)(_allocatedCapacity * sizeof(ulong)), BufferUsage.DynamicDraw);
            CreateSSBOBuffer(ref _normalMapHandleSsbo, BINDING_NORMAL_MAP_HANDLE, (uint)(_allocatedCapacity * sizeof(ulong)), BufferUsage.DynamicDraw);
            CreateSSBOBuffer(ref _featureMapHandleSsbo, BINDING_FEATURE_MAP_HANDLE, (uint)(_allocatedCapacity * sizeof(ulong)), BufferUsage.DynamicDraw);
            CreateSSBOBuffer(ref _tileStateSsbo, BINDING_TILE_STATE, (uint)(_allocatedCapacity * sizeof(int)), BufferUsage.DynamicDraw);

            CreateDrawCmdBuffer(ref _drawCmdBuffer);
            Console.WriteLine($"[InitBuffers] _drawCmdBuffer = {_drawCmdBuffer}");

            _vertexLodShader = new TerrainSharedEdgeTessCompute(StrRes.PROJECT_PATH);
            CreateSSBOBuffer(ref _vertexLodSsbo, BINDING_VERTEX_LOD,
                (uint)(GRID * GRID * sizeof(float)), BufferUsage.DynamicCopy);
        }

        protected sealed override void CreateDrawCmdBuffer(ref uint bufferId)
        {
            if (bufferId == 0) bufferId = Gl.GenBuffer();

            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, bufferId);

            var cmd = new DrawElementsIndirectCommand { Count = (uint)_indexCount };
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

            // 업로드 확인 (디버그)
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, bufferId);
            uint[] verify = new uint[5];
            unsafe
            {
                fixed (uint* p = verify)
                    Gl.GetBufferSubData(BufferTarget.DrawIndirectBuffer,
                        IntPtr.Zero, 5 * sizeof(uint), new IntPtr(p));
            }
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, 0);

            Console.WriteLine($"[CreateDrawCmd] count={verify[0]} instanceCount={verify[1]}");
        }
    }
}