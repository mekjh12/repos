using OpenGL;
using System;
using System.Collections.Generic;
using ZetaExt;

namespace Foliage
{
    /// <summary>
    /// 나무 메쉬를 생성하고 VAO/VBO를 보유합니다.
    /// 정점에 굽는 바람 속성: aPivot(xyz=가지 attach, w=가지위상), aBranchDir, aWind(x=가지가중치, y=잎가중치, z=잎위상)
    /// </summary>
    public class TreeMeshBuilder : IDisposable
    {
        // ── VAO / VBO ────────────────────────────────────────────────
        public uint Vao { get; private set; }
        public int IndexCount { get; private set; }

        private uint _vbo;
        private uint _ebo;

        // ── 정점 레이아웃 (stride = 15 floats = 60 bytes) ────────────
        // layout 0 : aPosition  vec3
        // layout 1 : aNormal    vec3
        // layout 2 : aPivot     vec4   (xyz = attach, w = 가지위상)
        // layout 3 : aBranchDir vec3
        // layout 4 : aWind      vec3   (x = 가지가중치, y = 잎가중치, z = 잎위상)
        private const int STRIDE = 16 * sizeof(float);   // 16 floats
        private const int OFF_POSITION = 0;
        private const int OFF_NORMAL = 3 * sizeof(float);
        private const int OFF_PIVOT = 6 * sizeof(float);
        private const int OFF_BRANCHDIR = 10 * sizeof(float);
        private const int OFF_WIND = 13 * sizeof(float);

        // ── 내부 빌드 버퍼 ───────────────────────────────────────────
        private readonly List<float> _verts = new List<float>();
        private readonly List<uint> _indices = new List<uint>();
        private uint _nextIndex = 0;

        // ── 난수 ────────────────────────────────────────────────────
        private readonly Random _rng;

        // ── 하드코딩 파라미터 ────────────────────────────────────────
        private const float TREE_HEIGHT = 8.0f;
        private const float TRUNK_RADIUS_BOT = 0.25f;
        private const float TRUNK_RADIUS_TOP = 0.08f;
        private const int TRUNK_SEGS = 8;    // 원통 단면 분할 수
        private const int TRUNK_RINGS = 6;    // 줄기 높이 분할 수
        private const int BRANCH_COUNT = 7;
        private const float BRANCH_LENGTH = 2.5f;
        private const float BRANCH_RADIUS = 0.05f;
        private const int BRANCH_SEGS = 5;
        private const int BRANCH_RINGS = 3;
        private const int LEAVES_PER_BRANCH = 6;
        private const float LEAF_WIDTH = 0.4f;
        private const float LEAF_HEIGHT = 0.6f;

        // ── 생성자 ───────────────────────────────────────────────────
        public TreeMeshBuilder(int seed = 42)
        {
            _rng = new Random(seed);
        }

        // ── Build + Upload ───────────────────────────────────────────
        /// <summary>메쉬를 생성하고 GPU에 업로드합니다.</summary>
        public void Build()
        {
            _verts.Clear();
            _indices.Clear();
            _nextIndex = 0;

            BuildTrunk();
            BuildBranches();
            Upload();
        }

        // ── 줄기 ─────────────────────────────────────────────────────
        private void BuildTrunk()
        {
            // 줄기의 pivot = 뿌리(0,0,0), branchDir = (0,0,1) [위쪽], 가중치는 높이에 따라 선형
            var pivot = new float[] { 0f, 0f, 0f };
            var branchDir = new float[] { 0f, 0f, 1f };
            float phase = RandPhase();

            for (int ring = 0; ring <= TRUNK_RINGS; ring++)
            {
                float t = ring / (float)TRUNK_RINGS;
                float z = t * TREE_HEIGHT;
                float radius = Lerp(TRUNK_RADIUS_BOT, TRUNK_RADIUS_TOP, t);

                for (int seg = 0; seg <= TRUNK_SEGS; seg++)
                {
                    float angle = seg / (float)TRUNK_SEGS * MathF.Pi * 2f;
                    float nx = MathF.Cos(angle);
                    float ny = MathF.Sin(angle);
                    float px = nx * radius;
                    float py = ny * radius;

                    AddVertex(
                        px, py, z,          // position
                        nx, ny, 0f,          // normal
                        pivot, phase,        // aPivot
                        branchDir,           // aBranchDir
                        0f, 0f, 0f           // aWind : 줄기는 가지 흔들림/잎 떨림 대상이 아님 (줄기 굽힘은 높이로 계산)
                    );
                }
            }

            // 인덱스 (tube quad strip)
            uint cols = (uint)(TRUNK_SEGS + 1);
            uint baseIdx = 0;
            for (int ring = 0; ring < TRUNK_RINGS; ring++)
            {
                for (int seg = 0; seg < TRUNK_SEGS; seg++)
                {
                    uint a = baseIdx + (uint)(ring * cols + seg);
                    uint b = a + 1;
                    uint c = a + cols;
                    uint d = c + 1;
                    AddQuadIndices(a, b, c, d);
                }
            }

            _nextIndex = (uint)(_verts.Count / 16);
        }

        // ── 가지들 ───────────────────────────────────────────────────
        private void BuildBranches()
        {
            for (int i = 0; i < BRANCH_COUNT; i++)
            {
                // 가지가 줄기에 붙는 높이 (트리 아래 1/3은 비움)
                float t = (float)_rng.NextDouble() * 0.6f + 0.35f;
                float attachZ = t * TREE_HEIGHT;
                float attachR = Lerp(TRUNK_RADIUS_BOT, TRUNK_RADIUS_TOP, t);

                // 가지 방향: 수평으로 퍼지되 약간 위를 향함
                float azimuth = (float)_rng.NextDouble() * MathF.Pi * 2f;
                float elevation = (float)_rng.NextDouble() * 0.4f + 0.1f;  // 0.1 ~ 0.5 rad
                float dx = MathF.Cos(azimuth) * MathF.Cos(elevation);
                float dy = MathF.Sin(azimuth) * MathF.Cos(elevation);
                float dz = MathF.Sin(elevation);

                // attach point (줄기 표면)
                var pivot = new float[] { dx * attachR, dy * attachR, attachZ };
                var branchDir = new float[] { dx, dy, dz };
                float phase = RandPhase();

                BuildBranchTube(pivot, branchDir, phase, BRANCH_LENGTH);
                BuildLeaves(pivot, branchDir, phase);
            }
        }

        // ── 가지 tube ────────────────────────────────────────────────
        private void BuildBranchTube(float[] pivot, float[] branchDir, float phase, float length)
        {
            uint startIdx = (uint)(_verts.Count / 16);

            // 가지 로컬 좌표계
            var dir = Normalize3(branchDir);
            var perp = GetPerp(dir);
            var up2 = Cross(dir, perp);

            for (int ring = 0; ring <= BRANCH_RINGS; ring++)
            {
                float t = ring / (float)BRANCH_RINGS;
                float weight = t;
                // 가지 중심점
                float cx = pivot[0] + dir[0] * length * t;
                float cy = pivot[1] + dir[1] * length * t;
                float cz = pivot[2] + dir[2] * length * t;
                float radius = BRANCH_RADIUS * (1f - t * 0.6f);

                for (int seg = 0; seg <= BRANCH_SEGS; seg++)
                {
                    float angle = seg / (float)BRANCH_SEGS * MathF.Pi * 2f;
                    float cos = MathF.Cos(angle);
                    float sin = MathF.Sin(angle);

                    float nx = perp[0] * cos + up2[0] * sin;
                    float ny = perp[1] * cos + up2[1] * sin;
                    float nz = perp[2] * cos + up2[2] * sin;

                    AddVertex(
                        cx + nx * radius, cy + ny * radius, cz + nz * radius,
                        nx, ny, nz,
                        pivot, phase,
                        branchDir,
                        weight, 0f, 0f
                    );
                }
            }

            uint cols = (uint)(BRANCH_SEGS + 1);
            for (int ring = 0; ring < BRANCH_RINGS; ring++)
            {
                for (int seg = 0; seg < BRANCH_SEGS; seg++)
                {
                    uint a = startIdx + (uint)(ring * cols + seg);
                    uint b = a + 1;
                    uint c = a + cols;
                    uint d = c + 1;
                    AddQuadIndices(a, b, c, d);
                }
            }

            _nextIndex = (uint)(_verts.Count / 16);
        }

        // ── 잎 카드 ──────────────────────────────────────────────────
        private void BuildLeaves(float[] pivot, float[] branchDir, float branchPhase)
        {
            var dir = Normalize3(branchDir);
            var perp = GetPerp(dir);
            var up2 = Cross(dir, perp);

            for (int i = 0; i < LEAVES_PER_BRANCH; i++)
            {
                float t = (float)_rng.NextDouble() * 0.5f + 0.4f; // 가지 중간~끝
                float leafPhase = RandPhase() + 0.001f;   // 0보다 크게 → 셰이더에서 잎 판별용으로도 사용

                // 잎이 붙은 가지 위치의 가지 가중치 (가지와 같은 양만큼 함께 회전해야 붙어 있음)
                float wBranchBot = t;
                float wBranchTop = Math.Min(1f, t + LEAF_HEIGHT / BRANCH_LENGTH);

                // 잎이 붙는 가지 위치
                float cx = pivot[0] + dir[0] * BRANCH_LENGTH * t;
                float cy = pivot[1] + dir[1] * BRANCH_LENGTH * t;
                float cz = pivot[2] + dir[2] * BRANCH_LENGTH * t;

                // 잎 카드 로컬 방향 (무작위 회전)
                float cardAngle = (float)_rng.NextDouble() * MathF.Pi * 2f;
                float rx = perp[0] * MathF.Cos(cardAngle) + up2[0] * MathF.Sin(cardAngle);
                float ry = perp[1] * MathF.Cos(cardAngle) + up2[1] * MathF.Sin(cardAngle);
                float rz = perp[2] * MathF.Cos(cardAngle) + up2[2] * MathF.Sin(cardAngle);

                float hw = LEAF_WIDTH * 0.5f;
                float hh = LEAF_HEIGHT * 0.5f;

                // 카드 4정점 (안쪽→바깥쪽 가중치: 0→1)
                // 아래 두 점 (뿌리 쪽, weight=0)
                float[] p0 = { cx - rx * hw, cy - ry * hw, cz + 0f };  // 좌하
                float[] p1 = { cx + rx * hw, cy + ry * hw, cz + 0f };  // 우하
                // 위 두 점 (끝 쪽, weight=1)
                float[] p2 = { cx - rx * hw + dir[0] * hh, cy - ry * hw + dir[1] * hh, cz + dir[2] * hh }; // 좌상
                float[] p3 = { cx + rx * hw + dir[0] * hh, cy + ry * hw + dir[1] * hh, cz + dir[2] * hh }; // 우상

                // 법선 = 카드 표면 법선
                float[] normal = Normalize3(new float[] { -ry * dir[2] + rz * dir[1], -rz * dir[0] + rx * dir[2], -rx * dir[1] + ry * dir[0] });

                uint si = (uint)(_verts.Count / 16);

                AddVertex(p0[0], p0[1], p0[2], normal[0], normal[1], normal[2], pivot, branchPhase, branchDir, wBranchBot, 0f, leafPhase);
                AddVertex(p1[0], p1[1], p1[2], normal[0], normal[1], normal[2], pivot, branchPhase, branchDir, wBranchBot, 0f, leafPhase);
                AddVertex(p2[0], p2[1], p2[2], normal[0], normal[1], normal[2], pivot, branchPhase, branchDir, wBranchTop, 1f, leafPhase);
                AddVertex(p3[0], p3[1], p3[2], normal[0], normal[1], normal[2], pivot, branchPhase, branchDir, wBranchTop, 1f, leafPhase);

                // 앞면
                _indices.Add(si + 0); _indices.Add(si + 1); _indices.Add(si + 2);
                _indices.Add(si + 1); _indices.Add(si + 3); _indices.Add(si + 2);
                // 뒷면 (잎은 양면 렌더)
                _indices.Add(si + 2); _indices.Add(si + 1); _indices.Add(si + 0);
                _indices.Add(si + 2); _indices.Add(si + 3); _indices.Add(si + 1);

                _nextIndex = (uint)(_verts.Count / 16);
            }
        }

        #region 기타 유틸 함수

        // ── GPU 업로드 ───────────────────────────────────────────────
        private void Upload()
        {
            float[] vArray = _verts.ToArray();
            uint[] iArray = _indices.ToArray();
            IndexCount = iArray.Length;

            // VAO
            Vao = Gl.GenVertexArray();
            Gl.BindVertexArray(Vao);

            // VBO
            _vbo = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.ArrayBuffer, _vbo);
            Gl.BufferData(BufferTarget.ArrayBuffer, (uint)(vArray.Length * sizeof(float)), vArray, BufferUsage.StaticDraw);

            // EBO
            _ebo = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.ElementArrayBuffer, _ebo);
            Gl.BufferData(BufferTarget.ElementArrayBuffer, (uint)(iArray.Length * sizeof(uint)), iArray, BufferUsage.StaticDraw);

            // 속성 포인터
            Gl.EnableVertexAttribArray(0);
            Gl.VertexAttribPointer(0, 3, VertexAttribType.Float, false, STRIDE, (IntPtr)OFF_POSITION);

            Gl.EnableVertexAttribArray(1);
            Gl.VertexAttribPointer(1, 3, VertexAttribType.Float, false, STRIDE, (IntPtr)OFF_NORMAL);

            Gl.EnableVertexAttribArray(2);
            Gl.VertexAttribPointer(2, 4, VertexAttribType.Float, false, STRIDE, (IntPtr)OFF_PIVOT);

            Gl.EnableVertexAttribArray(3);
            Gl.VertexAttribPointer(3, 3, VertexAttribType.Float, false, STRIDE, (IntPtr)OFF_BRANCHDIR);

            Gl.EnableVertexAttribArray(4);
            Gl.VertexAttribPointer(4, 3, VertexAttribType.Float, false, STRIDE, (IntPtr)OFF_WIND);

            Gl.BindVertexArray(0);
        }

        // ── 헬퍼: 정점 추가 ─────────────────────────────────────────
        private void AddVertex(
            float px, float py, float pz,
            float nx, float ny, float nz,
            float[] pivot, float phase,
            float[] branchDir,
            float windX, float windY, float windZ)
        {
            // position
            _verts.Add(px); _verts.Add(py); _verts.Add(pz);
            // normal
            _verts.Add(nx); _verts.Add(ny); _verts.Add(nz);
            // aPivot (xyz + w=phase)
            _verts.Add(pivot[0]); _verts.Add(pivot[1]); _verts.Add(pivot[2]); _verts.Add(phase);
            // aBranchDir
            _verts.Add(branchDir[0]); _verts.Add(branchDir[1]); _verts.Add(branchDir[2]);
            // aWind
            _verts.Add(windX); _verts.Add(windY); _verts.Add(windZ);
        }

        private void AddQuadIndices(uint a, uint b, uint c, uint d)
        {
            _indices.Add(a); _indices.Add(b); _indices.Add(c);
            _indices.Add(b); _indices.Add(d); _indices.Add(c);
        }

        // ── 수학 헬퍼 ────────────────────────────────────────────────
        private float RandPhase() => (float)(_rng.NextDouble() * Math.PI * 2.0);

        private static float Lerp(float a, float b, float t) => a + (b - a) * t;

        private static float[] Normalize3(float[] v)
        {
            float len = MathF.Sqrt(v[0] * v[0] + v[1] * v[1] + v[2] * v[2]);
            if (len < 1e-6f) return new float[] { 0f, 0f, 1f };
            return new float[] { v[0] / len, v[1] / len, v[2] / len };
        }

        private static float[] Cross(float[] a, float[] b) => new float[]
        {
            a[1]*b[2] - a[2]*b[1],
            a[2]*b[0] - a[0]*b[2],
            a[0]*b[1] - a[1]*b[0],
        };

        // 임의의 수직 벡터
        private static float[] GetPerp(float[] v)
        {
            float[] up = Math.Abs(v[2]) < 0.9f ? new float[] { 0f, 0f, 1f } : new float[] { 1f, 0f, 0f };
            return Normalize3(Cross(up, v));
        }

        #endregion

        // ── Dispose ──────────────────────────────────────────────────
        public void Dispose()
        {
            if (Vao != 0) { Gl.DeleteVertexArrays(Vao); Vao = 0; }
            if (_vbo != 0) { Gl.DeleteBuffers(_vbo); _vbo = 0; }
            if (_ebo != 0) { Gl.DeleteBuffers(_ebo); _ebo = 0; }
        }
    }
}