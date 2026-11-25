using System;
using System.Text;

namespace Foliage.LSystem
{
    /// <summary>
    /// 버드나무 (수양버들). 사방으로 뻗는 주 가지와 길게 아래로 처지는 수양가지, 잎 커튼.
    /// 웹 편집기(WeepingWillowPreset.js)와 같은 규칙·같은 난수 순서 → 같은 시드면 같은 문자열.
    ///
    /// 기호
    ///   T(k, w, l) : 주간(원줄기)
    ///   B(m, w, l) : 1차 주 가지
    ///   W(n, w, l) : 길게 늘어지는 수양가지 + 잎(A)
    ///   g(w)       : 잎 방향을 연직 아래로 w 만큼 당김 (웹 TreeLoader 확장 기호)
    ///
    /// ※ g(w) 는 이 프로젝트의 C# TreeLoader 가 아직 해석하지 않는다 (알 수 없는 기호는 무시됨).
    ///    그래서 C# 에서 이 문자열로 직접 메시를 만들면 잎이 가지 방향대로 뻗는다.
    ///    웹에서 저장한 .ftree 의 LOD0·1·2 메시를 그대로 읽는 경우에는 영향이 없다.
    /// </summary>
    public class WeepingWillowPreset : TreePresetBase
    {
        public override int RecommendedGenerations => 2;

        public override TreeLoaderOptions Options(float scale)
        {
            return new TreeLoaderOptions
            {
                Scale = scale,
                PipeExponent = 0f,
                Taper = 1f,
                LeavesPerNode = 3,
                LeafLength = 4.8f,
                LeafWidth = 0.45f,
                LeafSpan = 0.85f,
                LeafTilt = 15f,
                LeafMinDepth = 1,
                BranchJitter = 1f,
                TrunkSegs = 2,
                Branch1Segs = 4,
                Branch1Rings = 1,
                LeafRotCount = 2,
            };
        }

        protected override MString BuildAxiom(LSystemUnif ls)
        {
            // ── T: 주간 및 1차 주 가지 분기 ────────────────────────────────
            ls.AddRule(ProductionNumber.P1, "T", 3, null,
                (t, p, nn, g) =>
                {
                    int k = (int)t[0];
                    float w = t[1];
                    float l = t[2];
                    var sb = new StringBuilder();
                    float roll = ls.RandomFloat(0f, 360f);

                    for (int i = 0; i < k; i++)
                    {
                        float u = (float)i / k;
                        float wi = Lerp(w, w * 0.42f, u);
                        float li = l * ls.RandomFloat(0.9f, 1.1f);
                        float lean = (float)Math.Sin(u * 4.5f) * 7.5f + ls.RandomFloat(-4f, 4f);

                        sb.Append($"&({N(lean)})!({N(wi)})F({N(li)})");

                        // 중반 이후 사방으로 주 가지 뻗기
                        if (u > 0.32f && i % 2 == 0)
                        {
                            roll = roll + (137.5f + ls.RandomFloat(-20f, 20f));
                            float bPitch = Lerp(56f, 34f, u);
                            float bLen = l * Lerp(1.1f, 0.75f, u);
                            float bThick = wi * 0.52f;
                            int bSegs = (int)Lerp(7f, 4f, u);
                            sb.Append($"[/({N(roll)})&({N(bPitch)})B({bSegs},{N(bThick)},{N(bLen)})]");
                        }
                    }

                    // 주간 상단 수관 분기 및 수양가지
                    int crownCount = 5;
                    float topW = w * 0.42f;
                    for (int j = 0; j < crownCount; j++)
                    {
                        float v = (float)j / crownCount;
                        roll = roll + (137.5f + ls.RandomFloat(-15f, 15f));
                        float pitch = Lerp(48f, 22f, v);
                        sb.Append($"[/({N(roll)})&({N(pitch)})B(5,{N(topW * 0.55f)},{N(l * 0.75f)})]");
                    }

                    sb.Append($"!({N(topW * 0.25f)})W(9,{N(topW * 0.16f)},{N(l * 0.55f)})");
                    return MString.Parse(sb.ToString(), g);
                });

            // ── B: 1차 주 가지 (바깥으로 뻗으며 수양가지 생성) ────────────────
            ls.AddRule(ProductionNumber.P2, "B", 3, null,
                (t, p, nn, g) =>
                {
                    int m = (int)t[0];
                    float w = t[1];
                    float l = t[2];
                    var sb = new StringBuilder();

                    for (int i = 0; i < m; i++)
                    {
                        float u = (float)i / m;
                        float wi = Lerp(w, w * 0.3f, u);
                        float li = l * ls.RandomFloat(0.88f, 1.12f);
                        float pitch = u * 6.0f - 2.5f;
                        float roll = ls.RandomFloat(-18f, 18f);

                        sb.Append($"/({N(roll)})&({N(pitch)})!({N(wi)})F({N(li)})");

                        // 가지 중간부터 아래로 처지는 수양가지 분기
                        if (u > 0.25f)
                        {
                            int side = (i % 2 == 0) ? 75 : -75;
                            float wLen = l * Lerp(0.55f, 0.72f, u);
                            int wSegs = (int)Lerp(7f, 11f, u);
                            sb.Append($"[/({side})&(38)W({wSegs},{N(wi * 0.35f)},{N(wLen)})]");
                        }
                    }

                    // 주 가지 끝에서 길게 늘어지는 수양가지
                    sb.Append($"!({N(w * 0.24f)})&(32)W(11,{N(w * 0.16f)},{N(l * 0.65f)})");
                    return MString.Parse(sb.ToString(), g);
                });

            // ── W: 길게 처지는 수양가지와 잎 배치 ───────────────────────────
            //  잎 앞의 g(1): 잎이 가지 방향과 상관없이 항상 아래로 늘어진다.
            ls.AddRule(ProductionNumber.P3, "W", 3, null,
                (t, p, nn, g) =>
                {
                    int n = (int)t[0];
                    float w = t[1];
                    float l = t[2];
                    var sb = new StringBuilder();

                    for (int i = 0; i < n; i++)
                    {
                        float u = (float)i / n;
                        float wi = Lerp(w, w * 0.25f, u);
                        float li = l * ls.RandomFloat(0.85f, 1.15f);
                        // 점점 아래로 수직에 가깝게 처지도록 양(+)의 피치 적용
                        float droop = 6.5f + u * 7.5f;
                        float sway = ls.RandomFloat(-8f, 8f);

                        sb.Append($"/({N(sway)})&({N(droop)})!({N(wi)})F({N(li)})");

                        // 처지는 가지 마디마다 좌우로 잎 달기
                        if (u > 0.15f)
                        {
                            int sideRoll = (i % 2 == 0) ? 80 : -80;
                            sb.Append($"[/({sideRoll})&(28)g(1)A]");
                        }
                    }

                    sb.Append("[&(20)g(1)A]");
                    return MString.Parse(sb.ToString(), g);
                });

            // ── 공리: 버드나무 밑동 및 주간 시작 ────────────────────────────
            float baseWidth = ls.RandomFloat(4.2f, 5.0f);
            float segLen = ls.RandomFloat(7.5f, 8.8f);
            int trunkSegs = 12;

            string axiom = $"!({N(baseWidth * 1.15f)})/({N(ls.RandomFloat(0f, 360f))})&({N(ls.RandomFloat(2f, 7f))})";
            axiom += $"F({N(segLen * 0.7f)})";
            axiom += $"T({trunkSegs},{N(baseWidth)},{N(segLen)})";

            return MString.Parse(axiom, null);
        }
    }
}