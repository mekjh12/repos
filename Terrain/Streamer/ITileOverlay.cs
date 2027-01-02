namespace Terrain.Streamer
{
    /// <summary>
    /// # 구운 타일 위에 더하는 것 (ITileOverlay)
    /// 파일의 타일을 읽은 바로 뒤에 그 바이트를 고친다 (`TilePackReader.Overlay`). 그래서 그 파일을 읽는 모든 곳이 고친 것을 본다
    ///
    /// > 파일은 고치지 않는다
    /// ! 여러 스레드에서 함께 부른다
    /// </summary>
    public interface ITileOverlay
    {
        /// <summary>이 타일을 고치는가</summary>
        bool Touches(int tileX, int tileY);

        /// <summary>고치는 내용이 바뀔 때마다 달라지는 값. 고친 적이 없으면 0</summary>
        int GetVersion(int tileX, int tileY);

        /// <summary>읽은 타일을 그 자리에서 고친다. 파일에 없던 타일이면 모두 0xFF 로 채워져 온다</summary>
        void Apply(byte[] tile, int tileX, int tileY);
    }
}
