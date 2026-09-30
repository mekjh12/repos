using Common;

namespace Terrain.Loader2
{
    /// <summary>
    /// 로드 완료된 Zone 하나의 GPU 리소스 및 CPU 데이터를 보관한다.
    /// </summary>
    internal class ZoneCachedTile
    {
        // ── 고도맵 (R32f) ─────────────────────────────────────────────
        public uint ElevTexId;
        public ulong ElevHandle;

        // ── 법선맵 (Rgba8, A채널 = feature 포함) ─────────────────────
        public uint NormalTexId;
        public ulong NormalHandle;

        // ── 특성맵 (R8ui) ─────────────────────────────────────────────
        public uint FeatureTexId;
        public ulong FeatureHandle;

        // ── CPU 데이터 (SampleHeight 용) ──────────────────────────────
        /// <summary>
        /// 고도맵 float 배열 (257×257 = 66,049 요소).
        /// keepCpuData = true 일 때만 채워진다.
        /// </summary>
        public float[] ElevCpuData;

        // ── 공간 정보 ─────────────────────────────────────────────────
        public AABB3f AABB;
    }

    /// <summary>
    /// 뷰 범위를 벗어난 Zone 을 TTL 만료까지 GPU 리소스와 함께 보관한다.
    /// </summary>
    internal class ZoneRetiredEntry
    {
        public ZoneCachedTile Tile;

        /// <summary>은퇴 시각 (Update 에 전달되는 currentTime 기준)</summary>
        public float RetiredAt;
    }
}