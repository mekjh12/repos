using Common;
using Occlusion;
using OpenGL;
using System;

namespace Terrain
{
    /// <summary>
    /// HiZ(Hierarchical-Z) 오클루전 컬링 커맨드 빌더.
    /// 이전 프레임의 HiZ 깊이 피라미드로 AABB를 판정하고 가려진 오브젝트의 InstanceCount를 0으로 마스킹한다.
    /// <para>SSBO 바인딩: binding 0=AABB, binding 1~N=커맨드 배열</para>
    /// <para>텍스처 유닛: Texture0~N=HiZ 밉맵 레벨별 깊이 텍스처</para>
    /// </summary>
    public class GpuHiZCommandBuilder : CullingCommandBuilder
    {
        // ─────────────────────────────────────────────
        // HiZ 전용 리소스
        // ─────────────────────────────────────────────

        /// <summary>
        /// 이전 프레임의 HiZ 깊이 피라미드. AABB의 최대 Z값과 해당 밉맵 레벨 깊이를 비교하는 데 사용.
        /// </summary>
        private readonly HierarchyZBuffer _hiZBuffer;

        /// <summary>
        /// HiZ 컬링 전용 Compute Shader 래퍼. VP 행렬, HiZ 텍스처, AABB SSBO 바인딩 담당.
        /// </summary>
        private HiZCullComputeShader _shader;

        // ─────────────────────────────────────────────
        // 생성자
        // ─────────────────────────────────────────────

        /// <summary>
        /// HiZ 컬링 커맨드 빌더를 초기화한다.
        /// </summary>
        /// <param name="hiZBuffer">이전 프레임의 HiZ 깊이 피라미드 버퍼</param>
        /// <param name="objectCount">컬링 대상 오브젝트 수</param>
        /// <param name="commandCounts">VAO 그룹별 커맨드 수 배열. 예: [9, 28, 3, 3, 3, 3]</param>
        public GpuHiZCommandBuilder(HierarchyZBuffer hiZBuffer, int objectCount, int[] commandCounts) : base(objectCount, commandCounts)
        {
            _hiZBuffer = hiZBuffer;
        }

        // ─────────────────────────────────────────────
        // 초기화
        // ─────────────────────────────────────────────

        /// <inheritdoc/>
        protected override void InitComputeShader()
        {
            _shader = new HiZCullComputeShader(StrRes.PROJECT_PATH);
        }

        // ─────────────────────────────────────────────
        // IGpuCommandBuilder 구현
        // ─────────────────────────────────────────────

        /// <inheritdoc/>
        /// <remarks>
        /// 바인딩 순서: Shader 활성화 → VP 유니폼 → HiZ 텍스처(Texture0~N) → AABB SSBO(binding 0) → 커맨드 SSBO(binding 1~N)
        /// </remarks>
        public override void Bind(Matrix4x4f vp, Matrix4x4f view)
        {
            _shader.Bind();

            // ── 공통 유니폼 ──
            _shader.LoadVP(vp);
            _shader.LoadObjectCount(ObjectCount);

            // ── HiZ 텍스처: 바인딩은 빌더가, 샘플러 인덱스만 셰이더에 업로드 ──
            for (int i = 0; i < _hiZBuffer.Levels; i++)
            {
                Gl.ActiveTexture(TextureUnit.Texture0 + i);
                Gl.BindTexture(TextureTarget.Texture2d, _hiZBuffer.HiZTexture[i]);
            }
            _shader.LoadHZBParams(_hiZBuffer.Levels, _hiZBuffer.Width, _hiZBuffer.Height);
            _shader.LoadHZBSamplers(_hiZBuffer.Levels);

            // ── SSBO 바인딩 ──
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 0, AabbSsbo);
            for (int i = 0; i < CommandSsbos.Length; i++)
                Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, (uint)(i + 1), CommandSsbos[i]);
        }

        /// <inheritdoc/>
        public override void Dispatch()
        {
            uint groups = (uint)((ObjectCount + WorkGroupSize - 1) / WorkGroupSize);
            Gl.DispatchCompute(groups, 1, 1);
            _shader.Unbind();
        }

        /// <inheritdoc/>
        /// <remarks>
        /// CPU에서 AABB 배열을 조합해 AabbSsbo에 BufferSubData로 부분 업로드.
        /// 구체적인 AABB 수집 로직은 CollectAabbs()에서 override.
        /// </remarks>
        public override void UpdateSourceData()
        {
            var aabbs = CollectAabbs();

            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, AabbSsbo);
            Gl.BufferSubData(
                BufferTarget.ShaderStorageBuffer,
                IntPtr.Zero,
                (uint)(aabbs.Length * AabbStride),
                aabbs);
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
        }

        /// <summary>
        /// 씬에서 AABB 배열을 수집한다. 하위 클래스에서 override해 씬 매니저에 접근한다.
        /// 반환 배열 길이는 반드시 ObjectCount와 일치해야 한다.
        /// </summary>
        /// <returns>std430 레이아웃 AABB 배열. 각 원소: vec4 min(xyz+패딩), vec4 max(xyz+패딩)</returns>
        protected virtual float[] CollectAabbs()
        {
            // 기본 구현: 하위 클래스에서 override
            // 예: TerrainHiZCommandBuilder에서 StreamingManager 접근
            return new float[ObjectCount * AabbStride / sizeof(float)];
        }

        /// <inheritdoc/>
        public override void Dispose()
        {
            base.Dispose();
            _shader?.Dispose();
        }
    }
}