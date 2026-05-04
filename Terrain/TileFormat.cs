using OpenGL;

namespace Terrain
{
    /// <summary>
    /// 타일 형식 설정 구조체
    /// </summary>
    public struct TileFormat
    {
        public uint TileSize;
        public uint ChannelCount;
        public PixelFormat PixelFormat;
        public InternalFormat InternalFormat;
        public int BytesPerChannel;
        public float NormalizeValue;

        /// <summary>
        /// 저해상도 지형맵 (16bit -> float)
        /// </summary>
        public static TileFormat HeightmapLowFloat() => new TileFormat
        {
            TileSize = 128,
            ChannelCount = 1,
            PixelFormat = OpenGL.PixelFormat.Red,
            InternalFormat = InternalFormat.R32f,
            BytesPerChannel = 1,
            NormalizeValue = 1f
        };

        /// <summary>
        /// 고해상도 지형맵 (16bit -> float) CPU에서 디코딩 후 R32f
        /// </summary>
        public static TileFormat HeightmapHighFloat() => new TileFormat
        {
            TileSize = 1024,
            ChannelCount = 1,
            PixelFormat = OpenGL.PixelFormat.Red,
            InternalFormat = InternalFormat.R32f,
            BytesPerChannel = 1,
            NormalizeValue = 1f
        };

        /// <summary>
        /// 노말맵 (RGB 8bit) — 셰이더에서 normal = texture * 2.0 - 1.0 언패킹 필요
        /// </summary>
        public static TileFormat NormalMapRGB8() => new TileFormat
        {
            TileSize = 1024,
            ChannelCount = 3,
            PixelFormat = OpenGL.PixelFormat.Rgb,
            InternalFormat = InternalFormat.Rgb8,
            BytesPerChannel = 1,
            NormalizeValue = 255.0f   // GPU 업로드 시 /255 정규화
        };

        /// <summary>
        /// 노말맵 저해상도 (RGB 8bit) — 셰이더에서 normal = texture * 2.0 - 1.0 언패킹 필요
        /// </summary>
        public static TileFormat NormalMapLowRGB8() => new TileFormat
        {
            TileSize = 128,
            ChannelCount = 3,
            PixelFormat = OpenGL.PixelFormat.Rgb,
            InternalFormat = InternalFormat.Rgb8,
            BytesPerChannel = 1,
            NormalizeValue = 255.0f
        };

        /// <summary>
        /// 노말맵 (RGB 8bit)
        /// </summary>
        public static TileFormat MapLowRGB8f() => new TileFormat
        {
            TileSize = 128,
            ChannelCount = 3,
            PixelFormat = OpenGL.PixelFormat.Rgb,
            InternalFormat = InternalFormat.Rgb8,
            BytesPerChannel = 1, // byte
            NormalizeValue = 255.0f
        };

        /// <summary>
        /// 노말맵 (RGB 16bit -> float, [-1, 1] 범위로 언패킹 필요)
        /// </summary>
        public static TileFormat NormalMapRGB16f() => new TileFormat
        {
            TileSize = 1025,
            ChannelCount = 3,
            PixelFormat = OpenGL.PixelFormat.Rgb,
            InternalFormat = InternalFormat.Rgb16,  // 또는 Rgb32f
            BytesPerChannel = 2, // ushort
            NormalizeValue = 65535.0f
        };

        /// <summary>
        /// 지형 정보 비트플래그 맵 (R8ui, 정수 포맷)
        /// bit0=강, bit1=길, bit2=초원, bit3=숲, bit4=설원, bit5=도시, bit6=암석
        /// </summary>
        public static TileFormat FeatureMap() => new TileFormat
        {
            TileSize = 1025,
            ChannelCount = 1,
            PixelFormat = PixelFormat.Red,  // 정수 포맷 필수
            InternalFormat = InternalFormat.R8,          // 정규화 없음
            BytesPerChannel = 1,                           // byte
            NormalizeValue = 1.0f                          // 정수 포맷은 정규화 없음
        };

        public int GetExpectedFileSize()
            => (int)(TileSize * TileSize * ChannelCount * BytesPerChannel);
    }
}
