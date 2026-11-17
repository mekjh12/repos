using System;
using ZetaExt;

namespace Foliage.LSystem
{
    /// <summary>
    /// 수형(樹形) 프리셋 추상 베이스 클래스.
    /// 모든 수종/식생 프리셋은 이 클래스를 상속한다.
    ///
    /// 공통 헬퍼: N(), J(), Lerp()
    /// 필수 구현: RecommendedGenerations, Options(), BuildAxiom()
    /// </summary>
    public abstract class TreePresetBase
    {
        // ----------------------------------------------------------------
        // 공통 헬퍼
        // ----------------------------------------------------------------

        /// <summary>소수 셋째 자리까지만 찍어 문자열 길이를 줄인다.</summary>
        protected static string N(float v) => v.ToString("0.###");

        /// <summary>1-jitter ~ 1+jitter 범위의 배율 흔들림.</summary>
        protected static float J(LSystemUnif ls, float jitter)
            => ls.RandomFloat(1.0f - jitter, 1.0f + jitter);

        /// <summary>선형 보간.</summary>
        protected static float Lerp(float a, float b, float t) => a + (b - a) * t;

        // ----------------------------------------------------------------
        // 서브클래스 구현 계약
        // ----------------------------------------------------------------

        /// <summary>
        /// 이 수형의 권장 세대 수(n).
        /// 이 세대에서 성장이 끝나며, 더 늘려도 문자열이 변하지 않는다.
        /// </summary>
        public abstract int RecommendedGenerations { get; }

        /// <summary>
        /// 이 수형의 권장 메시 옵션. 반환값을 고쳐서 TreeLoader.Load에 넘기면 된다.
        /// </summary>
        public abstract TreeLoaderOptions Options(float scale = 0.05f);

        /// <summary>
        /// L-System 규칙을 등록하고 공리(Axiom)를 반환한다.
        /// Build() 내부에서 호출된다.
        /// </summary>
        protected abstract MString BuildAxiom(LSystemUnif ls);

        /// <summary>
        /// 규칙을 초기화하고 n세대 문자열을 생성해 반환한다.
        /// </summary>
        public MString Build(LSystemUnif ls, int n, bool debug = false)
        {
            ls.ClearRules();
            MString axiom = BuildAxiom(ls);
            return ls.Generate(axiom, n, debug);
        }
    }
}