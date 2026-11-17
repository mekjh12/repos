using System;
using ZetaExt;

namespace Foliage.LSystem
{
    /// <summary>
    /// 관목 덤불 (Understory Shrub) — 낮고 무성하게 퍼지는 소형 덤불.
    ///
    /// 기호:
    ///   B(l, w) : 가지 (l = 길이, w = 굵기)
    /// </summary>
    public sealed class ShrubPreset : TreePresetBase
    {
        public override int RecommendedGenerations => 2;

        public override TreeLoaderOptions Options(float scale = 0.05f) => new TreeLoaderOptions
        {
            Scale = scale,
            PipeExponent = 1.8f,
            Taper = 1f,
            TrunkSegs = 5,
            TrunkRings = 2,
            Branch1Segs = 4,
            Branch1Rings = 1,
            Branch2Segs = 3,
            Branch2Rings = 1,
            Leaves = true,
            LeavesPerNode = 6,
            LeafLength = 5f,
            LeafWidth = 0.4f,
            LeafSpan = 0.6f,
            LeafTilt = 50f,
            LeafSizeJitter = 0.3f,
            LeafRollJitter = 25f,
            LeafRotCount = 2,
            LeafMinDepth = 1,
            BranchJitter = 5f,
            Caps = true,
        };

        protected override MString BuildAxiom(LSystemUnif ls)
        {
            const float wMin = 0.4f;

            // ── B: 2~3갈래 분지 ──────────────────────────────────────────
            ls.AddRule(ProductionNumber.P1, "B", varCount: 2,
                condition: (t, p, nn) => t[1] > wMin,
                func: (t, p, nn, g) =>
                {
                    float l = t[0], w = t[1];
                    float jl = l * J(ls, 0.15f);
                    float dip = ls.RandomFloat(-6f, 10f);
                    string txt = $"!({N(w)})&({N(dip)})+({N(ls.RandomFloat(-12f, 12f))})F({N(jl)})";

                    int cnt = ls.RandomFloat() < 0.5f ? 2 : 3;
                    float r0 = ls.RandomFloat(0f, 360f);
                    for (int i = 0; i < cnt; i++)
                    {
                        float roll = r0 + 360f * i / cnt + ls.RandomFloat(-25f, 25f);
                        float ang = ls.RandomFloat(28f, 50f);
                        float bl = l * Lerp(0.72f, 0.6f, (float)i / cnt) * J(ls, 0.2f);
                        float bw = w * Lerp(0.68f, 0.55f, (float)i / cnt);
                        txt += $"[/({N(roll)})&({N(ang)})B({N(bl)},{N(bw)})]";
                    }
                    return MString.Parse(txt, g);
                },
                probability: 0.65f);

            // ── B: 한쪽 곁가지 + 연장 ───────────────────────────────────
            ls.AddRule(ProductionNumber.P1, "B", varCount: 2,
                condition: (t, p, nn) => t[1] > wMin,
                func: (t, p, nn, g) =>
                {
                    float l = t[0], w = t[1];
                    float jl = l * J(ls, 0.15f);
                    float dip = ls.RandomFloat(-5f, 8f);
                    string side = ls.RandomFloat() < 0.5f ? "+" : "-";
                    float ang = ls.RandomFloat(32f, 55f);
                    return MString.Parse(
                        $"!({N(w)})&({N(dip)})F({N(jl)})" +
                        $"[{side}({N(ls.RandomFloat(25f, 45f))})&({N(ang)})B({N(l * 0.65f)},{N(w * 0.6f)})]" +
                        $"B({N(l * 0.82f)},{N(w * 0.78f)})", g);
                },
                probability: 0.35f);

            // ── B: 말단 가지 (잎 뭉치) ──────────────────────────────────
            ls.AddRule(ProductionNumber.P1, "B", varCount: 2,
                condition: (t, p, nn) => t[1] <= wMin,
                func: (t, p, nn, g) =>
                {
                    float l = t[0], w = t[1];
                    string txt = $"!({N(w)})F({N(l * 0.4f)})A";
                    for (int i = 0; i < 3; i++)
                    {
                        float roll = ls.RandomFloat(0f, 360f);
                        float ang = ls.RandomFloat(30f, 65f);
                        txt += $"[/({N(roll)})&({N(ang)})!(0.2)F({N(l * 0.3f)})A]";
                    }
                    return MString.Parse(txt, g);
                });

            // ── 공리: 밑동 2~5개 주줄기 ─────────────────────────────────
            int stemCount = (int)ls.RandomFloat(2f, 6f);
            string s = "";
            for (int i = 0; i < stemCount; i++)
            {
                float roll = 360f * i / stemCount + ls.RandomFloat(-30f, 30f);
                float lean = ls.RandomFloat(15f, 40f);
                float l0 = ls.RandomFloat(14f, 22f);
                float w0 = ls.RandomFloat(1.4f, 2.2f);
                s += $"[/({N(roll)})!(2.0)F(3)&({N(lean)})B({N(l0)},{N(w0)})]";
            }

            return MString.Parse(s, null);
        }
    }
}