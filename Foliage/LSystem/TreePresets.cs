using System;
using ZetaExt;

namespace Foliage.LSystem
{
    /// <summary>
    /// 수형(樹形)별 L-System 규칙 모음 — 야자수, 대나무, 활엽수.
    /// 사용법:
    ///     var ls = new LSystemUnif(rnd);
    ///     int n = TreePresets.RecommendedGenerations(TreePresets.Kind.Palm);
    ///     MString sentence = TreePresets.Build(ls, TreePresets.Kind.Palm, n);
    ///     var opt = TreePresets.Options(TreePresets.Kind.Palm);
    ///     RawModel3d tree = TreeLoader.Load(sentence, opt, ls.GlobalParameter, out float height);
    /// </summary>
    public static class TreePresets
    {
        // ※ .lsys 파일의 preset 번호와 호환되도록 새 수형은 항상 enum 끝에 추가한다.
        public enum Kind
        {
            Palm,       // 야자수     - 휘어진 외줄기 + 아치형 깃꼴 잎, 꼭대기 코코넛(K)
            Bamboo,     // 대나무     - 마디 있는 여러 줄기, 위쪽 마디에 잔가지·잎
            Broadleaf,  // 활엽수     - 맨 줄기 + 원가지 2~3갈래 + 어긋나기 재귀 분기, 둥근 수관
        }

        /// <summary>소수 셋째 자리까지만 찍어 문자열 길이를 줄인다.</summary>
        private static string N(float v) => v.ToString("0.###");

        /// <summary>1-jitter ~ 1+jitter 범위의 배율 흔들림.</summary>
        private static float J(LSystemUnif ls, float jitter)
            => ls.RandomFloat(1.0f - jitter, 1.0f + jitter);

        /// <summary>선형 보간.</summary>
        private static float Lerp(float a, float b, float t) => a + (b - a) * t;

        /// <summary>
        /// 수형별 권장 세대 수(n). 이 세대에서 성장이 끝나며,
        /// 더 늘려도 문자열이 변하지 않는다.
        /// </summary>
        public static int RecommendedGenerations(Kind kind)
        {
            switch (kind)
            {
                case Kind.Palm: return 1;
                case Kind.Bamboo: return 2;
                case Kind.Broadleaf: return 8;    // 6~9 로 풍성함 조절 (마디 길이가 1.4 미만이면 멈춤)
                default: return 1;
            }
        }

        /// <summary>
        /// 수형별 권장 메시 옵션. 반환값을 고쳐서 TreeLoader.Load에 넘기면 된다.
        /// </summary>
        public static TreeLoaderOptions Options(Kind kind, float scale = 0.05f)
        {
            var o = new TreeLoaderOptions { Scale = scale };
            switch (kind)
            {
                case Kind.Palm:
                    o.PipeExponent = 0f;
                    o.Taper = 1f;
                    o.LeavesPerNode = 30;
                    o.LeafLength = 14f;
                    o.LeafWidth = 0.11f;
                    o.LeafSpan = 1.0f;
                    o.LeafTilt = 55f;   // frond 진행 방향에서 좌/우로 벌어지는 각도 (좌우 구분은 문자열 /(±90))
                    o.LeafSizeJitter = 0.15f;
                    o.LeafMinDepth = 1;
                    o.BranchJitter = 1.5f;
                    o.TrunkSegs = 10;
                    o.TrunkRings = 2;
                    o.Branch1Segs = 4;
                    // 열매(코코넛)
                    o.Fruits = true;
                    o.FruitSize = 10f;
                    o.FruitSizeJitter = 0.12f;
                    o.LeafRotCount = 1;     // 좌우 쌍은 R 규칙 문자열에서 처리
                    o.FruitRotCount = 1;    // 코코넛은 단면 쿼드 1장(둥근 텍스처)
                    break;

                case Kind.Bamboo:
                    o.PipeExponent = 0f;
                    o.Taper = 1f;
                    o.LeavesPerNode = 1;
                    o.LeafLength = 7.0f;
                    o.LeafWidth = 0.5f;
                    o.LeafSpan = 0.9f;
                    o.LeafTilt = 0f;    // 기존 모양 유지 (TreeLoader에서 LeafTilt가 무시되던 때와 동일)
                    o.LeafMinDepth = 1;
                    o.BranchJitter = 1f;
                    o.TrunkSegs = 1;
                    o.Branch1Segs = 5;
                    o.Branch1Rings = 1;
                    o.LeafRotCount = 1;
                    break;

                case Kind.Broadleaf:
                    o.PipeExponent = 2.3f;  // 파이프 모델 (부모^e = Σ자식^e). 0.6은 가지가 실처럼 가늘어짐
                    o.Taper = 1f;
                    o.LeavesPerNode = 5;
                    o.LeafLength = 6.5f;   // 나무를 2배로 키우면서 잎도 같이 키움
                    o.LeafWidth = 0.5f;
                    o.LeafSpan = 0.9f;
                    o.LeafTilt = 50f;
                    o.LeafSizeJitter = 0.25f;
                    o.LeafRollJitter = 25f;
                    o.LeafMinDepth = 1;     // 잎은 문자열에서 측지(d>=1)에만 넣음
                    o.BranchJitter = 2.0f;
                    o.TrunkSegs = 10;
                    o.TrunkRings = 2;
                    o.Branch1Segs = 6;
                    o.Branch1Rings = 2;
                    o.Branch2Segs = 4;
                    o.Branch2Rings = 1;
                    o.LeafRotCount = 2;
                    break;
            }
            return o;
        }

        public static MString Build(LSystemUnif ls, Kind kind, int n, bool debug = false)
        {
            ls.ClearRules();

            MString axiom;
            switch (kind)
            {
                case Kind.Palm: axiom = Palm(ls); break;
                case Kind.Bamboo: axiom = Bamboo(ls); break;
                case Kind.Broadleaf: axiom = Broadleaf(ls); break;
                default: axiom = Palm(ls); break;
            }

            return ls.Generate(axiom, n, debug);
        }


        // ----------------------------------------------------------------
        // 야자수 - 한쪽으로 휘어진 외줄기 + 아치형 깃꼴 잎
        // ----------------------------------------------------------------
        private static MString Palm(LSystemUnif ls)
        {
            // -------------------------------------------------------------
            // 1. 야자수 잎(Frond, 기호 "R")을 생성하는 규칙(Rule) 정의
            // -------------------------------------------------------------
            ls.AddRule(ProductionNumber.P1, "R", varCount: 3,
                condition: null,
                func: (t, p, nn, g) =>
                {
                    // 전달받은 매개변수: t[0] = 길이(l), t[1] = 너비(w), t[2] = 처짐 정도(d)
                    float l = t[0], w = t[1], d = t[2];
                    const int segs = 9;       // 잎을 구성하는 총 세그먼트(마디) 개수
                    float seg = l / segs;     // 각 세그먼트의 길이
                    string txt = "";

                    // 잎을 여러 개의 세그먼트로 나누어 곡선 형태로 생성
                    for (int i = 0; i < segs; i++)
                    {
                        // 끝으로 갈수록 잎의 두께(너비)가 가늘어짐
                        float wi = w * (1f - 0.75f * i / segs);
                        // 중력에 의해 아래로 처지는 정도 계산 (랜덤 노이즈 J 적용)
                        float droop = d * (3f + 1.8f * i) * J(ls, 0.2f);

                        // 두께(!), 처짐(&), 전진(F)
                        txt += $"!({N(wi)})&({N(droop)})F({N(seg)})";

                        // 첫 세그먼트 이후부터 frond 양쪽에 잎(A)을 한 쌍씩 배치
                        // /(±90) : 잎이 frond 좌/우로 벌어짐 (벌어지는 각 = LeafTilt)
                        // ~(30)  : 잎 너비를 수평으로 눕히고 끝을 30° 아래로 처지게
                        if (i > 0)
                            txt += "[/(90)~(30)A][/(-90)~(30)A]";
                    }
                    return MString.Parse(txt, g);
                });

            // -------------------------------------------------------------
            // 2. 야자수 줄기(Trunk) 생성 로직
            // -------------------------------------------------------------
            const float w0 = 3.2f;          // 줄기 시작 부분의 기본 두께
            const int trunkSegs = 16;       // 줄기를 구성하는 세그먼트 개수
            float bend = ls.RandomFloat(0.2f, 1.0f); // 줄기가 휘어지는 정도(랜덤)

            // 줄기의 시작 두께 설정 및 무작위 회전(/) 각도 부여
            string s = $"!({N(w0 * 1.3f)})/({N(ls.RandomFloat(0f, 360f))})";

            // 줄기 마디를 반복 생성하며 위로 올라갈수록 두께가 약간씩 가늘어지도록 함
            for (int i = 0; i < trunkSegs; i++)
            {
                float wi = i == 0 ? w0 * 1.3f : w0 * (1f - 0.2f * i / trunkSegs);
                // 두께(!), 휘어짐(&), 전진(F) 명령어를 이용해 줄기 형태 구성
                s += $"!({N(wi)})&({N(bend * J(ls, 0.4f))})F({N(9f * J(ls, 0.08f))})";
            }
            // 줄기 꼭대기(왕관 부분) 마무리 세그먼트 추가
            s += "!(3.4)F(5)";

            // -------------------------------------------------------------
            // 3. 야자수 꼭대기의 잎사귀(Fronds) 방사형 배치 로직
            // -------------------------------------------------------------
            const int fronds = 18;          // 사방으로 펼쳐질 잎의 총 개수
            for (int i = 0; i < fronds; i++)
            {
                float k = i / (fronds - 1f); // 0에서 1 사이의 정규화된 인덱스

                // 잎이 뻗어나가는 각도(Pitch), 길이(len), 처짐(droop) 계산
                // 총 꺾임 ≈ pitch + droop × 92°  →  위쪽 ≈ 55°, 아래쪽 ≈ 130°
                // (아래쪽이 150°를 넘으면 frond가 줄기를 따라 수직으로 늘어진다)
                float pitch = Lerp(15f, 60f, k) * J(ls, 0.08f);
                float len = Lerp(45f, 72f, Math.Min(1f, k * 2.5f)) * J(ls, 0.1f);
                float droop = Lerp(0.42f, 0.75f, k);

                // 황금각(137.5도)을 활용해 잎들이 사방으로 골고루 퍼지도록 회전(Roll) 값 계산
                float roll = i * 137.5f + ls.RandomFloat(-10f, 10f);

                // 분기문([ ]) 안에서 회전, 각도, 앞서 정의한 잎 규칙(R)을 호출하여 추가
                s += $"[/({N(roll)})&({N(pitch)})R({N(len)},1,{N(droop)})]";
            }

            // ---------------------------------------------------------------
            // 4. 꼭대기 코코넛(K) 배치 — fronds 사이에 아래로 늘어지게
            // ---------------------------------------------------------------
            const int coconuts = 5;
            for (int i = 0; i < coconuts; i++)
            {
                // 황금각으로 돌려 frond 사이 틈새에 배치
                float kRoll = i * 137.5f + ls.RandomFloat(-15f, 15f);
                // pitch: 양수 = 아래쪽(&), 중간 높이에서 약간 아래로 늘어지도록
                float kPitch = ls.RandomFloat(60f, 85f);
                // 줄기에서 살짝 뻗어 나온 짧은 자루 위에 K
                float kStem = ls.RandomFloat(1.5f, 3.0f);
                s += $"[/({N(kRoll)})&({N(kPitch)})!(1.2)F({N(kStem)})K]";
            }

            // 줄기 맨 꼭대기 중앙에 솟아오르는 새순/봉우리 구조 추가
            s += "[!(0.8)F(8)!(0.5)F(5)]";

            // 최종 완성된 L-시스템 문자열 반환
            return MString.Parse(s, null);
        }

        // ----------------------------------------------------------------
        // 대나무
        // ----------------------------------------------------------------
        private static MString Bamboo(LSystemUnif ls)
        {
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

        // ----------------------------------------------------------------
        // 활엽수 — 맨 줄기 → 원가지 2~3갈래 → 어긋나기(137.5° 나선) 재귀 분기, 둥근 수관
        //
        // 기호:
        //   B(l, d, k) : 생장점(apex)
        //                l = 이번 마디 길이, d = 분기 차수(0=원가지), k = 이 축의 마디 순번
        //   A          : 잎 (d >= 1 인 가지 마디에만)
        //
        // 한 세대 = 한 마디:  마디 F + 잎 A + 측지(어긋나기) + 생장점 계속
        //   · 측지는 마디마다 137.5°씩 돌아가며 1개, 30% 확률로 반대쪽에 하나 더
        //   · 마디 길이가 BROADLEAF_MIN_LEN 미만이면 규칙이 멈춤 → 세대를 늘리면 그때까지 자란다
        // ----------------------------------------------------------------
        private const float BROADLEAF_MIN_LEN = 1.4f;

        private static MString Broadleaf(LSystemUnif ls)
        {
            ls.AddRule(ProductionNumber.P1, "B", varCount: 3,
                condition: (t, p, nn) => t[0] >= BROADLEAF_MIN_LEN,
                func: (t, p, nn, g) =>
                {
                    float l = t[0];
                    int d = (int)t[1];
                    int k = (int)t[2];
                    string txt = "";

                    if (d == 0)
                    {
                        // 원가지: 위로 뻗되 조금씩 흔들림
                        txt += $"/({N(ls.RandomFloat(-20f, 20f))})&({N(ls.RandomFloat(-3f, 5f))})";
                    }
                    else
                    {
                        // 측지: Left를 수평으로 맞춘 뒤 아래로 숙임 → 차수가 높을수록 바깥으로 처짐
                        txt += $"$&({N((1.5f + 2.0f * d) * J(ls, 0.4f))})";
                    }

                    txt += $"F({N(l * J(ls, 0.12f))})";
                    if (d >= 1) txt += "A";

                    // 어긋나기 측지: 137.5° 나선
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

                    // 생장점 계속
                    float ka = d == 0 ? ls.RandomFloat(0.86f, 0.92f) : ls.RandomFloat(0.84f, 0.90f);
                    txt += $"B({N(l * ka)},{d},{k + 1})";

                    return MString.Parse(txt, g);
                });

            // -------------------------------------------------------
            // Axiom: 곧은 맨 줄기 → 원가지 2~3갈래로 갈라짐
            // -------------------------------------------------------
            float trunkW = ls.RandomFloat(4.5f, 5.5f);
            float clearH = ls.RandomFloat(32f, 40f);     // 원가지가 갈라지는 높이
            float crownL = ls.RandomFloat(13f, 16f);     // 원가지 첫 마디 길이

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