namespace Physics
{
    /// <summary>
    /// 비중 = 물질의 밀도 / 표준 물질의 밀도
    /// </summary>
    public static class SpecificGravityList
    {
        public static float Water = 1.0f;       // 물 (표준)
        public static float Fe = 7.87f;         // 철
        public static float Au = 19.3f;         // 금
        public static float Sand = 1.4f;        // 모래
        public static float Aluminum = 2.7f;    // 알루미늄
        public static float Grass = 2.5f;       // 유리
        public static float Tree = 0.45f;       // 나무
        public static float Infinity = float.MaxValue;
    }
}