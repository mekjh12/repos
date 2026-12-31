namespace Structures
{
    /// <summary>
    /// # 흙바닥을 그리는 것 (IYardPainter)
    /// 사람이 밟아 다져진 땅이 어디인지는 게임의 규칙이다. 엔진은 존마다 그림을 채워 달라고만 한다
    /// - 구현: `StructureYardGround` (마당과 고샅)
    ///
    /// > 쓰는 곳: `StructureGroundCover`(가까운 땅), `StructureFarYards`(먼 마을)
    /// ! 그릴 때 쓰는 버퍼를 다시 쓰므로 하나를 두 스레드가 함께 부르지 않는다. 저장소마다 하나씩 만든다
    /// </summary>
    public interface IYardPainter
    {
        /// <summary>존의 흙바닥을 그린다. 흙이 하나도 없으면 false.</summary>
        /// <param name="zoneX">존 X</param>
        /// <param name="zoneY">존 Y</param>
        /// <param name="mask">채울 그림 (0 = 흙 없음, 255 = 흙). 텍셀 i 의 자리는 존 원점 + i × 존 크기 / (pixels - 1) 이다</param>
        /// <param name="pixels">그림 한 변의 텍셀 수 (존 한 변의 m + 1)</param>
        bool Fill(int zoneX, int zoneY, byte[] mask, int pixels);
    }
}
