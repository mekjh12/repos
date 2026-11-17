using System;
using ZetaExt;

namespace Foliage.LSystem
{
    /// <summary>
    /// 야자수 — 휘어진 외줄기 + 아치형 깃꼴 잎, 꼭대기 코코넛(K).
    /// </summary>
    public sealed class PalmPreset : TreePresetBase
    {
        public override int RecommendedGenerations => 1;

        public override TreeLoaderOptions Options(float scale = 0.05f) => new TreeLoaderOptions
        {
            Scale = scale,
            PipeExponent = 0f,
            Taper = 1f,
            LeavesPerNode = 3,
            LeafLength = 14f,
            LeafWidth = 0.51f,
            LeafSpan = 1.0f,
            LeafTilt = 55f,   // frond 진행 방향에서 좌/우로 벌어지는 각도
            LeafSizeJitter = 0.15f,
            LeafMinDepth = 1,
            BranchJitter = 1.5f,
            TrunkSegs = 6,
            TrunkRings = 1,
            Branch1Segs = 4,
            Fruits = true,
            FruitSize = 10f,
            FruitSizeJitter = 0.12f,
            LeafRotCount = 1,     // 좌우 쌍은 R 규칙 문자열에서 처리
            FruitRotCount = 1,     // 코코넛은 단면 쿼드 1장(둥근 텍스처)
        };

        protected override MString BuildAxiom(LSystemUnif ls)
        {
            // ── 1. 야자수 잎(Frond, 기호 "R") 규칙 ─────────────────────
            ls.AddRule(ProductionNumber.P1, "R", varCount: 3,
                condition: null,
                func: (t, p, nn, g) =>
                {
                    float l = t[0], w = t[1], d = t[2];
                    const int segs = 9;
                    float seg = l / segs;
                    string txt = "";

                    for (int i = 0; i < segs; i++)
                    {
                        float wi = w * (1f - 0.75f * i / segs);
                        float droop = d * (3f + 1.8f * i) * J(ls, 0.2f);
                        txt += $"!({N(wi)})&({N(droop)})F({N(seg)})";

                        if (i > 0)
                            txt += "[/(90)~(30)A][/(-90)~(30)A]";
                    }
                    return MString.Parse(txt, g);
                });

            // ── 2. 줄기(Trunk) ───────────────────────────────────────────
            const float w0 = 3.2f;
            const int trunkSegs = 16;
            float bend = ls.RandomFloat(0.2f, 1.0f);

            string s = $"!({N(w0 * 1.3f)})/({N(ls.RandomFloat(0f, 360f))})";
            for (int i = 0; i < trunkSegs; i++)
            {
                float wi = i == 0 ? w0 * 1.3f : w0 * (1f - 0.2f * i / trunkSegs);
                s += $"!({N(wi)})&({N(bend * J(ls, 0.4f))})F({N(9f * J(ls, 0.08f))})";
            }
            s += "!(3.4)F(5)";

            // ── 3. 꼭대기 잎사귀(Fronds) 방사형 ────────────────────────
            const int fronds = 18;
            for (int i = 0; i < fronds; i++)
            {
                float k = i / (fronds - 1f);
                float pitch = Lerp(15f, 60f, k) * J(ls, 0.08f);
                float len = Lerp(45f, 72f, Math.Min(1f, k * 2.5f)) * J(ls, 0.1f);
                float droop = Lerp(0.42f, 0.75f, k);
                float roll = i * 137.5f + ls.RandomFloat(-10f, 10f);
                s += $"[/({N(roll)})&({N(pitch)})R({N(len)},1,{N(droop)})]";
            }

            // ── 4. 코코넛(K) 배치 ────────────────────────────────────────
            const int coconuts = 5;
            for (int i = 0; i < coconuts; i++)
            {
                float kRoll = i * 137.5f + ls.RandomFloat(-15f, 15f);
                float kPitch = ls.RandomFloat(60f, 85f);
                float kStem = ls.RandomFloat(1.5f, 3.0f);
                s += $"[/({N(kRoll)})&({N(kPitch)})!(1.2)F({N(kStem)})K]";
            }

            s += "[!(0.8)F(8)!(0.5)F(5)]";
            return MString.Parse(s, null);
        }
    }
}