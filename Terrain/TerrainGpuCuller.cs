using Common;
using OpenGL;
using System;
using System.Runtime.InteropServices;

namespace Terrain
{
    public partial class TerrainGPUCuller :
        GPUDrivenRendererBase<TerrainGPUCuller.AABB, TerrainCullComputeShader, TerrainRenderShader>
    {
        private const int MaxAABBCount = 49;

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
        /// <c>glDrawArraysIndirect</c>에 전달되는 간접 드로우 커맨드 구조체.
        /// GPU 버퍼(SSBO)에 배열로 저장되며, Compute Shader가 컬링 결과에 따라
        /// <see cref="InstanceCount"/>를 직접 기록함으로써 CPU 개입 없이 드로우 콜을 제어한다.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct DrawElementsIndirectCommand
        {
            public uint Count;          // IBO 인덱스 수
            public uint InstanceCount;  // Compute Shader가 채움 (0으로 초기화)
            public uint FirstIndex;     // 0
            public int BaseVertex;      // 0
            public uint BaseInstance;   // 0
        }

        // Quad Patch VAO/VBO/EBO
        private uint _quadVao, _quadVbo, _quadEbo;

        // ──────────────────────────────────────────────────────────────
        // SSBO 핸들
        // ──────────────────────────────────────────────────────────────
        private uint _aabbSsbo;             // binding=0 : AABB 입력
        private uint _visibleIndexSsbo;     // binding=1 : 컬링 통과 인덱스
        private uint _drawCmdBuffer;        // binding=2 : DrawElementsIndirectCommand
                                            //             (Dispatch에서 ShaderStorage, Draw에서 DrawIndirect로 사용)
        private uint _counterSsbo;          // binding=3 : 가시 카운터
        private uint _heightMapHandleSsbo;  // binding=4 : 타일 높이맵 핸들  (TES 사용)
        private uint _normalMapHandleSsbo;  // binding=5 : 타일 법선맵 핸들  (FS 사용)
        private uint _featureMapHandleSsbo; // binding=6 : 타일 피처맵 핸들  (FS 사용)

        // Dispatch/Draw 파라미터 그룹
        private Plane[] _frustumPlanes;
        private Matrix4x4f _viewProj;
        private Matrix4x4f _view;

        // 인덱스 개수 (DrawElementsIndirectCommand.Count)
        private int _indexCount;

        public uint AabbSsbo => _aabbSsbo;
        public uint VisibleIndexSsbo => _visibleIndexSsbo;
        public uint HeightMapHandleSsbo => _heightMapHandleSsbo;
        public uint NormalMapHandleSsbo => _normalMapHandleSsbo;
        public uint FeatureMapHandleSsbo => _featureMapHandleSsbo;
        public uint DrawCmdBuffer => _drawCmdBuffer;

        /// <summary>프래그먼트 디버그 출력 모드 (배선 검증용, G-Buffer 이식 후 제거 예정)</summary>
        public TerrainRenderShader.DebugMode DebugMode { get; set; }
            = TerrainRenderShader.DebugMode.Normal;

        public TerrainGPUCuller(TerrainCullComputeShader cs, TerrainRenderShader rs) : base(cs, rs)
        {
            CreateQuadPatchVAO();
            InitBuffers();
        }

        private void CreateQuadPatchVAO()
        {
            const int divisions = 16;
            const int vertCount = divisions + 1;

            float[] verts = new float[vertCount * vertCount * 3];
            int vi = 0;
            for (int row = 0; row < vertCount; row++)
            {
                for (int col = 0; col < vertCount; col++)
                {
                    verts[vi++] = col / (float)divisions; // x
                    verts[vi++] = row / (float)divisions; // y
                    verts[vi++] = 0f;                     // z
                }
            }

            // 쿼드 패치: 셀당 4인덱스
            // TCS gl_in[0]=LB, [1]=RB, [2]=RT, [3]=LT
            uint[] indices = new uint[divisions * divisions * 4];
            int ii = 0;
            for (int row = 0; row < divisions; row++)
            {
                for (int col = 0; col < divisions; col++)
                {
                    uint lb = (uint)(row * vertCount + col);
                    uint rb = (uint)(row * vertCount + col + 1);
                    uint rt = (uint)((row + 1) * vertCount + col + 1);
                    uint lt = (uint)((row + 1) * vertCount + col);

                    indices[ii++] = lb; // [0]
                    indices[ii++] = rb; // [1]
                    indices[ii++] = rt; // [2]
                    indices[ii++] = lt; // [3]
                }
            }

            _quadVao = Gl.GenVertexArray();
            _quadVbo = Gl.GenBuffer();
            _quadEbo = Gl.GenBuffer();

            Gl.BindVertexArray(_quadVao);

            Gl.BindBuffer(BufferTarget.ArrayBuffer, _quadVbo);
            Gl.BufferData(BufferTarget.ArrayBuffer,
                (uint)(verts.Length * sizeof(float)),
                verts, BufferUsage.StaticDraw);

            Gl.BindBuffer(BufferTarget.ElementArrayBuffer, _quadEbo);
            Gl.BufferData(BufferTarget.ElementArrayBuffer,
                (uint)(indices.Length * sizeof(uint)),
                indices, BufferUsage.StaticDraw);

            Gl.EnableVertexAttribArray(0);
            Gl.VertexAttribPointer(0, 3, VertexAttribType.Float, false,
                3 * sizeof(float), IntPtr.Zero);

            Gl.BindVertexArray(0);

            _indexCount = indices.Length; // divisions² × 4 = 1024
        }

        public void SetDispatchPlanes(Plane[] frustumPlanes) => _frustumPlanes = frustumPlanes;
        public void SetViewProjMatrix(Matrix4x4f viewProj) => _viewProj = viewProj;
        public void SetViewMatrix(Matrix4x4f view) => _view = view;

        public override void Upload()
        {
            if (_data == null || _activeCount == 0) return;

            UploadToSSBO(_aabbSsbo, _data, _activeCount);
        }

        // ──────────────────────────────────────────────────────────────
        // 바인드리스 핸들 업로드
        //
        // ★ 높이맵 / 법선맵 / 피처맵 세 배열은 AABB 배열과 반드시
        //   동일한 인덱스 순서를 공유해야 한다. Vertex Shader가
        //   visibleIndices[gl_InstanceID] 로 얻은 realIdx 하나로
        //   네 배열을 모두 조회하기 때문이다.
        // ──────────────────────────────────────────────────────────────

        /// <summary>ulong[] 핸들 배열을 지정 SSBO에 업로드한다.</summary>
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

        /// <summary>타일 높이맵 핸들 업로드 (binding=4, TES에서 사용)</summary>
        public void UploadHeightMapHandles(ulong[] handles, int count)
            => UploadHandleBuffer(_heightMapHandleSsbo, handles, count);

        /// <summary>타일 법선맵 핸들 업로드 (binding=5, FS에서 사용)</summary>
        public void UploadNormalMapHandles(ulong[] handles, int count)
            => UploadHandleBuffer(_normalMapHandleSsbo, handles, count);

        /// <summary>타일 피처맵 핸들 업로드 (binding=6, FS에서 사용)</summary>
        public void UploadFeatureMapHandles(ulong[] handles, int count)
            => UploadHandleBuffer(_featureMapHandleSsbo, handles, count);

        public override void Dispatch()
        {
            if (_activeCount == 0) return;

            ResetPerFrameBuffers();  // 매 프레임 리셋

            while (Gl.GetError() != ErrorCode.NoError) { }

            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 0, _aabbSsbo);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 1, _visibleIndexSsbo);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 2, _drawCmdBuffer);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 3, _counterSsbo);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 4, _heightMapHandleSsbo);

            ComputeShader.Bind();
            ComputeShader.LoadActiveCount(_activeCount);
            ComputeShader.LoadFrustumPlanes(_frustumPlanes);
            Gl.DispatchCompute((uint)((_activeCount + 63) / 64), 1u, 1u);
            ComputeShader.Unbind();

            Gl.MemoryBarrier(MemoryBarrierMask.CommandBarrierBit | MemoryBarrierMask.ShaderStorageBarrierBit);

            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 0, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 1, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 2, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 3, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 4, 0);
        }

        public override void Draw(uint cameraUbo)
        {
            if (_activeCount == 0) return;

            RenderShader.Bind();
            RenderShader.LoadTessParams(1f, 16f, 50f, 1000f);
            RenderShader.LoadDebugMode(DebugMode);
            RenderShader.LoadColorTexcoordScaling(800.0f);
            RenderShader.LoadSlopeBlendEdges(0.35f, 0.60f);
            RenderShader.LoadFaultParams(0.0001f, 80.0f, 0.05f, 0.7f);
            RenderShader.LoadRiverEdgeDist(14);
            RenderShader.LoadIsDetailMap(true);
            RenderShader.LoadHeightThresholds(100f, 300f, 500f, 800f, 1200f);

            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 0, _aabbSsbo);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 1, _visibleIndexSsbo);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 4, _heightMapHandleSsbo);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 5, _normalMapHandleSsbo);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 6, _featureMapHandleSsbo);
            Gl.BindBufferBase(BufferTarget.UniformBuffer, 0, cameraUbo);

            Gl.PatchParameter(PatchParameterName.PatchVertices, 4);

            Gl.BindVertexArray(_quadVao);
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, _drawCmdBuffer);
            Gl.DrawElementsIndirect(PrimitiveType.Patches, DrawElementsType.UnsignedInt, IntPtr.Zero);
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, 0);
            Gl.BindVertexArray(0);

            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 0, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 1, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 4, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 5, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 6, 0);

            RenderShader.Unbind();
        }

        public override void ResetPerFrameBuffers()
        {
            unsafe
            {
                uint zero = 0u;

                // Counter SSBO 리셋 (visibleCount = 0)
                Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _counterSsbo);
                Gl.BufferSubData(BufferTarget.ShaderStorageBuffer,
                    IntPtr.Zero,
                    sizeof(uint),
                    new IntPtr(&zero));
                Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);

                // DrawElementsIndirectCommand 레이아웃:
                // [0]  Count        : uint (4B) ← 건드리지 않음 (IBO 인덱스 수 고정값)
                // [4]  InstanceCount: uint (4B) ← 여기만 0으로 리셋
                // [8]  FirstIndex   : uint (4B)
                // [12] BaseVertex   : int  (4B)
                // [16] BaseInstance : uint (4B)
                Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, _drawCmdBuffer);
                Gl.BufferSubData(BufferTarget.DrawIndirectBuffer,
                    new IntPtr(sizeof(uint)),   // offset=4 → InstanceCount
                    sizeof(uint),
                    new IntPtr(&zero));
                Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, 0);
            }
        }

        protected sealed override void InitBuffers()
        {
            CreateSSBOBuffer(ref _aabbSsbo, 0, (uint)(MaxAABBCount * Marshal.SizeOf<AABB>()), BufferUsage.DynamicDraw);
            CreateSSBOBuffer(ref _visibleIndexSsbo, 1, (uint)(MaxAABBCount * sizeof(uint)), BufferUsage.DynamicCopy);
            CreateSSBOBuffer(ref _counterSsbo, 3, sizeof(uint), BufferUsage.DynamicDraw);
            CreateSSBOBuffer(ref _heightMapHandleSsbo, 4, (uint)(MaxAABBCount * sizeof(ulong)), BufferUsage.DynamicDraw);
            CreateSSBOBuffer(ref _normalMapHandleSsbo, 5, (uint)(MaxAABBCount * sizeof(ulong)), BufferUsage.DynamicDraw);
            CreateSSBOBuffer(ref _featureMapHandleSsbo, 6, (uint)(MaxAABBCount * sizeof(ulong)), BufferUsage.DynamicDraw);

            // _indexCount 를 읽으므로 CreateQuadPatchVAO() 이후, 그리고 마지막에 호출되어야 한다.
            CreateDrawCmdBuffer(ref _drawCmdBuffer);    // binding=2, DrawIndirectBuffer
        }

        protected sealed override void CreateDrawCmdBuffer(ref uint bufferId)
        {
            bufferId = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, bufferId);

            // _indexCount = 1024 (쿼드 패치) — CreateQuadPatchVAO() 이후 호출되므로 자동 반영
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
        }

        public override void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            if (_quadVao != 0) Gl.DeleteVertexArrays(_quadVao);
            if (_quadVbo != 0) Gl.DeleteBuffers(_quadVbo);
            if (_quadEbo != 0) Gl.DeleteBuffers(_quadEbo);

            Gl.DeleteBuffers(_aabbSsbo, _visibleIndexSsbo, _drawCmdBuffer, _counterSsbo,
                             _heightMapHandleSsbo, _normalMapHandleSsbo, _featureMapHandleSsbo);
        }
    }
}