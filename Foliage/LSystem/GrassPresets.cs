using System;
using ZetaExt;

namespace Foliage.LSystem
{
    /// <summary>
    /// 하층 식생(Lower Vegetation) L-System 규칙 모음.
    /// 고사리·속새·볏과풀·사초·관목 덤불 등 지면 가까이 자라는 식물을 생성한다.
    ///
    /// 사용법:
    ///     var ls = new LSystemUnif(rnd);
    ///     int n = GrassPresets.RecommendedGenerations(GrassPresets.Kind.Fern);
    ///     MString sentence = GrassPresets.Build(ls, GrassPresets.Kind.Fern, n);
    ///     var opt = GrassPresets.Options(GrassPresets.Kind.Fern, scale: 0.05f);
    ///     RawModel3d plant = TreeLoader.Load(sentence, opt, ls.GlobalParameter, out float height);
    ///
    /// 종류:
    ///     Fern      - 고사리 (Dryopteris)   - 방사형 깃꼴 엽상체
    ///     HorseTail - 속새 (Equisetum)      - 마디 있는 줄기 + 윤생 가지
    ///     Grass     - 볏과 풀 (Poaceae)     - 분얼 다발 + 이삭
    ///     Sedge     - 사초 (Carex)          - 삼릉 줄기 + 이삭
    ///     Shrub     - 관목 덤불 (Understory) - 낮고 무성한 소형 덤불
    /// </summary>
    public static class GrassPresets
    {
        // ※ .lsys 파일의 preset 번호와 호환되도록 새 수형은 항상 enum 끝에 추가한다.
        public enum Kind
        {
            Fern,       // 고사리 (Dryopteris) - 땅에서 방사형으로 퍼지는 깃꼴 엽상체
            HorseTail,  // 속새 (Equisetum) - 마디 있는 외줄기 + 가는 윤생 가지
            Grass,      // 볏과 풀 (Poaceae) - 아래로 늘어지는 가늘고 긴 잎 다발
            Sedge,      // 사초 (Carex) - 삼릉형 줄기 + 곧추서는 선형 잎 다발
            Shrub,      // 관목/잡초 덤불 (Understory Shrub) - 낮고 무성하게 퍼지는 소형 덤불
        }

        /// <summary>소수 셋째 자리까지만 찍어 문자열 길이를 줄인다.</summary>
        private static string N(float v) => v.ToString("0.###");

        /// <summary>1-jitter ~ 1+jitter 범위의 배율 흔들림.</summary>
        private static float J(LSystemUnif ls, float jitter)
            => ls.RandomFloat(1.0f - jitter, 1.0f + jitter);

        /// <summary>선형 보간.</summary>
        private static float Lerp(float a, float b, float t) => a + (b - a) * t;

        /// <summary>
        /// 종류별 권장 세대 수(n). 하층 식생은 공리에서 완전 전개하므로 대부분 1세대.
        /// Shrub는 가지 분지가 2세대 필요하여 2를 반환한다.
        /// </summary>
        public static int RecommendedGenerations(Kind kind)
        {
            switch (kind)
            {
                case Kind.Fern: return 1;
                case Kind.HorseTail: return 1;
                case Kind.Grass: return 1;
                case Kind.Sedge: return 1;
                case Kind.Shrub: return 2;
                default: return 1;
            }
        }

        /// <summary>
        /// 종류별 권장 메시 옵션. scale은 월드 단위(m) 기준 조정값.
        /// </summary>
        public static TreeLoaderOptions Options(Kind kind, float scale = 0.05f)
        {
            var o = new TreeLoaderOptions { Scale = scale };
            switch (kind)
            {
                case Kind.Fern:
                    // 고사리: 깃꼴 엽상체, 잎(A)은 소엽 역할
                    // 줄기 없음(PipeExponent=0, 뿌리줄기에서 바로 잎자루)
                    o.PipeExponent = 0f;
                    o.Taper = 1f;
                    o.TrunkSegs = 4;        // 잎자루는 가늘어서 4각형으로 충분
                    o.TrunkRings = 1;
                    o.Branch1Segs = 3;      // 소엽자루
                    o.Branch1Rings = 1;
                    o.Branch2Segs = 3;
                    o.Branch2Rings = 1;
                    o.Leaves = true;
                    o.LeavesPerNode = 2;    // 각 소엽 노드에 소엽편 2장(앞뒤)
                    o.LeafLength = 6.5f;    // 소엽편 길이
                    o.LeafWidth = 0.55f;    // 소엽편 반폭 (타원형)
                    o.LeafSpan = 0.85f;
                    o.LeafTilt = 15f;       // 거의 소엽자루와 평행
                    o.LeafSizeJitter = 0.2f;
                    o.LeafRollJitter = 5f;
                    o.LeafRotCount = 1;
                    o.LeafMinDepth = 2;     // 2차 가지(소엽자루)에만 잎
                    o.BranchJitter = 2f;
                    o.Caps = false;         // 가는 가지 뚜껑 생략
                    break;

                case Kind.HorseTail:
                    // 속새: 가는 원통 줄기, 마디에서 윤생
                    o.PipeExponent = 0f;
                    o.Taper = 1f;
                    o.TrunkSegs = 5;
                    o.TrunkRings = 1;
                    o.Branch1Segs = 3;
                    o.Branch1Rings = 1;
                    o.Leaves = true;
                    o.LeavesPerNode = 3;    // 마디당 가는 잎 3장
                    o.LeafLength = 10f;
                    o.LeafWidth = 0.04f;    // 매우 가는 잎
                    o.LeafSpan = 1.0f;
                    o.LeafTilt = 30f;
                    o.LeafSizeJitter = 0.1f;
                    o.LeafRotCount = 2;     // 십자 배치로 가는 느낌
                    o.LeafMinDepth = 1;
                    o.BranchJitter = 0.5f;  // 속새는 거의 굽지 않음
                    o.Caps = false;
                    break;

                case Kind.Grass:
                    // 볏과 풀: 가는 줄기 없음, 잎 다발만
                    o.PipeExponent = 0f;
                    o.Taper = 1f;
                    o.TrunkSegs = 3;        // 삼각형 단면 잎자루
                    o.TrunkRings = 1;
                    o.Branch1Segs = 3;
                    o.Branch1Rings = 1;
                    o.Leaves = true;
                    o.LeavesPerNode = 1;    // 잎마다 1개 (잎 자체가 F 위의 단면)
                    o.LeafLength = 20f;     // 길고 가는 잎
                    o.LeafWidth = 0.12f;
                    o.LeafSpan = 1.0f;
                    o.LeafTilt = 5f;        // 거의 줄기 방향
                    o.LeafSizeJitter = 0.3f;
                    o.LeafRollJitter = 15f;
                    o.LeafRotCount = 1;
                    o.LeafMinDepth = 1;
                    o.BranchJitter = 3f;    // 잎 끝이 휘어지는 느낌
                    o.Caps = false;
                    break;

                case Kind.Sedge:
                    // 사초: 삼릉 줄기, 선형 잎, 꼭대기에 이삭
                    o.PipeExponent = 0f;
                    o.Taper = 0.9f;
                    o.TrunkSegs = 3;        // 삼각형 단면
                    o.TrunkRings = 1;
                    o.Branch1Segs = 3;
                    o.Branch1Rings = 1;
                    o.Leaves = true;
                    o.LeavesPerNode = 1;
                    o.LeafLength = 18f;
                    o.LeafWidth = 0.09f;
                    o.LeafSpan = 0.9f;
                    o.LeafTilt = 8f;
                    o.LeafSizeJitter = 0.2f;
                    o.LeafRollJitter = 10f;
                    o.LeafRotCount = 1;
                    o.LeafMinDepth = 1;
                    o.BranchJitter = 1.5f;
                    o.Caps = false;
                    break;

                case Kind.Shrub:
                    // 관목 덤불: 낮고 많은 가지, 작은 잎
                    o.PipeExponent = 1.8f;
                    o.Taper = 1f;
                    o.TrunkSegs = 5;
                    o.TrunkRings = 2;
                    o.Branch1Segs = 4;
                    o.Branch1Rings = 1;
                    o.Branch2Segs = 3;
                    o.Branch2Rings = 1;
                    o.Leaves = true;
                    o.LeavesPerNode = 6;
                    o.LeafLength = 5f;
                    o.LeafWidth = 0.4f;
                    o.LeafSpan = 0.6f;
                    o.LeafTilt = 50f;
                    o.LeafSizeJitter = 0.3f;
                    o.LeafRollJitter = 25f;
                    o.LeafRotCount = 2;
                    o.LeafMinDepth = 1;
                    o.BranchJitter = 5f;
                    o.Caps = true;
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
                case Kind.Fern: axiom = Fern(ls); break;
                case Kind.HorseTail: axiom = HorseTail(ls); break;
                case Kind.Grass: axiom = Grass(ls); break;
                case Kind.Sedge: axiom = Sedge(ls); break;
                case Kind.Shrub: axiom = Shrub(ls); break;
                default: axiom = Grass(ls); break;
            }

            return ls.Generate(axiom, n, debug);
        }

        // ================================================================
        //  하층 식생 프리셋
        // ================================================================

        // ----------------------------------------------------------------
        // 고사리 (Fern, Dryopteris類)
        //   - 뿌리줄기에서 여러 엽상체가 방사형으로 올라옴
        //   - 엽상체: 잎자루가 살짝 기울어 솟은 뒤 끝으로 갈수록 처짐
        //   - 각 소엽자루 마디마다 좌우 소엽 (삼각형 실루엣: 가운데가 가장 넓음)
        //   - 전개 세대 = 1 (공리에서 한 번에 완전 생성)
        //
        // 기호: P(l,w,d) 엽상체 (l=잎자루 길이, w=소엽 기준 길이, d=처짐 계수)
        //       Q(len,pw,u) 소엽자루 한 마디 — 소엽편(A) 붙임
        // ----------------------------------------------------------------
        private static MString Fern(LSystemUnif ls)
        {
            // ── P: 엽상체 한 장 — 소엽자루 12마디 ─────────────────────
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
                        float u = (float)i / (segs - 1);    // 0(밑)~1(끝)

                        // 잎자루 굵기: 밑에서 끝으로 가늘어짐
                        float wi = 0.5f * (1f - 0.75f * u);
                        // 처짐: 위로 솟다 중간 이후 점점 아래로
                        float droop = i < 3
                            ? -1.5f * (3 - i)                   // 첫 3마디: 살짝 뒤로 기울어 솟음
                            : d * (1.2f + 2.0f * (u - 0.25f)) * J(ls, 0.15f);
                        txt += $"!({N(wi)})&({N(droop)})F({N(seg * J(ls, 0.08f))})";

                        // 소엽: 삼각형 실루엣 — sin 커브로 가운데(u≈0.4)가 최대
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

            // ── Q: 소엽자루 — 3~4마디, 각 마디에 소엽편(A) ────────────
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

            // ── 공리: 뿌리줄기에서 엽상체 8~12장 방사형 ────────────────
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

            // 고사리순(새순): 아직 펼쳐지지 않은 말린 순 2~3개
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

        // ----------------------------------------------------------------
        // 속새 (HorseTail, Equisetum)
        //   - 외줄기 단일(또는 소수 줄기): 마디가 뚜렷하게 도드라짐
        //   - 각 마디에서 가는 가지들이 윤생(방사형, 6~8개)으로 뻗음
        //   - 아래쪽 가지가 길고 위쪽은 짧아 원뿔형 실루엣
        //   - 생식줄기(포자낭이삭): 꼭대기에 약간 굵은 머리
        //
        // 기호: S(h) 줄기(h=현재 마디 번호), W(l,k) 윤생 가지 한 개
        // ----------------------------------------------------------------
        private static MString HorseTail(LSystemUnif ls)
        {
            const int nodeCount = 14;

            // ── S: 줄기 — 마디마다 윤생 가지 붙임 ─────────────────────
            ls.AddRule(ProductionNumber.P1, "S", varCount: 1,
                condition: (t, p, nn) => t[0] < nodeCount,
                func: (t, p, nn, g) =>
                {
                    float h = t[0];
                    float u = h / nodeCount;

                    float thick = 0.8f * (1f - 0.55f * u);
                    float nodeLen = 4.5f * (float)Math.Sin(Math.PI * Math.Min(1.0, u * 1.6 + 0.1)) * J(ls, 0.08f);
                    nodeLen = Math.Max(0.8f, nodeLen);

                    float thickRing = thick * 1.18f;

                    int whorls = (int)Lerp(6f, 4f, u);
                    float branchLen = Lerp(18f, 2.5f, u) * J(ls, 0.12f);

                    string txt = $"!({N(thick * 0.75f)})F(0.4)!({N(thickRing)})F(0.3)!({N(thick)})F({N(nodeLen)})";

                    if (branchLen > 1f)
                    {
                        float roll0 = h * (360f / whorls * 0.5f) + ls.RandomFloat(-8f, 8f);
                        for (int i = 0; i < whorls; i++)
                        {
                            float roll = roll0 + 360f * i / whorls;
                            float ang = ls.RandomFloat(70f, 85f);
                            txt += $"[/({N(roll)})&({N(ang)})W({N(branchLen)},0)]";
                        }
                    }

                    txt += $"S({N(h + 1)})";
                    return MString.Parse(txt, g);
                });

            // ── S: 꼭대기 — 포자낭이삭 ─────────────────────────────────
            ls.AddRule(ProductionNumber.P1, "S", varCount: 1,
                condition: (t, p, nn) => t[0] >= nodeCount,
                func: (t, p, nn, g) =>
                    MString.Parse("!(0.5)F(1.5)!(0.7)F(2)!(0.9)F(1.5)!(0.6)F(2)!(0.3)F(1.5)", g));

            // ── W: 윤생 가지 — 아래로 처지며 2~3마디, 끝에 잎(A) ────────
            ls.AddRule(ProductionNumber.P2, "W", varCount: 2,
                condition: (t, p, nn) => t[1] < 3,
                func: (t, p, nn, g) =>
                {
                    float l = t[0], k = t[1];
                    float droop = 5f + 8f * k;
                    float wi = 0.18f * (1f - 0.3f * k / 3f);
                    float seg = l * 0.38f;
                    return MString.Parse(
                        $"!({N(wi)})&({N(droop)})F({N(seg)})A" +
                        $"W({N(l * 0.68f)},{N(k + 1)})", g);
                });

            ls.AddRule(ProductionNumber.P2, "W", varCount: 2,
                condition: (t, p, nn) => t[1] >= 3,
                func: (t, p, nn, g) => MString.Parse($"!(0.1)F({N(t[0] * 0.3f)})A", g));

            // ── 공리: 1~3개 줄기 클러스터 ───────────────────────────────
            int culmCount = (int)ls.RandomFloat(1f, 4f);
            string s = "";
            for (int i = 0; i < culmCount; i++)
            {
                float roll = 360f * i / culmCount + ls.RandomFloat(-30f, 30f);
                float lean = ls.RandomFloat(1f, 6f);
                float baseH = ls.RandomFloat(0f, 3f);
                s += $"[/({N(roll)})&({N(85f - lean)})!(1.0)F({N(baseH)})S(0)]";
            }

            return MString.Parse(s, null);
        }

        // ----------------------------------------------------------------
        // 볏과 풀 (Grass, Poaceae)
        //   - 지면에서 여러 대가 뭉쳐 나옴 (tiller; 분얼)
        //   - 각 대: 아래는 거의 수직, 위로 갈수록 바깥쪽으로 휘어 처짐
        //   - 각 마디에서 선형 잎 한 장이 반대 방향으로 교차하며 나옴
        //   - 꼭대기: 이삭(수상화서) — 작은 가지들이 방사형으로 늘어짐
        //
        // 기호: G(h,r) 대 한 마디 (h=마디번호, r=롤방향 0/1)
        //       E(l,k) 이삭 가지
        // ----------------------------------------------------------------
        private static MString Grass(LSystemUnif ls)
        {
            const int nodeCount = 7;

            // ── G: 대 한 마디 ──────────────────────────────────────────
            ls.AddRule(ProductionNumber.P1, "G", varCount: 2,
                condition: (t, p, nn) => t[0] < nodeCount,
                func: (t, p, nn, g) =>
                {
                    float h = t[0], side = t[1];
                    float u = h / nodeCount;

                    float thick = 0.6f * (1f - 0.7f * u);
                    float segLen = Lerp(3f, 8f, (float)Math.Sin(Math.PI * u)) * J(ls, 0.12f);
                    segLen = Math.Max(2f, segLen);

                    // 대 굽힘: 위로 갈수록 바깥으로 휨
                    float bendOut = Lerp(0f, 7f, u * u) * J(ls, 0.3f);

                    // 잎: 마디마다 교대로 반대 방향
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

            // ── G: 꼭대기 — 이삭 생성 ───────────────────────────────────
            ls.AddRule(ProductionNumber.P1, "G", varCount: 2,
                condition: (t, p, nn) => t[0] >= nodeCount,
                func: (t, p, nn, g) =>
                {
                    int spikeletCount = (int)ls.RandomFloat(4f, 8f);
                    string txt = $"!(0.3)F(3)";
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

        // ----------------------------------------------------------------
        // 사초 (Sedge, Carex)
        //   - 삼릉(삼각형 단면) 줄기: 세 면에서 순서대로 잎이 나옴
        //   - 잎: 선형, 아래 2/3는 거의 직립하다 끝 1/3이 급격히 처짐
        //   - 꼭대기: 이삭이 여러 개 (숫이삭/암이삭 위아래 배치)
        //   - 포기: 5~10대가 모여 복잡한 덩어리 형성
        //
        // 기호: C(h) 줄기 한 마디, L(l) 잎 한 장
        // ----------------------------------------------------------------
        private static MString Sedge(LSystemUnif ls)
        {
            const int nodeCount = 8;

            // ── C: 줄기 마디 — 삼릉 느낌으로 120° 간격으로 잎 붙임 ─────
            ls.AddRule(ProductionNumber.P1, "C", varCount: 1,
                condition: (t, p, nn) => t[0] < nodeCount,
                func: (t, p, nn, g) =>
                {
                    float h = t[0];
                    float u = h / nodeCount;

                    float thick = 0.55f * (1f - 0.5f * u);
                    float segLen = Lerp(3.5f, 2f, u) * J(ls, 0.1f);

                    float leafRoll = h * 120f + ls.RandomFloat(-8f, 8f);
                    float leafLen = Lerp(32f, 10f, u) * J(ls, 0.18f);

                    string txt = $"!({N(thick)})F({N(segLen)})";
                    txt += $"[/({N(leafRoll)})L({N(leafLen)})]";
                    txt += $"C({N(h + 1)})";
                    return MString.Parse(txt, g);
                });

            // ── C: 꼭대기 — 이삭 여러 개 (숫+암) ───────────────────────
            ls.AddRule(ProductionNumber.P1, "C", varCount: 1,
                condition: (t, p, nn) => t[0] >= nodeCount,
                func: (t, p, nn, g) =>
                {
                    string txt = "!(0.3)F(2)!(0.5)F(3)!(0.3)F(4)A"; // 숫이삭 (직립)
                    int pistillate = (int)ls.RandomFloat(2f, 4f);
                    for (int i = 0; i < pistillate; i++)
                    {
                        float roll = 120f * i + ls.RandomFloat(-20f, 20f);
                        float ang = ls.RandomFloat(55f, 75f);
                        float il = ls.RandomFloat(6f, 10f);
                        txt += $"[/({N(roll)})&({N(ang)})!(0.2)F({N(il * 0.5f)})&(20)!(0.15)F({N(il * 0.5f)})A]";
                    }
                    return MString.Parse(txt, g);
                });

            // ── L: 잎 — 직립 2/3 + 처지는 1/3 ─────────────────────────
            ls.AddRule(ProductionNumber.P2, "L", varCount: 1,
                condition: null,
                func: (t, p, nn, g) =>
                {
                    float l = t[0];
                    float thick = 0.15f;
                    float segA = l * 0.65f;
                    float segB = l * 0.35f;
                    float kink = ls.RandomFloat(28f, 45f);
                    return MString.Parse(
                        $"!({N(thick)})&(3)F({N(segA * 0.5f)})A" +
                        $"&(3)F({N(segA * 0.5f)})" +
                        $"&({N(kink)})!({N(thick * 0.65f)})F({N(segB * 0.5f)})A" +
                        $"&(15)!({N(thick * 0.4f)})F({N(segB * 0.5f)})A", g);
                });

            // ── 공리: 포기 (5~10대) ──────────────────────────────────────
            int culmCount = (int)ls.RandomFloat(5f, 11f);
            string s = "";
            for (int i = 0; i < culmCount; i++)
            {
                float roll = 360f * i / culmCount + ls.RandomFloat(-25f, 25f);
                float lean = ls.RandomFloat(0f, 12f) * J(ls, 0.4f);
                s += $"[/({N(roll)})&({N(lean)})C(0)]";
            }

            return MString.Parse(s, null);
        }

        // ----------------------------------------------------------------
        // 관목 덤불 (Shrub, Understory)
        //   - 짧은 주줄기 여러 개가 땅에서 비스듬히 솟아 넓게 퍼짐
        //   - 가지는 2~3세대 분지: 풍성하고 낮은 돔형 실루엣
        //   - 잎: 중간 크기, 가지 끝에 집중 (LeafMinDepth=1 — 1차 가지부터)
        //
        // 기호: B(l,w) 가지
        // ----------------------------------------------------------------
        private static MString Shrub(LSystemUnif ls)
        {
            const float wMin = 0.4f;

            // ── B: 가지 — 2~3갈래 분지 (굵기 감소) ─────────────────────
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

            // ── B: 가지 — 한쪽 곁가지 + 연장 ─────────────────────────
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

            // ── B: 말단 가지 — 잎 뭉치 ──────────────────────────────────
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

            // ── 공리: 밑동 2~5개 주줄기가 비스듬히 퍼짐 ──────────────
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