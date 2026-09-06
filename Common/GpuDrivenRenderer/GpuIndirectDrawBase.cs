using OpenGL;
using System;

namespace Common
{
    /// <summary>
    /// Compute Shader + Indirect Draw 파이프라인의 추상 기반 클래스.
    /// ComputePass(커맨드 생성)와 RenderPass(드로우)를 조립해 파이프라인을 구성한다.
    /// <para>활용 패턴: GPU 컬링 / 인스턴싱 / LOD / 오브젝트 스트리밍 / 멀티 패스 렌더링</para>
    /// <para>매 프레임 흐름: UpdateSourceData() → RunComputePass(vp, view) → RunRenderPass()</para>
    /// </summary>
    public abstract class GpuIndirectDrawBase : IDisposable
    {
        /// <summary>
        /// Compute Shader 패스 전략. 하위 클래스 생성자에서 반드시 초기화.
        /// </summary>
        protected IGpuComputePass ComputePass { get; set; }

        /// <summary>
        /// 렌더 패스 전략. 하위 클래스 생성자에서 반드시 초기화.
        /// </summary>
        protected IGpuRenderPass RenderPass { get; set; }

        // ─────────────────────────────────────────────────────────
        // 공통 고정 흐름
        // ─────────────────────────────────────────────────────────

        /// <summary>
        /// AABB, 인스턴스 행렬 등 GPU 데이터를 갱신한다. 변경 없는 프레임은 생략 가능.
        /// </summary>
        public virtual void UpdateSourceData()
        {
            ComputePass.UpdateSourceData();
        }

        /// <summary>
        /// Compute Shader 패스 전체를 실행한다. (바인딩 → Dispatch → MemoryBarrier)
        /// <para>주의: MemoryBarrier는 여기서만 호출. Dispatch() 안에서 호출하지 말 것.</para>
        /// </summary>
        public void RunComputePass(Matrix4x4f vp, Matrix4x4f view)
        {
            ComputePass.Bind(vp, view);
            ComputePass.Dispatch();
            // Compute Shader 쓰기 → Indirect Draw 읽기 동기화
            // 이 위치에서만 호출하며, Builder/Pass 구현체에서 중복 호출 금지
            Gl.MemoryBarrier(MemoryBarrierMask.CommandBarrierBit);
        }

        /// <summary>
        /// 커맨드 버퍼를 RenderPass에 전달해 단일 또는 멀티 패스 렌더링을 실행한다.
        /// <para>반드시 RunComputePass() 이후에 호출할 것.</para>
        /// </summary>
        public void RunRenderPass()
        {
            RenderPass.Draw(
                ComputePass.CommandSsbos,
                ComputePass.CommandCounts);
        }

        /// <summary>
        /// 커맨드 버퍼를 전체 렌더링 상태로 리셋한다.
        /// <para>RunComputePass()를 건너뛰는 프레임에서 이전 컬링 결과가 남지 않도록 호출.</para>
        /// </summary>
        public virtual void ResetCommands()
        {
            ComputePass.Reset();
        }

        /// <summary>
        /// ComputePass와 RenderPass의 GPU 리소스를 해제한다.
        /// <para>하위 클래스에서 override 시 base.Dispose() 반드시 호출. GL 컨텍스트 유효 상태에서 호출.</para>
        /// </summary>
        public void Dispose()
        {
            DisposeManagedResources();   // 하위 클래스 강제 구현
            ComputePass?.Dispose();
            RenderPass?.Dispose();
        }

        // ─────────────────────────────────────────────────────────
        // 하위 클래스 강제 구현
        // ─────────────────────────────────────────────────────────

        /// <summary>
        /// ComputePass를 생성하고 초기화한다. 생성자에서 호출.
        /// </summary>
        protected abstract void InitComputePass();

        /// <summary>
        /// RenderPass를 생성하고 초기화한다. 생성자에서 호출.
        /// </summary>
        protected abstract void InitRenderPass();

        /// <summary>
        /// 하위 클래스 고유 GPU 리소스를 해제한다.
        /// </summary>
        protected abstract void DisposeManagedResources();

    }
}