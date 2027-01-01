namespace Terrain.Edit
{
    /// <summary>저절로 심으려는 나무 하나 (마을 만들기 등). `TreeStreamer.PlantGenerated` 에 넘긴다</summary>
    public struct GeneratedTree
    {
        public double X;                // 월드 X
        public double Y;                // 월드 Y
        public byte Species;            // 데이터 수종 번호 (나무의 목록 `trees.json` 의 `id`)
        public byte Yaw;                // 방향 (0 ~ 255 = 한 바퀴)
        public byte Scale;              // 크기 (0 ~ 255 = 그 수종의 가장 작은 것 ~ 가장 큰 것)
        public byte Clearing;           // 이 거리 안의 숲 나무를 숨긴다 (m, 0 ~ 15)
    }
}