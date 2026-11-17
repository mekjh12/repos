using System;
using ZetaExt;

namespace Foliage.LSystem
{
    /// <summary>
    /// 속새 (Equisetum) — 마디 있는 외줄기 + 가는 윤생 가지.
    ///
    /// 기호:
    ///   S(h) : 줄기 마디 (h = 마디 번호)
    ///   W(l, k) : 윤생 가지 한 개
    /// </summary>
    public sealed class HorseTailPreset : TreePresetBase
    {
        public override int RecommendedGenerations => 1;

        public override TreeLoaderOptions Options(float scale = 0.05f) => new TreeLoaderOptions
        {
            Scale = scale,
            PipeExponent = 0f,
            Taper = 1f,
            TrunkSegs = 5,
            TrunkRings = 1,
            Branch1Segs = 3,
            Branch1Rings = 1,
            Leaves = true,
            LeavesPerNode = 3,
            LeafLength = 10f,
            LeafWidth = 0.04f,
            LeafSpan = 1.0f,
            LeafTilt = 30f,
            LeafSizeJitter = 0.1f,
            LeafRotCount = 2,
            LeafMinDepth = 1,
            BranchJitter = 0.5f,
            Caps = false,
        };

        protected override MString BuildAxiom(LSystemUnif ls)
        {
            const int nodeCount = 14;

            // ── S: 줄기 마디 ─────────────────────────────────────────────
            ls.AddRule(ProductionNumber.P1, "S", varCount: 1,
                condition: (t, p, nn) => t[0] < nodeCount,
                func: (t, p, nn, g) =>
                {
                    float h = t[0];
                    float u = h / nodeCount;

                    float thick = 0.8f * (1f - 0.55f * u);
                    float nodeLen = 4.5f * (float)Math.Sin(Math.PI * Math.Min(1.0, u * 1.6 + 0.1)) * J(ls, 0.08f);
                    nodeLen = Math.Max(0.8f, nodeLen);

                    float thickRing = thick * 1.18f;
                    int whorls = (int)Lerp(6f, 4f, u);
                    float branchLen = Lerp(18f, 2.5f, u) * J(ls, 0.12f);

                    string txt = $"!({N(thick * 0.75f)})F(0.4)!({N(thickRing)})F(0.3)!({N(thick)})F({N(nodeLen)})";

                    if (branchLen > 1f)
                    {
                        float roll0 = h * (360f / whorls * 0.5f) + ls.RandomFloat(-8f, 8f);
                        for (int i = 0; i < whorls; i++)
                        {
                            float roll = roll0 + 360f * i / whorls;
                            float ang = ls.RandomFloat(70f, 85f);
                            txt += $"[/({N(roll)})&({N(ang)})W({N(branchLen)},0)]";
                        }
                    }
                    txt += $"S({N(h + 1)})";
                    return MString.Parse(txt, g);
                });

            // ── S: 꼭대기 (포자낭이삭) ──────────────────────────────────
            ls.AddRule(ProductionNumber.P1, "S", varCount: 1,
                condition: (t, p, nn) => t[0] >= nodeCount,
                func: (t, p, nn, g) =>
                    MString.Parse("!(0.5)F(1.5)!(0.7)F(2)!(0.9)F(1.5)!(0.6)F(2)!(0.3)F(1.5)", g));

            // ── W: 윤생 가지 ─────────────────────────────────────────────
            ls.AddRule(ProductionNumber.P2, "W", varCount: 2,
                condition: (t, p, nn) => t[1] < 3,
                func: (t, p, nn, g) =>
                {
                    float l = t[0], k = t[1];
                    float droop = 5f + 8f * k;
                    float wi = 0.18f * (1f - 0.3f * k / 3f);
                    float seg = l * 0.38f;
                    return MString.Parse(
                        $"!({N(wi)})&({N(droop)})F({N(seg)})A" +
                        $"W({N(l * 0.68f)},{N(k + 1)})", g);
                });

            ls.AddRule(ProductionNumber.P2, "W", varCount: 2,
                condition: (t, p, nn) => t[1] >= 3,
                func: (t, p, nn, g) => MString.Parse($"!(0.1)F({N(t[0] * 0.3f)})A", g));

            // ── 공리: 1~3개 줄기 클러스터 ───────────────────────────────
            int culmCount = (int)ls.RandomFloat(1f, 4f);
            string s = "";
            for (int i = 0; i < culmCount; i++)
            {
                float roll = 360f * i / culmCount + ls.RandomFloat(-30f, 30f);
                float lean = ls.RandomFloat(1f, 6f);
                float baseH = ls.RandomFloat(0f, 3f);
                s += $"[/({N(roll)})&({N(85f - lean)})!(1.0)F({N(baseH)})S(0)]";
            }

            return MString.Parse(s, null);
        }
    }
}