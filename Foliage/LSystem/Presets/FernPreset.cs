using System;
using ZetaExt;

namespace Foliage.LSystem
{
    /// <summary>
    /// 고사리 (Dryopteris) — 방사형 깃꼴 엽상체.
    ///
    /// 기호:
    ///   P(l, w, d) : 엽상체 (l=잎자루 길이, w=소엽 기준 길이, d=처짐 계수)
    ///   Q(len, pw, u) : 소엽자루 한 마디 — 소엽편(A) 붙임
    /// </summary>
    public sealed class FernPreset : TreePresetBase
    {
        public override int RecommendedGenerations => 1;

        public override TreeLoaderOptions Options(float scale = 0.05f) => new TreeLoaderOptions
        {
            Scale = scale,
            PipeExponent = 0f,
            Taper = 1f,
            TrunkSegs = 4,
            TrunkRings = 1,
            Branch1Segs = 3,
            Branch1Rings = 1,
            Branch2Segs = 3,
            Branch2Rings = 1,
            Leaves = true,
            LeavesPerNode = 2,
            LeafLength = 6.5f,
            LeafWidth = 0.55f,
            LeafSpan = 0.85f,
            LeafTilt = 15f,
            LeafSizeJitter = 0.2f,
            LeafRollJitter = 5f,
            LeafRotCount = 1,
            LeafMinDepth = 2,
            BranchJitter = 2f,
            Caps = false,
        };

        protected override MString BuildAxiom(LSystemUnif ls)
        {
            // ── P: 엽상체 한 장 ─────────────────────────────────────────
            ls.AddRule(ProductionNumber.P1, "P", varCount: 3,
                condition: null,
                func: (t, p, nn, g) =>
                {
                    float l = t[0], leafBase = t[1], d = t[2];
                    const int segs = 12;
                    float seg = l / segs;
                    string txt = "";

                    for (int i = 0; i < segs; i++)
                    {
                        float u = (float)i / (segs - 1);
                        float wi = 0.5f * (1f - 0.75f * u);
                        float droop = i < 3
                            ? -1.5f * (3 - i)
                            : d * (1.2f + 2.0f * (u - 0.25f)) * J(ls, 0.15f);

                        txt += $"!({N(wi)})&({N(droop)})F({N(seg * J(ls, 0.08f))})";

                        if (i >= 1)
                        {
                            float pinnulaLen = leafBase * (float)Math.Sin(Math.PI * Math.Min(1.0, u * 2.0)) * J(ls, 0.2f);
                            if (pinnulaLen > 0.5f)
                            {
                                float pa = ls.RandomFloat(62f, 78f);
                                txt += $"[+({N(pa)})&(5)!(0.12)Q({N(pinnulaLen)},0,{N(u)})]" +
                                       $"[-({N(pa)})&(5)!(0.12)Q({N(pinnulaLen)},0,{N(u)})]";
                            }
                        }
                    }
                    return MString.Parse(txt, g);
                });

            // ── Q: 소엽자루 ─────────────────────────────────────────────
            ls.AddRule(ProductionNumber.P2, "Q", varCount: 3,
                condition: null,
                func: (t, p, nn, g) =>
                {
                    float l = t[0];
                    int qsegs = ls.RandomFloat() < 0.5f ? 4 : 3;
                    float qs = l / qsegs;
                    string txt = "";
                    for (int i = 0; i < qsegs; i++)
                    {
                        float wu = 0.12f * (1f - 0.6f * i / qsegs);
                        float droop = 2f + 3f * i / qsegs;
                        txt += $"!({N(wu)})&({N(droop)})F({N(qs)})A";
                    }
                    return MString.Parse(txt, g);
                });

            // ── 공리: 엽상체 8~12장 방사형 ──────────────────────────────
            int frondCount = (int)ls.RandomFloat(8f, 13f);
            string s = "";
            for (int i = 0; i < frondCount; i++)
            {
                float roll = 360f * i / frondCount + ls.RandomFloat(-18f, 18f);
                float riseAngle = ls.RandomFloat(60f, 82f);
                float l = ls.RandomFloat(28f, 42f) * J(ls, 0.15f);
                float leafBase = ls.RandomFloat(8f, 13f);
                float droop = ls.RandomFloat(0.6f, 1.0f);
                s += $"[/({N(roll)})&({N(riseAngle)})P({N(l)},{N(leafBase)},{N(droop)})]";
            }

            // 고사리순(새순)
            int fiddleCount = (int)ls.RandomFloat(2f, 4f);
            for (int i = 0; i < fiddleCount; i++)
            {
                float roll = ls.RandomFloat(0f, 360f);
                s += $"[/({N(roll)})&(50)!(0.4)F(3)";
                float a = 20f;
                for (int c = 0; c < 7; c++)
                {
                    s += $"&({N(a)})!({N(0.4f - 0.04f * c)})F({N(1.8f - 0.15f * c)})";
                    a += 10f;
                }
                s += "]";
            }

            return MString.Parse(s, null);
        }
    }
}