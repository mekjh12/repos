using Camera3d;
using Common;
using Common.Abstractions;
using Occlusion;
using OpenGL;
using System;
using System.Runtime.InteropServices;

namespace Terrain
{
    public partial class TerrainGPUCuller :
        GPUDrivenRendererBase<TerrainGPUCuller.AABB, TerrainCullComputeShader>
    {
        // ────────────────────────────────────────────────────────────────────
        //  상수
        // ────────────────────────────────────────────────────────────────────

        // SSBO 바인딩 슬롯
        private const int BINDING_AABB = 0;
        private const int BINDING_VISIBLE_INDEX = 1;
        private const int BINDING_DRAW_CMD = 2;
        private const int BINDING_COUNTER = 3;
        private const int BINDING_HEIGHT_MAP_HANDLE = 4;
        private const int BINDING_NORMAL_MAP_HANDLE = 5;
        private const int BINDING_SDF_MAP_HANDLE = 6;   // R=강 G=강줄기 B=고속도로 A=도로
        private const int BINDING_PYRAMID = 7;
        private const int BINDING_CURVATURE = 8;
        private const int BINDING_WATER_MAP_HANDLE = 9;
        private const int BINDING_TILE_STATE = 10;
        private const int BINDING_VERTEX_LOD = 11;
        private const int BINDING_DEBUG = 12;  // ReadbackDebug 전용, 렌더링 미사용

        public const int GRID = 7 * 16 + 1;          // 113
        public const float TESS_MIN = 1f, TESS_MAX = 16f;
        public const float DIST_MIN = 20f, DIST_MAX = 1500f;

        // UBO 바인딩 슬롯
        private const int UBO_CAMERA = 0;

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
        //  SSBO 핸들
        // ────────────────────────────────────────────────────────────────────

        private uint _aabbSsbo;            // BINDING_AABB             : AABB 입력
        private uint _visibleIndexSsbo;    // BINDING_VISIBLE_INDEX    : 컬링 통과 인덱스
        private uint _drawCmdBuffer;       // BINDING_DRAW_CMD         : DrawElementsIndirectCommand
        private uint _counterSsbo;         // BINDING_COUNTER          : 가시 카운터
        private uint _heightMapHandleSsbo; // BINDING_HEIGHT_MAP_HANDLE: 타일 높이맵 핸들 (TES)
        private uint _normalMapHandleSsbo; // BINDING_NORMAL_MAP_HANDLE: 타일 법선맵 핸들 (FS)
        private uint _sdfMapHandleSsbo;    // BINDING_SDF_MAP_HANDLE   : SDF 핸들 (FS) RGBA16
        private uint _pyramidSsboId;       // BINDING_PYRAMID          : 피라미드 LOD 정보 (FS)
        private uint _curvatureSsboId;     // BINDING_CURVATURE        : 곡률 분류 16×16
        private uint _debugSsbo;           // BINDING_DEBUG            : 디버그 출력
        private uint _waterMapHandleSsbo;  // BINDING_WATER_MAP_HANDLE : 물 타일 핸들
        private uint _tileStateSsbo;       // BINDING_TILE_STATE       : 타일 상태 (0=기존, 1=새 타일)
        private uint _vertexLodSsbo;       // BINDING_VERTEX_LOD       : 전역 정점 LOD 113×113

        // ────────────────────────────────────────────────────────────────────
        //  Dispatch / Draw 파라미터
        // ────────────────────────────────────────────────────────────────────

        private Plane[] _frustumPlanes;
        private Matrix4x4f _viewProj;
        private Matrix4x4f _view;
        private int _minTileX, _minTileY;
        private bool _enableHiZCulling = true;
        private bool _useCellCulling = false;
        private bool _useCellHiZCulling = false;

        // ────────────────────────────────────────────────────────────────────
        //  공유 엣지 테셀레이션 LOD
        // ────────────────────────────────────────────────────────────────────

        private TerrainSharedEdgeTessCompShader _vertexLodShader;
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

        public int ActiveCount => _activeCount;
        public uint AabbSsbo => _aabbSsbo;
        public uint VisibleIndexSsbo => _visibleIndexSsbo;
        public uint HeightMapHandleSsbo => _heightMapHandleSsbo;
        public uint NormalMapHandleSsbo => _normalMapHandleSsbo;
        public uint SdfMapHandleSsbo => _sdfMapHandleSsbo;
        public uint PyramidSsboId => _pyramidSsboId;
        public uint DrawCmdBuffer => _drawCmdBuffer;
        public bool EnableHiZCulling { get => _enableHiZCulling; set => _enableHiZCulling = value; }

        public TerrainRenderShader.DebugMode DebugMode { get; set; }
            = TerrainRenderShader.DebugMode.Normal;

        // ────────────────────────────────────────────────────────────────────
        //  생성자
        // ────────────────────────────────────────────────────────────────────

        public TerrainGPUCuller(HierarchyZBuffer hiZBuffer, uint indexCount)
            : base()
        {
            _hiZBuffer = hiZBuffer;
            InitBuffers(indexCount);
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

        public void UploadSdfMapHandles(ulong[] handles, int count)
            => UploadHandleBuffer(_sdfMapHandleSsbo, handles, count);   // binding=6

        public void UploadHeightMapHandles(ulong[] handles, int count)
            => UploadHandleBuffer(_heightMapHandleSsbo, handles, count);

        public void UploadNormalMapHandles(ulong[] handles, int count)
            => UploadHandleBuffer(_normalMapHandleSsbo, handles, count);

        public void UploadWaterMapHandles(ulong[] handles, int count)
            => UploadHandleBuffer(_waterMapHandleSsbo, handles, count);

        // ────────────────────────────────────────────────────────────────────
        //  Dispatch (Compute 컬링 패스)
        // ────────────────────────────────────────────────────────────────────

        public override void Dispatch(TerrainCullComputeShader computeShader)
            => DispatchCore(computeShader, null, _enableHiZCulling);

        /// <summary>
        /// 섀도맵 캐스케이드용 컬링. 광원 상자의 평면 6개로 프러스텀 테스트만 하고 HiZ 는 쓰지 않는다
        /// (HiZ 는 카메라 시점 깊이라 광원 시점에는 맞지 않는다).
        /// 결과 버퍼는 카메라용과 같다 — 호출 뒤에 카메라 기준 <see cref="Dispatch"/> 를 다시 해야 한다.
        /// </summary>
        public void DispatchShadow(TerrainCullComputeShader computeShader, Vertex4f[] planes)
            => DispatchCore(computeShader, planes, useHiZ: false);

        private void DispatchCore(TerrainCullComputeShader computeShader, Vertex4f[] planes, bool useHiZ)
        {
            if (_activeCount == 0) return;

            ResetPerFrameBuffers();

            // 1. SSBO 바인딩
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_AABB, _aabbSsbo);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_VISIBLE_INDEX, _visibleIndexSsbo);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_DRAW_CMD, _drawCmdBuffer);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_COUNTER, _counterSsbo);

            // 2. Compute Shader 설정
            computeShader.Bind();
            computeShader.LoadActiveCount(_activeCount);
            if (planes != null) computeShader.LoadFrustumPlanes(planes);
            else computeShader.LoadFrustumPlanes(_frustumPlanes);
            computeShader.LoadUseHiZ(useHiZ);
            computeShader.LoadViewProj(_viewProj);
            computeShader.LoadView(_view);
            computeShader.LoadDepthRange(100_000f);

            int activeMipCount = 0;
            if (_hiZBuffer != null && useHiZ)
            {
                activeMipCount = Math.Min(_hiZBuffer.Levels, 16);

                for (int mip = 0; mip < activeMipCount; mip++)
                {
                    Gl.ActiveTexture(TextureUnit.Texture0 + mip);
                    Gl.BindTexture(TextureTarget.Texture2d, _hiZBuffer.GetTexture(mip));
                }

                computeShader.LoadHiZMipCount(activeMipCount);
                computeShader.LoadHiZScreenSize(_hiZBuffer.Width, _hiZBuffer.Height);
                computeShader.LoadHiZMaps(TextureUnit.Texture0, activeMipCount);
            }

            // 3. Dispatch
            Gl.DispatchCompute((uint)((_activeCount + 63) / 64), 1u, 1u);
            computeShader.Unbind();

            // 4. 메모리 배리어
            Gl.MemoryBarrier(
                MemoryBarrierMask.CommandBarrierBit |
                MemoryBarrierMask.ShaderStorageBarrierBit);

            // 5. 정리
            if (useHiZ)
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

        public void BindSsboBuffers()
        {
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_AABB, _aabbSsbo);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_VISIBLE_INDEX, _visibleIndexSsbo);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_HEIGHT_MAP_HANDLE, _heightMapHandleSsbo);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_NORMAL_MAP_HANDLE, _normalMapHandleSsbo);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_SDF_MAP_HANDLE, _sdfMapHandleSsbo);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_PYRAMID, _pyramidSsboId);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_CURVATURE, _curvatureSsboId);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_WATER_MAP_HANDLE, _waterMapHandleSsbo);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_TILE_STATE, _tileStateSsbo);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_VERTEX_LOD, _vertexLodSsbo);
        }

        public void BindCameraUbo(uint cameraUbo)
        {
            Gl.BindBufferBase(BufferTarget.UniformBuffer, UBO_CAMERA, cameraUbo);
        }

        public void UnbindSsboBuffers()
        {
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_AABB, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_VISIBLE_INDEX, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_HEIGHT_MAP_HANDLE, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_NORMAL_MAP_HANDLE, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_SDF_MAP_HANDLE, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_PYRAMID, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_CURVATURE, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_WATER_MAP_HANDLE, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_TILE_STATE, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_VERTEX_LOD, 0);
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

            Gl.DeleteBuffers(
                _aabbSsbo, _visibleIndexSsbo, _drawCmdBuffer, _counterSsbo,
                _heightMapHandleSsbo, _normalMapHandleSsbo, _sdfMapHandleSsbo,
                _waterMapHandleSsbo,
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

            CreateSSBOBuffer(ref _aabbSsbo, BINDING_AABB, (uint)(_allocatedCapacity * Marshal.SizeOf<AABB>()), BufferUsage.StaticDraw);
            CreateSSBOBuffer(ref _visibleIndexSsbo, BINDING_VISIBLE_INDEX, (uint)(_allocatedCapacity * sizeof(uint)), BufferUsage.DynamicCopy);
            CreateSSBOBuffer(ref _heightMapHandleSsbo, BINDING_HEIGHT_MAP_HANDLE, (uint)(_allocatedCapacity * sizeof(ulong)), BufferUsage.StaticDraw);
            CreateSSBOBuffer(ref _normalMapHandleSsbo, BINDING_NORMAL_MAP_HANDLE, (uint)(_allocatedCapacity * sizeof(ulong)), BufferUsage.StaticDraw);
            CreateSSBOBuffer(ref _sdfMapHandleSsbo, BINDING_SDF_MAP_HANDLE, (uint)(_allocatedCapacity * sizeof(ulong)), BufferUsage.StaticDraw);
            CreateSSBOBuffer(ref _waterMapHandleSsbo, BINDING_WATER_MAP_HANDLE, (uint)(_allocatedCapacity * sizeof(ulong)), BufferUsage.StaticDraw);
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

        public void PrecomputeSharedEdgeTess(uint cameraUbo)
        {
            if (!_hasGridOrigin) return;
            if (_curvatureSsboId == 0) return;

            _vertexLodShader.Bind();
            _vertexLodShader.LoadGrid(_gridOriginX, _gridOriginY, _cellSize);
            _vertexLodShader.LoadTessParams(TESS_MIN, TESS_MAX, DIST_MIN, DIST_MAX);
            _vertexLodShader.LoadMinTile(_minTileX, _minTileY);

            Gl.BindBufferBase(BufferTarget.UniformBuffer, UBO_CAMERA, cameraUbo);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_PYRAMID, _pyramidSsboId);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_CURVATURE, _curvatureSsboId);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_VERTEX_LOD, _vertexLodSsbo);

            uint groups = (uint)((GRID + 7) / 8);
            Gl.DispatchCompute(groups, groups, 1u);
            Gl.MemoryBarrier(MemoryBarrierMask.ShaderStorageBarrierBit);

            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_PYRAMID, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_CURVATURE, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, BINDING_VERTEX_LOD, 0);
            _vertexLodShader.Unbind();
        }

        protected sealed override void InitBuffers(uint indexCount)
        {
            Console.WriteLine("[InitBuffers] 호출됨");

            CreateSSBOBuffer(ref _aabbSsbo, BINDING_AABB, (uint)(_allocatedCapacity * Marshal.SizeOf<AABB>()), BufferUsage.DynamicDraw);
            CreateSSBOBuffer(ref _visibleIndexSsbo, BINDING_VISIBLE_INDEX, (uint)(_allocatedCapacity * sizeof(uint)), BufferUsage.DynamicCopy);
            CreateSSBOBuffer(ref _counterSsbo, BINDING_COUNTER, sizeof(uint), BufferUsage.DynamicDraw);
            CreateSSBOBuffer(ref _heightMapHandleSsbo, BINDING_HEIGHT_MAP_HANDLE, (uint)(_allocatedCapacity * sizeof(ulong)), BufferUsage.DynamicDraw);
            CreateSSBOBuffer(ref _normalMapHandleSsbo, BINDING_NORMAL_MAP_HANDLE, (uint)(_allocatedCapacity * sizeof(ulong)), BufferUsage.DynamicDraw);
            CreateSSBOBuffer(ref _sdfMapHandleSsbo, BINDING_SDF_MAP_HANDLE, (uint)(_allocatedCapacity * sizeof(ulong)), BufferUsage.DynamicDraw);
            CreateSSBOBuffer(ref _waterMapHandleSsbo, BINDING_WATER_MAP_HANDLE, (uint)(_allocatedCapacity * sizeof(ulong)), BufferUsage.DynamicDraw);
            CreateSSBOBuffer(ref _tileStateSsbo, BINDING_TILE_STATE, (uint)(_allocatedCapacity * sizeof(int)), BufferUsage.DynamicDraw);

            CreateDrawCmdBuffer(ref _drawCmdBuffer, indexCount);
            Console.WriteLine($"[InitBuffers] _drawCmdBuffer = {_drawCmdBuffer}");

            _vertexLodShader = new TerrainSharedEdgeTessCompShader(StrRes.PROJECT_PATH);
            CreateSSBOBuffer(ref _vertexLodSsbo, BINDING_VERTEX_LOD,
                (uint)(GRID * GRID * sizeof(float)), BufferUsage.DynamicCopy);

            // ── 진단 ──
            int[] sdfArr = new int[1];
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _sdfMapHandleSsbo);
            Gl.GetBufferParameter(BufferTarget.ShaderStorageBuffer, Gl.BUFFER_SIZE, sdfArr);
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);

            Console.WriteLine($"[SSBO] sdf={sdfArr[0]}B({sdfArr[0] / 8}개)  " +
                              $"id={_sdfMapHandleSsbo}  capacity={_allocatedCapacity}");
        }

        protected sealed override void CreateDrawCmdBuffer(ref uint bufferId, uint indexCount)
        {
            if (bufferId == 0) bufferId = Gl.GenBuffer();

            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, bufferId);

            var cmd = new DrawElementsIndirectCommand { Count = (uint)indexCount };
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

        /// <summary>
        /// SDF 핸들 SSBO가 올바르게 업로드됐는지 확인한다.
        /// 핸들 값과 유효/무효 여부를 콘솔에 출력한다.
        /// </summary>
        public void DebugReadbackSdfHandles(int count)
        {
            if (_sdfMapHandleSsbo == 0)
            {
                Console.WriteLine("[SDF SSBO] 버퍼 미생성");
                return;
            }

            ulong[] readback = new ulong[count];

            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _sdfMapHandleSsbo);
            unsafe
            {
                fixed (ulong* ptr = readback)
                    Gl.GetBufferSubData(BufferTarget.ShaderStorageBuffer,
                        IntPtr.Zero, (uint)(count * sizeof(ulong)), new IntPtr(ptr));
            }
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);

            int validCount = 0;
            for (int i = 0; i < count; i++)
            {
                bool valid = readback[i] != 0UL;
                if (valid) validCount++;
                Console.WriteLine($"  [{i:D2}] {(valid ? "OK  " : "ZERO")} 0x{readback[i]:X16}");
            }

            Console.WriteLine($"[SDF SSBO] {validCount}/{count} 유효  ssbo={_sdfMapHandleSsbo}");
        }
    }
}