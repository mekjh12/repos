namespace Terrain.Streamer
{
    /// <summary>
    /// # 구운 그림 위에 더하는 것 (IFeatureLayer)
    /// 원본 피처맵(`near_feature.pack`)은 그대로 두고, 존을 올린 뒤에 게임이 더한 것을 합친다. 지금은 놓은 길이 이것이다
    ///
    /// > 메인 스레드에서만 부른다
    /// </summary>
    public interface IFeatureLayer
    {
        /// <summary>존에 더한 것이 바뀔 때마다 달라지는 값. 더한 적이 없으면 0</summary>
        /// <param name="zoneX">존 X</param>
        /// <param name="zoneY">존 Y</param>
        int GetVersion(int zoneX, int zoneY);

        /// <summary>피처맵(257 x 257, 1 m 칸)에 더한 것을 적는다</summary>
        /// <param name="feature">원본 피처맵의 사본. 원본이 없는 존이면 모두 0</param>
        /// <param name="zoneX">존 X</param>
        /// <param name="zoneY">존 Y</param>
        /// <returns>적은 칸이 있으면 true</returns>
        bool Mark(byte[] feature, int zoneX, int zoneY);

        /// <summary>땅 셰이더가 읽을 그림 (RGBA8, `ZoneStreamer.ROAD_PICTURE_PIXELS` 정사각, 0.5 m 간격). 그릴 것이 없으면 null</summary>
        /// <param name="zoneX">존 X</param>
        /// <param name="zoneY">존 Y</param>
        byte[] Draw(int zoneX, int zoneY);
    }
}
