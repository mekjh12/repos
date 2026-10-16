using OpenGL;
using System;

namespace Terrain.Loader2
{
    /// <summary>
    /// 7×7 타일의 16×16 곡률 분류값을 SSBO에 올린다.
    ///
    /// ── 사용법 ──────────────────────────────────────────────────────────
    ///   var ssbo = new CurvatureSSBO();
    ///
    ///   중심 타일 기준으로 7×7 윈도우 업로드
    ///   ssbo.Upload(centerTileX, centerTileY, (tx, ty) => tileMap[tx, ty]?.curvData);
    /// 
    ///  타일 이동 시 재업로드 (중심 타일이 바뀔 때마다 호출)
    ///   ssbo.Upload(newCenterX, newCenterY, getCpuData);
    ///
    ///   SSBO binding=8 에 바인딩 (셰이더 layout binding 번호와 일치)
    ///   ssbo.Bind(8);
    ///   // ... 드로우 콜 ...
    ///   ssbo.Unbind(8);
    ///
    ///   
    /// ── 버퍼 레이아웃 ────────────────────────────────────────────────────
    /// uint[49 × 64] — 셀 4개를 uint 1개에 바이트 패킹
    ///   tileIdx = (dy + RADIUS) * GRID + (dx + RADIUS)  (중심 타일 = 24)
    ///   uintIdx = cellIdx / 4   (cellIdx = cy * 16 + cx,  0~255)
    ///
    /// ── 셀당 비트 레이아웃 (8비트 / 1바이트) ────────────────────────────
    ///   [7:4] 예약 (미사용)
    ///   [3]   예약
    ///   [2]   CLIFF  — 절벽/급경사  (0x04)  Inner 테셀 8~16으로 클램프
    ///   [1]   FLAT   — 평탄 지형   (0x02)  Inner 테셀 2로 고정
    ///   [0]   예약
    ///
    ///   우선순위: CLIFF(bit2) > FLAT(bit1)
    ///   두 비트가 모두 0이면 일반 거리 기반 LOD를 그대로 사용
    ///
    /// ── uint 패킹 (Upload 참고) ──────────────────────────────────────────
    ///   uint = raw[i]            (셀 0, bits  7:0)
    ///        | raw[i+1] << 8     (셀 1, bits 15:8)
    ///        | raw[i+2] << 16    (셀 2, bits 23:16)
    ///        | raw[i+3] << 24    (셀 3, bits 31:24)
    ///
    /// ── GLSL 언패킹 (GetCurvature 참고) ─────────────────────────────────
    ///   uint packed = curvCells[tileIdx * 64 + cellIdx / 4];
    ///   uint cell   = (packed >> uint((cellIdx % 4) * 8)) & 0xFF;
    ///   bool isCliff = (cell & 0x04u) != 0u;
    ///   bool isFlat  = (cell & 0x02u) != 0u;
    /// </summary>
    public class CurvatureSSBO : IDisposable
    {
        // ── 상수 ────────────────────────────────────────────────
        public const int GRID = 7;                  // 7×7 타일 윈도우
        public const int RADIUS = GRID / 2;         // 3
        public const int N_TILES = GRID * GRID;     // 49
        public const int CELL_DIM = 16;             // 한 타일 = 16×16 셀
        public const int N_CELLS = CELL_DIM * CELL_DIM; // 256
        private const int N_UINTS = N_CELLS / 4;    // 64  (4바이트 → 1 uint)
        private const int BUF_UINTS = N_TILES * N_UINTS;   // 3136

        // ── GPU 버퍼 ─────────────────────────────────────────────
        private uint _ssboId;
        private uint[] _cpu = new uint[BUF_UINTS];

        public uint SsboId => _ssboId;

        // ── 초기화 ───────────────────────────────────────────────
        public CurvatureSSBO()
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
        {
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, (uint)bindingPoint, _ssboId);
        }

        public void Unbind(int bindingPoint)
        {
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, (uint)bindingPoint, 0);
        }

        public void Dispose()
        {
            if (_ssboId != 0) { Gl.DeleteBuffers(_ssboId); _ssboId = 0; }
        }
    }
}