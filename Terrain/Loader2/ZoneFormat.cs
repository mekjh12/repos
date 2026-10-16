using OpenGL;

namespace Terrain.Loader2
{
    /// <summary>
    /// Zone(256m 단위) 전용 포맷 정보 구조체.
    /// ZoneStreamer 가 GPU 텍스처 생성 시 참조한다.
    /// </summary>
    public struct ZoneFormat
    {
        public uint TileSize;
        public uint ChannelCount;

        /// <summary>
        /// CPU → GPU 전달 시 채널 구성<br/>
        /// Red         : 채널 1개, 부동소수점 텍스처용<br/>
        /// RedInteger  : 채널 1개, 정수 텍스처용 ← R8ui 등에 필수<br/>
        /// Rgba        : 채널 4개 (R, G, B, A 순)
        /// </summary>
        public PixelFormat PixelFormat;

        /// <summary>
        /// GPU 내부 저장 포맷<br/>
        /// R8ui  : 채널 1개, 8비트 정수 (0~255)<br/>
        /// R32f  : 채널 1개, 32비트 float<br/>
        /// Rgba8 : 채널 4개, 각 8비트 정규화
        /// </summary>
        public InternalFormat InternalFormat;
        public int BytesPerChannel;
        public float NormalizeValue;

        // ── Zone (256m 단위, 257×257px) ──────────────────────────────

        /// <summary>
        /// Zone 고도맵 — Float32 1ch 257×257 (~256KB)
        /// </summary>
        public static ZoneFormat HeightmapZoneFloat() => new ZoneFormat
        {
            TileSize = 257,
            ChannelCount = 1,
            PixelFormat = PixelFormat.Red,
            InternalFormat = InternalFormat.R32f,
            BytesPerChannel = 4,
            NormalizeValue = 1f
        };

        /// <summary>
        /// Zone 법선맵 — RGBA8 4ch 257×257 (~256KB, A = featureMap)
        /// </summary>
        public static ZoneFormat NormalMapZone() => new ZoneFormat
        {
            TileSize = 257,
            ChannelCount = 4,
            PixelFormat = PixelFormat.Rgba,
            InternalFormat = InternalFormat.Rgba8,
            BytesPerChannel = 1,
            NormalizeValue = 255f
        };

        /// <summary>
        /// Zone 지형 특성맵 — U8 1ch 257×257 (~64KB)<br/>
        /// bit0     : 도로 여부<br/>
        /// bit1~2   : 도로 종류 (00=흙길 01=콘크리트 10=아스팔트)<br/>
        /// bit3     : 강/수면 여부<br/>
        /// bit4~7   : 강 외곽선으로부터 BFS 거리 (0~15)
        /// </summary>
        public static ZoneFormat FeatureMapZone() => new ZoneFormat
        {
            TileSize = 257,
            ChannelCount = 1,
            PixelFormat = PixelFormat.RedInteger,
            InternalFormat = InternalFormat.R8ui,
            BytesPerChannel = 1,
            NormalizeValue = 1f
        };

        /// <summary>
        /// Zone 곡률맵 — Float32 1ch 257×257 (~256KB)<br/>
        /// 고도의 라플라시안(∇²h) 또는 평균 곡률 값.<br/>
        /// 음수 = 오목, 양수 = 볼록.
        /// </summary>
        public static ZoneFormat CurvatureMapZone() => new ZoneFormat
        {
            TileSize = 257,
            ChannelCount = 1,
            PixelFormat = PixelFormat.Red,
            InternalFormat = InternalFormat.R32f,
            BytesPerChannel = 4,
            NormalizeValue = 1f
        };

        /// <summary>
        /// Zone 곡률맵 — Float32 1ch 257×257 (~256KB)<br/>
        /// 고도의 라플라시안(∇²h) 또는 평균 곡률 값.<br/>
        /// 음수 = 오목, 양수 = 볼록.
        /// </summary>
        public static ZoneFormat CurvatureMapZone2() => new ZoneFormat
        {
            TileSize = 16,
            ChannelCount = 1,
            PixelFormat = PixelFormat.Red,
            InternalFormat = InternalFormat.R32f,
            BytesPerChannel = 1,
            NormalizeValue = 1f
        };

        // ── 유틸 ─────────────────────────────────────────────────────

        /// <summary>파일 크기 검증용 예상 바이트 수</summary>
        public int GetExpectedFileSize()
            => (int)(TileSize * TileSize * ChannelCount * BytesPerChannel);

        public override string ToString() =>
            $"ZoneFormat({TileSize}px, {ChannelCount}ch, {BytesPerChannel}B/ch, " +
            $"{InternalFormat}, ~{GetExpectedFileSize() / 1024}KB)";
    }
}