using Model3d;
using OpenGL;
using System;
using System.Collections.Generic;
using System.IO;
using Pose = Common.Mathematics.Pose;

namespace Foliage.LSystem
{
    /// <summary>
    /// L-System 문자열을 해석하여 나무 줄기·잎 메시를 생성한다.
    ///
    /// 정점 레이아웃 (stride = 26 floats = 104 bytes)
    ///  loc0 aPosition   vec3  ( 0)
    ///  loc1 aNormal     vec3  ( 3)
    ///  loc2 aPivot      vec4  ( 6)   xyz = 1차 가지 attach,  w = 1차 위상
    ///  loc3 aBranchDir  vec3  (10)   1차 가지 방향
    ///  loc4 aWind       vec3  (13)   x = 1차 가중치, y = 잎 가중치, z = 잎 위상
    ///  loc5 aPivot2     vec4  (16)   xyz = 2차 가지 attach,  w = 2차 위상
    ///  loc6 aBranchDir2 vec4  (20)   xyz = 2차 가지 방향,    w = 2차 가중치
    ///  loc7 aTexCoord   vec2  (24)   줄기: u = 둘레 방향. 밑둥 링이 0~1, 가는 가지는 둘레 비율만큼 (0~둘레/밑둥둘레)
    ///                                      → 굵기와 상관없이 텍스처 가로 크기가 일정 (가는 가지에서 압축 안 됨)
    ///                                      v = 월드 길이 (기존과 동일, 렌더러 쪽 정규화와 호환)
    ///                                잎  : 0~1
    ///
    /// 난수 (LOD 일관성)
    ///  순차 난수(Random) 대신 "요소 번호 → 해시" 방식을 쓴다.
    ///  메시 해상도·잎 수 같은 옵션이 바뀌어도 같은 요소는 항상 같은 값을 받으므로
    ///  LOD0/1/2가 같은 골격(가지 굽힘)과 같은 바람 위상을 공유한다.
    ///   - 가지 위상  : '[' 서수        (STREAM_BRANCH_PHASE)
    ///   - 가지 굽힘  : F 서수 + 축     (STREAM_BRANCH_JITTER)
    ///   - 잎        : A 서수 + 잎 k + 면 n (STREAM_LEAF)
    ///  서수는 옵션과 무관하게 문자열에 등장하는 순서로 센다 (잎을 끄거나 메시를 생략해도 증가).
    /// </summary>
    public class TreeLoader
    {
        private const uint NO_TIP = uint.MaxValue;

        // ── stride ───────────────────────────────────────────────────
        /// <summary>정점 하나당 float 수. 24(바람) + 2(UV) = 26.</summary>
        private const int FLOATS = 26;

        // ── 해시 난수 스트림 ─────────────────────────────────────────
        private const uint STREAM_BRANCH_PHASE = 1;
        private const uint STREAM_BRANCH_JITTER = 2;
        private const uint STREAM_LEAF = 3;

        // 잎 스트림 내부 용도 구분 (salt)
        private const uint LEAF_NODE = 0xFFFFu;      // 노드 단위 값 (k 자리에 넣음)
        private const uint SALT_BASE_ROLL = 0;
        private const uint SALT_LEAF_PHASE = 1;
        private const uint SALT_SIZE = 2;
        private const uint SALT_ROLL_JITTER = 3;

        // ----------------------------------------------------------------
        // 가지 계층 정보
        // ----------------------------------------------------------------

        private class BranchLevel
        {
            public Vertex3f Pivot;
            public Vertex3f Dir;
            public float Phase;
            public float TotalLen;
            public float CurLen;

            public static readonly BranchLevel Trunk = new BranchLevel
            {
                Pivot = Vertex3f.Zero,
                Dir = new Vertex3f(0, 0, 1),
                Phase = 0f,
                TotalLen = 1f,
                CurLen = 0f,
            };
            public static readonly BranchLevel None = new BranchLevel
            {
                Pivot = Vertex3f.Zero,
                Dir = Vertex3f.Zero,
                Phase = 0f,
                TotalLen = 1f,
                CurLen = 0f,
            };
        }

        // ----------------------------------------------------------------
        // 전처리
        // ----------------------------------------------------------------

        private static void GetTreeInfo(MString word, out float rootThick, out int maxDepth)
        {
            rootThick = 1.0f; maxDepth = 0;
            bool rootFound = false; int depth = 0;
            for (int i = 0; i < word.Length; i++)
            {
                MChar c = word[i];
                if (c.Alphabet == "!") { if (!rootFound && c.Length > 0) { rootThick = c[0]; rootFound = true; } }
                else if (c.Alphabet == "[") { depth++; maxDepth = Math.Max(maxDepth, depth); }
                else if (c.Alphabet == "]") { depth--; }
            }
        }

        private static float[] ComputeBranchLengths(MString word)
        {
            var result = new List<float>();
            var lengthStack = new Stack<float>();
            for (int i = 0; i < word.Length; i++)
            {
                MChar c = word[i];
                if (c.Alphabet == "[") { result.Add(0f); lengthStack.Push(result.Count - 1); }
                else if (c.Alphabet == "]") { if (lengthStack.Count > 0) lengthStack.Pop(); }
                else if (c.Alphabet == "F" && lengthStack.Count > 0)
                {
                    int idx = (int)lengthStack.Peek();
                    result[idx] += c.Length > 0 ? c[0] : 1f;
                }
            }
            return result.ToArray();
        }

        private static float[] ComputePipeRadii(MString word, float rootThick, float exponent)
        {
            var parent = new List<int>(); var st = new Stack<int>(); int current = -1;
            for (int i = 0; i < word.Length; i++)
            {
                MChar c = word[i];
                if (c.Alphabet == "F") { parent.Add(current); current = parent.Count - 1; }
                else if (c.Alphabet == "[") st.Push(current);
                else if (c.Alphabet == "]") { if (st.Count > 0) current = st.Pop(); }
            }
            int n = parent.Count;
            float[] radii = new float[n];
            if (n == 0) return radii;
            bool[] hasChild = new bool[n];
            for (int i = 0; i < n; i++) if (parent[i] >= 0) hasChild[parent[i]] = true;
            float[] tips = new float[n];
            for (int i = 0; i < n; i++) tips[i] = hasChild[i] ? 0f : 1f;
            for (int i = n - 1; i >= 0; i--) if (parent[i] >= 0) tips[parent[i]] += tips[i];
            float total = 0f;
            for (int i = 0; i < n; i++) if (parent[i] < 0) total += tips[i];
            float inv = 1f / exponent;
            for (int i = 0; i < n; i++) radii[i] = rootThick * (float)Math.Pow(tips[i] / total, inv);
            return radii;
        }

        /// <summary>
        /// 각 '[' 위치가 "끝 가지(tip branch)"인지 반환한다.
        /// tip  = '[...]' 이후 같은 깊이에 F가 없는 경우 (부모 가지 끝에서 뻗어나옴).
        /// mid  = '[...]' 이후 같은 깊이에 F가 1개 이상 있는 경우 (부모 가지 중간에서 뻗어나옴).
        /// </summary>
        private static bool[] ComputeIsTipBranch(MString word)
        {
            // 1) 대응 닫는 괄호 위치 계산
            var matchClose = new int[word.Length];
            var openStack = new Stack<int>();
            for (int i = 0; i < word.Length; i++)
            {
                if (word[i].Alphabet == "[") openStack.Push(i);
                else if (word[i].Alphabet == "]" && openStack.Count > 0)
                    matchClose[openStack.Pop()] = i;
            }

            // 2) 각 '[' 에 대해 ']' 이후 같은 레벨에 F가 있는지 확인
            var result = new bool[word.Length];
            for (int i = 0; i < word.Length; i++)
            {
                if (word[i].Alphabet != "[") continue;
                int closeIdx = matchClose[i];
                bool hasF = false;
                int innerDepth = 0;
                for (int j = closeIdx + 1; j < word.Length; j++)
                {
                    string a = word[j].Alphabet;
                    if (a == "[") innerDepth++;
                    else if (a == "]")
                    {
                        if (innerDepth == 0) break; // 부모 컨텍스트를 벗어남
                        innerDepth--;
                    }
                    else if (a == "F" && innerDepth == 0) { hasF = true; break; }
                }
                result[i] = !hasF; // F가 없으면 tip
            }
            return result;
        }

        // ----------------------------------------------------------------
        // 잎 생성
        // ----------------------------------------------------------------

        /// <param name="aIdx">이 A의 서수 (문자열 등장 순서). 잎 난수 키.</param>
        private static void CreateLeaves(TreeLoaderOptions opt, Pose pose,
            Vertex3f segStart, float segLen, float segRadius,
            BranchLevel lv1, float w1End, BranchLevel lv2, float w2End,
            float vCoord, uint aIdx,
            List<float> leafVerts, List<uint> leafIdx,
            float flatDroop = float.NaN)
        {
            // flatDroop: '~(deg)' 상태. NaN이면 꺼짐.
            //   켜지면 잎 너비를 수평(Z⊥)으로 맞추고, 너비축을 중심으로 deg만큼 잎 끝을 아래로 숙인다.
            bool flat = !float.IsNaN(flatDroop);
            float dRad = flat ? flatDroop * (float)Math.PI / 180f : 0f;
            float dc = (float)Math.Cos(dRad), ds = (float)Math.Sin(dRad);

            const float GOLDEN_ANGLE = 137.5f;
            float s = opt.Scale;

            Vertex3f segEnd = pose.Position;
            Vertex3f H = segLen > 1e-5f ? (segEnd - segStart).Normalized : pose.Forward().Normalized;
            Vertex3f U0 = H.Cross(pose.Left());
            if (U0.Norm() < 1e-4f)
                U0 = H.Cross(Math.Abs(H.z) > 0.99f ? Vertex3f.UnitX : Vertex3f.UnitZ);
            U0 = U0.Normalized;
            Vertex3f S0 = U0.Cross(H).Normalized;

            int count = Math.Max(1, opt.LeavesPerNode);
            int rotCount = Math.Max(1, opt.LeafRotCount);
            float crossDeg = 180f / rotCount;
            float tiltRad = opt.LeafTilt * (float)Math.PI / 180f;
            float tc = (float)Math.Cos(tiltRad), ts = (float)Math.Sin(tiltRad);
            float baseRoll = HashRange(0f, 360f, STREAM_LEAF, aIdx, LEAF_NODE, 0, SALT_BASE_ROLL);
            float leafPhase = HashPhase(STREAM_LEAF, aIdx, LEAF_NODE, 0, SALT_LEAF_PHASE) + 0.001f;
            float tot1 = lv1.TotalLen > 0 ? lv1.TotalLen : 1f;
            float tot2 = lv2.TotalLen > 0 ? lv2.TotalLen : 1f;

            for (int k = 0; k < count; k++)
            {
                uint uk = (uint)k;
                float t = 1f - opt.LeafSpan * k / count;
                float back = (1f - t) * segLen;
                Vertex3f axisPt = segStart + (segEnd - segStart) * t;

                float w1 = Math.Max(0f, w1End - back / tot1);
                float w2 = Math.Max(0f, w2End - back / tot2);

                float sizeMul = 1f + HashRange(-opt.LeafSizeJitter, opt.LeafSizeJitter,
                                               STREAM_LEAF, aIdx, uk, 0, SALT_SIZE);
                float len = opt.LeafLength * sizeMul;
                float hw = len * opt.LeafWidth;
                float w2Top = Math.Min(1f, w2 + len / tot2);
                float roll = 0;// baseRoll + GOLDEN_ANGLE * k;

                for (int n = 0; n < rotCount; n++)
                {
                    float deg = roll + crossDeg * n
                        + HashRange(-opt.LeafRollJitter, opt.LeafRollJitter,
                                    STREAM_LEAF, aIdx, uk, (uint)n, SALT_ROLL_JITTER);
                    float rad = deg * (float)Math.PI / 180f;
                    float cs = (float)Math.Cos(rad), sn = (float)Math.Sin(rad);

                    Vertex3f S = S0 * cs + U0 * sn;
                    Vertex3f N0 = U0 * cs - S0 * sn;
                    Vertex3f L = H * tc + N0 * ts;
                    Vertex3f norm = N0 * tc - H * ts;

                    if (flat)
                    {
                        // 너비 = Z × L (수평). 잎이 거의 수직이면 외적이 0 → 기존 방식 유지
                        Vertex3f Sf = Vertex3f.UnitZ.Cross(L);
                        if (Sf.Norm() > 1e-3f)
                        {
                            Sf = Sf.Normalized;
                            // UV 좌/우가 뒤집히지 않도록 기존 S와 같은 쪽으로
                            if (Sf.x * S.x + Sf.y * S.y + Sf.z * S.z < 0f) Sf = Sf * -1f;

                            // P: L에 수직인 연직면 위쪽 방향
                            Vertex3f P = L.Cross(Sf).Normalized;
                            if (P.z < 0f) P = P * -1f;

                            // 너비축(Sf) 중심 회전 → 끝이 아래로, 너비는 계속 수평
                            L = (L * dc - P * ds).Normalized;
                            S = Sf;
                            norm = L.Cross(S).Normalized;   // S × L = -norm (감는 순서와 일치)
                        }
                    }

                    Vertex3f attach = axisPt + N0 * (segRadius * opt.LeafAttachRadius);

                    Vertex3f[] corners = {
                        attach - S * hw,
                        attach + S * hw,
                        attach + S * hw + L * len,
                        attach - S * hw + L * len,
                    };
                    // 잎 UV: u=0/1 (폭 좌/우), v=0/1 (밑/끝)
                    float[] lu = { 0f, 1f, 1f, 0f };
                    float[] lv = { 0f, 0f, 1f, 1f };
                    float[] leafWs = { 0f, 0f, 1f, 1f };

                    uint si = VCount(leafVerts);
                    for (int i = 0; i < 4; i++)
                    {
                        Vertex3f p = corners[i] * s;
                        AddWindVertex(leafVerts,
                            p.x, p.y, p.z, norm.x, norm.y, norm.z,
                            lv1, w1, lv2, i < 2 ? w2 : w2Top,
                            leafWs[i], leafPhase, s,
                            lu[i], lv[i]);
                    }

                    // 감는 순서를 법선과 맞춘다: S × L = -norm 이므로 0-2-1 / 0-3-2 (반시계 앞면 = +norm 쪽)
                    // 순서가 반대면 gl_FrontFacing 뒤집기가 거꾸로 되어, 보이는 잎 법선이 모두 카메라 반대쪽을 향한다.
                    leafIdx.Add(si + 0); leafIdx.Add(si + 2); leafIdx.Add(si + 1);
                    leafIdx.Add(si + 0); leafIdx.Add(si + 3); leafIdx.Add(si + 2);
                }
            }
        }

        private static uint VCount(List<float> verts) => (uint)(verts.Count / FLOATS);

        // ----------------------------------------------------------------
        // 뚜껑(Cap)
        // ----------------------------------------------------------------

        private static void AddCap(List<uint> indices, uint ringIndex, int resolution, bool faceDown)
        {
            uint center = ringIndex + (uint)resolution + 1;
            for (uint i = 0; i < resolution; i++)
            {
                uint a = ringIndex + i, b = ringIndex + i + 1;
                indices.Add(center);
                if (faceDown) { indices.Add(b); indices.Add(a); }
                else { indices.Add(a); indices.Add(b); }
            }
        }

        // ----------------------------------------------------------------
        // 정점 추가 (UV 포함)
        // ----------------------------------------------------------------

        private static void AddWindVertex(List<float> buf,
            float px, float py, float pz,
            float nx, float ny, float nz,
            BranchLevel lv1, float w1,
            BranchLevel lv2, float w2,
            float leafW, float leafPhase,
            float scaled,
            float u, float v)                // ← UV 추가
        {
            float s = scaled;
            bool isTrunk = ReferenceEquals(lv1, BranchLevel.Trunk);
            float p1x = isTrunk ? 0f : lv1.Pivot.x * s;
            float p1y = isTrunk ? 0f : lv1.Pivot.y * s;
            float p1z = isTrunk ? pz : lv1.Pivot.z * s;

            buf.Add(px); buf.Add(py); buf.Add(pz);              // 0  aPosition
            buf.Add(nx); buf.Add(ny); buf.Add(nz);              // 3  aNormal
            buf.Add(p1x); buf.Add(p1y); buf.Add(p1z);           // 6  aPivot.xyz
            buf.Add(lv1.Phase);                                  // 9  aPivot.w
            buf.Add(lv1.Dir.x); buf.Add(lv1.Dir.y); buf.Add(lv1.Dir.z); // 10 aBranchDir
            buf.Add(w1); buf.Add(leafW); buf.Add(leafPhase);    // 13 aWind
            buf.Add(lv2.Pivot.x * s); buf.Add(lv2.Pivot.y * s); buf.Add(lv2.Pivot.z * s); // 16
            buf.Add(lv2.Phase);                                  // 19 aPivot2.w
            buf.Add(lv2.Dir.x); buf.Add(lv2.Dir.y); buf.Add(lv2.Dir.z); // 20 aBranchDir2.xyz
            buf.Add(w2);                                         // 23 aBranchDir2.w
            buf.Add(u); buf.Add(v);                              // 24 aTexCoord
        }

        // ----------------------------------------------------------------
        // 메인 로드 (호환 오버로드)
        // ----------------------------------------------------------------

        public static RawModel3d Load(
            MString sentence, float scaled, string objfilename = "", int resolution = 8)
        {
            var opt = new TreeLoaderOptions
            {
                Scale = scaled,
                TrunkSegs = resolution,
                Branch1Segs = resolution,
                Branch2Segs = resolution,
                TrunkRings = 1,
                Branch1Rings = 1,
                Branch2Rings = 1,
            };
            return Load(sentence, opt, new GlobalParam(), out _, out _, objfilename);
        }

        /// <summary>
        /// 옵션 기반 로드.
        /// stemIndexCount : 인덱스 배열에서 줄기 부분의 개수 (이후 잎이 이어짐).
        ///                  렌더링 시 줄기·잎에 각각 다른 텍스처를 바인딩할 때 사용.
        /// </summary>
        public static RawModel3d Load(MString sentence, TreeLoaderOptions opt,
            GlobalParam g, out float treeHeight, string objfilename = "")
            => Load(sentence, opt, g, out treeHeight, out _, objfilename);

        /// <summary>
        /// stemIndexCount 까지 반환.
        /// </summary>
        public static RawModel3d Load(MString sentence, TreeLoaderOptions opt,
            GlobalParam g, out float treeHeight, out int stemIndexCount,
            string objfilename = "")
            => Load(sentence, opt, g, out treeHeight, out stemIndexCount, out _, objfilename);

        /// <summary>
        /// 풀 버전 — .ftree 저장용 CPU 메시(meshData: 정점·인덱스 배열)까지 반환.
        /// </summary>
        public static RawModel3d Load(MString sentence, TreeLoaderOptions opt,
            GlobalParam g, out float treeHeight, out int stemIndexCount, out TreeMeshData meshData,
            string objfilename = "")
        {
            if (opt == null) opt = new TreeLoaderOptions();
            if (g == null) g = new GlobalParam();

            _seed = unchecked((uint)opt.Seed);
            float scaled = opt.Scale;

            var branchVerts = new List<float>();
            var branchIndices = new List<uint>();
            var leafVerts = new List<float>();
            var leafIndices = new List<uint>();

            GetTreeInfo(sentence, out float rootThick, out int maxDepth);
            float[] branchLens = ComputeBranchLengths(sentence);
            float[] pipeRadii = opt.PipeExponent > 0f
                ? ComputePipeRadii(sentence, rootThick, opt.PipeExponent) : null;

            // ── tip/mid 가지 판별 ─────────────────────────────────────
            bool[] tipBranches = ComputeIsTipBranch(sentence);

            int fCount = 0;   // F 서수 (pipeRadii 인덱스 겸 가지 굽힘 난수 키)
            int aCount = 0;   // A 서수 (잎 난수 키) — 잎 생성 여부와 무관하게 증가

            float thick = opt.RootThickRatio * rootThick;

            // ── 스택 ──────────────────────────────────────────────────
            var stack = new Stack<Pose>();
            var thickStack = new Stack<float>();
            var branchBaseStack = new Stack<Vertex3f[]>();
            var parentIndexStack = new Stack<uint>();
            var depthStack = new Stack<uint>();
            var tipIndexStack = new Stack<uint>();
            var branchStartStack = new Stack<bool>();
            var resStack = new Stack<int>();
            var segStartStack = new Stack<Vertex3f>();
            var segLenStack = new Stack<float>();
            var segRadiusStack = new Stack<float>();
            var vCoordStack = new Stack<float>();   // UV v 좌표 스택

            var lv1Stack = new Stack<BranchLevel>();
            var lv2Stack = new Stack<BranchLevel>();
            var windDepthStack = new Stack<int>();
            var branchLenIdxStack = new Stack<int>();

            // tip/mid 상태 스택
            var isTipStack = new Stack<bool>();
            var parentRadiusAtBranchStack = new Stack<float>();
            var leafFlatStack = new Stack<float>();   // '~' 잎 수평 상태 (NaN = 꺼짐)

            // ── 초기 상태 ─────────────────────────────────────────────
            Pose pose = new Pose(Vertex3f.UnitX.Rotate(-90f), Vertex3f.Zero);
            BranchLevel curLv1 = BranchLevel.Trunk;
            BranchLevel curLv2 = BranchLevel.None;
            int windDepth = 0, branchLenCounter = 0, branchLenIdx = -1;
            int curRes = opt.SegsFor(0);
            float vCoord = 0f;    // 현재 줄기 v 좌표 (높이 방향)

            // 현재 가지의 tip 여부와 부모 반지름
            bool curIsTip = false;
            float curParentRadius = 0f;
            float leafFlat = float.NaN;   // '~(deg)' : 이후 A 잎의 너비를 수평으로, deg만큼 처짐

            // ── 줄기 UV 기준 둘레 (밑둥 링) ──────────────────────────
            _rootCirc = PolyCirc(thick, curRes);

            // ── 밑둥 링 ───────────────────────────────────────────────
            float unitTheta = 360f / curRes;
            Vertex3f[] baseVertor = new Vertex3f[curRes + 1];
            for (int i = 0; i <= curRes; i++)
            {
                Vertex3f p = Vertex3f.UnitZ.Rotate(Vertex3f.UnitX * thick, i * unitTheta);
                baseVertor[i] = p;
                Vertex3f sp = p * scaled;
                Vertex3f norm = new Vertex3f(p.x, p.y, 0).Normalized;
                float u = i / (float)curRes;
                AddWindVertex(branchVerts,
                    sp.x, sp.y, 0f, norm.x, norm.y, 0f,
                    curLv1, 0f, curLv2, 0f, 0f, 0f, scaled,
                    u, 0f);
            }
            AddWindVertex(branchVerts,
                0f, 0f, 0f, 0f, 0f, -1f,
                curLv1, 0f, curLv2, 0f, 0f, 0f, scaled,
                0.5f, 0f);
            if (opt.Caps) AddCap(branchIndices, 0, curRes, faceDown: true);

            uint parentIndex = 0, depthU = 0, tipIndex = NO_TIP;
            bool branchStart = false;
            Vertex3f lastSegStart = Vertex3f.Zero;
            float lastSegLen = 0f, lastSegRadius = thick, maxZ = 0f;

            // ── 메인 루프 ─────────────────────────────────────────────
            for (int idx = 0; idx < sentence.Length; idx++)
            {
                MChar c = sentence[idx];
                Vertex3f forward = pose.Forward(), up = pose.Up(), left = pose.Left();
                Vertex3f startPos = pose.Position;
                float angle = c.Length > 0 ? c[0] : 0f;

                if (c.Alphabet == "F")
                {
                    float r = c[0];
                    Vertex3f end = startPos + forward * r;

                    uint fIdx = (uint)fCount;
                    float segRadius = (pipeRadii != null && fCount < pipeRadii.Length)
                        ? pipeRadii[fCount] : thick;
                    fCount++;

                    float tot1 = curLv1.TotalLen > 0 ? curLv1.TotalLen : 1f;
                    float w1Bef = Math.Min(1f, curLv1.CurLen / tot1);
                    if (windDepth == 1) curLv1.CurLen += r;
                    float w1Aft = Math.Min(1f, curLv1.CurLen / tot1);

                    float tot2 = curLv2.TotalLen > 0 ? curLv2.TotalLen : 1f;
                    float w2Bef = Math.Min(1f, curLv2.CurLen / tot2);
                    if (windDepth == 2) curLv2.CurLen += r;
                    float w2Aft = Math.Min(1f, curLv2.CurLen / tot2);

                    // v 좌표: 월드 길이 (기존과 동일 — 렌더러/셰이더의 v 해석을 바꾸지 않는다)
                    float vBef = vCoord;
                    float vAft = vCoord + r * scaled;

                    // LOD: 깊이 제한을 넘는 가지는 메시만 생략한다.
                    //      위치·바람 가중치·굽힘·잎은 그대로 진행 → 잎은 원래 자리에 남는다.
                    bool emitMesh = opt.MaxMeshDepth < 0 || windDepth <= opt.MaxMeshDepth;

                    if (emitMesh && branchStart)
                    {
                        // ── 시작 링 반지름 결정 ───────────────────────
                        // tip 가지: 부모 가지 끝에서 뻗어나옴 → 부모 반지름에서 시작
                        // mid 가지: 부모 가지 중간에서 뻗어나옴 → 설정된 segRadius 바로 사용
                        float startRadius = curIsTip ? curParentRadius : segRadius;

                        uint ringIdx = VCount(branchVerts);
                        baseVertor = CreateStartRing(branchVerts,
                            startPos, forward, startRadius, curRes, depthU, scaled,
                            curLv1, w1Bef, curLv2, w2Bef, vBef);
                        parentIndex = ringIdx;
                        branchStart = false;
                    }

                    int rings = emitMesh ? opt.RingsFor(windDepth) : 0;
                    for (int k = 1; k <= rings; k++)
                    {
                        float t0 = (k - 1) / (float)rings;
                        float t1 = k / (float)rings;
                        Vertex3f a = startPos + forward * (r * t0);
                        Vertex3f b = startPos + forward * (r * t1);

                        float w1a = w1Bef + (w1Aft - w1Bef) * t0;
                        float w1b = w1Bef + (w1Aft - w1Bef) * t1;
                        float w2a = w2Bef + (w2Aft - w2Bef) * t0;
                        float w2b = w2Bef + (w2Aft - w2Bef) * t1;
                        float va = vBef + (vAft - vBef) * t0;
                        float vb = vBef + (vAft - vBef) * t1;

                        uint ringIdx = VCount(branchVerts);
                        LoadBranch(parentIndex, ringIdx, depthU, scaled, baseVertor,
                            a, b, segRadius,
                            curLv1, w1a, w1b, curLv2, w2a, w2b,
                            va, vb,
                            out float[] data, out uint[] indices, out Vertex3f[] q);

                        branchVerts.AddRange(data);
                        branchIndices.AddRange(indices);
                        parentIndex = ringIdx;
                        baseVertor = q;
                        tipIndex = ringIdx;
                    }

                    pose.Position = end;
                    lastSegStart = startPos;
                    lastSegLen = r;
                    lastSegRadius = segRadius;
                    vCoord = vAft;
                    maxZ = Math.Max(maxZ, end.z * scaled);
                    depthU++;
                    thick *= opt.Taper;

                    if (opt.BranchJitter > 0f && windDepth > 0)
                    {
                        // F 서수 + 축(0=Up, 1=Left)으로 결정 — 링 수·잎 수와 무관
                        float jScale = Math.Min(windDepth, 2) * opt.BranchJitter;
                        float jUp = HashRange(-jScale, jScale, STREAM_BRANCH_JITTER, fIdx, 0);
                        float jLeft = HashRange(-jScale, jScale, STREAM_BRANCH_JITTER, fIdx, 1);
                        pose.Quaternion = pose.Up().Rotate(jUp)
                            .Concatenate(pose.Left().Rotate(jLeft))
                            .Concatenate(pose.Quaternion);
                    }

                    if (g.ContainsKey("Tx") && g.ContainsKey("e"))
                    {
                        Vertex3f Hv = forward;
                        Vertex3f T = new Vertex3f(g["Tx"], g["Ty"], g["Tz"]);
                        Vertex3f B = Hv.Cross(T);
                        float alpha = g["e"] * B.Norm();
                        B.Normalize();
                        Vertex3f H1 = B.Rotate(Hv, alpha).Normalized;
                        Vertex3f L1 = H1.Cross(T).Normalized;
                        Vertex3f U1 = H1.Cross(L1).Normalized;
                        pose.Quaternion = Matrix3x3f.Identity.ToQuaternionFromTNB(L1, U1, H1);
                    }
                }
                else if (c.Alphabet == "A")
                {
                    uint aIdx = (uint)aCount++;   // 잎을 만들지 않아도 서수는 증가
                    if (opt.Leaves && windDepth >= opt.LeafMinDepth)
                    {
                        float w1N = Math.Min(1f, curLv1.CurLen / (curLv1.TotalLen > 0 ? curLv1.TotalLen : 1f));
                        float w2N = Math.Min(1f, curLv2.CurLen / (curLv2.TotalLen > 0 ? curLv2.TotalLen : 1f));
                        CreateLeaves(opt, pose, lastSegStart, lastSegLen, lastSegRadius,
                            curLv1, w1N, curLv2, w2N, vCoord, aIdx,
                            leafVerts, leafIndices, leafFlat);
                    }
                }
                else if (c.Alphabet == "+") pose.Quaternion = up.Rotate(angle).Concatenate(pose.Quaternion);
                else if (c.Alphabet == "-") pose.Quaternion = up.Rotate(-angle).Concatenate(pose.Quaternion);
                else if (c.Alphabet == "&") pose.Quaternion = left.Rotate(angle).Concatenate(pose.Quaternion);
                else if (c.Alphabet == "^") pose.Quaternion = left.Rotate(-angle).Concatenate(pose.Quaternion);
                else if (c.Alphabet == "\\") pose.Quaternion = forward.Rotate(angle).Concatenate(pose.Quaternion);
                else if (c.Alphabet == "/") pose.Quaternion = forward.Rotate(-angle).Concatenate(pose.Quaternion);
                else if (c.Alphabet == "$")
                {
                    Vertex3f V = Vertex3f.UnitZ;
                    Vertex3f Hv = pose.ToMatrix4x4f().ForwardVector.Normalized;
                    Vertex3f L1 = V.Cross(Hv);
                    if (L1.Norm() > 1e-4f)   // 진행 방향이 거의 수직이면 수평 Left를 정할 수 없음 → 그대로 둔다
                    {
                        L1 = L1.Normalized;
                        Vertex3f U1 = Hv.Cross(L1).Normalized;
                        pose.Quaternion = Matrix3x3f.Identity.ToQuaternionFromTNB(Hv, L1, U1);
                    }
                }
                else if (c.Alphabet == "~") leafFlat = angle;   // 파라미터 없으면 0° (처짐 없음)
                else if (c.Alphabet == "!") thick = c[0];
                else if (c.Alphabet == "[")
                {
                    stack.Push(pose); parentIndexStack.Push(parentIndex);
                    branchBaseStack.Push(baseVertor); depthStack.Push(depthU);
                    thickStack.Push(thick); tipIndexStack.Push(tipIndex);
                    branchStartStack.Push(branchStart); resStack.Push(curRes);
                    segStartStack.Push(lastSegStart); segLenStack.Push(lastSegLen);
                    segRadiusStack.Push(lastSegRadius); vCoordStack.Push(vCoord);
                    lv1Stack.Push(curLv1); lv2Stack.Push(curLv2);
                    windDepthStack.Push(windDepth); branchLenIdxStack.Push(branchLenIdx);

                    // tip/mid 상태 저장 후 갱신
                    isTipStack.Push(curIsTip);
                    parentRadiusAtBranchStack.Push(curParentRadius);
                    leafFlatStack.Push(leafFlat);
                    curIsTip = tipBranches[idx];       // 이 '[' 가 tip 가지인지
                    curParentRadius = lastSegRadius;   // 부모의 마지막 링 반지름

                    int myLenIdx = branchLenCounter++;   // '[' 서수 (위상 난수 키 겸용)
                    float myLen = myLenIdx < branchLens.Length ? branchLens[myLenIdx] : 1f;

                    if (windDepth == 0)
                    {
                        curLv1 = new BranchLevel
                        {
                            Pivot = startPos,
                            Dir = forward.Normalized,
                            Phase = HashPhase(STREAM_BRANCH_PHASE, (uint)myLenIdx),
                            TotalLen = myLen,
                            CurLen = 0f
                        };
                        curLv2 = BranchLevel.None; windDepth = 1;
                    }
                    else if (windDepth == 1)
                    {
                        curLv2 = new BranchLevel
                        {
                            Pivot = startPos,
                            Dir = forward.Normalized,
                            Phase = HashPhase(STREAM_BRANCH_PHASE, (uint)myLenIdx),
                            TotalLen = myLen,
                            CurLen = 0f
                        };
                        windDepth = 2;
                    }
                    else windDepth++;

                    curRes = opt.SegsFor(windDepth);
                    branchLenIdx = myLenIdx; tipIndex = NO_TIP;
                    branchStart = true; lastSegStart = startPos;
                    lastSegLen = 0f; lastSegRadius = thick; vCoord = vCoordStack.Peek();
                }
                else if (c.Alphabet == "]")
                {
                    if (opt.Caps && tipIndex != NO_TIP) AddCap(branchIndices, tipIndex, curRes, faceDown: false);

                    pose = stack.Pop(); parentIndex = parentIndexStack.Pop();
                    baseVertor = branchBaseStack.Pop(); depthU = depthStack.Pop();
                    thick = thickStack.Pop(); tipIndex = tipIndexStack.Pop();
                    branchStart = branchStartStack.Pop(); curRes = resStack.Pop();
                    lastSegStart = segStartStack.Pop(); lastSegLen = segLenStack.Pop();
                    lastSegRadius = segRadiusStack.Pop(); vCoord = vCoordStack.Pop();
                    curLv1 = lv1Stack.Pop(); curLv2 = lv2Stack.Pop();
                    windDepth = windDepthStack.Pop(); branchLenIdx = branchLenIdxStack.Pop();

                    // tip/mid 상태 복원
                    curIsTip = isTipStack.Pop();
                    curParentRadius = parentRadiusAtBranchStack.Pop();
                    leafFlat = leafFlatStack.Pop();
                }
            }

            if (opt.Caps && tipIndex != NO_TIP) AddCap(branchIndices, tipIndex, curRes, faceDown: false);

            treeHeight = maxZ > 1e-3f ? maxZ : 1f;

            // ── 줄기 인덱스 수 기록 (텍스처 분리 렌더링용) ───────────────
            stemIndexCount = branchIndices.Count;

            // ── 잎 버퍼 합치기 ────────────────────────────────────────────
            uint stemVertCount = VCount(branchVerts);
            foreach (uint i in leafIndices) branchIndices.Add(i + stemVertCount);
            branchVerts.AddRange(leafVerts);

            // ── GPU 업로드 ────────────────────────────────────────────────
            // stride = 26 floats: 3+3+4+3+3+4+4+2
            int[] splitOpt = new int[] { 3, 3, 4, 3, 3, 4, 4, 2 };

            float[] allVerts = branchVerts.ToArray();
            uint[] allIdx = branchIndices.ToArray();

            meshData = new TreeMeshData
            {
                Vertices = allVerts,
                Indices = allIdx,
                SplitOpt = splitOpt,
                StemIndexCount = stemIndexCount,
                TreeHeight = treeHeight,
            };
            RawModel3d rawModel = Upload(meshData);

            if (!string.IsNullOrEmpty(objfilename))
                SaveObj(objfilename, splitOpt, allVerts, allIdx);

            return rawModel;
        }

        // ----------------------------------------------------------------
        // CPU 메시 → GPU 업로드 (.ftree 불러오기에서도 사용)
        // ----------------------------------------------------------------

        /// <summary>TreeMeshData를 VAO로 올려 RawModel3d를 만든다.</summary>
        public static RawModel3d Upload(TreeMeshData mesh)
        {
            uint vao = GpuLoader.LoadData(mesh.Vertices, mesh.SplitOpt, mesh.Indices, BufferUsage.StaticDraw);
            RawModel3d rawModel = new RawModel3d(vao, mesh.Vertices) { IsDrawElement = true };
            rawModel.IndexCount = mesh.Indices.Length;
            return rawModel;
        }

        // ----------------------------------------------------------------
        // 곁가지 시작 링 (UV 포함)
        // ----------------------------------------------------------------

        private static Vertex3f[] CreateStartRing(List<float> verts,
            Vertex3f center, Vertex3f forward, float radius, int resolution, uint depth, float scaled,
            BranchLevel lv1, float w1, BranchLevel lv2, float w2, float v)
        {
            Vertex3f fwd = forward.Normalized;
            Vertex3f alt = (Math.Abs(fwd.z) > 0.99f) ? Vertex3f.UnitX : Vertex3f.UnitZ;
            Vertex3f side = fwd.Cross(alt).Normalized * radius;

            Vertex3f[] ring = new Vertex3f[resolution + 1];
            float unitDeg = 360f / resolution;

            for (int i = 0; i <= resolution; i++)
            {
                Vertex3f p = fwd.Rotate(side, unitDeg * i) + center;
                Vertex3f norm = (p - center).Normalized;
                ring[i] = p;
                float u = i / (float)resolution * USpan(radius, resolution);
                AddWindVertex(verts,
                    p.x * scaled, p.y * scaled, p.z * scaled, norm.x, norm.y, norm.z,
                    lv1, w1, lv2, w2, 0f, 0f, scaled, u, v);
            }
            AddWindVertex(verts,
                center.x * scaled, center.y * scaled, center.z * scaled,
                -fwd.x, -fwd.y, -fwd.z,
                lv1, w1, lv2, w2, 0f, 0f, scaled, 0.5f, v);

            return ring;
        }

        // ----------------------------------------------------------------
        // 가지 한 마디 메시 (UV 포함)
        // ----------------------------------------------------------------

        private static void LoadBranch(
            uint parentIndex, uint baseIndex, uint depth, float scaled,
            Vertex3f[] p, Vertex3f start, Vertex3f end, float thick,
            BranchLevel lv1, float w1Bot, float w1Top,
            BranchLevel lv2, float w2Bot, float w2Top,
            float vBot, float vTop,
            out float[] data, out uint[] indices, out Vertex3f[] q)
        {
            var vertices = new List<float>();
            var indexList = new List<uint>();

            uint N = (uint)p.Length - 1;
            q = new Vertex3f[N + 1];

            Vertex3f s0 = p[0];
            Vertex3f s = s0 - start;
            Vertex3f f = end - start;

            Vertex3f u = f.Cross(s);
            if (u.Norm() < 1e-5f)
            {
                Vertex3f fn = f.Normalized;
                Vertex3f alt = (Math.Abs(fn.z) > 0.99f) ? Vertex3f.UnitX : Vertex3f.UnitZ;
                u = f.Cross(alt);
            }
            u.Normalize();

            Vertex3f l = u.Cross(f).Normalized;
            q[0] = f + l * thick;
            float unitDeg = 360f / N;
            Vertex3f r0 = q[0];

            for (int i = 0; i <= N; i++)
            {
                Vertex3f src = f.Rotate(r0, unitDeg * i) + start;
                Vertex3f norm = (src - end).Normalized;
                q[i] = src;
                float uv = i / (float)N * USpan(thick, (int)N);
                AddWindVertex(vertices,
                    src.x * scaled, src.y * scaled, src.z * scaled,
                    norm.x, norm.y, norm.z,
                    lv1, w1Top, lv2, w2Top, 0f, 0f, scaled,
                    uv, vTop);
            }

            Vertex3f endN = f.Normalized;
            AddWindVertex(vertices,
                end.x * scaled, end.y * scaled, end.z * scaled,
                endN.x, endN.y, endN.z,
                lv1, w1Top, lv2, w2Top, 0f, 0f, scaled,
                0.5f, vTop);

            for (uint i = 0; i < N; i++)
            {
                uint a = i, b = i + 1;
                indexList.Add(parentIndex + a); indexList.Add(parentIndex + b); indexList.Add(baseIndex + b);
                indexList.Add(parentIndex + a); indexList.Add(baseIndex + b); indexList.Add(baseIndex + a);
            }

            data = vertices.ToArray();
            indices = indexList.ToArray();
        }

        // ----------------------------------------------------------------
        // 헬퍼
        // ----------------------------------------------------------------

        /// <summary>현재 Load 호출의 시드. 해시 난수의 첫 키.</summary>
        private static uint _seed = 42;
        /// <summary>밑둥 링의 둘레 (L-System 단위). 줄기 UV u 범위의 기준.</summary>
        private static float _rootCirc = 1f;

        /// <summary>N각형 링의 실제 둘레 = 2·N·r·sin(π/N).</summary>
        private static float PolyCirc(float radius, int n)
            => 2f * n * Math.Max(radius, 1e-6f) * (float)Math.Sin(Math.PI / n);

        /// <summary>
        /// 링 한 바퀴의 u 범위 = 링 둘레 / 밑둥 둘레 (최대 1).
        /// 밑둥은 0~1 (기존과 동일), 가는 가지는 비율만큼만 감아 텍스처가 가로로 압축되지 않는다.
        /// </summary>
        private static float USpan(float radius, int n)
            => _rootCirc > 1e-6f ? Math.Min(1f, PolyCirc(radius, n) / _rootCirc) : 1f;

        // ── 해시 난수 ────────────────────────────────────────────────

        /// <summary>32비트 정수 해시 (lowbias32). 비트를 고르게 섞는 전단사 함수.</summary>
        private static uint Mix(uint h)
        {
            unchecked
            {
                h ^= h >> 16; h *= 0x7FEB352Du;
                h ^= h >> 15; h *= 0x846CA68Bu;
                h ^= h >> 16;
                return h;
            }
        }

        /// <summary>(시드, 스트림, 키 a·b·c·d) → 32비트 해시.</summary>
        private static uint Hash(uint stream, uint a, uint b = 0, uint c = 0, uint d = 0)
        {
            unchecked
            {
                uint h = Mix(_seed ^ 0x9E3779B9u);
                h = Mix(h ^ stream);
                h = Mix(h ^ a);
                h = Mix(h ^ b);
                h = Mix(h ^ c);
                h = Mix(h ^ d);
                return h;
            }
        }

        /// <summary>[0, 1) 균등 실수. 상위 24비트 사용 (float 가수부 정밀도).</summary>
        private static float Hash01(uint stream, uint a, uint b = 0, uint c = 0, uint d = 0)
            => (Hash(stream, a, b, c, d) >> 8) * (1f / 16777216f);

        /// <summary>[lo, hi) 균등 실수.</summary>
        private static float HashRange(float lo, float hi,
            uint stream, uint a, uint b = 0, uint c = 0, uint d = 0)
            => lo + Hash01(stream, a, b, c, d) * (hi - lo);

        /// <summary>[0, 2π) 위상.</summary>
        private static float HashPhase(uint stream, uint a, uint b = 0, uint c = 0, uint d = 0)
            => Hash01(stream, a, b, c, d) * (float)(Math.PI * 2.0);

        // ----------------------------------------------------------------
        // OBJ 저장
        // ----------------------------------------------------------------

        private static void SaveObj(string objfilename, int[] splitOpt, float[] vertices, uint[] indices)
        {
            int stride = 0; foreach (int s in splitOpt) stride += s;
            string filename = Path.GetFileNameWithoutExtension(objfilename);
            using (StreamWriter sw = new StreamWriter(objfilename))
            {
                sw.WriteLine("# WaveFront *.obj file (generated by LSystem)");
                sw.WriteLine("g Tree_1");
                sw.WriteLine($"mtllib {filename}.mtl");
                sw.WriteLine($"usemtl {filename}.001");
                for (int i = 0; i < vertices.Length; i += stride)
                {
                    sw.WriteLine($"v {vertices[i]} {vertices[i + 2]} {vertices[i + 1]}");
                    // UV: float[24], float[25]
                    sw.WriteLine($"vt {vertices[i + 24]} {vertices[i + 25]}");
                }
                for (int i = 0; i < indices.Length; i += 3)
                    sw.WriteLine($"f {indices[i] + 1}/{indices[i] + 1} {indices[i + 1] + 1}/{indices[i + 1] + 1} {indices[i + 2] + 1}/{indices[i + 2] + 1}");
            }
            using (StreamWriter sw = new StreamWriter(Path.GetDirectoryName(objfilename) + $"\\{filename}.mtl"))
            {
                sw.WriteLine($"newmtl {filename}.001");
                sw.WriteLine("Ns 96.078431"); sw.WriteLine("Ka 1 1 1"); sw.WriteLine("Kd 0.64 0.64 0.64");
                sw.WriteLine("Ks 0 0 0"); sw.WriteLine("d 1"); sw.WriteLine("illum 2");
                sw.WriteLine($"map_Kd {filename}.png");
            }
        }
    }
}