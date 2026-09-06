using OpenGL;
using System;

namespace Common
{
    /// <summary>
    /// 단일 렌더 패스에서 Indirect Draw를 실행하는 IGpuRenderPass 구현체.
    /// VAO[i]와 CommandSsbo[i]를 1:1 대응하여 glMultiDrawElementsIndirect를 호출한다.
    /// </summary>
    public class SingleRenderPass : IGpuRenderPass
    {
        // ─────────────────────────────────────────────
        // 렌더링 리소스
        // ─────────────────────────────────────────────

        /// <summary>
        /// VAO 핸들 배열. CommandSsbos[i]의 커맨드는 _vaos[i]를 기준으로 그린다.
        /// </summary>
        private readonly uint[] _vaos;

        /// <summary>
        /// 인덱스 버퍼 타입. 기본값: UnsignedInt
        /// </summary>
        private readonly DrawElementsType _indexType;

        // ─────────────────────────────────────────────
        // 생성자
        // ─────────────────────────────────────────────

        /// <summary>
        /// 단일 렌더 패스를 초기화한다.
        /// </summary>
        /// <param name="vaos">VAO 핸들 배열. 커맨드 SSBO 배열과 길이가 일치해야 한다.</param>
        /// <param name="indexType">인덱스 버퍼 타입. 기본값: UnsignedInt</param>
        public SingleRenderPass(
            uint[] vaos,
            DrawElementsType indexType = DrawElementsType.UnsignedInt)
        {
            _vaos = vaos;
            _indexType = indexType;
        }

        // ─────────────────────────────────────────────
        // IGpuRenderPass 구현
        // ─────────────────────────────────────────────

        /// <inheritdoc/>
        /// <remarks>
        /// commandSsbos[i]를 DrawIndirectBuffer에 바인딩하고 _vaos[i]로 glMultiDrawElementsIndirect 호출.
        /// 전제: RunComputePass()의 MemoryBarrier(CommandBarrierBit)가 완료된 상태여야 한다.
        /// </remarks>
        public void Draw(uint[] commandSsbos, int[] commandCounts)
        {
            for (int i = 0; i < _vaos.Length; i++)
            {
                Gl.BindVertexArray(_vaos[i]);
                Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, commandSsbos[i]);

                Gl.MultiDrawElementsIndirect(
                    PrimitiveType.Triangles,
                    _indexType,
                    IntPtr.Zero,
                    commandCounts[i],
                    0);         // stride=0 → 커맨드가 밀집 배열임을 의미
            }

            Gl.BindVertexArray(0);
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, 0);
        }

        /// <inheritdoc/>
        /// <remarks>VAO는 외부 소유이므로 여기서 해제하지 않는다.</remarks>
        public void Dispose() { }
    }
}