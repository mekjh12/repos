namespace Terrain.Streamer
{
    /// <summary>
    /// # 존의 길을 고치는 것 (IFeatureLayer)
    /// 원본 피처맵(`near_feature.pack`)은 그대로 두고, 읽은 뒤에 게임이 놓은 길을 더하고 지운 길을 뺀다
    ///
    /// ! 여러 스레드에서 함께 부른다
    /// </summary>
    public interface IFeatureLayer
    {
        /// <summary>존에서 고칠 것이 바뀔 때마다 달라지는 값. 고칠 것이 없으면 0</summary>
        /// <param name="zoneX">존 X</param>
        /// <param name="zoneY">존 Y</param>
        int GetVersion(int zoneX, int zoneY);

        /// <summary>피처맵(257 x 257, 1 m 칸)의 길을 고친다</summary>
        /// <param name="feature">원본 피처맵의 사본. 원본이 없는 존이면 모두 0</param>
        /// <param name="zoneX">존 X</param>
        /// <param name="zoneY">존 Y</param>
        /// <returns>고친 칸이 있으면 true</returns>
        bool Mark(byte[] feature, int zoneX, int zoneY);

        /// <summary>땅 셰이더가 읽을 그림 (RGBA8, `ZoneStreamer.ROAD_PICTURE_PIXELS` 정사각, 0.5 m 간격). 그릴 것이 없으면 null</summary>
        /// <param name="zoneX">존 X</param>
        /// <param name="zoneY">존 Y</param>
        byte[] Draw(int zoneX, int zoneY);
    }
}
