using ZetaExt;

namespace Foliage.LSystem
{
    /// <summary>
    /// 수목·하층 식생 L-System 프리셋 통합 클래스.
    ///
    /// 사용법:
    ///     var ls = new LSystemUnif(rnd);
    ///     int n = PlantPresets.RecommendedGenerations(PlantPresets.Kind.Palm);
    ///     MString sentence = PlantPresets.Build(ls, PlantPresets.Kind.Palm, n);
    ///     var opt = PlantPresets.Options(PlantPresets.Kind.Palm);
    ///     RawModel3d tree = TreeLoader.Load(sentence, opt, ls.GlobalParameter, out float height);
    ///
    /// ※ .lsys 파일의 preset 번호와 호환되도록 새 수형은 항상 enum 끝에 추가한다.
    /// </summary>
    public static class PlantPresets
    {
        public enum Kind
        {
            // ── 수목 ────────────────────────────────────────────────────
            Palm,       // 야자수     - 휘어진 외줄기 + 아치형 깃꼴 잎, 꼭대기 코코넛(K)
            Bamboo,     // 대나무     - 마디 있는 여러 줄기, 위쪽 마디에 잔가지·잎
            Broadleaf,  // 활엽수     - 맨 줄기 + 원가지 2~3갈래 + 어긋나기 재귀 분기, 둥근 수관

            // ── 하층 식생 ────────────────────────────────────────────────
            Fern,       // 고사리 (Dryopteris)    - 방사형 깃꼴 엽상체
            HorseTail,  // 속새 (Equisetum)       - 마디 있는 외줄기 + 가는 윤생 가지
            Grass,      // 볏과 풀 (Poaceae)      - 분얼 다발 + 이삭
            Sedge,      // 사초 (Carex)           - 삼릉 줄기 + 이삭
            Shrub,      // 관목 덤불 (Understory) - 낮고 무성한 소형 덤불
        }

        // ── 팩토리: Kind → 프리셋 인스턴스 ─────────────────────────────
        private static readonly TreePresetBase[] _presets =
        {
            new PalmPreset(),       // Kind.Palm       = 0
            new BambooPreset(),     // Kind.Bamboo     = 1
            new BroadleafPreset(),  // Kind.Broadleaf  = 2
            new FernPreset(),       // Kind.Fern       = 3
            new HorseTailPreset(),  // Kind.HorseTail  = 4
            new GrassPreset(),      // Kind.Grass      = 5
            new SedgePreset(),      // Kind.Sedge      = 6
            new ShrubPreset(),      // Kind.Shrub      = 7
        };

        private static TreePresetBase Get(Kind kind) => _presets[(int)kind];

        // ── 편의 메서드 ──────────────────────────────────────────────────

        public static int RecommendedGenerations(Kind kind)
            => Get(kind).RecommendedGenerations;

        public static TreeLoaderOptions Options(Kind kind, float scale = 0.05f)
            => Get(kind).Options(scale);

        public static MString Build(LSystemUnif ls, Kind kind, int n, bool debug = false)
            => Get(kind).Build(ls, n, debug);
    }
}