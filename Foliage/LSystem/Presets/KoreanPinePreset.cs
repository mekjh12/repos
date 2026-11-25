using System;
using System.Text;

namespace Foliage.LSystem
{
    /// <summary>
    /// 한국 전통 소나무 (적송/반송).
    /// 웅장하게 S자로 뒤틀리는 굵은 주간, 다층으로 얽히는 수평 가지, 두툼하게 겹쳐진 구름 모양 솔잎(수관).
    /// 웹 편집기(KoreanPinePreset.js)와 같은 규칙·같은 난수 순서 → 같은 시드면 같은 문자열.
    ///
    /// 기호
    ///   T(k, w, l) : 주간(원줄기)
    ///   B(m, w, l) : 1차 굵은 주 가지 (용가지)
    ///   S(m, w, l) : 2차 수평 곁가지
    ///   C(s)       : 두툼한 2단 구름 모양 솔잎 뭉치 (Cloud Pad)
    /// </summary>
    public class KoreanPinePreset : TreePresetBase
    {
        public override int RecommendedGenerations => 3;

        public override TreeLoaderOptions Options(float scale)
        {
            return new TreeLoaderOptions
            {
                Scale = scale,
                PipeExponent = 0f,
                Taper = 1f,
                LeavesPerNode = 24,     // 잎 밀도를 높여 풍성한 솔잎 덩어리
                LeafLength = 9.5f,
                LeafWidth = 0.42f,      // 겹쳤을 때 빈틈이 보이지 않도록 잎 폭 확대
                LeafSpan = 3.2f,        // 넓고 두툼하게 퍼지는 솔잎 반경
                LeafTilt = 20f,
                LeafMinDepth = 1,
                BranchJitter = 1f,
                TrunkSegs = 2,
                Branch1Segs = 4,
                Branch1Rings = 1,
                LeafRotCount = 5,
            };
        }

        protected override MString BuildAxiom(LSystemUnif ls)
        {
            // ── T: 굵고 웅장하게 S자로 뒤틀리는 주간 및 다층 주 가지 ───────────
            ls.AddRule(ProductionNumber.P1, "T", 3, null,
                (t, p, nn, g) =>
                {
                    int k = (int)t[0];
                    float w = t[1];
                    float l = t[2];
                    var sb = new StringBuilder();

                    for (int i = 0; i < k; i++)
                    {
                        float u = (float)i / k;
                        float wi = Lerp(w, w * 0.36f, u);
                        float li = l * ls.RandomFloat(0.9f, 1.12f);

                        // 강한 S자 굴곡 + 입체적인 비틀림(Roll)
                        float wave = (float)Math.Sin(u * 10.5f);
                        float pitch = wave * 15.5f;
                        float twist = (float)Math.Cos(u * 6.0f) * 14.0f;

                        sb.Append($"/({N(twist)})&({N(pitch)})!({N(wi)})F({N(li)})");

                        // 하단 35% 지점부터 굵은 용가지(주 가지)를 촘촘히 배치
                        if (i >= 5 && i % 2 == 1)
                        {
                            int side = (i % 4 == 1) ? 85 : -85;
                            float rollOffset = side + ls.RandomFloat(-28f, 28f);
                            float bPitch = Lerp(74f, 48f, u);
                            float bLen = l * Lerp(1.25f, 0.85f, u);
                            float bThick = wi * 0.62f;
                            int bSegs = (i <= 11) ? 8 : 6;

                            sb.Append($"[/({N(rollOffset)})&({N(bPitch)})B({bSegs},{N(bThick)},{N(bLen)})]");
                        }
                    }

                    // 최상단 수관부(넓고 웅장한 우산형 갓): 7방향으로 주 가지 전개
                    float topW = w * 0.38f;
                    int crownCount = 7;
                    for (int j = 0; j < crownCount; j++)
                    {
                        float v = (float)j / crownCount;
                        float roll = j * (360f / crownCount) + ls.RandomFloat(-15f, 15f);
                        float pitch = Lerp(62f, 32f, v);
                        float bLen = l * Lerp(0.95f, 0.65f, v);
                        float bThick = topW * Lerp(0.68f, 0.48f, v);
                        sb.Append($"[/({N(roll)})&({N(pitch)})B(6,{N(bThick)},{N(bLen)})]");
                    }

                    // 주간 정중앙 최상단 대형 구름송이
                    sb.Append($"!({N(topW * 0.45f)})F({N(l * 0.6f)})C(1.45)");
                    return MString.Parse(sb.ToString(), g);
                });

            // ── B: 수평으로 뻗으며 여러 갈래로 갈라지는 1차 주 가지 ────────────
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
                        float wi = Lerp(w, w * 0.28f, u);
                        float li = l * ls.RandomFloat(0.88f, 1.12f);

                        float wavePitch = (float)Math.Sin(u * 5.5f) * 10.0f - 3.0f;
                        float waveRoll = (float)Math.Cos(u * 4.5f) * 18.0f;

                        sb.Append($"/({N(waveRoll)})&({N(wavePitch)})!({N(wi)})F({N(li)})");

                        // 거의 모든 마디에서 좌우로 2차 곁가지(S)를 풍성하게 분기
                        if (i >= 1)
                        {
                            int side = (i % 2 == 0) ? 72 : -72;
                            float sRoll = side + ls.RandomFloat(-18f, 18f);
                            float sPitch = ls.RandomFloat(-14f, 10f);
                            float sLen = l * Lerp(0.92f, 0.55f, u);
                            float sThick = wi * 0.55f;
                            int sSegs = (i < m - 2) ? 5 : 3;
                            sb.Append($"[/({N(sRoll)})&({N(sPitch)})S({sSegs},{N(sThick)},{N(sLen)})]");
                        }
                    }

                    // 주 가지 끝부분 대형 구름송이
                    sb.Append($"!({N(w * 0.28f)})^(-14)F({N(l * 0.55f)})C(1.35)");
                    return MString.Parse(sb.ToString(), g);
                });

            // ── S: 2차 곁가지 (잔가지 갈라짐과 솔잎 구름 배치) ─────────────────
            ls.AddRule(ProductionNumber.P3, "S", 3, null,
                (t, p, nn, g) =>
                {
                    int m = (int)t[0];
                    float w = t[1];
                    float l = t[2];
                    var sb = new StringBuilder();

                    for (int i = 0; i < m; i++)
                    {
                        float u = (float)i / m;
                        float wi = Lerp(w, w * 0.35f, u);
                        float li = l * ls.RandomFloat(0.85f, 1.12f);
                        float yaw = ls.RandomFloat(-24f, 24f);
                        float pitch = u * 6.0f - 3.5f;

                        sb.Append($"/({N(yaw)})&({N(pitch)})!({N(wi)})F({N(li)})");

                        // 중간 이후 마디에서 좌우 소지(작은 구름송이) 추가
                        if (i >= 1)
                        {
                            int side = (i % 2 == 0) ? 65 : -65;
                            sb.Append($"[/({side})&(-12)!({N(wi * 0.5f)})F({N(li * 0.75f)})C(1.05)]");
                        }
                    }

                    sb.Append($"!({N(w * 0.3f)})^(-12)F({N(l * 0.55f)})C(1.2)");
                    return MString.Parse(sb.ToString(), g);
                });

            // ── C: 두툼한 2단 구름 모양 솔잎 뭉치 (총 19개 잎눈 밀집 배치) ──────
            ls.AddRule(ProductionNumber.P4, "C", 1, null,
                (t, p, nn, g) =>
                {
                    float size = t[0];
                    float rLen = 2.8f * size;
                    var sb = new StringBuilder();

                    // 1단(하단 외곽): 9방향 방사형으로 넓게 퍼지는 테두리
                    int outerSpokes = 9;
                    for (int i = 0; i < outerSpokes; i++)
                    {
                        float roll = i * (360f / outerSpokes) + ls.RandomFloat(-10f, 10f);
                        float pitch = ls.RandomFloat(74f, 86f);
                        sb.Append($"[/({N(roll)})&({N(pitch)})!(0.28)F({N(rLen)})A]");
                    }

                    // 2단(중간 볼륨): 6방향으로 겹쳐 올려 두께감 형성
                    int midSpokes = 6;
                    for (int j = 0; j < midSpokes; j++)
                    {
                        float roll = j * (360f / midSpokes) + 30f;
                        float pitch = ls.RandomFloat(45f, 62f);
                        sb.Append($"[/({N(roll)})&({N(pitch)})!(0.26)F({N(rLen * 0.8f)})A]");
                    }

                    // 3단(상단 봉우리): 중앙부를 돔 형태로 꽉 채움
                    for (int q = 0; q < 3; q++)
                    {
                        float roll = q * 120f;
                        sb.Append($"[/({N(roll)})&(22)!(0.24)F({N(rLen * 0.55f)})A]");
                    }
                    sb.Append($"[!(0.24)F({N(rLen * 0.45f)})A]");

                    return MString.Parse(sb.ToString(), g);
                });

            // ── 공리: 굵은 뿌리 밑동에서 강하게 휘어 올라가는 시작점 ───────────
            float startRoll = ls.RandomFloat(0f, 360f);
            float initialTilt = ls.RandomFloat(25f, 34f);
            int trunkSegs = 20;
            float baseWidth = ls.RandomFloat(6.5f, 7.5f);
            float segLen = ls.RandomFloat(6.2f, 7.0f);

            // 굵은 밑동 뿌리부 2마디
            string axiom = $"!({N(baseWidth * 1.3f)})/({N(startRoll)})&({N(initialTilt)})";
            axiom += $"F({N(segLen * 0.6f)})";
            axiom += $"!({N(baseWidth * 1.15f)})&(-10)F({N(segLen * 0.6f)})";
            axiom += $"T({trunkSegs},{N(baseWidth)},{N(segLen)})";

            return MString.Parse(axiom, null);
        }
    }
}