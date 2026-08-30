using OpenGL;

namespace Common
{
    /// <summary>
    /// Compute Shader + Indirect Draw 범용 기반 클래스
    /// HiZ, 프러스텀 등 컬링 방식과 무관한 공통 흐름을 담당
    /// 
    /// 하위 클래스(예):
    ///   GpuHiZCullerBase      : HiZ 컬링
    ///   GpuFrustumCullerBase  : 프러스텀 컬링
    /// </summary>
    public abstract class GpuIndirectDrawBase : IGpuCullable
    {
        // SSBO
        protected uint _aabbSsbo;
        protected uint[] _commandSsbos;

        // 공통 초기화
        protected abstract void InitAABBSsbo();
        protected abstract void InitCommandSsbos();
        protected abstract void InitComputeShader();

        // Compute 실행
        protected abstract void BindComputeShader(Matrix4x4f vp, Matrix4x4f view);
        protected abstract void DispatchCompute();

        // 외부 인터페이스
        public abstract void UpdateAABBs();
        public abstract void DrawAll();

        /// <summary>
        /// Compute 실행 → MemoryBarrier 흐름 고정
        /// MemoryBarrier는 여기서만 호출, 하위 클래스 중복 호출 금지
        /// </summary>
        public void Cull(Matrix4x4f vp, Matrix4x4f view)
        {
            BindComputeShader(vp, view);
            DispatchCompute();
            Gl.MemoryBarrier(MemoryBarrierMask.CommandBarrierBit);
        }

        public virtual void Dispose()
        {
            if (_aabbSsbo != 0) Gl.DeleteBuffers(_aabbSsbo);
            if (_commandSsbos != null)
                foreach (var ssbo in _commandSsbos)
                    if (ssbo != 0) Gl.DeleteBuffers(ssbo);
        }
    }
}
