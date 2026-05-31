using OpenGL;

namespace Terrain
{
    public enum InterpolateMethod { Nearest = Gl.NEAREST, Linear = Gl.LINEAR };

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
        /// 저해상도 지형맵 — 129×129 (= 128+1, 경계 공유)
        /// </summary>
        public static TileFormat HeightmapLowFloat() => new TileFormat
        {
            TileSize = 129,
            ChannelCount = 1,
            PixelFormat = OpenGL.PixelFormat.Red,
            InternalFormat = InternalFormat.R32f,
            BytesPerChannel = 1,
            NormalizeValue = 1f
        };

        /// <summary>
        /// 고해상도 지형맵 — 1025×1025 (= 1024+1, 경계 공유)
        /// CPU에서 Mapbox RGB 디코딩 후 R32f 업로드
        /// </summary>
        public static TileFormat HeightmapHighFloat() => new TileFormat
        {
            TileSize = 1025,
            ChannelCount = 1,
            PixelFormat = OpenGL.PixelFormat.Red,
            InternalFormat = InternalFormat.R32f,
            BytesPerChannel = 1,
            NormalizeValue = 1f
        };

        /// <summary>
        /// 노말맵 고해상도 — 1025×1025 (= 1024+1, 경계 공유)
        /// R=nx, G=ny, B=nz, A=featuremap(biome bitflag)
        /// </summary>
        public static TileFormat NormalMapRGB8() => new TileFormat
        {
            TileSize = 1025,
            ChannelCount = 4,                          // 3 → 4
            PixelFormat = OpenGL.PixelFormat.Rgba,     // Rgb → Rgba
            InternalFormat = InternalFormat.Rgba8,     // Rgb8 → Rgba8
            BytesPerChannel = 1,
            NormalizeValue = 255.0f
        };

        /// <summary>
        /// 노말맵 저해상도 — 129×129 (= 128+1, 경계 공유)
        /// 셰이더에서 normal = texture * 2.0 - 1.0 언패킹 필요
        /// </summary>
        public static TileFormat NormalMapLowRGB8() => new TileFormat
        {
            TileSize = 129,
            ChannelCount = 3,
            PixelFormat = OpenGL.PixelFormat.Rgb,
            InternalFormat = InternalFormat.Rgb8,
            BytesPerChannel = 1,
            NormalizeValue = 255.0f
        };

        /// <summary>
        /// 노말맵 저해상도 — 129×129
        /// R=nx, G=ny, B=nz, A=featuremap(biome bitflag)
        /// </summary>
        public static TileFormat MapLowRGB8f() => new TileFormat
        {
            TileSize = 129,
            ChannelCount = 4,                          // 3 → 4
            PixelFormat = OpenGL.PixelFormat.Rgba,     // Rgb → Rgba
            InternalFormat = InternalFormat.Rgba8,     // Rgb8 → Rgba8
            BytesPerChannel = 1,
            NormalizeValue = 255.0f
        };

        /// <summary>
        /// 노말맵 (RGB 16bit → float, [-1, 1] 범위로 언패킹 필요)
        /// </summary>
        public static TileFormat NormalMapRGB16f() => new TileFormat
        {
            TileSize = 1025,
            ChannelCount = 3,
            PixelFormat = OpenGL.PixelFormat.Rgb,
            InternalFormat = InternalFormat.Rgb16,
            BytesPerChannel = 2,
            NormalizeValue = 65535.0f
        };

        /// <summary>
        /// 지형 정보 비트플래그 맵 — 1025×1025 (= 1024+1, 경계 공유)
        /// bit0=강, bit1=길, bit2=초원, bit3=숲, bit4=설원, bit5=도시, bit6=암석
        /// </summary>
        public static TileFormat FeatureMap() => new TileFormat
        {
            TileSize = 1025,
            ChannelCount = 1,
            PixelFormat = PixelFormat.Red,
            InternalFormat = InternalFormat.R8,
            BytesPerChannel = 1,
            NormalizeValue = 1.0f
        };

        public int GetExpectedFileSize()
            => (int)(TileSize * TileSize * ChannelCount * BytesPerChannel);
    }
}