using Common;
using OpenGL;
using System;

namespace Common
{
    /// <summary>
    /// GPU 컬링 Compute 패스 추상 클래스.
    /// AABB SSBO 관리, 커맨드 버퍼 초기화·리셋 등 컬링 공통 인프라를 제공한다.
    /// <para>구현체 예시</para>
    /// <para>GpuHiZComputePass(HiZ 오클루전)</para>
    /// <para>GpuFrustumComputePass(프러스텀)</para>
    /// </summary>
    public abstract class CullingComputePass : IGpuComputePass
    {
        // ─────────────────────────────────────────────
        // IGpuComputePass 구현
        // ─────────────────────────────────────────────

        /// <inheritdoc/>
        public uint[] CommandSsbos { get; protected set; }

        /// <inheritdoc/>
        public int[] CommandCounts { get; protected set; }

        // ─────────────────────────────────────────────
        // 컬링 공통 SSBO
        // ─────────────────────────────────────────────

        /// <summary>
        /// 오브젝트별 AABB SSBO 핸들. Compute Shader binding 0.
        /// 레이아웃: struct AABB { vec4 min; vec4 max; } 배열 (std430)
        /// </summary>
        protected uint AabbSsbo;

        /// <summary>
        /// 컬링 대상 오브젝트 수. 워크그룹 수 계산에 사용.
        /// </summary>
        protected readonly int ObjectCount;

        /// <summary>
        /// 워크그룹당 오브젝트 수. 셰이더의 local_size_x와 일치해야 한다.
        /// </summary>
        protected virtual int WorkGroupSize => 64;

        // ─────────────────────────────────────────────
        // 생성자
        // ─────────────────────────────────────────────

        /// <summary>
        /// 컬링 공통 인프라를 초기화한다. (AABB SSBO → 커맨드 SSBO → Compute Shader 순)
        /// </summary>
        /// <param name="objectCount">컬링 대상 오브젝트 수</param>
        /// <param name="commandCounts">VAO 그룹별 커맨드 수 배열. 인덱스별로 고해상도/저해상도 등을 분리.</param>
        protected CullingComputePass(int objectCount, int[] commandCounts)
        {
            ObjectCount = objectCount;
            CommandCounts = commandCounts;

            InitAabbSsbo();
            InitCommandSsbos();
            InitComputeShader();
        }

        // ─────────────────────────────────────────────
        // 초기화 추상 메서드
        // ─────────────────────────────────────────────

        /// <summary>
        /// 컬링 방식별 Compute Shader를 컴파일·링크한다.
        /// </summary>
        protected abstract void InitComputeShader();

        // ─────────────────────────────────────────────
        // IGpuComputePass 추상 메서드
        // ─────────────────────────────────────────────

        /// <inheritdoc/>
        /// <remarks>
        /// Compute Shader 활성화 후 VP·View 행렬 유니폼, AABB SSBO(binding 0), 커맨드 SSBO(binding 1~N) 바인딩.
        /// 주의: MemoryBarrier는 여기서 호출하지 말 것.
        /// </remarks>
        public abstract void Bind(Matrix4x4f vp, Matrix4x4f view);

        /// <inheritdoc/>
        /// <remarks>
        /// 워크그룹 수: (ObjectCount + WorkGroupSize - 1) / WorkGroupSize
        /// MemoryBarrier는 RunComputePass()가 담당.
        /// </remarks>
        public abstract void Dispatch();

        /// <inheritdoc/>
        public abstract void UpdateSourceData();

        // ─────────────────────────────────────────────
        // 공통 초기화 구현
        // ─────────────────────────────────────────────

        /// <summary>
        /// AABB SSBO 생성 및 ObjectCount만큼 공간 예약. 실제 데이터는 UpdateSourceData()에서 업로드.
        /// </summary>
        private void InitAabbSsbo()
        {
            AabbSsbo = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, AabbSsbo);
            Gl.BufferData(
                BufferTarget.ShaderStorageBuffer,
                (uint)(ObjectCount * AabbStride),
                IntPtr.Zero,
                BufferUsage.DynamicDraw);
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
        }

        /// <summary>
        /// 커맨드 SSBO 배열 생성 및 CommandCounts에 맞춰 공간 예약. 초기값은 Reset()에서 채움.
        /// </summary>
        private void InitCommandSsbos()
        {
            CommandSsbos = new uint[CommandCounts.Length];
            Gl.GenBuffers(CommandSsbos);

            for (int i = 0; i < CommandCounts.Length; i++)
            {
                Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, CommandSsbos[i]);
                Gl.BufferData(
                    BufferTarget.DrawIndirectBuffer,
                    (uint)(CommandCounts[i] * CommandStride),
                    IntPtr.Zero,
                    BufferUsage.DynamicDraw);
            }
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, 0);

            // 생성 직후 전체 렌더링 상태로 초기화
            Reset();
        }

        // ─────────────────────────────────────────────
        // 공통 구현 메서드
        // ─────────────────────────────────────────────

        /// <inheritdoc/>
        /// <remarks>
        /// 모든 커맨드의 InstanceCount를 1로 복원. 커맨드 구조체가 다를 경우 override.
        /// </remarks>
        public virtual void Reset()
        {
            // InstanceCount 오프셋(4bytes)만 1로 패치
            // DrawElementsIndirectCommand: Count(4) | InstanceCount(4) | ...
            for (int i = 0; i < CommandSsbos.Length; i++)
            {
                Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, CommandSsbos[i]);
                for (int j = 0; j < CommandCounts[i]; j++)
                {
                    int offset = j * CommandStride + sizeof(uint); // InstanceCount 위치
                    uint one = 1u;
                    Gl.BufferSubData(
                        BufferTarget.DrawIndirectBuffer,
                        (IntPtr)offset,
                        sizeof(uint),
                        one);
                }
            }
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, 0);
        }

        /// <inheritdoc/>
        public virtual void Dispose()
        {
            if (AabbSsbo != 0)
                Gl.DeleteBuffers(AabbSsbo);

            if (CommandSsbos != null)
                foreach (var ssbo in CommandSsbos)
                    if (ssbo != 0) Gl.DeleteBuffers(ssbo);
        }

        // ─────────────────────────────────────────────
        // 크기 상수 (하위 클래스에서 override 가능)
        // ─────────────────────────────────────────────

        /// <summary>
        /// AABB 구조체 1개 크기. 기본값: vec4 × 2 = 32bytes (std430). 구조체가 다를 경우 override.
        /// </summary>
        protected virtual int AabbStride => 32;

        /// <summary>
        /// Indirect Draw 커맨드 구조체 1개 크기. 기본값: glDrawElementsIndirectCommand = 20bytes.
        /// glDrawArraysIndirectCommand(16bytes) 사용 시 override.
        /// </summary>
        protected virtual int CommandStride => 20;
    }
}