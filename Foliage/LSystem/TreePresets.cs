using ZetaExt;

namespace Foliage.LSystem
{
    /// <summary>
    /// 수형(樹形)별 L-System 규칙 모음 — 야자수, 대나무, 활엽수.
    ///
    /// 사용법:
    ///     var ls = new LSystemUnif(rnd);
    ///     int n = TreePresets.RecommendedGenerations(TreePresets.Kind.Palm);
    ///     MString sentence = TreePresets.Build(ls, TreePresets.Kind.Palm, n);
    ///     var opt = TreePresets.Options(TreePresets.Kind.Palm);
    ///     RawModel3d tree = TreeLoader.Load(sentence, opt, ls.GlobalParameter, out float height);
    /// </summary>
    public static class TreePresets
    {
        // ※ .lsys 파일의 preset 번호와 호환되도록 새 수형은 항상 enum 끝에 추가한다.
        public enum Kind
        {
            Palm,       // 야자수     - 휘어진 외줄기 + 아치형 깃꼴 잎, 꼭대기 코코넛(K)
            Bamboo,     // 대나무     - 마디 있는 여러 줄기, 위쪽 마디에 잔가지·잎
            Broadleaf,  // 활엽수     - 맨 줄기 + 원가지 2~3갈래 + 어긋나기 재귀 분기, 둥근 수관
        }

        // ── 팩토리: Kind → 프리셋 인스턴스 ─────────────────────────────
        private static readonly TreePresetBase[] _presets =
        {
            new PalmPreset(),       // Kind.Palm      = 0
            new BambooPreset(),     // Kind.Bamboo     = 1
            new BroadleafPreset(),  // Kind.Broadleaf  = 2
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