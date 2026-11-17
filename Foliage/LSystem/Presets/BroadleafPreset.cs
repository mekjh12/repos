using System;
using ZetaExt;

namespace Foliage.LSystem
{
    /// <summary>
    /// 활엽수 — 맨 줄기 + 원가지 2~3갈래 + 어긋나기 재귀 분기, 둥근 수관.
    ///
    /// 기호:
    ///   B(l, d, k) : 생장점(apex)
    ///                l = 이번 마디 길이, d = 분기 차수(0=원가지), k = 이 축의 마디 순번
    ///   A          : 잎 (d >= 1 인 가지 마디에만)
    ///
    /// 마디 길이가 MIN_LEN 미만이면 규칙이 멈춤 → 세대를 늘리면 그때까지 자란다.
    /// </summary>
    public sealed class BroadleafPreset : TreePresetBase
    {
        private const float MIN_LEN = 1.4f;

        public override int RecommendedGenerations => 8; // 6~9 로 풍성함 조절

        public override TreeLoaderOptions Options(float scale = 0.05f) => new TreeLoaderOptions
        {
            Scale = scale,
            PipeExponent = 2.3f,  // 파이프 모델 (부모^e = Σ자식^e)
            Taper = 1f,
            LeavesPerNode = 5,
            LeafLength = 6.5f,
            LeafWidth = 0.5f,
            LeafSpan = 0.9f,
            LeafTilt = 50f,
            LeafSizeJitter = 0.25f,
            LeafRollJitter = 25f,
            LeafMinDepth = 1,
            BranchJitter = 2.0f,
            TrunkSegs = 10,
            TrunkRings = 2,
            Branch1Segs = 6,
            Branch1Rings = 2,
            Branch2Segs = 4,
            Branch2Rings = 1,
            LeafRotCount = 2,
        };

        protected override MString BuildAxiom(LSystemUnif ls)
        {
            // ── B: 생장점 규칙 ───────────────────────────────────────────
            ls.AddRule(ProductionNumber.P1, "B", varCount: 3,
                condition: (t, p, nn) => t[0] >= MIN_LEN,
                func: (t, p, nn, g) =>
                {
                    float l = t[0];
                    int d = (int)t[1];
                    int k = (int)t[2];
                    string txt = "";

                    if (d == 0)
                        txt += $"/({N(ls.RandomFloat(-20f, 20f))})&({N(ls.RandomFloat(-3f, 5f))})";
                    else
                        txt += $"$&({N((1.5f + 2.0f * d) * J(ls, 0.4f))})";

                    txt += $"F({N(l * J(ls, 0.12f))})";
                    if (d >= 1) txt += "A";

                    // 어긋나기 측지(137.5° 나선)
                    float roll = 137.5f * k + ls.RandomFloat(-15f, 15f);
                    float kl = d == 0 ? ls.RandomFloat(0.80f, 0.88f) : ls.RandomFloat(0.74f, 0.84f);

                    if (ls.RandomFloat(0f, 1f) >= 0.1f)
                    {
                        float pitch = d == 0 ? ls.RandomFloat(40f, 60f) : ls.RandomFloat(30f, 50f);
                        txt += $"[/({N(roll)})^({N(pitch)})B({N(l * kl)},{d + 1},0)]";
                    }
                    if (ls.RandomFloat(0f, 1f) < 0.3f)
                    {
                        float pitch = d == 0 ? ls.RandomFloat(35f, 55f) : ls.RandomFloat(25f, 45f);
                        float roll2 = roll + ls.RandomFloat(150f, 210f);
                        txt += $"[/({N(roll2)})^({N(pitch)})B({N(l * kl * 0.85f)},{d + 1},1)]";
                    }

                    float ka = d == 0 ? ls.RandomFloat(0.86f, 0.92f) : ls.RandomFloat(0.84f, 0.90f);
                    txt += $"B({N(l * ka)},{d},{k + 1})";

                    return MString.Parse(txt, g);
                });

            // ── 공리: 곧은 맨 줄기 → 원가지 2~3갈래 ────────────────────
            float trunkW = ls.RandomFloat(4.5f, 5.5f);
            float clearH = ls.RandomFloat(32f, 40f);
            float crownL = ls.RandomFloat(13f, 16f);

            string axiom =
                $"!({N(trunkW)})/({N(ls.RandomFloat(0f, 360f))})" +
                $"&({N(ls.RandomFloat(1f, 3f))})F({N(clearH * 0.55f)})" +
                $"&({N(ls.RandomFloat(-2f, 2f))})F({N(clearH * 0.45f)})";

            int leaders = ls.RandomFloat(0f, 1f) < 0.5f ? 2 : 3;
            float leadRoll = ls.RandomFloat(0f, 360f);
            for (int i = 0; i < leaders; i++)
            {
                float roll = leadRoll + 360f * i / leaders + ls.RandomFloat(-20f, 20f);
                float pitch = ls.RandomFloat(18f, 32f);
                float len = crownL * J(ls, 0.12f);
                axiom += $"[/({N(roll)})^({N(pitch)})B({N(len)},0,{i * 2})]";
            }

            return MString.Parse(axiom, null);
        }
    }
}