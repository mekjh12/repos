using OpenGL;
using System;

namespace Common
{
    /// <summary>
    /// Compute Shader 패스를 정의하는 전략 인터페이스.
    /// 구현체 교체로 컬링/인스턴싱/LOD/스트리밍 방식을 런타임에 전환할 수 있다.
    /// <para>구현체: CullingComputePass, InstancingComputePass, LodComputePass, StreamingComputePass</para>
    /// <para>흐름: UpdateSourceData() → Bind(vp, view) → Dispatch() → MemoryBarrier는 RunComputePass()가 처리</para>
    /// </summary>
    public interface IGpuComputePass : IDisposable
    {
        /// <summary>
        /// 커맨드 SSBO 핸들 배열. RenderPass에 전달된다.
        /// </summary>
        uint[] CommandSsbos { get; }

        /// <summary>
        /// 각 SSBO의 커맨드 수. CommandSsbos[i]와 1:1 대응.
        /// </summary>
        int[] CommandCounts { get; }

        /// <summary>
        /// Compute Shader 활성화 및 유니폼·SSBO 바인딩. Dispatch() 직전 호출.
        /// </summary>
        void Bind(Matrix4x4f vp, Matrix4x4f view);

        /// <summary>
        /// GPU에 Compute 작업 제출.
        /// 주의: MemoryBarrier는 RunComputePass()가 담당하므로 여기서 호출하지 말 것.
        /// </summary>
        void Dispatch();

        /// <summary>
        /// 커맨드 버퍼를 전체 렌더링 상태로 리셋. 컬링 건너뛰는 프레임 전에 호출.
        /// </summary>
        void Reset();

        /// <summary>
        /// AABB, 인스턴스 행렬 등 GPU 데이터 갱신. 매 프레임 또는 변경 시 호출.
        /// </summary>
        void UpdateSourceData();
    }
}