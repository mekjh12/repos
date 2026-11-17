using System;
using ZetaExt;

namespace Foliage.LSystem
{
    /// <summary>
    /// 대나무 — 마디 있는 여러 줄기, 위쪽 마디에 잔가지·잎.
    /// </summary>
    public sealed class BambooPreset : TreePresetBase
    {
        public override int RecommendedGenerations => 2;

        public override TreeLoaderOptions Options(float scale = 0.05f) => new TreeLoaderOptions
        {
            Scale = scale,
            PipeExponent = 0f,
            Taper = 1f,
            LeavesPerNode = 1,
            LeafLength = 7.0f,
            LeafWidth = 0.5f,
            LeafSpan = 0.9f,
            LeafTilt = 0f,
            LeafMinDepth = 1,
            BranchJitter = 1f,
            TrunkSegs = 1,
            Branch1Segs = 5,
            Branch1Rings = 1,
            LeafRotCount = 1,
        };

        protected override MString BuildAxiom(LSystemUnif ls)
        {
            // ── C: 줄기 단위 ─────────────────────────────────────────────
            ls.AddRule(ProductionNumber.P1, "C", varCount: 3,
                condition: null,
                func: (t, p, nn, g) =>
                {
                    int k = (int)t[0];
                    float w = t[1], l = t[2];
                    float side = ls.RandomFloat(0f, 360f);
                    string txt = "";

                    for (int i = 0; i < k; i++)
                    {
                        float u = (float)i / k;
                        float li = l * (0.5f + 0.7f * (float)Math.Sin(Math.PI * u));
                        float wi = w * (1f - 0.45f * u);
                        txt += $"!({N(wi)})F({N(li)})!({N(wi * 1.12f)})F(0.5)";

                        if (u > 0.45f)
                        {
                            side += 180f + ls.RandomFloat(-25f, 25f);
                            float tl = l * Lerp(0.9f, 0.45f, u);
                            txt += $"[/({N(side)})&({N(ls.RandomFloat(40f, 60f))})T({N(tl)},{N(wi * 0.22f)})]";
                        }
                        txt += $"&({N(0.2f + 1.6f * u * u)})";
                    }
                    txt += $"!({N(w * 0.5f)})F({N(l * 0.4f)})A";
                    return MString.Parse(txt, g);
                });

            // ── T: 가지 끝 잎 ───────────────────────────────────────────
            ls.AddRule(ProductionNumber.P2, "T", varCount: 2,
                condition: null,
                func: (t, p, nn, g) =>
                {
                    string txt = "";
                    int leafCount = 1;
                    for (int i = 0; i < leafCount; i++)
                    {
                        float pitch = 30f + i * 8f;
                        float roll = i * (360f / leafCount) + ls.RandomFloat(-10f, 10f);
                        txt += $"[/({N(roll)})&({N(pitch)})A]";
                        txt += $"[/({N(roll + 90f)})&({N(pitch)})A]";
                    }
                    return MString.Parse(txt, g);
                });

            // ── 공리: 대 클러스터 ────────────────────────────────────────
            string s = "!(1.6)";
            const int culms = 12;
            for (int i = 0; i < culms; i++)
            {
                float roll = 360f * i / culms + ls.RandomFloat(-25f, 25f);
                float spread = ls.RandomFloat(2f, 14f);
                float lean = ls.RandomFloat(2f, 10f);
                int k = (int)ls.RandomFloat(13f, 19f);
                float w = ls.RandomFloat(1.1f, 1.6f);
                float l = ls.RandomFloat(11f, 15f);
                s += $"[/({N(roll)})&(90)!(0.9)F({N(spread)})^({N(90f - lean)})C({k},{N(w)},{N(l)})]";
            }
            s += $"[/({N(ls.RandomFloat(0f, 360f))})&(90)!(0.9)F(9)^(85)!(1.4)F(6)!(1)F(4)!(0.5)F(3)]";

            return MString.Parse(s, null);
        }
    }
}