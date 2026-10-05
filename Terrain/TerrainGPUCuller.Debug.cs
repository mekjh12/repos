using Camera3d;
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
        public void _zDEBUG_Draw_AABB(uint cameraUbo, uint quadVao)
        {
            // 디버그 오버레이 Draw
            Gl.Enable(EnableCap.Blend);
            Gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);

            _terrainCellShader.Bind();
            _terrainCellShader.LoadUseCellHiZCulling(_useCellHiZCulling);
            _terrainCellShader.LoadMinTile(_minTileX, _minTileY);
            _terrainCellShader.LoadViewProj(_camera.VPMatrix);
            _terrainCellShader.LoadView(_camera.ViewMatrix);
            _terrainCellShader.LoadDepthRange(100_000f);
            _terrainCellShader.LoadAlpha(1.0f);

            /*
            // HiZ 바인딩 (기존 Draw와 동일)
            int hizCount = Math.Min(_hiZBuffer?.Levels ?? 0, 16);
            for (int mip = 0; mip < hizCount; mip++)
            {
                Gl.ActiveTexture(TextureUnit.Texture0 + HIZ_TEX_UNIT_BASE + mip);
                Gl.BindTexture(TextureTarget.Texture2d, _hiZBuffer.GetTexture(mip));
            }
            _terrainCellShader.LoadHiZMaps(HIZ_TEX_UNIT_BASE, hizCount);
            _terrainCellShader.LoadHiZMipCount(hizCount);
            */

            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 0, _aabbSsbo);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 1, _visibleIndexSsbo);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 7, _pyramidSsboId);
            Gl.BindBufferBase(BufferTarget.UniformBuffer, 0, cameraUbo);

            Gl.BindVertexArray(quadVao);
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, _drawCmdBuffer);
            Gl.DrawElementsIndirect(PrimitiveType.Patches, DrawElementsType.UnsignedInt, IntPtr.Zero);
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, 0);
            Gl.BindVertexArray(0);

            _terrainCellShader.Unbind();
            Gl.Disable(EnableCap.Blend);

        }

        public unsafe void _zDEBUG_ReadBackHiZDebug()
        {
            if (_activeCount == 0 || _debugSsbo == 0) return;

            // 할당된 용량에 맞춰 배열 크기 설정 (또는 _activeCount * 4)
            float[] data = new float[_allocatedCapacity * 4];
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _debugSsbo);
            fixed (float* p = data)
            {
                Gl.GetBufferSubData(BufferTarget.ShaderStorageBuffer,
                    IntPtr.Zero, (uint)(_activeCount * 4 * sizeof(float)), new IntPtr(p));
            }
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);

            for (int i = 0; i < _activeCount; i++)
            {
                float nz = data[i * 4 + 0];
                float hiz = data[i * 4 + 1];
                float u = data[i * 4 + 2];
                float v = data[i * 4 + 3];
                Console.WriteLine(
                    $"[{i,2}] normalizedZ={nz:F6}  hizDepth={hiz:F6}  uv=({u:F3},{v:F3})  " +
                    $"{(nz <= hiz ? "VISIBLE" : "OCCLUDED")}");
            }
        }

        public void ReadDrawCommand()
        {
            uint[] cmd = new uint[5];
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, _drawCmdBuffer);
            Gl.GetBufferSubData(BufferTarget.DrawIndirectBuffer,
                IntPtr.Zero, (uint)(5 * sizeof(uint)), cmd);
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, 0);

            Console.WriteLine($"[DrawCmd] Count={cmd[0]} InstanceCount={cmd[1]} " +
                              $"FirstIndex={cmd[2]} BaseVertex={cmd[3]} BaseInstance={cmd[4]}");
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

            // MaxAABBCount 대신 동적 용량인 _allocatedCapacity 사용
            uint safeCount = Math.Min(visibleCount, (uint)_allocatedCapacity);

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

            // MaxAABBCount 대신 동적 용량인 _allocatedCapacity 사용
            uint safeCount = Math.Min(visibleCount, (uint)_allocatedCapacity);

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
