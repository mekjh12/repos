using OpenGL;
using System;

namespace Common
{
    /// <summary>
    /// GPU Driven Rendering 파이프라인 베이스 클래스.
    /// Compute Shader 컬링 → Indirect Draw 구조를 강제한다.
    /// </summary>
    /// <typeparam name="T">SSBO에 업로드할 데이터 구조체 (unmanaged)</typeparam>
    /// <typeparam name="TCompute">Compute Shader 타입</typeparam>
    /// <typeparam name="TRender">Render Shader 타입</typeparam>
    /// <remarks>
    /// 상속 시 구현 순서:
    /// <list type="number">
    ///   <item>생성자에서 base() 호출 후 InitBuffers() 실행</item>
    ///   <item>InitBuffers() — CreateSSBOBuffer, CreateDrawCmdBuffer로 버퍼 생성</item>
    ///   <item>Upload()      — ResetPerFrameBuffers() 후 UploadToSSBO() 호출</item>
    ///   <item>Dispatch()    — SSBO 바인딩 → ComputeShader 실행 → MemoryBarrier → 언바인딩</item>
    ///   <item>Draw()        — SSBO 바인딩 → RenderShader 실행 → DrawArraysIndirect → 언바인딩</item>
    ///   <item>Dispose()     — GL 버퍼만 해제 (셰이더는 외부 소유)</item>
    /// </list>
    /// </remarks>
    public abstract class GPUDrivenRendererBase<T, TCompute, TRender> : IGPUDrivenRenderer
        where T : unmanaged
        where TCompute : class, IComputeShader
        where TRender : class, IRenderShader
    {
        /// <summary>Compute Shader 인스턴스 (외부 소유 — Dispose 대상 아님)</summary>
        protected readonly TCompute ComputeShader;

        /// <summary>Render Shader 인스턴스 (외부 소유 — Dispose 대상 아님)</summary>
        protected readonly TRender RenderShader;

        /// <summary>SSBO에 업로드할 데이터 배열</summary>
        protected T[] _data;

        /// <summary>실제 사용할 데이터 개수</summary>
        protected int _activeCount;

        protected bool _disposed;

        /// <param name="computeShader">컬링용 Compute Shader</param>
        /// <param name="renderShader">렌더링용 Render Shader</param>
        protected GPUDrivenRendererBase(TCompute computeShader, TRender renderShader)
        {
            ComputeShader = computeShader ?? throw new ArgumentNullException(nameof(computeShader));
            RenderShader = renderShader ?? throw new ArgumentNullException(nameof(renderShader));
        }

        /// <summary>SSBO 및 DrawCommand 버퍼를 생성하고 초기화합니다. 생성자에서 호출하세요.</summary>
        protected abstract unsafe void InitBuffers();

        /// <summary>SSBO에 데이터를 업로드합니다. Upload() 내부에서 ResetPerFrameBuffers()를 호출하세요.</summary>
        public abstract void Upload();

        /// <summary>매 프레임 카운터와 DrawCommand를 초기화합니다. Upload() 시작 시 호출하세요.</summary>
        public abstract void ResetPerFrameBuffers();

        /// <summary>Compute Shader로 컬링을 실행합니다.</summary>
        public abstract void Dispatch();

        /// <summary>Indirect Draw를 실행합니다.</summary>
        public abstract void Draw(uint cameraUbo);

        /// <summary>GPU 리소스를 해제합니다. 셰이더는 외부 소유이므로 해제하지 않습니다.</summary>
        public abstract void Dispose();

        /// <summary>
        /// DrawArraysIndirectCommand 버퍼를 생성합니다.
        /// DrawIndirectBuffer와 ShaderStorageBuffer 양쪽으로 사용됩니다.
        /// </summary>
        /// <param name="bufferId">생성된 버퍼 핸들 (출력)</param>
        protected abstract unsafe void CreateDrawCmdBuffer(ref uint bufferId);
        /// <summary>
        /// SSBO에 업로드할 데이터를 설정합니다.
        /// Upload() 호출 전에 반드시 실행하세요.
        /// </summary>
        /// <param name="data">업로드할 데이터 배열</param>
        /// <param name="activeCount">실제 사용할 데이터 개수</param>
        public void SetData(T[] data, int activeCount)
        {
            _data = data;
            _activeCount = activeCount;
        }

        /// <summary>
        /// 데이터 배열을 지정한 SSBO에 업로드합니다.
        /// </summary>
        /// <param name="ssbo">대상 SSBO 핸들</param>
        /// <param name="data">업로드할 데이터 배열</param>
        /// <param name="count">업로드할 데이터 개수</param>
        protected unsafe void UploadToSSBO(uint ssbo, T[] data, int count)
        {
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, ssbo);
            fixed (T* ptr = data)
            {
                Gl.BufferSubData(BufferTarget.ShaderStorageBuffer,
                    IntPtr.Zero,
                    (uint)(count * sizeof(T)),
                    (IntPtr)ptr);
            }
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
        }

        /// <summary>
        /// SSBO 버퍼를 생성하고 지정한 binding 포인트에 바인딩합니다.
        /// </summary>
        /// <param name="bufferId">생성된 버퍼 핸들 (출력)</param>
        /// <param name="bufferBindingIndex">SSBO binding 포인트</param>
        /// <param name="size">버퍼 크기 (bytes)</param>
        /// <param name="usage">버퍼 사용 힌트</param>
        protected void CreateSSBOBuffer(ref uint bufferId, uint bufferBindingIndex, uint size, BufferUsage usage = BufferUsage.DynamicDraw)
        {
            bufferId = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, bufferId);
            Gl.BufferData(BufferTarget.ShaderStorageBuffer, size, IntPtr.Zero, usage);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, bufferBindingIndex, bufferId);
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
        }

    }
}