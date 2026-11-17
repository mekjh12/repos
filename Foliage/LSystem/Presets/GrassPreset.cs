using System;
using ZetaExt;

namespace Foliage.LSystem
{
    /// <summary>
    /// 볏과 풀 (Poaceae) — 분얼 다발 + 이삭.
    ///
    /// 기호:
    ///   G(h, r) : 대 한 마디 (h = 마디 번호, r = 롤 방향 0/1)
    ///   E(l, k) : 이삭 가지
    /// </summary>
    public sealed class GrassPreset : TreePresetBase
    {
        public override int RecommendedGenerations => 1;

        public override TreeLoaderOptions Options(float scale = 0.05f) => new TreeLoaderOptions
        {
            Scale = scale,
            PipeExponent = 0f,
            Taper = 1f,
            TrunkSegs = 3,
            TrunkRings = 1,
            Branch1Segs = 3,
            Branch1Rings = 1,
            Leaves = true,
            LeavesPerNode = 1,
            LeafLength = 20f,
            LeafWidth = 0.62f,
            LeafSpan = 1.0f,
            LeafTilt = 5f,
            LeafSizeJitter = 0.3f,
            LeafRollJitter = 15f,
            LeafRotCount = 1,
            LeafMinDepth = 1,
            BranchJitter = 3f,
            Caps = false,
        };

        protected override MString BuildAxiom(LSystemUnif ls)
        {
            const int nodeCount = 7;

            // ── G: 대 마디 ───────────────────────────────────────────────
            ls.AddRule(ProductionNumber.P1, "G", varCount: 2,
                condition: (t, p, nn) => t[0] < nodeCount,
                func: (t, p, nn, g) =>
                {
                    float h = t[0], side = t[1];
                    float u = h / nodeCount;

                    float thick = 0.6f * (1f - 0.7f * u);
                    float segLen = Lerp(3f, 8f, (float)Math.Sin(Math.PI * u)) * J(ls, 0.12f);
                    segLen = Math.Max(2f, segLen);

                    float bendOut = Lerp(0f, 7f, u * u) * J(ls, 0.3f);

                    float leafRoll = side < 0.5f ? 0f : 180f;
                    leafRoll += ls.RandomFloat(-15f, 15f);
                    float leafBase = ls.RandomFloat(55f, 72f);
                    float leafLen = Lerp(28f, 14f, u) * J(ls, 0.2f);
                    float leafThick = thick * 0.4f;

                    string txt = $"!({N(thick)})&({N(bendOut)})F({N(segLen)})";
                    txt += $"[/({N(leafRoll)})&({N(leafBase)})!({N(leafThick)})F({N(leafLen * 0.3f)})";
                    txt += $"&({N(ls.RandomFloat(5f, 18f))})F({N(leafLen * 0.4f)})";
                    txt += $"&({N(ls.RandomFloat(8f, 22f))})!({N(leafThick * 0.5f)})F({N(leafLen * 0.3f)})A]";
                    txt += $"G({N(h + 1)},{N(1f - side)})";
                    return MString.Parse(txt, g);
                });

            // ── G: 꼭대기 (이삭) ─────────────────────────────────────────
            ls.AddRule(ProductionNumber.P1, "G", varCount: 2,
                condition: (t, p, nn) => t[0] >= nodeCount,
                func: (t, p, nn, g) =>
                {
                    int spikeletCount = (int)ls.RandomFloat(4f, 8f);
                    string txt = "!(0.3)F(3)";
                    for (int i = 0; i < spikeletCount; i++)
                    {
                        float roll = 360f * i / spikeletCount + ls.RandomFloat(-20f, 20f);
                        float ang = ls.RandomFloat(30f, 55f);
                        float el = ls.RandomFloat(5f, 10f);
                        txt += $"[/({N(roll)})&({N(ang)})E({N(el)},0)]";
                    }
                    txt += "!(0.15)F(4)A";
                    return MString.Parse(txt, g);
                });

            // ── E: 이삭 가지 ─────────────────────────────────────────────
            ls.AddRule(ProductionNumber.P2, "E", varCount: 2,
                condition: (t, p, nn) => t[1] < 2,
                func: (t, p, nn, g) =>
                {
                    float l = t[0], k = t[1];
                    return MString.Parse(
                        $"!(0.12)&(8)F({N(l * 0.5f)})A" +
                        $"E({N(l * 0.65f)},{N(k + 1)})", g);
                });

            ls.AddRule(ProductionNumber.P2, "E", varCount: 2,
                condition: (t, p, nn) => t[1] >= 2,
                func: (t, p, nn, g) => MString.Parse($"!(0.08)F({N(t[0] * 0.4f)})A", g));

            // ── 공리: 분얼 풀 한 포기 (5~12대) ─────────────────────────
            int tillersCount = (int)ls.RandomFloat(5f, 13f);
            string s = "";
            for (int i = 0; i < tillersCount; i++)
            {
                float roll = 360f * i / tillersCount + ls.RandomFloat(-22f, 22f);
                float lean = Lerp(2f, 22f, (float)i / tillersCount) * J(ls, 0.3f);
                float startRoll = ls.RandomFloat(0f, 1f) < 0.5f ? 0f : 1f;
                s += $"[/({N(roll)})&({N(lean)})G(0,{N(startRoll)})]";
            }

            return MString.Parse(s, null);
        }
    }
}