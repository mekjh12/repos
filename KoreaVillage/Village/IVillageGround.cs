using Structures;

namespace KoreaVillage
{
    /// <summary>
    /// # 마을이 보는 땅 (IVillageGround)
    /// 마을을 놓을 때 필요한 지형의 정보. `Structures` 는 지형을 모르므로 폼이 구현해 넘긴다
    /// </summary>
    public interface IVillageGround
    {
        /// <summary>둘레의 길과 물을 읽어 둔다. 다 읽었으면 true. 아니면 다음 프레임에 다시 부른다</summary>
        bool Prepare(double worldX, double worldY, float radius);

        /// <summary>읽어 둔 길과 물을 버린다</summary>
        void Release();

        /// <summary>정밀한 지형 높이 (m). 없으면 null</summary>
        float? SampleHeight(float worldX, float worldY);

        /// <summary>그 존의 구조물을 다 읽었는가. 읽지 않은 존에는 놓지 않는다</summary>
        bool IsZoneLoaded(int zoneX, int zoneY);

        /// <summary>마을이 써도 되는 땅인가. 성벽의 둘레나 도성의 궁 안이면 false. 물과 길은 보지 않는다</summary>
        bool IsOpen(double worldX, double worldY);

        /// <summary>물가까지의 거리 (m). 물 안쪽은 음수. 멀면 큰 값</summary>
        float GetWaterDistance(double worldX, double worldY);

        /// <summary>가장 가까운 길의 가장자리까지의 거리 (m). 길 위는 음수. 멀면 큰 값</summary>
        float GetWayDistance(double worldX, double worldY);
    }
}