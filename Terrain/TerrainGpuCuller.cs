using Common;
using OpenGL;
using System;
using System.Runtime.InteropServices;

namespace Terrain
{
    public partial class TerrainGPUCuller : 
        GPUDrivenRendererBase<TerrainGPUCuller.AABB, TerrainCullComputeShader, TerrainTessellationShader>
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
        private struct DrawArraysIndirectCommand
        {
            /// <summary>
            /// 드로우 콜에서 렌더링할 버텍스의 총 수.
            /// <c>glDrawArraysIndirect</c>의 <c>count</c> 파라미터에 해당한다.
            /// </summary>
            public uint Count;

            /// <summary>
            /// 렌더링할 인스턴스 수.
            /// Compute Shader가 컬링 결과에 따라 직접 채워 넣으며,
            /// 0이면 해당 드로우 콜은 GPU에서 자동으로 스킵된다.
            /// </summary>
            public uint InstanceCount;

            /// <summary>
            /// 버텍스 버퍼에서 읽기 시작할 첫 번째 버텍스의 인덱스(오프셋).
            /// 일반적으로 0이지만, 하나의 VBO에 여러 메시를 패킹할 때 사용한다.
            /// </summary>
            public uint First;

            /// <summary>
            /// 인스턴스 데이터 버퍼에서 읽기 시작할 첫 번째 인스턴스의 인덱스.
            /// <c>gl_InstanceID</c>에 더해져 셰이더 내 인스턴스 식별에 사용된다.
            /// </summary>
            public uint BaseInstance;
        }

        // SSBO 핸들
        private uint _aabbSsbo;             // binding=0 : AABB 입력
        private uint _visibleIndexSsbo;     // binding=1 : 컬링 통과 인덱스
        private uint _drawCmdBuffer;        // binding=2 : DrawArraysIndirectCommand (Dispatch에서 ShaderStorage, Draw에서 DrawIndirect로 사용)
        private uint _counterSsbo;          // binding=3 : 가시 카운터
        private uint _heightMapHandleSsbo;  // binding=4 : 

        // Dispatch/Draw 파라미터 그룹
        private Plane[] _frustumPlanes;
        private Matrix4x4f _viewProj;

        public uint AabbSsbo => _aabbSsbo;
        public uint VisibleIndexSsbo => _visibleIndexSsbo;
        public uint HeightMapHandleSsbo => _heightMapHandleSsbo;
        public uint DrawCmdBuffer => _drawCmdBuffer;

        public TerrainGPUCuller (TerrainCullComputeShader computeShader, TerrainTessellationShader renderShader)
            : base(computeShader, renderShader)
        {
            InitBuffers();
        }

        public void SetDispatchPlanes(Plane[] frustumPlanes) => _frustumPlanes = frustumPlanes;
        public void SetViewProjMatrix(Matrix4x4f viewProj) => _viewProj = viewProj;

        public override void Upload()
        {
            if (_data == null || _activeCount == 0) return;

            ResetPerFrameBuffers();
            UploadToSSBO(_aabbSsbo, _data, _activeCount);
        }

        /// <summary>
        /// 핸들 업로드 메서드 추가
        /// </summary>
        /// <param name="handles"></param>
        /// <param name="count"></param>
        public void UploadHeightMapHandles(ulong[] handles, int count)
        {
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _heightMapHandleSsbo);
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

        public override void Dispatch()
        {
            if (_activeCount == 0) return;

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

        public override void Draw()
        {
            if (_activeCount == 0) return;

            if (_quadVao == 0) _zDEBUG_CreateQuadVAO();

            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 0, _aabbSsbo);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 1, _visibleIndexSsbo);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 4, _heightMapHandleSsbo);

            RenderShader.Bind();


            RenderShader.Unbind();

            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 0, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 1, 0);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 4, 0);
        }

        public override void ResetPerFrameBuffers()
        {
            unsafe
            {
                uint zero = 0u;

                Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _counterSsbo);
                Gl.BufferSubData(BufferTarget.ShaderStorageBuffer, IntPtr.Zero, sizeof(uint), new IntPtr(&zero));
                Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);

                // DrawIndirectBuffer 타깃으로만 접근 — offset=4(InstanceCount)만 초기화
                Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, _drawCmdBuffer);
                Gl.BufferSubData(BufferTarget.DrawIndirectBuffer, new IntPtr(sizeof(uint)), sizeof(uint), new IntPtr(&zero));
                Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, 0);
            }
        }

        protected sealed override void InitBuffers()
        {
            CreateSSBOBuffer(ref _aabbSsbo, 0, (uint)(MaxAABBCount * Marshal.SizeOf<AABB>()), BufferUsage.DynamicDraw);
            CreateSSBOBuffer(ref _visibleIndexSsbo, 1, (uint)(MaxAABBCount * sizeof(uint)), BufferUsage.DynamicCopy);
            CreateSSBOBuffer(ref _counterSsbo, 3, sizeof(uint), BufferUsage.DynamicDraw);
            CreateSSBOBuffer(ref _heightMapHandleSsbo, 4, (uint)(MaxAABBCount * sizeof(ulong)), BufferUsage.DynamicDraw);
            CreateDrawCmdBuffer(ref _drawCmdBuffer);    // binding=2, DrawIndirectBuffer, DrawArraysIndirectCommand
        }

        protected sealed override void CreateDrawCmdBuffer(ref uint bufferId)
        {
            bufferId = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, bufferId);

            var cmd = new DrawArraysIndirectCommand { Count = 6 };
            int size = Marshal.SizeOf<DrawArraysIndirectCommand>();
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

            Gl.DeleteBuffers(_aabbSsbo, _visibleIndexSsbo, _drawCmdBuffer, _counterSsbo, _heightMapHandleSsbo);
        }
    }
}