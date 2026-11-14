using System;
using ZetaExt;

namespace Foliage.LSystem
{
    /// <summary>
    /// 수형(樹形)별 L-System 규칙 모음 — 레위니옹(Réunion) 섬 식생.
    /// 사용법:
    ///     var ls = new LSystemUnif(rnd);
    ///     int n = TreePresets.RecommendedGenerations(TreePresets.Kind.Vacoa);
    ///     MString sentence = TreePresets.Build(ls, TreePresets.Kind.Vacoa, n);
    ///     var opt = TreePresets.Options(TreePresets.Kind.Vacoa);
    ///     RawModel3d tree = TreeLoader.Load(sentence, opt, ls.GlobalParameter, out float height);
    ///
    /// 고도별 배치 예:
    ///     해안      : Palm, Vacoa, Filao, Badamier, Flamboyant
    ///     저지대 숲 : Bamboo, Badamier
    ///     산지 우림 : Fanjan
    ///     고지대    : Tamarin
    /// </summary>
    public static class TreePresets
    {
        // ※ .lsys 파일의 preset 번호와 호환되도록 새 수형은 항상 enum 끝에 추가한다.
        public enum Kind
        {
            Palm,       // 야자수     - 휘어진 외줄기 + 아치형 깃꼴 잎
            Bamboo,     // 대나무     - 마디 있는 여러 줄기, 위쪽 마디에 잔가지·잎
            Tamarin,    // 타마린 데 오 (Acacia heterophylla) - 고지대 고유종, 기울고 뒤틀린 줄기
            Vacoa,      // 바쿠아 (Pandanus utilis) - 버팀뿌리 + 두 갈래 분지 + 끝마다 나선 잎다발
            Filao,      // 필라오 (Casuarina equisetifolia) - 원뿔형, 가늘게 늘어지는 잔가지
            Badamier,   // 바다미에 (Terminalia catappa) - 층층이 수평 가지가 돌려나는 탑형
            Fanjan,     // 판잔 (나무고사리 Cyathea) - 외줄기 + 깃꼴 고사리잎 우산
            Flamboyant, // 플랑부아양 (Delonix regia) - 낮게 갈라지는 넓고 납작한 우산형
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
                case Kind.Tamarin: return 12;
                case Kind.Vacoa: return 7;
                case Kind.Filao: return 20;
                case Kind.Badamier: return 14;
                case Kind.Fanjan: return 1;
                case Kind.Flamboyant: return 12;
                default: return 6;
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
                case Kind.Palm:     // 굵기를 !(w) 그대로 사용, 잎줄기 따라 긴 소엽
                    o.PipeExponent = 0f;        // 파이프 모델 비활성화 (굵기 유지)
                    o.Taper = 1f;               // Taper 비활성화
                    o.LeavesPerNode = 10;       // 노드당 잎 수
                    o.LeafLength = 14f;         // 잎 길이
                    o.LeafWidth = 0.06f;        // 잎 너비
                    o.LeafSpan = 1.0f;          // 잎 퍼짐 구간 비율
                    o.LeafTilt = 70f;           // 잎 각도 (바깥으로 벌어짐)
                    o.LeafSizeJitter = 0.15f;   // 잎 크기 랜덤 편차
                    o.LeafMinDepth = 1;         // 잎 생성 최소 깊이 (1차 가지부터)
                    o.BranchJitter = 1.5f;      // 가지 랜덤 굽힘
                    o.TrunkSegs = 10;           // 줄기 둘레 분할 수
                    o.TrunkRings = 2;           // 줄기 마디 링 수
                    o.Branch1Segs = 4;          // 1차 가지 둘레 분할 수
                    break;

                case Kind.Bamboo:   // 굵기를 !(w) 그대로 사용(마디 표현), 잔가지에만 잎
                    o.PipeExponent = 0f;        // 파이프 모델 비활성화
                    o.Taper = 1f;               // Taper 비활성화
                    o.LeavesPerNode = 1;        // 노드당 잎 수
                    o.LeafLength = 7.0f;        // 잎 길이
                    o.LeafWidth = 0.5f;         // 잎 너비
                    o.LeafSpan = 0.9f;          // 잎 퍼짐 구간 비율
                    o.LeafTilt = 55f;           // 잎 각도
                    o.LeafMinDepth = 1;         // 잎 생성 최소 깊이 (2차 가지부터)
                    o.BranchJitter = 1f;        // 가지 랜덤 굽힘
                    o.TrunkSegs = 1;            // 줄기 둘레 분할 수
                    o.Branch1Segs = 5;          // 1차 가지 둘레 분할 수
                    o.Branch1Rings = 1;         // 1차 가지 마디 링 수
                    o.LeafRotCount = 1; // ← 이 부분을 2(십자) 또는 3으로 설정
                    break;

                case Kind.Tamarin:  // 낫 모양 가는 잎(가짜잎), 가지 굽힘 강함
                    o.LeavesPerNode = 12;       // 노드당 잎 수
                    o.LeafLength = 10f;         // 잎 길이
                    o.LeafWidth = 0.15f;        // 잎 너비
                    o.LeafSpan = 0.9f;          // 잎 퍼짐 구간 비율
                    o.LeafTilt = 55f;           // 잎 각도
                    o.LeafMinDepth = 1;         // 잎 생성 최소 깊이
                    o.LeafRotCount = 2;         // 잎 교차 면 수 (십자)
                    o.BranchJitter = 9f;        // 가지 랜덤 굽힘 (강함)
                    o.TrunkSegs = 10;           // 줄기 둘레 분할 수
                    o.TrunkRings = 3;           // 줄기 마디 링 수
                    break;

                case Kind.Vacoa:    // 굵기 직접 지정(버팀뿌리), 길고 뻣뻣한 잎이 나선 다발
                    o.PipeExponent = 0f;        // 파이프 모델 비활성화
                    o.Taper = 1f;               // Taper 비활성화
                    o.LeavesPerNode = 22;       // 노드당 잎 수
                    o.LeafLength = 32f;         // 잎 길이 (긺)
                    o.LeafWidth = 0.06f;        // 잎 너비
                    o.LeafSpan = 0.6f;          // 잎 퍼짐 구간 비율
                    o.LeafTilt = 55f;           // 잎 각도
                    o.LeafSizeJitter = 0.25f;   // 잎 크기 랜덤 편차
                    o.LeafRollJitter = 8f;      // 잎 롤 편차
                    o.LeafMinDepth = 1;         // 잎 생성 최소 깊이
                    o.BranchJitter = 3f;        // 가지 랜덤 굽힘
                    break;

                case Kind.Filao:    // 실처럼 가는 녹색 잔가지가 늘어짐
                    o.LeavesPerNode = 20;       // 노드당 잎 수
                    o.LeafLength = 11f;         // 잎 길이
                    o.LeafWidth = 0.05f;        // 잎 너비 (가늠)
                    o.LeafSpan = 1.0f;          // 잎 퍼짐 구간 비율
                    o.LeafTilt = 20f;           // 잎 각도 (완만함)
                    o.LeafMinDepth = 1;         // 잎 생성 최소 깊이
                    o.LeafRotCount = 2;         // 잎 교차 면 수
                    o.BranchJitter = 4f;        // 가지 랜덤 굽힘
                    break;

                case Kind.Badamier: // 큰 주걱 모양 잎이 가지 끝에 장미꼴로 모임
                    o.LeavesPerNode = 9;        // 노드당 잎 수
                    o.LeafLength = 15f;         // 잎 길이
                    o.LeafWidth = 0.45f;        // 잎 너비 (넓음)
                    o.LeafSpan = 0.4f;          // 잎 퍼짐 구간 비율
                    o.LeafTilt = 60f;           // 잎 각도
                    o.LeafMinDepth = 1;         // 잎 생성 최소 깊이
                    o.BranchJitter = 3f;        // 가지 랜덤 굽힘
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
                case Kind.Tamarin: axiom = Tamarin(ls); break;
                case Kind.Vacoa: axiom = Vacoa(ls); break;
                case Kind.Filao: axiom = Filao(ls); break;
                case Kind.Badamier: axiom = Badamier(ls); break;
                case Kind.Fanjan: axiom = Fanjan(ls); break;
                case Kind.Flamboyant: axiom = Flamboyant(ls); break;
                default: axiom = Palm(ls); break;
            }

            return ls.Generate(axiom, n, debug);
        }

        // ----------------------------------------------------------------
        // 야자수 - 한쪽으로 휘어진 외줄기 + 아치형 깃꼴 잎
        //   - 줄기는 공리에서 한 번에 생성 (롤 없이 &만 누적 → 매끈한 아치)
        //   - 잎(R)은 137.5° 나선으로 배치, 어린 잎은 곧추서고 오래된 잎은 처짐
        //   - 잎줄기는 끝으로 갈수록 처짐 각이 커지는 중력 곡선
        //   - Options에서 PipeExponent=0 → !(w) 굵기를 그대로 사용
        //
        // 기호: R(l,w,d) 잎 (d = 처짐 배율)
        // 권장 n = 1 (R이 한 세대에 전부 전개됨)
        // ----------------------------------------------------------------
        private static MString Palm(LSystemUnif ls)
        {
            // ── R: 잎 한 장 — 9마디, 마디마다 처짐 증가 ───────────────
            ls.AddRule(ProductionNumber.P1, "R", varCount: 3,
                condition: null,
                func: (t, p, nn, g) =>
                {
                    float l = t[0], w = t[1], d = t[2];                 // t[0]: 잎 길이, t[1]: 잎 폭, t[2]: 처짐 계수
                    const int segs = 9;                                 // 잎을 구성하는 총 마디(세그먼트) 수
                    float seg = l / segs;                               // 각 마디의 길이
                    string txt = "";                                    // L-System 문자열 누적 변수
                    for (int i = 0; i < segs; i++)
                    {
                        float wi = w * (1f - 0.75f * i / segs);         // 잎끝으로 갈수록 폭이 좁아지도록 계산
                        float droop = d * (3f + 1.8f * i) * J(ls, 0.2f);// 마디가 진행될수록 누적되는 처짐 각도 (랜덤 편차 적용)
                        txt += $"!({N(wi)})&({N(droop)})F({N(seg)})" + (i == 0 ? "" : "A"); // 굵기, 처짐, 세그먼트 추가 (첫 마디 제외하고 'A' 심볼 연결)
                    }
                    return MString.Parse(txt, g);                       // 생성된 문자열을 파싱하여 반환
                });

            // ── 줄기: 밑동이 살짝 굵고 한쪽으로 휜다 ──────────────────
            const float w0 = 3.2f;                                      // 줄기 기본 두께
            const int trunkSegs = 16;                                   // 줄기 마디 분할 수
            float bend = ls.RandomFloat(0.2f, 1.0f);                    // 줄기가 한쪽으로 휘는 정도(랜덤)
            string s = $"!({N(w0 * 1.3f)})/({N(ls.RandomFloat(0f, 360f))})"; // 밑동을 살짝 굵게 하고 임의의 방향으로 회전
            for (int i = 0; i < trunkSegs; i++)
            {
                float wi = i == 0 ? w0 * 1.3f : w0 * (1f - 0.2f * i / trunkSegs); // 높이에 따른 줄기 두께 (위로 갈수록 가늘어짐)
                s += $"!({N(wi)})&({N(bend * J(ls, 0.4f))})F({N(9f * J(ls, 0.08f))})"; // 두께, 굽힘 각도, 마디 길이를 누적
            }
            s += "!(3.4)F(5)";                                          // 잎이 모이는 줄기 상단 머리 부분 (살짝 불룩하게 표현)

            // ── 수관: 잎 18장, 어린 잎(위·곧추)→오래된 잎(아래·처짐) ──
            const int fronds = 18;                                      // 전체 잎(프론드) 장수
            for (int i = 0; i < fronds; i++)
            {
                float k = i / (fronds - 1f);                            // 잎 생성 순서 비율 (0.0 ~ 1.0)
                float pitch = Lerp(18f, 88f, k) * J(ls, 0.08f);         // 위쪽 잎은 곧추서고(18°), 아래쪽은 처지도록(88°) 각도 조절
                float len = Lerp(45f, 72f, Math.Min(1f, k * 2.5f)) * J(ls, 0.1f); // 어린 잎은 짧고, 성숙한 아래쪽 잎은 길게 설정
                float droop = Lerp(0.3f, 0.95f, k);                     // 잎 처짐 계수 보간
                float roll = i * 137.5f + ls.RandomFloat(-10f, 10f);    // 황금각(137.5°)을 활용하여 사방으로 고르게 잎 배치
                s += $"[/({N(roll)})&({N(pitch)})R({N(len)},1,{N(droop)})]"; // 회전, 피치, 잎 생성 함수(R)를 스트링에 추가
            }
            s += "[!(0.8)F(8)!(0.5)F(5)]";                               // 수관 정중앙에 솟아오르는 어린 새순(창 모양) 추가

            return MString.Parse(s, null);                                // 최종 완성된 L-System 문자열 반환
        }

        // ----------------------------------------------------------------
        // 대나무 - 마디가 있는 여러 줄기의 대숲
        //   - 땅속줄기(수평 F)로 조금씩 떨어진 자리에서 줄기가 솟음
        //   - 마디마다 살짝 굵은 고리(!(w·1.12)F(0.5)) → 대나무 마디 표현
        //   - 줄기 위쪽 55%부터 마디마다 좌우 번갈아 잔가지(T), 위로 갈수록 휨
        //   - Options에서 PipeExponent=0 → !(w) 굵기를 그대로 사용
        //
        // 기호: C(k,w,l) 대 한 줄기 (k=마디 수), T(l,w) 잎 달린 잔가지
        // 권장 n = 2 (1세대: 줄기, 2세대: 잔가지)
        // ----------------------------------------------------------------
        private static MString Bamboo(LSystemUnif ls)
        {
            // ── C: 줄기 한 대를 한 번에 생성 ──────────────────────────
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
                        float li = l * (0.5f + 0.7f * (float)Math.Sin(Math.PI * u)); // 가운데 마디가 가장 김
                        float wi = w * (1f - 0.45f * u);
                        txt += $"!({N(wi)})F({N(li)})!({N(wi * 1.12f)})F(0.5)";       // 마디 + 마디 고리
                        if (u > 0.45f)
                        {
                            side += 180f + ls.RandomFloat(-25f, 25f);                  // 좌우 번갈아
                            float tl = l * Lerp(0.9f, 0.45f, u);
                            txt += $"[/({N(side)})&({N(ls.RandomFloat(40f, 60f))})T({N(tl)},{N(wi * 0.22f)})]";
                        }
                        txt += $"&({N(0.2f + 1.6f * u * u)})";                          // 위로 갈수록 휨
                    }
                    txt += $"!({N(w * 0.5f)})F({N(l * 0.4f)})A";
                    return MString.Parse(txt, g);
                });

            // ── T: 잔가지 제거 버전 — 줄기 마디에서 가지 없이 곧바로 잎사귀 다발 생성 ─────────────
            ls.AddRule(ProductionNumber.P2, "T", varCount: 2,
                condition: null,
                func: (t, p, nn, g) =>
                {
                    string txt = "";
                    // 부채꼴 모양이나 방사형으로 여러 방향의 잎사귀(A)를 바로 모아 붙임
                    // 예: 5~6장의 잎을 각도를 조금씩 틀어가며 방사형으로 생성
                    int leafCount = 1;
                    for (int i = 0; i < leafCount; i++)
                    {
                        float pitch = 30f + i * 8f;                     // 위아래 각도 분산
                        float roll = i * (360f / leafCount) + ls.RandomFloat(-10f, 10f); // 사방으로 회전 분산
                        // 각 잎사귀를 회전시킨 후 바로 A(잎) 심볼 배치
                        txt += $"[/({N(roll)})&({N(pitch)})A]";
                        txt += $"[/({N(roll + 90f)})&({N(pitch)})A]";
                    }

                    return MString.Parse(txt, g);
                });

            // ── 공리: 땅속줄기에서 솟는 줄기 7대 + 죽순 1개 ───────────
            string s = "!(1.6)";
            const int culms = 12;
            for (int i = 0; i < culms; i++)
            {
                float roll = 360f * i / culms + ls.RandomFloat(-25f, 25f);
                float spread = ls.RandomFloat(2f, 14f);       // 밑동 사이 거리
                float lean = ls.RandomFloat(2f, 10f);       // 바깥으로 기울기
                int k = (int)ls.RandomFloat(13f, 19f);
                float w = ls.RandomFloat(1.1f, 1.6f);
                float l = ls.RandomFloat(11f, 15f);
                s += $"[/({N(roll)})&(90)!(0.9)F({N(spread)})^({N(90f - lean)})C({k},{N(w)},{N(l)})]";
            }
            s += $"[/({N(ls.RandomFloat(0f, 360f))})&(90)!(0.9)F(9)^(85)!(1.4)F(6)!(1)F(4)!(0.5)F(3)]"; // 죽순

            return MString.Parse(s, null);
        }

        // ----------------------------------------------------------------
        // 타마린 데 오 (Tamarin des Hauts, Acacia heterophylla)
        //   - 레위니옹 고지대(1,000~2,000m) 고유종
        //   - 바람에 밀린 듯 한쪽으로 기운 굵은 줄기가 낮게 2~3갈래로 갈라짐
        //   - 가지는 크게 비틀리며(+,&,/ 랜덤) 뻗고, 끝에 납작한 잎 뭉치(K)
        //   - 주지는 바람 방향(한쪽 부채꼴)으로 치우침 → 비대칭 실루엣
        //
        // 기호: X(l,w) 가지, K(l) 잎 뭉치
        // ----------------------------------------------------------------
        private static MString Tamarin(LSystemUnif ls)
        {
            const float wmin = 0.7f;
            const float maxTilt = 88f;   // 가지가 이 각(수직 기준)을 넘어 땅으로 처지지 않게

            // 곁가지 각: 부모의 최대 기울기(a)에 더해도 maxTilt를 넘지 않게 제한
            float Side(float a, float lo, float hi) => Math.Max(6f, Math.Min(ls.RandomFloat(lo, hi), maxTilt - a));

            // ── X: 곁가지 + 연장 ──────────────────────────────────────
            ls.AddRule(ProductionNumber.P1, "X", varCount: 3,
                condition: (t, p, nn) => t[1] > wmin,
                func: (t, p, nn, g) =>
                {
                    float l = t[0], w = t[1], a = t[2];
                    float sa = Side(a, 35f, 55f);
                    return MString.Parse(
                        $"!({N(w)})+({N(ls.RandomFloat(-15f, 15f))})&({N(ls.RandomFloat(-10f, 4f))})F({N(l)})" +
                        $"[/({N(ls.RandomFloat(0f, 360f))})&({N(sa)})X({N(l * 0.7f * J(ls, 0.2f))},{N(w * 0.6f)},{N(a + sa)})]" +
                        $"X({N(l * 0.78f)},{N(w * 0.78f)},{N(a)})", g);
                },
                probability: 0.5f);

            // ── X: 두 갈래 ────────────────────────────────────────────
            ls.AddRule(ProductionNumber.P1, "X", varCount: 3,
                condition: (t, p, nn) => t[1] > wmin,
                func: (t, p, nn, g) =>
                {
                    float l = t[0], w = t[1], a = t[2];
                    float r = ls.RandomFloat(0f, 360f);
                    float s1 = Side(a, 28f, 48f), s2 = Side(a, 28f, 48f);
                    return MString.Parse(
                        $"!({N(w)})+({N(ls.RandomFloat(-12f, 12f))})&({N(ls.RandomFloat(-8f, 4f))})F({N(l)})" +
                        $"[/({N(r)})&({N(s1)})X({N(l * 0.78f)},{N(w * 0.7f)},{N(a + s1)})]" +
                        $"[/({N(r + 180f + ls.RandomFloat(-30f, 30f))})&({N(s2)})X({N(l * 0.78f)},{N(w * 0.7f)},{N(a + s2)})]", g);
                },
                probability: 0.3f);

            // ── X: 크게 비틀리며 연장만 ───────────────────────────────
            ls.AddRule(ProductionNumber.P1, "X", varCount: 3,
                condition: (t, p, nn) => t[1] > wmin,
                func: (t, p, nn, g) =>
                {
                    float l = t[0], w = t[1], a = t[2];
                    return MString.Parse(
                        $"!({N(w)})+({N(ls.RandomFloat(-25f, 25f))})&({N(ls.RandomFloat(-12f, 5f))})F({N(l)})" +
                        $"/({N(ls.RandomFloat(60f, 160f))})X({N(l * 0.88f)},{N(w * 0.86f)},{N(a)})", g);
                },
                probability: 0.2f);

            ls.AddRule(ProductionNumber.P1, "X", varCount: 3,
                condition: (t, p, nn) => t[1] <= wmin,
                func: (t, p, nn, g) => MString.Parse($"K({N(t[0])})", g));

            // ── K: 잎 뭉치 — 부채꼴로 퍼지는 짧은 잔가지 ─────────────
            ls.AddRule(ProductionNumber.P2, "K", varCount: 1,
                condition: null,
                func: (t, p, nn, g) =>
                {
                    float l = t[0];
                    return MString.Parse(
                        $"!(0.4)F({N(l * 0.4f)})A" +
                        $"[+({N(ls.RandomFloat(40f, 65f))})!(0.3)F({N(l * 0.5f)})A]" +
                        $"[-({N(ls.RandomFloat(40f, 65f))})!(0.3)F({N(l * 0.5f)})A]" +
                        $"[+({N(ls.RandomFloat(10f, 25f))})^(25)!(0.3)F({N(l * 0.4f)})A]" +
                        $"[-({N(ls.RandomFloat(10f, 25f))})^(15)!(0.3)F({N(l * 0.4f)})A]" +
                        $"!(0.3)F({N(l * 0.35f)})A", g);
                });

            // ── 공리: 기운 줄기 → 낮게 갈라지는 주지 (바람 방향으로 치우침) ─
            float wind = ls.RandomFloat(0f, 360f);
            float lean = ls.RandomFloat(12f, 20f) + ls.RandomFloat(3f, 8f);   // 줄기 전체 기울기
            string s = $"!(7)/({N(wind)})&({N(lean * 0.65f)})F(28)" +
                       $"+({N(ls.RandomFloat(-10f, 10f))})&({N(lean * 0.35f)})F(18)";
            int limbs = ls.RandomFloat() < 0.5f ? 2 : 3;
            for (int i = 0; i < limbs; i++)
            {
                float roll = ls.RandomFloat(-80f, 80f);                 // 바람 쪽 부채꼴
                float pa = ls.RandomFloat(36f, 54f);
                s += $"[/({N(roll)})&({N(pa)})X({N(ls.RandomFloat(34f, 42f))},4.5,{N(lean + pa)})]";
            }
            float pb = ls.RandomFloat(15f, 30f);
            s += $"[/({N(ls.RandomFloat(150f, 210f))})&({N(pb)})X(30,3.6,{N(lean + pb)})]"; // 반대쪽 짧은 가지
            return MString.Parse(s, null);
        }

        // ----------------------------------------------------------------
        // 바쿠아 (Vacoa, Pandanus utilis)
        //   - 밑동에서 여러 버팀뿌리(지주근)가 비스듬히 땅에 박힘
        //     (뿌리 길이 = 시작 높이 / cos(아래쪽 각) → 끝이 땅에 닿음)
        //   - 줄기 위에서 Y자로 계속 둘로 갈라지는 촛대형 (단계마다 각도 감소)
        //   - 가지 끝마다 길고 뻣뻣한 잎이 나선형으로 다발 (잎 옵션의 137.5° 배치)
        //   - Options에서 PipeExponent=0 → !(w) 굵기를 그대로 사용
        //
        // 기호: Y(l,w,k) 분지(k=남은 분지 횟수), Z(l,w) 잎다발
        // ----------------------------------------------------------------
        private static MString Vacoa(LSystemUnif ls)
        {
            const int levels = 5;

            // ── Y: 두 갈래 (가끔 세 갈래), 위로 갈수록 벌어지는 각 감소 ─
            ls.AddRule(ProductionNumber.P1, "Y", varCount: 3,
                condition: (t, p, nn) => t[2] > 0,
                func: (t, p, nn, g) =>
                {
                    float l = t[0], w = t[1], k = t[2];
                    float spread = Lerp(12f, 28f, k / levels);          // 첫 분지 28° → 끝 12°
                    int cnt = ls.RandomFloat() < 0.25f ? 3 : 2;
                    float r = ls.RandomFloat(0f, 360f);
                    string txt = $"!({N(w)})F({N(l)})";
                    for (int i = 0; i < cnt; i++)
                        txt += $"[/({N(r + 360f * i / cnt + ls.RandomFloat(-20f, 20f))})&({N(spread * J(ls, 0.25f))})" +
                               $"Y({N(l * 0.78f * J(ls, 0.15f))},{N(w * 0.8f)},{N(k - 1)})]";
                    return MString.Parse(txt, g);
                });

            ls.AddRule(ProductionNumber.P1, "Y", varCount: 3,
                condition: (t, p, nn) => t[2] <= 0,
                func: (t, p, nn, g) => MString.Parse($"!({N(t[1])})F({N(t[0])})Z({N(t[0])},{N(t[1])})", g));

            // ── Z: 잎다발 — 짧은 마디 2개에 잎을 몰아 단다 ───────────
            ls.AddRule(ProductionNumber.P2, "Z", varCount: 2,
                condition: null,
                func: (t, p, nn, g) =>
                {
                    float l = t[0], w = t[1];
                    return MString.Parse(
                        $"!({N(w * 0.9f)})F({N(l * 0.15f)})A!({N(w * 0.75f)})F({N(l * 0.12f)})A!({N(w * 0.6f)})F({N(l * 0.08f)})A", g);
                });

            // ── 공리: 가는 밑동 + 버팀뿌리 + 줄기 ─────────────────────
            string s = "!(2.0)F(5)";
            float h = 5f;
            int roots = (int)ls.RandomFloat(6f, 10f);
            float rollAcc = ls.RandomFloat(0f, 360f);
            for (int i = 0; i < roots; i++)
            {
                // 뿌리 시작 높이를 조금씩 올리며 줄기를 잇는다
                float step = ls.RandomFloat(2.5f, 5f);
                s += $"!(2.4)F({N(step)})";
                h += step;
                rollAcc += 137.5f + ls.RandomFloat(-20f, 20f);
                float down = ls.RandomFloat(140f, 155f);                 // 위쪽에서 잰 각 (90 초과 = 아래로)
                float len = h / (float)Math.Cos((180f - down) * Math.PI / 180f) * 1.04f;
                s += $"[/({N(rollAcc)})&({N(down)})!({N(ls.RandomFloat(0.9f, 1.3f))})F({N(len * 0.5f)})!(0.8)F({N(len * 0.5f)})]";
            }
            s += $"/({N(ls.RandomFloat(0f, 360f))})&({N(ls.RandomFloat(2f, 8f))})";
            s += $"Y({N(ls.RandomFloat(40f, 50f))},2.7,{levels})";
            return MString.Parse(s, null);
        }

        // ----------------------------------------------------------------
        // 필라오 (Filao, Casuarina equisetifolia)
        //   - 곧은 단축 줄기, 마디마다 가지 2개 (137.5° 나선) → 원뿔형
        //   - 가지는 마디마다 &로 조금씩 아래로 처지는 아치 (롤 없이 누적)
        //   - 가지 양옆으로 실처럼 가는 잔가지 다발(S)이 아래로 늘어짐
        //   - 잎 옵션: 가늘고 긴 잎을 가지와 거의 평행하게(LeafTilt 15°)
        //
        // 기호: T(l,w,h) 줄기, B(l,w,s) 가지(s=마디 번호), S(l) 늘어진 잔가지
        // ----------------------------------------------------------------
        private static MString Filao(LSystemUnif ls)
        {
            const int H = 14;   // 줄기 마디 수
            const int bare = 2; // 맨줄기 마디 수

            // ── T: 줄기 ───────────────────────────────────────────────
            ls.AddRule(ProductionNumber.P1, "T", varCount: 3,
                condition: (t, p, nn) => t[2] < H,
                func: (t, p, nn, g) =>
                {
                    float l = t[0], w = t[1], h = t[2];
                    string txt = $"!({N(w)})F({N(l)})";
                    if (h >= bare)
                    {
                        float k = (h - bare) / (H - bare);              // 0 = 아래, 1 = 꼭대기
                        float roll0 = h * 137.5f;
                        for (int i = 0; i < 2; i++)
                        {
                            float ang = Lerp(78f, 50f, k) * J(ls, 0.1f);
                            float bl = Lerp(17f, 5f, k) * J(ls, 0.15f);  // 원뿔형: 아래 가지가 길다
                            txt += $"[/({N(roll0 + 180f * i + ls.RandomFloat(-25f, 25f))})&({N(ang)})B({N(bl)},{N(w * 0.4f)},0)]";
                        }
                    }
                    txt += $"T({N(l * 0.95f)},{N(w * 0.9f)},{N(h + 1)})";
                    return MString.Parse(txt, g);
                });

            ls.AddRule(ProductionNumber.P1, "T", varCount: 3,
                condition: (t, p, nn) => t[2] >= H,
                func: (t, p, nn, g) => MString.Parse($"!({N(t[1])})F({N(t[0])})S({N(t[0])})", g));

            // ── B: 가지 — 4마디 아치, 마디마다 양옆 잔가지 ─────────────
            ls.AddRule(ProductionNumber.P2, "B", varCount: 3,
                condition: (t, p, nn) => t[2] < 4,
                func: (t, p, nn, g) =>
                {
                    float l = t[0], w = t[1], s = t[2];
                    return MString.Parse(
                        $"!({N(w)})&({N(6f + 4f * s)})F({N(l)})" +
                        $"[+({N(ls.RandomFloat(35f, 55f))})S({N(l * 0.6f)})]" +
                        $"[-({N(ls.RandomFloat(35f, 55f))})S({N(l * 0.6f)})]" +
                        $"B({N(l * 0.85f)},{N(w * 0.8f)},{N(s + 1)})", g);
                });

            ls.AddRule(ProductionNumber.P2, "B", varCount: 3,
                condition: (t, p, nn) => t[2] >= 4,
                func: (t, p, nn, g) => MString.Parse($"S({N(t[0])})", g));

            // ── S: 늘어진 잔가지 다발 — 3마디, 갈수록 더 처짐 ────────
            ls.AddRule(ProductionNumber.P3, "S", varCount: 1,
                condition: null,
                func: (t, p, nn, g) =>
                {
                    float l = t[0];
                    return MString.Parse(
                        $"!(0.25)&(15)F({N(l * 0.4f)})A&(20)F({N(l * 0.35f)})A&(25)F({N(l * 0.3f)})A", g);
                });

            return MString.Parse("!(5)F(12)T(13,4.6,0)", null);
        }

        // ----------------------------------------------------------------
        // 바다미에 (Badamier, Terminalia catappa) - 탑(파고다)형
        //   - 단축 줄기에 층마다 4~5개 가지가 거의 수평으로 돌려남
        //   - 층 사이 36° 엇갈림, 위층일수록 짧음
        //   - 가지는 수평면에서 부채꼴로 갈라지고(+/-), 마디마다 위로 솟은
        //     짧은 잎자리(R)에 큰 잎이 장미꼴로 모인다
        //
        // 기호: W(l,w,h) 줄기, G(l,w) 가지
        // ----------------------------------------------------------------
        private static MString Badamier(LSystemUnif ls)
        {
            const int H = 6;      // 층 수
            const float gmin = 0.68f;
            const float baseL = 26f;   // 맨 아래층 가지 마디 길이

            // 위로 솟은 잎자리 (가지 끝·마디에 큰 잎 모음)
            string Rosette(float l, float w) =>
                $"[^({N(ls.RandomFloat(35f, 55f))})!({N(w * 0.5f)})F({N(l * 0.15f)})A]";

            // ── W: 줄기 — 층마다 수평 가지 돌려나기 ───────────────────
            ls.AddRule(ProductionNumber.P1, "W", varCount: 3,
                condition: (t, p, nn) => t[2] < H,
                func: (t, p, nn, g) =>
                {
                    float l = t[0], w = t[1], h = t[2];
                    float k = h / (H - 1f);
                    int cnt = ls.RandomFloat() < 0.5f ? 4 : 5;
                    string txt = $"!({N(w)})F({N(l)})";
                    for (int i = 0; i < cnt; i++)
                    {
                        float roll = 36f * h + 360f * i / cnt + ls.RandomFloat(-12f, 12f);
                        float ang = ls.RandomFloat(82f, 92f);
                        float bl = baseL * Lerp(1f, 0.45f, k) * J(ls, 0.12f);
                        txt += $"[/({N(roll)})&({N(ang)})G({N(bl)},{N(w * 0.5f)})]";
                    }
                    txt += $"W({N(l * 0.88f)},{N(w * 0.85f)},{N(h + 1)})";
                    return MString.Parse(txt, g);
                });

            ls.AddRule(ProductionNumber.P1, "W", varCount: 3,
                condition: (t, p, nn) => t[2] >= H,
                func: (t, p, nn, g) =>
                {
                    float l = t[0], w = t[1];
                    string txt = $"!({N(w)})F({N(l * 0.5f)})";
                    for (int i = 0; i < 3; i++)
                        txt += $"[/({N(120f * i)})&(60)G({N(l * 0.5f)},{N(w * 0.6f)})]";
                    return MString.Parse(txt + "A", g);
                });

            // ── G: 수평 가지 — 부채꼴 두 갈래 ─────────────────────────
            ls.AddRule(ProductionNumber.P2, "G", varCount: 2,
                condition: (t, p, nn) => t[1] > gmin,
                func: (t, p, nn, g) =>
                {
                    float l = t[0], w = t[1];
                    return MString.Parse(
                        $"!({N(w)})^({N(ls.RandomFloat(2f, 5f))})F({N(l)})" + Rosette(l, w) +
                        $"[+({N(ls.RandomFloat(25f, 40f))})G({N(l * 0.7f)},{N(w * 0.7f)})]" +
                        $"[-({N(ls.RandomFloat(25f, 40f))})G({N(l * 0.7f)},{N(w * 0.7f)})]", g);
                },
                probability: 0.6f);

            // ── G: 수평 가지 — 한쪽 곁가지 + 연장 ────────────────────
            ls.AddRule(ProductionNumber.P2, "G", varCount: 2,
                condition: (t, p, nn) => t[1] > gmin,
                func: (t, p, nn, g) =>
                {
                    float l = t[0], w = t[1];
                    string side = ls.RandomFloat() < 0.5f ? "+" : "-";
                    return MString.Parse(
                        $"!({N(w)})^({N(ls.RandomFloat(2f, 5f))})F({N(l)})" + Rosette(l, w) +
                        $"[{side}({N(ls.RandomFloat(30f, 45f))})G({N(l * 0.6f)},{N(w * 0.65f)})]" +
                        $"G({N(l * 0.8f)},{N(w * 0.8f)})", g);
                },
                probability: 0.4f);

            ls.AddRule(ProductionNumber.P2, "G", varCount: 2,
                condition: (t, p, nn) => t[1] <= gmin,
                func: (t, p, nn, g) => MString.Parse($"!({N(t[1])})^(10)F({N(t[0] * 0.5f)})A" + Rosette(t[0], t[1]), g));

            return MString.Parse("!(7)F(48)W(24,6,0)", null);
        }

        // ----------------------------------------------------------------
        // 판잔 (Fanjan, 나무고사리 Cyathea) - 산지 우림
        //   - 가지 없는 외줄기, 조금씩 구불거리며 섬유질 줄기 끝이 불룩
        //   - 큰 깃꼴 잎 14장이 우산처럼 펼쳐지며 끝이 처짐
        //   - 잎줄기 마디마다 좌우 깃조각(가운데가 가장 긴 피침형 실루엣)
        //   - 가운데에는 돌돌 말린 새순(고사리순) 몇 개
        //   - Options에서 PipeExponent=0, LeafMinDepth=2 (깃조각에만 잎)
        //
        // 기호: R(l,w,d) 잎 (d = 처짐 배율)
        // 권장 n = 1
        // ----------------------------------------------------------------
        private static MString Fanjan(LSystemUnif ls)
        {
            // ── R: 고사리잎 — 10마디, 마디마다 좌우 깃조각 ──────────
            ls.AddRule(ProductionNumber.P1, "R", varCount: 3,
                condition: null,
                func: (t, p, nn, g) =>
                {
                    float l = t[0], w = t[1], d = t[2];
                    const int segs = 10;
                    float seg = l / segs;
                    string txt = "";
                    for (int i = 0; i < segs; i++)
                    {
                        float u = (i + 0.5f) / segs;
                        float wi = w * (1f - 0.7f * u);
                        float droop = d * (2f + 1.6f * i) * J(ls, 0.2f);
                        txt += $"!({N(wi)})&({N(droop)})F({N(seg)})";
                        if (i >= 1)
                        {
                            float pl = l * 0.32f * (float)Math.Pow(Math.Sin(Math.PI * u), 0.8);
                            float pa = ls.RandomFloat(60f, 72f);
                            txt += $"[+({N(pa)})&(8)!(0.15)F({N(pl)})A]" +
                                   $"[-({N(pa)})&(8)!(0.15)F({N(pl)})A]";
                        }
                    }
                    return MString.Parse(txt, g);
                });

            // ── 줄기: 섬유질 외줄기, 조금씩 구불거림 ──────────────────
            const int trunkSegs = 9;
            string s = "!(3.2)";
            for (int i = 0; i < trunkSegs; i++)
            {
                float wi = 3.0f * (1f - 0.15f * i / trunkSegs);
                s += $"!({N(wi)})/({N(ls.RandomFloat(0f, 360f))})&({N(ls.RandomFloat(1f, 4f))})F({N(9f * J(ls, 0.1f))})";
            }
            s += "!(3.4)F(3)";   // 잎이 모이는 불룩한 머리

            // ── 수관: 잎 14장 (나선), 어린 잎일수록 곧추섬 ──────────
            const int fronds = 14;
            for (int i = 0; i < fronds; i++)
            {
                float k = i / (fronds - 1f);
                float pitch = Lerp(30f, 85f, k) * J(ls, 0.08f);
                float len = Lerp(55f, 75f, Math.Min(1f, k * 2f)) * J(ls, 0.1f);
                float droop = Lerp(0.35f, 0.9f, k);
                s += $"[/({N(i * 137.5f + ls.RandomFloat(-10f, 10f))})&({N(pitch)})R({N(len)},0.9,{N(droop)})]";
            }

            // ── 고사리순: 끝으로 갈수록 강하게 말림 ──────────────────
            for (int i = 0; i < 3; i++)
            {
                s += $"[/({N(120f * i + ls.RandomFloat(-20f, 20f))})&(12)!(0.5)F(6)";
                float a = 30f;
                for (int c = 0; c < 6; c++) { s += $"&({N(a)})!({N(0.5f - 0.06f * c)})F({N(1.6f - 0.18f * c)})"; a += 8f; }
                s += "]";
            }
            return MString.Parse(s, null);
        }

        // ----------------------------------------------------------------
        // 플랑부아양 (Flamboyant, Delonix regia) - 넓고 납작한 우산형
        //   - 짧은 줄기가 낮게 4개 주지로 갈라짐
        //   - 주지는 비스듬히 솟다가 점점 수평이 됨
        //     (p = 수직에서 잰 현재 각. 85°에 닿을 때까지만 &를 더함)
        //   - 수평면 부채꼴 분지(+/-) + 가끔 위로 솟는 가지(^) → 납작한 수관 윗면
        //
        // 기호: D(l,w,p) 가지
        // ----------------------------------------------------------------
        private static MString Flamboyant(LSystemUnif ls)
        {
            const float dmin = 0.55f;
            const float leafW = 1.4f;
            const float flat = 85f;   // 목표 각 (거의 수평)

            // ── 곁가지(수평면) + 가끔 위로 솟는 가지 + 연장 ───────────
            ls.AddRule(ProductionNumber.P1, "D", varCount: 3,
                condition: (t, p, nn) => t[1] > dmin,
                func: (t, p, nn, g) =>
                {
                    float l = t[0], w = t[1], a = t[2];
                    float delta = Math.Max(0f, Math.Min(9f, flat - a)) * J(ls, 0.2f);
                    float a2 = a + delta;
                    string leaf = w < leafW ? "A" : "";
                    string side = ls.RandomFloat() < 0.5f ? "+" : "-";
                    string txt = $"!({N(w)})&({N(delta)})F({N(l)}){leaf}" +
                                 $"[{side}({N(ls.RandomFloat(30f, 50f))})D({N(l * 0.7f)},{N(w * 0.66f)},{N(a2)})]";
                    if (ls.RandomFloat() < 0.5f)
                        txt += $"[^({N(ls.RandomFloat(30f, 45f))})D({N(l * 0.55f)},{N(w * 0.55f)},{N(a2 - 38f)})]";
                    txt += $"D({N(l * 0.85f)},{N(w * 0.8f)},{N(a2)})";
                    return MString.Parse(txt, g);
                },
                probability: 0.55f);

            // ── 수평면에서 두 갈래 ────────────────────────────────────
            ls.AddRule(ProductionNumber.P1, "D", varCount: 3,
                condition: (t, p, nn) => t[1] > dmin,
                func: (t, p, nn, g) =>
                {
                    float l = t[0], w = t[1], a = t[2];
                    float delta = Math.Max(0f, Math.Min(9f, flat - a)) * J(ls, 0.2f);
                    float a2 = a + delta;
                    string leaf = w < leafW ? "A" : "";
                    return MString.Parse(
                        $"!({N(w)})&({N(delta)})F({N(l)}){leaf}" +
                        $"[+({N(ls.RandomFloat(25f, 40f))})D({N(l * 0.8f)},{N(w * 0.72f)},{N(a2)})]" +
                        $"[-({N(ls.RandomFloat(25f, 40f))})D({N(l * 0.8f)},{N(w * 0.72f)},{N(a2)})]", g);
                },
                probability: 0.45f);

            ls.AddRule(ProductionNumber.P1, "D", varCount: 3,
                condition: (t, p, nn) => t[1] <= dmin,
                func: (t, p, nn, g) => MString.Parse($"!({N(t[1])})F({N(t[0])})A", g));

            // ── 공리: 짧은 줄기 + 낮게 갈라지는 주지 4개 ──────────────
            string s = "!(8)F(32)";
            float r0 = ls.RandomFloat(0f, 360f);
            for (int i = 0; i < 4; i++)
            {
                float lean = ls.RandomFloat(42f, 58f);
                s += $"[/({N(r0 + 90f * i + ls.RandomFloat(-20f, 20f))})&({N(lean)})D({N(ls.RandomFloat(30f, 36f))},4,{N(lean)})]";
            }
            s += "[&(10)D(24,2.6,10)]";   // 가운데 위로 솟는 가지
            return MString.Parse(s, null);
        }
    }
}