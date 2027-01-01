using Characters;

namespace KoreaVillage
{
    /// <summary>
    /// 동물이 보는 땅의 종류. 어디로 다닐지 고를 때 쓴다
    /// </summary>
    public enum AnimalGround
    {
        Unknown = 0,    // 아직 모른다 (타일이 없다). 가지 않는다
        Open,           // 다닐 수 있는 풀밭
        Bare,           // 다닐 수 있는 흙바닥 (길, 마당). 뜯을 풀이 없다
        Shallow,        // 얕은 물. 평소에는 들어가지 않고, 물을 마시러 오거나 달아날 때만 들어간다
        Deep,           // 깊은 물
        Crop,           // 논과 밭
        Steep,          // 가파른 비탈
        Solid,          // 나무, 벽, 바위, 다리
        Floor           // 집의 기단, 마루, 방바닥. 끌어도 올라가지 않는다
    }

    /// <summary>
    /// 그 자리의 땅의 종류. `Characters` 는 `Terrain` 을 모르므로 호스트가 넘긴다
    /// </summary>
    /// <param name="x">월드 X</param>
    /// <param name="y">월드 Y</param>
    /// <param name="radius">동물의 몸 반지름 (m). 이만큼 안에 나무나 벽이 있으면 `Solid` 이다</param>
    public delegate AnimalGround AnimalGroundQuery(float x, float y, float radius);
}
