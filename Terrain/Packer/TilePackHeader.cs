using System.Runtime.InteropServices;

namespace Terrain.Packer
{
    /// <summary>
    /// .pack 파일 포맷 상수 및 인덱스 엔트리 구조체.
    ///
    /// 파일 레이아웃:
    ///   [0x0000] Header       32 bytes
    ///   [0x0020] IndexBlock   MaxTiles × EntrySize
    ///              v1 (고정 길이) : 16 bytes = gx(4) + gy(4) + offset(8)
    ///              v2 (가변 길이) : 24 bytes = gx(4) + gy(4) + offset(8) + size(4) + reserved(4)
    ///   [......] DataBlock    타일 데이터 append
    ///
    /// Header.TileBytes 의미:
    ///   v1 : 모든 타일의 크기 (고정)
    ///   v2 : 가장 큰 타일의 크기 (버퍼 대여 기준). 실제 크기는 인덱스의 size.
    ///
    /// 미사용 인덱스 슬롯: Gx == int.MinValue (sentinel)
    /// </summary>
    public static class TilePackHeader
    {
        // ── 매직 / 버전 ───────────────────────────────────────────────
        public const string MAGIC = "TILEPACK";   // 8 bytes (ASCII)

        /// <summary>v1 : 고정 길이 타일.</summary>
        public const uint VERSION_FIXED = 1;
        /// <summary>v2 : 가변 길이 타일 (인덱스에 size 포함).</summary>
        public const uint VERSION_VAR = 2;
        /// <summary>하위 호환용 (= VERSION_FIXED).</summary>
        public const uint VERSION = VERSION_FIXED;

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

        public const int INDEX_ENTRY_SIZE = 16;   // v1 : gx(4) + gy(4) + offset(8)
        public const int INDEX_ENTRY_SIZE_V2 = 24;   // v2 : + size(4) + reserved(4)

        /// <summary>인덱스 블록 시작 오프셋 (= HEADER_SIZE).</summary>
        public const int INDEX_BLOCK_OFFSET = HEADER_SIZE;

        /// <summary>지원하는 버전인지.</summary>
        public static bool IsSupportedVersion(uint version)
            => version == VERSION_FIXED || version == VERSION_VAR;

        /// <summary>버전별 인덱스 엔트리 크기.</summary>
        public static int IndexEntrySize(uint version)
            => version == VERSION_VAR ? INDEX_ENTRY_SIZE_V2 : INDEX_ENTRY_SIZE;

        /// <summary>v1 데이터 블록 시작 오프셋 (하위 호환).</summary>
        public static long DataBlockOffset(int maxTiles)
            => HEADER_SIZE + (long)maxTiles * INDEX_ENTRY_SIZE;

        /// <summary>버전별 데이터 블록 시작 오프셋.</summary>
        public static long DataBlockOffset(int maxTiles, uint version)
            => HEADER_SIZE + (long)maxTiles * IndexEntrySize(version);

        // ── sentinel ─────────────────────────────────────────────────
        public const int UNUSED_SENTINEL = int.MinValue;
    }

    /// <summary>v1 인덱스 블록의 슬롯 1개 (16 bytes).</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct TileIndexEntry
    {
        public int Gx;      // UNUSED_SENTINEL 이면 미사용
        public int Gy;
        public long Offset;  // 데이터 블록 내 절대 파일 오프셋

        public bool IsUsed => Gx != TilePackHeader.UNUSED_SENTINEL;
    }

    /// <summary>v2 인덱스 블록의 슬롯 1개 (24 bytes).</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct TileIndexEntryV2
    {
        public int Gx;        // UNUSED_SENTINEL 이면 미사용
        public int Gy;
        public long Offset;    // 데이터 블록 내 절대 파일 오프셋
        public int Size;      // 실제 타일 바이트 수
        public int Reserved;  // 0 (향후 플래그용)

        public bool IsUsed => Gx != TilePackHeader.UNUSED_SENTINEL;
    }
}