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

        // ── 곡률맵 (R32f) ─────────────────────────────────────────────
        public uint CurvatureTexId;
        public ulong CurvatureHandle;

        // ── CPU 데이터 (SampleHeight 용) ──────────────────────────────
        public float[] ElevCpuData;

        // ── 공간 정보 ─────────────────────────────────────────────────
        public AABB3f AABB;

        // ── 블렌딩 (팝핑 방지) ────────────────────────────────────────
        /// <summary>
        /// 저해상도 ↔ 고해상도 블렌딩 계수.
        /// 0 = 저해상도만, 1 = 고해상도만.
        /// DrainUploadQueue() 등록 시 0 으로 시작, Update() 에서 서서히 올라간다.
        /// 은퇴 중(_retiring) 에는 서서히 내려가며 0 도달 시 GPU 해제.
        /// </summary>
        public float BlendFactor = 0f;

        /// <summary>
        /// 프레임당 BlendFactor 변화량 (단위: 초).
        /// Critical = 즉시 1.0 / High = 2.0f (0.5초) / Normal = 1.0f (1.0초)
        /// </summary>
        public float FadeSpeed = 1.0f;
    }

    /// <summary>
    /// 뷰 범위를 벗어난 Zone 을 BlendFactor 가 0 이 될 때까지 GPU 리소스와 함께 보관한다.
    /// </summary>
    internal class ZoneRetiredEntry
    {
        public ZoneCachedTile Tile;

        /// <summary>은퇴 시각 (Update 에 전달되는 currentTime 기준)</summary>
        public float RetiredAt;
    }
}