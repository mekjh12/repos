using System.Runtime.InteropServices;

namespace Terrain.Packer
{
    /// <summary>
    /// .pack 파일 포맷 상수 및 인덱스 엔트리 구조체.
    ///
    /// 파일 레이아웃:
    ///   [0x0000] Header       32 bytes
    ///   [0x0020] IndexBlock   MAX_TILES × 16 bytes  (기본 1024 × 16 = 16384 bytes)
    ///   [0x4020] DataBlock    타일 데이터 append
    ///
    /// 미사용 인덱스 슬롯: Gx == int.MinValue (sentinel)
    /// </summary>
    public static class TilePackHeader
    {
        // ── 매직 / 버전 ───────────────────────────────────────────────
        public const string MAGIC = "TILEPACK";   // 8 bytes (ASCII)
        public const uint VERSION = 1;

        // ── 기본값 ────────────────────────────────────────────────────
        public const int DEFAULT_MAX_TILES = 1024;

        // ── 오프셋 ────────────────────────────────────────────────────
        public const int OFFSET_MAGIC = 0;   // 8 bytes
        public const int OFFSET_VERSION = 8;   // 4 bytes
        public const int OFFSET_TILE_BYTES = 12;   // 4 bytes
        public const int OFFSET_MAX_TILES = 16;   // 4 bytes
        public const int OFFSET_TILE_COUNT = 20;   // 4 bytes
        public const int OFFSET_PADDING = 24;   // 8 bytes
        public const int HEADER_SIZE = 32;

        public const int INDEX_ENTRY_SIZE = 16;   // gx(4) + gy(4) + offset(8)

        /// <summary>인덱스 블록 시작 오프셋 (= HEADER_SIZE).</summary>
        public const int INDEX_BLOCK_OFFSET = HEADER_SIZE;

        /// <summary>데이터 블록 시작 오프셋. maxTiles 에 따라 달라진다.</summary>
        public static long DataBlockOffset(int maxTiles)
            => HEADER_SIZE + (long)maxTiles * INDEX_ENTRY_SIZE;

        // ── sentinel ─────────────────────────────────────────────────
        public const int UNUSED_SENTINEL = int.MinValue;
    }

    /// <summary>인덱스 블록의 슬롯 1개 (16 bytes).</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct TileIndexEntry
    {
        public int Gx;      // UNUSED_SENTINEL 이면 미사용
        public int Gy;
        public long Offset;  // 데이터 블록 내 절대 파일 오프셋

        public bool IsUsed => Gx != TilePackHeader.UNUSED_SENTINEL;
    }
}