using System;

namespace Foliage.LSystem
{
    /// <summary>
    /// TreeLoader 메시 생성 옵션.
    /// L-System 문법(수형)은 TreePresets가, 메시 해상도·잎·랜덤 편차는 이 클래스가 담당한다.
    ///
    /// 길이 단위 표기
    ///  - [LS]    : L-System 단위 (F(l)의 l과 같은 단위, Scale 곱하기 전)
    ///  - [ratio] : 비율
    ///  - [deg]   : 도
    /// </summary>
    public class TreeLoaderOptions
    {
        // ── 전체 ─────────────────────────────────────────────────────
        /// <summary>L-System 단위 → 월드 단위 배율.</summary>
        public float Scale = 0.05f;
        /// <summary>랜덤 시드 (위상·롤·굽힘). 같은 시드면 같은 메시.</summary>
        public int Seed = 42;

        // ── 텍스처 ───────────────────────────────────────────────────
        /// <summary>
        /// 줄기·가지에 사용할 OpenGL 텍스처 오브젝트 ID.
        /// 0이면 텍스처 없음(셰이더에서 단색 처리).
        /// 외부에서 Gl.GenTextures / Gl.BindTexture 로 올린 뒤 ID를 넣는다.
        /// </summary>
        public uint BarkTexture = 0;

        /// <summary>
        /// 잎에 사용할 OpenGL 텍스처 오브젝트 ID.
        /// 0이면 텍스처 없음(셰이더에서 단색 처리).
        /// 알파 채널(투명) PNG 권장.
        /// </summary>
        public uint LeafTexture = 0;

        /// <summary>열매(K)에 사용할 OpenGL 텍스처 오브젝트 ID. 0이면 텍스처 없음. 알파 PNG 권장.</summary>
        public uint FruitTexture = 0;

        /// <summary>꽃(B)에 사용할 OpenGL 텍스처 오브젝트 ID. 0이면 텍스처 없음. 알파 PNG 권장.</summary>
        public uint FlowerTexture = 0;

        // ── 줄기 (windDepth 0) ───────────────────────────────────────
        /// <summary>줄기 둘레 분할 수.</summary>
        public int TrunkSegs = 8;
        /// <summary>F 한 마디를 몇 개의 링으로 나눌지. 많을수록 바람에 휠 때 부드럽다.</summary>
        public int TrunkRings = 4;

        // ── 1차 가지 (windDepth 1) ───────────────────────────────────
        public int Branch1Segs = 6;
        public int Branch1Rings = 3;

        // ── 2차 이상 가지 (windDepth ≥ 2) ────────────────────────────
        public int Branch2Segs = 4;
        public int Branch2Rings = 2;

        // ── 굵기 ─────────────────────────────────────────────────────
        /// <summary>파이프 모델 지수 (부모^e = Σ자식^e). 0이면 끄고 !(w) 값을 그대로 사용.</summary>
        public float PipeExponent = 2.2f;
        /// <summary>F 마디마다 굵기 감소율 (PipeExponent=0일 때만 의미). 1이면 끔.</summary>
        public float Taper = 1.0f;
        /// <summary>밑둥 굵기 배율.</summary>
        public float RootThickRatio = 1.0f;

        // ── 가지 랜덤 굽힘 ───────────────────────────────────────────
        /// <summary>F 마디 끝마다 주는 랜덤 굽힘 [deg]. 1차 ×1, 2차 이상 ×2. 0이면 끔.</summary>
        public float BranchJitter = 4f;

        // ── 잎 ───────────────────────────────────────────────────────
        /// <summary>잎 생성 여부.</summary>
        public bool Leaves = true;
        /// <summary>이 깊이 이상의 가지에만 잎을 단다. 0=줄기 포함, 1=1차 가지부터.</summary>
        public int LeafMinDepth = 1;
        /// <summary>A 한 개당 잎 수. 직전 F 마디를 따라 나선(137.5°)으로 배치.</summary>
        public int LeavesPerNode = 5;
        /// <summary>잎이 퍼지는 구간 = 직전 F 마디 끝에서부터 이 비율만큼 [ratio].</summary>
        public float LeafSpan = 0.8f;
        /// <summary>잎 길이 [LS] (고정값).</summary>
        public float LeafLength = 24f;
        /// <summary>잎 반폭 = 잎 길이 × 이 값 [ratio].</summary>
        public float LeafWidth = 0.25f;
        /// <summary>잎 크기 랜덤 편차 (±) [ratio].</summary>
        public float LeafSizeJitter = 0.2f;
        /// <summary>잎 부착 반경 = 가지 반지름 × 이 값 [ratio]. 1이면 링 외곽 표면에 딱 붙음.</summary>
        public float LeafAttachRadius = 1.0f;
        /// <summary>가지 축에서 잎이 벌어지는 각도 [deg]. 0이면 가지와 평행.</summary>
        public float LeafTilt = 0f;
        /// <summary>한 잎을 십자로 겹치는 면 수 (1=단면, 2=십자).</summary>
        public int LeafRotCount = 1;
        /// <summary>잎 롤 랜덤 편차 (±) [deg].</summary>
        public float LeafRollJitter = 20f;

        // ── 열매 (K) ─────────────────────────────────────────────────
        //  K(s) : 현재 위치에서 월드 -Z(중력) 방향으로 매달린 세로 쿼드. s = 크기 배율 (생략 시 1).
        /// <summary>열매 생성 여부.</summary>
        public bool Fruits = true;
        /// <summary>열매 쿼드 한 변 [LS] (정사각형). K(s)의 s를 곱한다.</summary>
        public float FruitSize = 6f;
        /// <summary>열매 크기 랜덤 편차 (±) [ratio].</summary>
        public float FruitSizeJitter = 0.15f;
        /// <summary>열매를 Z축 둘레로 겹치는 면 수 (1=단면, 2=십자).</summary>
        public int FruitRotCount = 2;

        // ── 꽃 (B) ───────────────────────────────────────────────────
        //  B(s) : 직전 F 마디 방향(H)을 법선으로 하는 쿼드 (가지 끝에서 정면으로 핀 꽃). s = 크기 배율.
        /// <summary>꽃 생성 여부.</summary>
        public bool Flowers = true;
        /// <summary>꽃 쿼드 한 변 [LS] (정사각형). B(s)의 s를 곱한다.</summary>
        public float FlowerSize = 8f;
        /// <summary>꽃 크기 랜덤 편차 (±) [ratio].</summary>
        public float FlowerSizeJitter = 0.15f;

        /// <summary>bark 텍스처 U(둘레) 타일 배수. 기본 1 = 1회 감쌈.</summary>
        public float BarkURepeat { get; set; } = 1f;
        /// <summary>bark 텍스처 V(높이) 타일 배수. 기본 1 = 전체 높이에 1회.</summary>
        public float BarkVRepeat { get; set; } = 1f;

        // ── LOD ──────────────────────────────────────────────────────
        /// <summary>메시 LOD 개수 (0, 1, 2). 그보다 먼 단계는 임포스터가 맡는다.</summary>
        public const int MESH_LOD_COUNT = 3;

        /// <summary>
        /// 이 깊이(windDepth)를 넘는 가지는 메시를 만들지 않는다. -1이면 제한 없음.
        /// 가지를 따라가는 계산·바람 가중치·잎은 그대로 진행되므로 잎은 원래 자리에 남는다.
        /// </summary>
        public int MaxMeshDepth = -1;

        /// <summary>가지 끝·밑둥 뚜껑 생성 여부.</summary>
        public bool Caps = true;

        /// <summary>LOD1 잎 수 비율 (LOD0 대비).</summary>
        public float Lod1LeafKeep = 0.6f;
        /// <summary>LOD2 잎 수 비율 (LOD0 대비).</summary>
        public float Lod2LeafKeep = 0.4f;
        /// <summary>LOD2에서 메시를 만드는 최대 가지 깊이 (3차 이상 생략).</summary>
        public int Lod2MaxMeshDepth = 2;

        /// <summary>
        /// 이 옵션(= LOD0)을 기준으로 LOD 옵션을 만든다. 프리셋 값에 비율을 곱하는 방식.
        ///
        ///   LOD1 : 둘레 분할 약 3/4, 링 절반, 잎 수 × Lod1LeafKeep
        ///   LOD2 : 둘레 분할 약 1/2, 링 1, 잎 수 × Lod2LeafKeep, 3차 이상 가지 메시 생략, 뚜껑 없음
        ///
        /// 잎 크기 보정: 잎 수가 n0 → n으로 줄면 잎 길이 × √(n0/n).
        ///   잎 폭은 길이 비율(LeafWidth)이라 면적은 길이²에 비례 → 노드당 잎 면적이 유지된다.
        ///
        /// 시드·바람·텍스처 관련 값은 그대로 복사되므로 골격과 흔들림이 LOD0과 같다
        /// (TreeLoader가 해시 난수를 쓰기 때문).
        /// </summary>
        public TreeLoaderOptions ForLod(int lod)
        {
            TreeLoaderOptions o = Clone();
            if (lod <= 0) return o;
            if (lod >= MESH_LOD_COUNT) lod = MESH_LOD_COUNT - 1;

            if (lod == 1)
            {
                o.TrunkSegs = Lod1Segs(TrunkSegs);
                o.Branch1Segs = Lod1Segs(Branch1Segs);
                o.Branch2Segs = Lod1Segs(Branch2Segs);
                o.TrunkRings = HalfRings(TrunkRings);
                o.Branch1Rings = HalfRings(Branch1Rings);
                o.Branch2Rings = HalfRings(Branch2Rings);
                ScaleLeaves(o, Lod1LeafKeep);
            }
            else // lod == 2
            {
                o.TrunkSegs = Lod2Segs(TrunkSegs);
                o.Branch1Segs = Lod2Segs(Branch1Segs);
                o.Branch2Segs = Lod2Segs(Branch2Segs);
                o.TrunkRings = 1;
                o.Branch1Rings = 1;
                o.Branch2Rings = 1;
                o.MaxMeshDepth = MaxMeshDepth < 0
                    ? Lod2MaxMeshDepth
                    : Math.Min(MaxMeshDepth, Lod2MaxMeshDepth);
                o.Caps = false;
                ScaleLeaves(o, Lod2LeafKeep);
            }
            return o;
        }

        /// <summary>8→6, 6→4, 4→3, 10→7.</summary>
        private static int Lod1Segs(int s) => Math.Max(3, s - (s + 3) / 4);
        /// <summary>8→4, 6→3, 4→3, 10→5.</summary>
        private static int Lod2Segs(int s) => Math.Max(3, (s + 1) / 2);
        /// <summary>4→2, 3→2, 2→1, 1→1.</summary>
        private static int HalfRings(int r) => Math.Max(1, (r + 1) / 2);

        private void ScaleLeaves(TreeLoaderOptions o, float keep)
        {
            int n0 = Math.Max(1, LeavesPerNode);
            int n = Math.Max(1, (int)Math.Round(n0 * keep));
            o.LeavesPerNode = n;
            o.LeafLength = LeafLength * (float)Math.Sqrt(n0 / (double)n);
        }

        // ── 헬퍼 ─────────────────────────────────────────────────────
        internal int SegsFor(int windDepth)
        {
            int s = windDepth == 0 ? TrunkSegs : windDepth == 1 ? Branch1Segs : Branch2Segs;
            return s < 3 ? 3 : s;
        }

        internal int RingsFor(int windDepth)
        {
            int r = windDepth == 0 ? TrunkRings : windDepth == 1 ? Branch1Rings : Branch2Rings;
            return r < 1 ? 1 : r;
        }

        public TreeLoaderOptions Clone() => (TreeLoaderOptions)MemberwiseClone();
    }
}