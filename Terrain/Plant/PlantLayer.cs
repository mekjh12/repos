using OpenGL;

namespace Terrain.Plant
{
    /// <summary>
    /// # 풀의 층 (PlantLayer)
    /// 함께 심고 함께 그리는 풀의 값. 층마다 셀의 수, 촘촘함, 그리는 거리가 다르다
    /// | 층 | 거리 | 키 |
    /// |---|---|---|
    /// | `SILVER` 큰 풀 (억새, 갈대) | 100 m | 0.6 ~ 2.6 m |
    /// | `MEADOW` 들꽃 (강아지풀, 쑥부쟁이, 산국) | 60 m | 0.3 ~ 0.7 m |
    /// | `WEED` 낮은 잡초, 강돌 | 40 m | 0.1 ~ 0.4 m |
    /// | `CROP` 작물 (벼, 볏단, 밭작물) | 75 m | 0.2 ~ 2.1 m |
    /// </summary>
    public sealed class PlantLayer
    {
        /// <summary>큰 풀. 모양 0 ~ 2 억새, 3 ~ 4 갈대</summary>
        public static readonly PlantLayer SILVER = new PlantLayer
        {
            Index = 0,
            TimerName = "Plant_Silver",
            VariantCount = 5,
            CellReach = 7,
            CandidateSide = 16,
            StructureReach = 14.0f,
            CommandCapacity = 8192,
            Lod1Distance = 12.0f,
            Lod2Distance = 35.0f,
            Fade = new Vertex4f(80.0f, 100.0f, 45.0f, 90.0f),
            Thin = 0.5f,
            Top = 1.9f,
            Reach = 2.6f,
            WindScale = 1.0f,
            IsShadowed = true,
        };

        /// <summary>낮은 잡초. 발밑의 빈 곳을 채운다. 모양 0 ~ 2 잡초, 3 질경이, 4 ~ 5 물가의 강돌</summary>
        public static readonly PlantLayer WEED = new PlantLayer
        {
            Index = 1,
            TimerName = "Plant_Weed",
            VariantCount = 6,
            CellReach = 3,
            CandidateSide = 48,
            StructureReach = 3.5f,
            CommandCapacity = 8192,
            Lod1Distance = 10.0f,
            Lod2Distance = 22.0f,
            Fade = new Vertex4f(28.0f, 40.0f, 14.0f, 34.0f),
            Thin = 0.5f,
            Top = 0.38f,
            Reach = 0.50f,
            WindScale = 0.7f,
        };

        /// <summary>들꽃. 들판에 무더기로 난다. 모양 0 ~ 1 강아지풀, 2 ~ 3 쑥부쟁이, 4 ~ 5 산국</summary>
        public static readonly PlantLayer MEADOW = new PlantLayer
        {
            Index = 2,
            TimerName = "Plant_Meadow",
            VariantCount = 6,
            CellReach = 4,
            CandidateSide = 32,
            StructureReach = 3.0f,
            CommandCapacity = 4096,
            Lod1Distance = 8.0f,
            Lod2Distance = 20.0f,
            Fade = new Vertex4f(45.0f, 60.0f, 18.0f, 45.0f),
            Thin = 0.5f,
            Top = 0.62f,
            Reach = 0.75f,
            WindScale = 0.9f,
        };

        /// <summary>논밭의 작물. 모양 0 ~ 1 벼 (한 포기가 0.5 m 네모의 네 포기), 2 볏단, 3 콩, 4 수수, 5 고추, 6 배추, 7 무</summary>
        public static readonly PlantLayer CROP = new PlantLayer
        {
            Index = 3,
            TimerName = "Plant_Crop",
            VariantCount = 8,
            CellReach = 5,
            CandidateSide = 48,
            StructureReach = 0.5f,
            CommandCapacity = 16384,
            Lod1Distance = 7.0f,
            Lod2Distance = 20.0f,
            Fade = new Vertex4f(58.0f, 75.0f, 16.0f, 55.0f),
            Thin = 0.35f,
            Top = 0.95f,
            Reach = 0.80f,
            WindScale = 0.55f,
            IsCrop = true,
        };

        /// <summary>층의 번호. 셰이더와 메시가 이 번호로 층을 나눈다</summary>
        public int Index { get; private set; }

        /// <summary>GPU 시간의 이름</summary>
        public string TimerName { get; private set; }

        /// <summary>메시의 모양 수 (LOD 마다). 번호의 뜻은 `plant_place.comp` 의 `VARIANT_*` 와 같게</summary>
        public int VariantCount { get; private set; }

        /// <summary>캐릭터의 셀에서 한쪽으로 심는 셀 수. (이 수 x 16 m) 까지 심으므로 사라지는 거리보다 커야 한다</summary>
        public int CellReach { get; private set; }

        /// <summary>셀 한 변의 후보 수. 셀 하나에 (이 수의 제곱) 포기까지 심는다</summary>
        public int CandidateSide { get; private set; }

        /// <summary>집과 담이 이 거리 안에 있으면 풀이 달라진다 (m). `plant_place.comp` 의 `uWallTall`, `uWallShort`, `uWallMeadow` 의 끝 거리와 같게</summary>
        public float StructureReach { get; private set; }

        /// <summary>간접 명령 하나가 그릴 수 있는 포기 수</summary>
        public int CommandCapacity { get; private set; }

        /// <summary>LOD 1 이 시작하는 거리 (m)</summary>
        public float Lod1Distance { get; set; }

        /// <summary>LOD 2 가 시작하는 거리 (m)</summary>
        public float Lod2Distance { get; set; }

        /// <summary>가라앉기 시작하는 거리와 사라지는 거리 (캐릭터에서), 솎기 시작하는 거리와 끝나는 거리 (카메라에서) (m)</summary>
        public Vertex4f Fade { get; set; }

        /// <summary>솎기가 끝난 곳에 남는 비율 (1 = 솎지 않는다)</summary>
        public float Thin { get; set; }

        /// <summary>포기의 높이 (m, 크기 1)</summary>
        public float Top { get; private set; }

        /// <summary>포기가 옆으로 퍼지는 거리 (m, 크기 1). 밟혀 누웠을 때까지</summary>
        public float Reach { get; private set; }

        /// <summary>바람에 눕는 정도 (큰 풀 = 1)</summary>
        public float WindScale { get; private set; }

        /// <summary>그림자를 드리우는가. 키가 작은 층은 섀도맵의 한 칸(약 5 cm)보다 가늘어 넣지 않는다</summary>
        public bool IsShadowed { get; private set; }

        /// <summary>사람이 심은 작물인가. 줄 맞춰 심고(`crop_place.comp`), 절기에 따라 모습이 바뀌며, 메뉴의 풀 밀도를 따르지 않는다</summary>
        public bool IsCrop { get; private set; }

        /// <summary>한 변의 셀 수</summary>
        public int CellSide => CellReach * 2 + 1;

        /// <summary>셀 수</summary>
        public int CellCount => CellSide * CellSide;

        /// <summary>셀 하나에 심을 수 있는 포기 수</summary>
        public int CellCapacity => CandidateSide * CandidateSide;

        private PlantLayer() { }
    }
}