using Newtonsoft.Json;
using System.IO;

namespace Common.Theme
{
    /// <summary>지역 폴더의 목록(`trees.json`, `actors.json`)에 적힌 것 하나</summary>
    public abstract class ThemeItem
    {
        /// <summary>테마가 부르는 이름. **한 번 정하면 바꾸지 않는다**. 파일은 바꿔도 된다</summary>
        [JsonProperty("key")] public string Key { get; private set; }

        /// <summary>화면에 보이는 이름</summary>
        [JsonProperty("title")] public string Title { get; private set; }

        /// <summary>파일. 목록이 있는 폴더에서 본 경로이다</summary>
        [JsonProperty("file")] public string File { get; private set; }

        /// <summary>이제 쓰지 않는가. 번호를 다시 쓰지 않도록 줄은 남겨 둔다</summary>
        [JsonProperty("retired")] public bool IsRetired { get; private set; }

        /// <summary>목록이 있는 폴더 (전체 경로)</summary>
        [JsonIgnore] public string Folder { get; internal set; }

        /// <summary>파일의 전체 경로</summary>
        [JsonIgnore] public string FilePath => Path.Combine(Folder, File ?? "");
    }

    /// <summary>나무 한 종 (`Trees/trees.json`)</summary>
    public sealed class TreeModel : ThemeItem
    {
        /// <summary>데이터 수종 번호. 온 세계에서 하나이고, 저장 파일에 적히므로 **한 번 정하면 바꾸지 않는다**. 0 ~ 3 은 숲의 자리라 쓰지 않는다</summary>
        [JsonProperty("id")] public int Id { get; private set; }

        /// <summary>핫바의 아이콘 대용 글자</summary>
        [JsonProperty("label")] public string Label { get; private set; }

        /// <summary>가장 작은 나무의 크기 (배)</summary>
        [JsonProperty("scaleMin")] public float ScaleMin { get; private set; } = 0.8f;

        /// <summary>가장 큰 나무의 크기 (배)</summary>
        [JsonProperty("scaleMax")] public float ScaleMax { get; private set; } = 1.2f;
    }

    /// <summary>캐릭터 하나 (`Actors/actors.json`)</summary>
    public sealed class ActorModel : ThemeItem
    {
        /// <summary>엉덩이 뼈의 이름</summary>
        [JsonProperty("hipBone")] public string HipBone { get; private set; }

        /// <summary>모션 폴더 (`Res/Action` 아래). 뼈대가 같으면 테마가 달라도 함께 쓴다</summary>
        [JsonProperty("motions")] public string Motions { get; private set; }

        /// <summary>처음에 입고 있는 옷의 이름 (`clothes.json`)</summary>
        [JsonProperty("wears")] public string[] Wears { get; private set; } = new string[0];

        /// <summary>모션 폴더의 전체 경로</summary>
        [JsonIgnore] public string MotionFolder => Path.Combine(ProjectFolder.Motions, Motions ?? "");
    }

    /// <summary>옷 한 벌 (`Actors/clothes.json`)</summary>
    public sealed class ClothModel : ThemeItem
    {
        /// <summary>자리 (`bottom`, `top` 처럼 적는다). 한 자리에는 한 벌만 입는다</summary>
        [JsonProperty("slot")] public string Slot { get; private set; }

        /// <summary>이 옷이 맞는 캐릭터의 이름 (`actors.json`). 비어 있으면 누구나 입는다</summary>
        [JsonProperty("body")] public string Body { get; private set; }

        /// <summary>이 옷을 입으면 그리지 않는 재질 이름 (몸과 다른 옷)</summary>
        [JsonProperty("hides")] public string[] Hides { get; private set; } = new string[0];

        /// <summary>물들일 때 쓰는 천의 밝기 (그림의 평균 밝기, 0 ~ 1). 물들이지 않는 옷은 적지 않는다</summary>
        [JsonProperty("dyeBase")] public float DyeBase { get; private set; } = 1.0f;

        /// <summary>그 캐릭터의 몸에 맞는 옷인가</summary>
        public bool Fits(ActorModel actor) => string.IsNullOrEmpty(Body) || Body == actor.Key;
    }

    /// <summary>테마의 땅 텍스처. 모두 `Ground` 폴더의 그림 이름이다 (확장자를 뺀 것). 경로는 `ThemeProfile.FindGround` 로 찾는다</summary>
    public sealed class GroundTextures
    {
        /// <summary>높이마다의 땅 다섯 장. 낮은 곳부터이다</summary>
        [JsonProperty("levels")] public string[] Levels { get; private set; } = new string[0];

        /// <summary>바위</summary>
        [JsonProperty("rock")] public string Rock { get; private set; }

        /// <summary>바위의 지층 줄무늬 세기 (0 ~ 1). 쌓인 바위(퇴적암)는 1, 화강암은 0</summary>
        [JsonProperty("strata")] public float Strata { get; private set; } = 1.0f;

        /// <summary>땅 위에 놓인 바위. 4 m 마다 되풀이되고, `{이름}_normal` 그림이 함께 있어야 한다</summary>
        [JsonProperty("boulder")] public string Boulder { get; private set; }

        /// <summary>저절로 나는 바위의 양 (배). 0 이면 나지 않는다</summary>
        [JsonProperty("boulders")] public float BoulderDensity { get; private set; } = 1.0f;

        /// <summary>절벽에서 돌기둥과 촛대바위가 튀어나오는 정도 (배). 0 이면 절벽 메시를 만들지 않는다</summary>
        [JsonProperty("crags")] public float CragStrength { get; private set; } = 1.0f;

        /// <summary>절벽이 저절로 생기기 시작하는 땅의 경사 (도). 클수록 가파른 곳에만 생긴다</summary>
        [JsonProperty("cragSlope")] public float CragSlope { get; private set; } = 55.0f;

        /// <summary>이끼 낀 바위</summary>
        [JsonProperty("mossRock")] public string MossRock { get; private set; }

        /// <summary>길</summary>
        [JsonProperty("road")] public string Road { get; private set; }

        /// <summary>강바닥</summary>
        [JsonProperty("river")] public string River { get; private set; }

        /// <summary>가까이에서 더하는 결</summary>
        [JsonProperty("detail")] public string Detail { get; private set; }

        /// <summary>물의 법선</summary>
        [JsonProperty("waterNormal")] public string WaterNormal { get; private set; }
    }
}
