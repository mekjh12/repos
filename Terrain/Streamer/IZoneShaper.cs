using Terrain.Edit;

namespace Terrain.Streamer
{
    /// <summary>
    /// # 존의 땅을 다듬는 것 (IZoneShaper)
    /// 원본 고도를 읽은 바로 뒤에 불려, 고도를 그 자리에서 고친다. 일군 땅(`IWorkedLand`)보다 먼저 다듬는다
    ///
    /// > 원본 파일은 고치지 않는다. 곡괭이로 판 것(`.edit`)은 다듬은 땅 위에 더한다
    /// ! 여러 스레드에서 함께 부른다. 같은 원본에는 언제나 같은 결과가 나와야 한다
    /// </summary>
    public interface IZoneShaper
    {
        /// <summary>이 존의 땅을 다듬는 것이 바뀌면 달라지는 값. 0 이면 다듬지 않는다. 올라와 있는 존은 값이 바뀌면 새로 다듬는다</summary>
        /// <param name="zoneX">존 X</param>
        /// <param name="zoneY">존 Y</param>
        int GetVersion(int zoneX, int zoneY);

        /// <summary>고도를 다듬고 바뀐 범위를 돌려준다. 바뀐 것이 없으면 비어 있다</summary>
        /// <param name="heights">고도 (257 x 257, 1 m 간격, 코너 정렬)</param>
        /// <param name="zoneX">존 X</param>
        /// <param name="zoneY">존 Y</param>
        TexelRect Shape(float[] heights, int zoneX, int zoneY);
    }
}
