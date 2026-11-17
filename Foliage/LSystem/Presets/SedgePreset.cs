using System;
using ZetaExt;

namespace Foliage.LSystem
{
    /// <summary>
    /// 사초 (Carex) — 삼릉 줄기 + 이삭.
    ///
    /// 기호:
    ///   C(h) : 줄기 마디
    ///   L(l) : 잎 한 장
    /// </summary>
    public sealed class SedgePreset : TreePresetBase
    {
        public override int RecommendedGenerations => 1;

        public override TreeLoaderOptions Options(float scale = 0.05f) => new TreeLoaderOptions
        {
            Scale = scale,
            PipeExponent = 0f,
            Taper = 0.9f,
            TrunkSegs = 3,
            TrunkRings = 1,
            Branch1Segs = 3,
            Branch1Rings = 1,
            Leaves = true,
            LeavesPerNode = 1,
            LeafLength = 18f,
            LeafWidth = 0.59f,
            LeafSpan = 0.9f,
            LeafTilt = 8f,
            LeafSizeJitter = 0.2f,
            LeafRollJitter = 10f,
            LeafRotCount = 1,
            LeafMinDepth = 1,
            BranchJitter = 1.5f,
            Caps = false,
        };

        protected override MString BuildAxiom(LSystemUnif ls)
        {
            const int nodeCount = 8;

            // ── C: 줄기 마디 (120° 간격으로 잎 붙임) ────────────────────
            ls.AddRule(ProductionNumber.P1, "C", varCount: 1,
                condition: (t, p, nn) => t[0] < nodeCount,
                func: (t, p, nn, g) =>
                {
                    float h = t[0];
                    float u = h / nodeCount;

                    float thick = 0.55f * (1f - 0.5f * u);
                    float segLen = Lerp(3.5f, 2f, u) * J(ls, 0.1f);
                    float leafRoll = h * 120f + ls.RandomFloat(-8f, 8f);
                    float leafLen = Lerp(32f, 10f, u) * J(ls, 0.18f);

                    string txt = $"!({N(thick)})F({N(segLen)})";
                    txt += $"[/({N(leafRoll)})L({N(leafLen)})]";
                    txt += $"C({N(h + 1)})";
                    return MString.Parse(txt, g);
                });

            // ── C: 꼭대기 (숫이삭+암이삭) ───────────────────────────────
            ls.AddRule(ProductionNumber.P1, "C", varCount: 1,
                condition: (t, p, nn) => t[0] >= nodeCount,
                func: (t, p, nn, g) =>
                {
                    string txt = "!(0.3)F(2)!(0.5)F(3)!(0.3)F(4)A";
                    int pistillate = (int)ls.RandomFloat(2f, 4f);
                    for (int i = 0; i < pistillate; i++)
                    {
                        float roll = 120f * i + ls.RandomFloat(-20f, 20f);
                        float ang = ls.RandomFloat(55f, 75f);
                        float il = ls.RandomFloat(6f, 10f);
                        txt += $"[/({N(roll)})&({N(ang)})!(0.2)F({N(il * 0.5f)})&(20)!(0.15)F({N(il * 0.5f)})A]";
                    }
                    return MString.Parse(txt, g);
                });

            // ── L: 잎 (직립 2/3 + 처지는 1/3) ──────────────────────────
            ls.AddRule(ProductionNumber.P2, "L", varCount: 1,
                condition: null,
                func: (t, p, nn, g) =>
                {
                    float l = t[0];
                    float thick = 0.15f;
                    float segA = l * 0.65f;
                    float segB = l * 0.35f;
                    float kink = ls.RandomFloat(28f, 45f);
                    return MString.Parse(
                        $"!({N(thick)})&(3)F({N(segA * 0.5f)})A" +
                        $"&(3)F({N(segA * 0.5f)})" +
                        $"&({N(kink)})!({N(thick * 0.65f)})F({N(segB * 0.5f)})A" +
                        $"&(15)!({N(thick * 0.4f)})F({N(segB * 0.5f)})A", g);
                });

            // ── 공리: 포기 (5~10대) ──────────────────────────────────────
            int culmCount = (int)ls.RandomFloat(5f, 11f);
            string s = "";
            for (int i = 0; i < culmCount; i++)
            {
                float roll = 360f * i / culmCount + ls.RandomFloat(-25f, 25f);
                float lean = ls.RandomFloat(0f, 12f) * J(ls, 0.4f);
                s += $"[/({N(roll)})&({N(lean)})C(0)]";
            }

            return MString.Parse(s, null);
        }
    }
}