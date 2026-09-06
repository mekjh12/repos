using System;

namespace Common
{
    /// <summary>
    /// Indirect Draw 실행 방식을 정의하는 렌더 패스 전략 인터페이스.
    /// 커맨드 버퍼를 어떤 패스에서 소비할지를 캡슐화한다.
    /// <para>구현체: SingleRenderPass(단일 패스), MultiRenderPass(Shadow/GBuffer/Reflection 순차)</para>
    /// <para>흐름: BuildCommands() 완료 후 → Draw(commandSsbos, commandCounts)</para>
    /// </summary>
    public interface IGpuRenderPass : IDisposable
    {
        /// <summary>
        /// 커맨드 버퍼를 소비해 Indirect Draw를 실행한다.
        /// VAO 바인딩, 셰이더 설정, 렌더 타겟 전환은 구현체가 처리한다.
        /// </summary>
        /// <param name="commandSsbos">커맨드 버퍼 핸들 배열. IGpuCommandBuilder.CommandSsbos에서 전달.</param>
        /// <param name="commandCounts">각 버퍼의 커맨드 수. IGpuCommandBuilder.CommandCounts에서 전달.</param>
        void Draw(uint[] commandSsbos, int[] commandCounts);
    }
}