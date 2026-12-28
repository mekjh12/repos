namespace Common.Abstractions
{
    /// <summary>
    /// # 먼 마을의 흙바닥 (IFarYards)
    /// 저장소에 올라와 있지 않은 먼 존까지, 마당과 고샅이 땅을 덮는 정도를 타일마다 알려 준다. 중거리 지형의 색에 쓴다
    /// > 가까운 땅은 `IGroundCover.FillYards` 를 쓴다
    /// </summary>
    public interface IFarYards
    {
        /// <summary>타일의 내용이 바뀔 때마다 달라지는 값. 메인 스레드에서 부른다.</summary>
        /// <param name="tileX">중거리 타일 X</param>
        /// <param name="tileY">중거리 타일 Y</param>
        int GetVersion(int tileX, int tileY);

        /// <summary>타일의 흙바닥을 그린다. 흙이 하나도 없으면 false. 백그라운드에서 부른다. 한 번에 하나만 부른다.</summary>
        /// <param name="tileX">중거리 타일 X</param>
        /// <param name="tileY">중거리 타일 Y</param>
        /// <param name="cover">채울 그림. 텍셀마다 흙이 덮는 정도 (0 ~ 255)</param>
        /// <param name="pixels">그림 한 변의 텍셀 수. 존 한 변의 m 수를 나누어떨어지게 해야 한다</param>
        bool Fill(int tileX, int tileY, byte[] cover, int pixels);
    }
}
