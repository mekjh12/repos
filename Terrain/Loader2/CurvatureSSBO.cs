using OpenGL;
using System;

namespace Terrain.Loader2
{
    /// <summary>
    /// 7×7 타일의 16×16 곡률 분류값을 SSBO에 올린다.
    /// 레이아웃: uint[49 × 64] — 셀 4개를 uint 1개에 바이트 패킹
    /// tileIdx = (dy+3)*7 + (dx+3)  (중심=24)
    /// </summary>
    public class CurvatureSSBO : IDisposable
    {
        // ── 상수 ────────────────────────────────────────────────
        public const int GRID = 7;               // 7×7 타일 윈도우
        public const int RADIUS = GRID / 2;        // 3
        public const int N_TILES = GRID * GRID;     // 49
        public const int CELL_DIM = 16;              // 한 타일 = 16×16 셀
        public const int N_CELLS = CELL_DIM * CELL_DIM; // 256
        private const int N_UINTS = N_CELLS / 4;    // 64  (4바이트 → 1 uint)
        private const int BUF_UINTS = N_TILES * N_UINTS;   // 3136

        // ── GPU 버퍼 ─────────────────────────────────────────────
        private uint _ssboId;
        private uint[] _cpu = new uint[BUF_UINTS];

        public uint SsboId => _ssboId;

        // ── 초기화 ───────────────────────────────────────────────
        public void Initialize()
        {
            _ssboId = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _ssboId);
            Gl.BufferData(BufferTarget.ShaderStorageBuffer,
                          BUF_UINTS * sizeof(uint),
                          IntPtr.Zero, 
                          BufferUsage.DynamicDraw);
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
        }

        // ── 업로드 ───────────────────────────────────────────────
        /// <param name="getCpuData">tileX, tileY → byte[256] or null</param>
        public void Upload(int centerTileX, int centerTileY,
                           Func<int, int, byte[]> getCpuData)
        {
            Array.Clear(_cpu, 0, BUF_UINTS);

            for (int dy = -RADIUS; dy <= RADIUS; dy++)
                for (int dx = -RADIUS; dx <= RADIUS; dx++)
                {
                    byte[] raw = getCpuData(centerTileX + dx, centerTileY + dy);
                    if (raw == null || raw.Length < N_CELLS) continue;

                    int baseU = ((dy + RADIUS) * GRID + (dx + RADIUS)) * N_UINTS;

                    for (int i = 0; i < N_CELLS; i += 4)
                    {
                        _cpu[baseU + i / 4] =
                              (uint)raw[i]
                            | ((uint)raw[i + 1] << 8)
                            | ((uint)raw[i + 2] << 16)
                            | ((uint)raw[i + 3] << 24);
                    }
                }

            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _ssboId);
            Gl.BufferSubData(BufferTarget.ShaderStorageBuffer,
                             IntPtr.Zero, BUF_UINTS * sizeof(uint), _cpu);
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
        }

        // ── 바인딩 ───────────────────────────────────────────────
        public void Bind(int bindingPoint)
            => Gl.BindBufferBase( BufferTarget.ShaderStorageBuffer, (uint)bindingPoint, _ssboId);

        public void Dispose()
        {
            if (_ssboId != 0) { Gl.DeleteBuffers(_ssboId); _ssboId = 0; }
        }
    }
}