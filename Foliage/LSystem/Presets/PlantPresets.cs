using System;
using System.Collections.Generic;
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
    /// ※ .lsys / .ftree 의 preset 번호와 호환되도록 새 수형은 항상 enum 끝에 추가한다.
    ///    번호는 웹 편집기(PlantPresets.js Kind)와 같다. 8·9 (바나나·은행나무)는 C# 에 프리셋이 없어 비어 있다.
    /// </summary>
    public static class PlantPresets
    {
        public enum Kind
        {
            // ── 수목 ────────────────────────────────────────────────────
            Palm = 0,       // 야자수     - 휘어진 외줄기 + 아치형 깃꼴 잎, 꼭대기 코코넛(K)
            Bamboo = 1,     // 대나무     - 마디 있는 여러 줄기, 위쪽 마디에 잔가지·잎
            Broadleaf = 2,  // 활엽수     - 맨 줄기 + 원가지 2~3갈래 + 어긋나기 재귀 분기, 둥근 수관

            // ── 하층 식생 ────────────────────────────────────────────────
            Fern = 3,       // 고사리 (Dryopteris)    - 방사형 깃꼴 엽상체
            HorseTail = 4,  // 속새 (Equisetum)       - 마디 있는 외줄기 + 가는 윤생 가지
            Grass = 5,      // 볏과 풀 (Poaceae)      - 분얼 다발 + 이삭
            Sedge = 6,      // 사초 (Carex)           - 삼릉 줄기 + 이삭
            Shrub = 7,      // 관목 덤불 (Understory) - 낮고 무성한 소형 덤불

            // ── 웹 편집기에서 추가한 수목 (번호 8·9 는 건너뜀) ─────────────
            KoreanPine = 10,     // 한국 소나무 - S자 주간 + 구름 모양 솔잎
            WeepingWillow = 11,  // 버드나무    - 사방으로 뻗는 주 가지 + 길게 처지는 수양가지
        }

        // ── 팩토리: Kind → 프리셋 인스턴스 (번호가 건너뛰므로 딕셔너리) ─────
        private static readonly Dictionary<Kind, TreePresetBase> _presets = new Dictionary<Kind, TreePresetBase>
        {
            { Kind.Palm,          new PalmPreset() },
            { Kind.Bamboo,        new BambooPreset() },
            { Kind.Broadleaf,     new BroadleafPreset() },
            { Kind.Fern,          new FernPreset() },
            { Kind.HorseTail,     new HorseTailPreset() },
            { Kind.Grass,         new GrassPreset() },
            { Kind.Sedge,         new SedgePreset() },
            { Kind.Shrub,         new ShrubPreset() },
            { Kind.KoreanPine,    new KoreanPinePreset() },
            { Kind.WeepingWillow, new WeepingWillowPreset() },
        };

        private static TreePresetBase Get(Kind kind)
        {
            if (!_presets.TryGetValue(kind, out TreePresetBase preset))
                throw new ArgumentOutOfRangeException(nameof(kind), $"알 수 없는 프리셋: {kind}");
            return preset;
        }

        // ── 편의 메서드 ──────────────────────────────────────────────────

        public static int RecommendedGenerations(Kind kind)
            => Get(kind).RecommendedGenerations;

        public static TreeLoaderOptions Options(Kind kind, float scale = 0.05f)
            => Get(kind).Options(scale);

        public static MString Build(LSystemUnif ls, Kind kind, int n, bool debug = false)
            => Get(kind).Build(ls, n, debug);
    }
}