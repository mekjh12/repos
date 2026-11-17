using ZetaExt;

namespace Foliage.LSystem
{
    /// <summary>
    /// 하층 식생(Lower Vegetation) L-System 규칙 모음.
    /// 고사리·속새·볏과풀·사초·관목 덤불 등 지면 가까이 자라는 식물을 생성한다.
    ///
    /// 사용법:
    ///     var ls = new LSystemUnif(rnd);
    ///     int n = GrassPresets.RecommendedGenerations(GrassPresets.Kind.Fern);
    ///     MString sentence = GrassPresets.Build(ls, GrassPresets.Kind.Fern, n);
    ///     var opt = GrassPresets.Options(GrassPresets.Kind.Fern, scale: 0.05f);
    ///     RawModel3d plant = TreeLoader.Load(sentence, opt, ls.GlobalParameter, out float height);
    /// </summary>
    public static class GrassPresets
    {
        // ※ .lsys 파일의 preset 번호와 호환되도록 새 수형은 항상 enum 끝에 추가한다.
        public enum Kind
        {
            Fern,       // 고사리 (Dryopteris) - 땅에서 방사형으로 퍼지는 깃꼴 엽상체
            HorseTail,  // 속새 (Equisetum) - 마디 있는 외줄기 + 가는 윤생 가지
            Grass,      // 볏과 풀 (Poaceae) - 아래로 늘어지는 가늘고 긴 잎 다발
            Sedge,      // 사초 (Carex) - 삼릉형 줄기 + 곧추서는 선형 잎 다발
            Shrub,      // 관목/잡초 덤불 (Understory Shrub) - 낮고 무성하게 퍼지는 소형 덤불
        }

        // ── 팩토리: Kind → 프리셋 인스턴스 ─────────────────────────────
        private static readonly TreePresetBase[] _presets =
        {
            new FernPreset(),       // Kind.Fern       = 0
            new HorseTailPreset(),  // Kind.HorseTail  = 1
            new GrassPreset(),      // Kind.Grass      = 2
            new SedgePreset(),      // Kind.Sedge      = 3
            new ShrubPreset(),      // Kind.Shrub      = 4
        };

        private static TreePresetBase Get(Kind kind) => _presets[(int)kind];

        // ── 편의 메서드 (기존 호출부 호환) ──────────────────────────────

        public static int RecommendedGenerations(Kind kind)
            => Get(kind).RecommendedGenerations;

        public static TreeLoaderOptions Options(Kind kind, float scale = 0.05f)
            => Get(kind).Options(scale);

        public static MString Build(LSystemUnif ls, Kind kind, int n, bool debug = false)
            => Get(kind).Build(ls, n, debug);
    }
}