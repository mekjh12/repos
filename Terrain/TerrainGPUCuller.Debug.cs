using OpenGL;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Terrain
{
    public partial class TerrainGPUCuller
    {
        private uint _quadVao;
        private uint _quadVbo;

        private void _zDEBUG_CreateQuadVAO()
        {
            // 0~1 범위 XY 플랫 쿼드 (삼각형 2개, 6버텍스)
            float[] verts = {
                0f, 0f, 0f,
                0.98f, 0f, 0f,
                0.98f, 0.98f, 0f,
                0f, 0f, 0f,
                0.98f, 0.98f, 0f,
                0f, 0.98f, 0f,
            };

            _quadVao = Gl.GenVertexArray();
            _quadVbo = Gl.GenBuffer();

            Gl.BindVertexArray(_quadVao);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, _quadVbo);
            Gl.BufferData(BufferTarget.ArrayBuffer,
                (uint)(verts.Length * sizeof(float)),
                verts, BufferUsage.StaticDraw);

            Gl.EnableVertexAttribArray(0);
            Gl.VertexAttribPointer(0, 3, VertexAttribType.Float, false, 3 * sizeof(float), IntPtr.Zero);

            Gl.BindVertexArray(0);
        }

        /// <summary>
        /// Compute Shader 실행 후 visibleCount와 visibleIndices를 CPU로 읽어와 콘솔에 출력합니다.
        /// DispatchComputeShader() 이후, Render() 이전에 호출하세요.
        /// ⚠️ GPU→CPU 동기 읽기가 발생하므로 디버그 전용으로만 사용하세요.
        /// </summary>
        public unsafe void _zDEBUG_PrintVisibleIndices()
		{
			// 잔여 GL 에러 전부 소비
			while (Gl.GetError() != ErrorCode.NoError) { }

			Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
			Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, 0);

			// ── visibleCount 읽기 ───────────────────────────────────────
			uint visibleCount = 0;
			{
				Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _counterSsbo);
				if (Gl.GetError() != ErrorCode.NoError)
				{
					Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
					return;
				}

				IntPtr ptr = Gl.MapBufferRange(
					BufferTarget.ShaderStorageBuffer,
					IntPtr.Zero, sizeof(uint),
					BufferAccessMask.MapReadBit);

				if (ptr == IntPtr.Zero)
				{
					Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
					return;
				}

				visibleCount = *(uint*)ptr;
				Gl.UnmapBuffer(BufferTarget.ShaderStorageBuffer);
				Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
			}

			Console.WriteLine($"[GPUCuller] visibleCount = {visibleCount}");
			if (visibleCount == 0) return;

			uint safeCount = Math.Min(visibleCount, (uint)MaxAABBCount);

			// ── visibleIndices 읽기 ─────────────────────────────────────
			{
				Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _visibleIndexSsbo);
				if (Gl.GetError() != ErrorCode.NoError)
				{
					Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
					return;
				}

				IntPtr ptr = Gl.MapBufferRange(
					BufferTarget.ShaderStorageBuffer,
					IntPtr.Zero, (uint)(safeCount * sizeof(uint)),
					BufferAccessMask.MapReadBit);

				if (ptr == IntPtr.Zero)
				{
					Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
					return;
				}

				uint* indices = (uint*)ptr;
				var sb = new System.Text.StringBuilder();
				sb.Append($"[GPUCuller] indices({safeCount}): ");
				for (uint i = 0; i < safeCount; i++)
				{
					sb.Append(indices[i]);
					if (i < safeCount - 1) sb.Append(", ");
				}
				Gl.UnmapBuffer(BufferTarget.ShaderStorageBuffer);
				Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);

				Console.WriteLine(sb.ToString());
			}

			// ── DrawCmd 확인 ────────────────────────────────────────────
			{
				Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, _drawCmdBuffer);

				IntPtr ptr = Gl.MapBufferRange(
					BufferTarget.DrawIndirectBuffer,
					IntPtr.Zero, sizeof(uint) * 2,
					BufferAccessMask.MapReadBit);

				if (ptr != IntPtr.Zero)
				{
					uint* d = (uint*)ptr;
					Console.WriteLine($"[GPUCuller] DrawCmd Count={d[0]}, InstanceCount={d[1]}");
					Gl.UnmapBuffer(BufferTarget.DrawIndirectBuffer);
				}
				Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, 0);
			}
		}

		/// <summary>
		/// GPU 컬링 결과(visibleCount + visibleIndices)를 CPU로 읽어옵니다.
		/// DispatchComputeShader() 이후 호출해야 합니다.
		/// ⚠️ GPU→CPU 동기 읽기 - 디버그 전용
		/// </summary>
		/// <param name="visibleIndices">가시 인덱스 배열 (출력)</param>
		/// <returns>가시 타일 수 (0이면 readback 실패)</returns>
		public unsafe int _zDEBUG_ReadBackVisibleIndices(out uint[] visibleIndices)
		{
			visibleIndices = Array.Empty<uint>();

			// ── 1. visibleCount 읽기 ───────────────────────────────────────
			uint visibleCount = 0;
			{
				Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _counterSsbo);
				IntPtr ptr = Gl.MapBufferRange(
					BufferTarget.ShaderStorageBuffer,
					IntPtr.Zero, sizeof(uint),
					BufferAccessMask.MapReadBit);

				if (ptr == IntPtr.Zero)
				{
					Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
					return 0;
				}

				visibleCount = *(uint*)ptr;
				Gl.UnmapBuffer(BufferTarget.ShaderStorageBuffer);
				Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
			}

			if (visibleCount == 0) return 0;

			uint safeCount = Math.Min(visibleCount, (uint)MaxAABBCount);

			// ── 2. visibleIndices 읽기 ─────────────────────────────────────
			{
				Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _visibleIndexSsbo);
				IntPtr ptr = Gl.MapBufferRange(
					BufferTarget.ShaderStorageBuffer,
					IntPtr.Zero, (uint)(safeCount * sizeof(uint)),
					BufferAccessMask.MapReadBit);

				if (ptr == IntPtr.Zero)
				{
					Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
					return 0;
				}

				uint* raw = (uint*)ptr;
				visibleIndices = new uint[safeCount];
				for (uint i = 0; i < safeCount; i++)
					visibleIndices[i] = raw[i];

				Gl.UnmapBuffer(BufferTarget.ShaderStorageBuffer);
				Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
			}
            return (int)safeCount;
		}
	}
}
