using Terrain.Edit;

namespace Terrain.Streamer
{
    /// <summary>
    /// # 존 하나의 일군 땅 (IWorkedZone)
    /// 게임이 손댄 존 하나. 고도를 닦고, 땅 셰이더와 풀이 읽을 그림을 만든다
    ///
    /// ! 만든 뒤에는 바뀌지 않아야 한다. 백그라운드에서 닦는 사이에 게임의 땅이 바뀌어도 버전과 닦은 땅이 맞는다
    /// ! 여러 스레드에서 함께 부른다
    /// </summary>
    public interface IWorkedZone
    {
        /// <summary>바뀔 때마다 달라지는 값. 0 보다 크다</summary>
        int Version { get; }

        /// <summary>고도를 닦고 바뀐 범위를 돌려준다. 바뀐 것이 없으면 비어 있다</summary>
        /// <param name="heights">고도 (257 x 257, 1 m 간격, 코너 정렬)</param>
        /// <param name="zoneX">존 X</param>
        /// <param name="zoneY">존 Y</param>
        TexelRect Shape(float[] heights, int zoneX, int zoneY);

        /// <summary>존의 그림 (RGBA8, 한 변 `ZoneStreamer.LAND_PICTURE_PIXELS`). 그릴 것이 없으면 null</summary>
        /// <param name="zoneX">존 X</param>
        /// <param name="zoneY">존 Y</param>
        byte[] Draw(int zoneX, int zoneY);
    }

    /// <summary>
    /// # 게임이 일군 땅 (IWorkedLand)
    /// 월드에서 게임이 손댄 땅을 알려 준다. 가까운 존은 `ZoneStreamer`, 먼 땅의 색은 `LandUseMap` 이 읽는다
    ///
    /// > 그림의 채널이 무엇을 뜻하는지는 게임과 셰이더가 정한다
    /// ! `Find` 와 `DrawFar` 는 백그라운드에서도 부른다
    /// </summary>
    public interface IWorkedLand
    {
        /// <summary>존의 일군 땅. 손댄 적이 없으면 null</summary>
        /// <param name="zoneX">존 X</param>
        /// <param name="zoneY">존 Y</param>
        /// <remarks>손댄 것을 모두 지운 존은 null 이 아니라 빈 것을 준다. null 이면 땅이 닦인 채로 남는다</remarks>
        IWorkedZone Find(int zoneX, int zoneY);

        /// <summary>
        /// 먼 타일의 성긴 그림을 채운다. 칠할 것이 없으면 false 이고 그림은 건드리지 않는다
        ///
        /// > 밉을 만들 때 R, G, B 는 평균을 내고, A 는 섞지 않고 R + G 가 가장 큰 텍셀의 것을 고른다
        /// </summary>
        /// <param name="tileX">타일 X. 타일 한 변은 `pixels * texel` 미터이다</param>
        /// <param name="tileY">타일 Y</param>
        /// <param name="picture">채울 그림 (RGBA8). B 는 마을의 흙바닥이 덮어쓴다</param>
        /// <param name="pixels">그림 한 변의 텍셀 수</param>
        /// <param name="texel">텍셀의 크기 (m, 정수)</param>
        bool DrawFar(int tileX, int tileY, byte[] picture, int pixels, int texel);
    }
}
