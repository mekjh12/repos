using OpenGL;
using System;
using System.Collections.Generic;
using ZetaExt;

namespace Foliage
{
    /// <summary>
    /// 2단계 분기 나무 메쉬 빌더 (계층 피벗 방식).
    ///
    /// 정점 레이아웃 (stride = 24 floats = 96 bytes)
    ///  loc0 aPosition   vec3  (0)
    ///  loc1 aNormal     vec3  (3)
    ///  loc2 aPivot      vec4  (6)   xyz = 1차 가지 attach(줄기 위),  w = 1차 위상
    ///  loc3 aBranchDir  vec3  (10)  1차 가지 방향
    ///  loc4 aWind       vec3  (13)  x = 1차 가중치, y = 잎 가중치, z = 잎 위상
    ///  loc5 aPivot2     vec4  (16)  xyz = 2차 가지 attach(1차 가지 위), w = 2차 위상
    ///  loc6 aBranchDir2 vec4  (20)  xyz = 2차 가지 방향, w = 2차 가중치
    ///
    /// 규칙
    ///  - 줄기       : aPivot = (0,0,z)  → 셰이더의 줄기 굽힘 높이 = aPivot.z
    ///  - 1차 가지   : aWind.x = 0→1 (가지를 따라), 2차 속성은 전부 0
    ///  - 2차 가지/잎: aWind.x = t1 (붙은 지점의 1차 가중치, 상수) → 1차 회전을 '통째로' 받음
    ///                 aBranchDir2.w = 0→1 (2차 가지를 따라)
    /// </summary>
    public class TreeMeshBuilder2 : IDisposable
    {
        // ── VAO / VBO ────────────────────────────────────────────────
        public uint Vao { get; private set; }
        public int IndexCount { get; private set; }

        private uint _vbo;
        private uint _ebo;

        // ── 정점 레이아웃 ───────────────────────────────────────────
        private const int FLOATS = 24;
        private const int STRIDE = FLOATS * sizeof(float);
        private const int OFF_POSITION = 0;
        private const int OFF_NORMAL = 3 * sizeof(float);
        private const int OFF_PIVOT = 6 * sizeof(float);
        private const int OFF_BRANCHDIR = 10 * sizeof(float);
        private const int OFF_WIND = 13 * sizeof(float);
        private const int OFF_PIVOT2 = 16 * sizeof(float);
        private const int OFF_BRANCHDIR2 = 20 * sizeof(float);

        // ── 내부 버퍼 ───────────────────────────────────────────────
        private readonly List<float> _verts = new List<float>();
        private readonly List<uint> _indices = new List<uint>();
        private readonly Random _rng;

        // ── 파라미터 ─────────────────────────────────────────────────
        private const float TREE_HEIGHT = 8.0f;
        private const float TRUNK_RADIUS_BOT = 0.35f;
        private const float TRUNK_RADIUS_TOP = 0.08f;
        private const int TRUNK_SEGS = 8;
        private const int TRUNK_RINGS = 6;

        private const int BRANCH1_COUNT = 27;
        private const float BRANCH1_LENGTH = 2.5f;
        private const float BRANCH1_RADIUS = 0.055f;
        private const int BRANCH1_SEGS = 5;
        private const int BRANCH1_RINGS = 6;     // 2차 분기 지점과 가깝도록 촘촘히

        private const int BRANCH2_PER_BRANCH = 5;
        private const float BRANCH2_LENGTH = 1.2f;
        private const float BRANCH2_RADIUS = 0.025f;
        private const int BRANCH2_SEGS = 4;
        private const int BRANCH2_RINGS = 3;

        private const int LEAVES_PER_BRANCH2 = 15;
        private const float LEAF_WIDTH = 0.25f;
        private const float LEAF_HEIGHT = 0.35f;

        // ── 가지 한 단계의 피벗 정보 ────────────────────────────────
        private class Level
        {
            public float[] Pivot;
            public float Phase;
            public float[] Dir;

            public static readonly Level None = new Level
            {
                Pivot = new float[] { 0f, 0f, 0f },
                Phase = 0f,
                Dir = new float[] { 0f, 0f, 0f },   // 길이 0 → 셰이더에서 "2차 없음"으로 판별
            };
        }

        public TreeMeshBuilder2(int seed = 42)
        {
            _rng = new Random(seed);
        }

        // ── Build ────────────────────────────────────────────────────
        public void Build()
        {
            _verts.Clear();
            _indices.Clear();

            BuildTrunk();
            BuildBranches();
            Upload();
        }

        // ── 줄기 ─────────────────────────────────────────────────────
        private void BuildTrunk()
        {
            var up = new float[] { 0f, 0f, 1f };
            float phase = RandPhase();
            uint start = VertCount();

            for (int ring = 0; ring <= TRUNK_RINGS; ring++)
            {
                float t = ring / (float)TRUNK_RINGS;
                float z = t * TREE_HEIGHT;
                float radius = Lerp(TRUNK_RADIUS_BOT, TRUNK_RADIUS_TOP, t);

                // 줄기 정점의 피벗 = 같은 높이의 축 위 점 → 셰이더 zn = aPivot.z / H
                var l0 = new Level { Pivot = new float[] { 0f, 0f, z }, Phase = phase, Dir = up };

                for (int seg = 0; seg <= TRUNK_SEGS; seg++)
                {
                    float a = seg / (float)TRUNK_SEGS * MathF.Pi * 2f;
                    float nx = MathF.Cos(a);
                    float ny = MathF.Sin(a);

                    AddVertex(nx * radius, ny * radius, z, nx, ny, 0f,
                              l0, 0f, Level.None, 0f, 0f, 0f);
                }
            }

            AddTubeIndices(start, TRUNK_SEGS, TRUNK_RINGS);
        }

        // ── 1차 가지 ─────────────────────────────────────────────────
        private void BuildBranches()
        {
            for (int i = 0; i < BRANCH1_COUNT; i++)
            {
                float tz = (float)_rng.NextDouble() * 0.6f + 0.35f;
                float attachZ = tz * TREE_HEIGHT;
                float attachR = Lerp(TRUNK_RADIUS_BOT, TRUNK_RADIUS_TOP, tz);

                float azimuth = (float)_rng.NextDouble() * MathF.Pi * 2f;
                float elevation = (float)_rng.NextDouble() * 0.4f + 0.1f;

                var dir1 = new float[]
                {
                    MathF.Cos(azimuth) * MathF.Cos(elevation),
                    MathF.Sin(azimuth) * MathF.Cos(elevation),
                    MathF.Sin(elevation),
                };

                var l1 = new Level
                {
                    Pivot = new float[] { dir1[0] * attachR, dir1[1] * attachR, attachZ },
                    Phase = RandPhase(),
                    Dir = dir1,
                };

                // 1차 가지 : 1차 가중치 0→1, 2차 없음
                BuildTube(l1.Pivot, dir1, BRANCH1_LENGTH, BRANCH1_RADIUS, BRANCH1_SEGS, BRANCH1_RINGS,
                          (t) => new WindAttr { L1 = l1, W1 = t, L2 = Level.None, W2 = 0f });

                BuildSubBranches(l1);
            }
        }

        // ── 2차 가지 ─────────────────────────────────────────────────
        private void BuildSubBranches(Level l1)
        {
            var dir1 = l1.Dir;
            var perp1 = GetPerp(dir1);
            var up1 = Cross(dir1, perp1);

            for (int j = 0; j < BRANCH2_PER_BRANCH; j++)
            {
                // 1차 가지 위 분기 위치 (= 이 지점의 1차 가중치)
                float t1 = (float)_rng.NextDouble() * 0.5f + 0.4f;

                var attach2 = new float[]
                {
                    l1.Pivot[0] + dir1[0] * BRANCH1_LENGTH * t1,
                    l1.Pivot[1] + dir1[1] * BRANCH1_LENGTH * t1,
                    l1.Pivot[2] + dir1[2] * BRANCH1_LENGTH * t1,
                };

                // 1차 방향에서 옆으로 벌어지는 방향
                float az = (float)_rng.NextDouble() * MathF.Pi * 2f;
                float spread = (float)_rng.NextDouble() * 0.5f + 0.5f;     // 0.5~1.0 rad
                float sx = perp1[0] * MathF.Cos(az) + up1[0] * MathF.Sin(az);
                float sy = perp1[1] * MathF.Cos(az) + up1[1] * MathF.Sin(az);
                float sz = perp1[2] * MathF.Cos(az) + up1[2] * MathF.Sin(az);
                float c = MathF.Cos(spread), s = MathF.Sin(spread);

                var dir2 = Normalize3(new float[]
                {
                    dir1[0] * c + sx * s,
                    dir1[1] * c + sy * s,
                    dir1[2] * c + sz * s + 0.15f,   // 살짝 위로
                });

                var l2 = new Level { Pivot = attach2, Phase = RandPhase(), Dir = dir2 };

                // 2차 가지 : 1차 가중치는 t1 고정(강체로 실려감), 2차 가중치 0→1
                BuildTube(attach2, dir2, BRANCH2_LENGTH, BRANCH2_RADIUS, BRANCH2_SEGS, BRANCH2_RINGS,
                          (t) => new WindAttr { L1 = l1, W1 = t1, L2 = l2, W2 = t });

                BuildLeaves(l1, t1, l2);
            }
        }

        // ── 잎 (2차 가지 위) ─────────────────────────────────────────
        private void BuildLeaves(Level l1, float w1, Level l2)
        {
            var dir = l2.Dir;
            var perp = GetPerp(dir);
            var up2 = Cross(dir, perp);

            for (int i = 0; i < LEAVES_PER_BRANCH2; i++)
            {
                float t = (float)_rng.NextDouble() * 0.6f + 0.4f;
                float leafPhase = RandPhase() + 0.001f;

                float w2Bot = t;
                float w2Top = Math.Min(1f, t + LEAF_HEIGHT / BRANCH2_LENGTH);

                float cx = l2.Pivot[0] + dir[0] * BRANCH2_LENGTH * t;
                float cy = l2.Pivot[1] + dir[1] * BRANCH2_LENGTH * t;
                float cz = l2.Pivot[2] + dir[2] * BRANCH2_LENGTH * t;

                float ca = (float)_rng.NextDouble() * MathF.Pi * 2f;
                float rx = perp[0] * MathF.Cos(ca) + up2[0] * MathF.Sin(ca);
                float ry = perp[1] * MathF.Cos(ca) + up2[1] * MathF.Sin(ca);
                float rz = perp[2] * MathF.Cos(ca) + up2[2] * MathF.Sin(ca);

                float rsize = (float)(_rng.NextDouble() * 0.5f + 0.5f);
                float hw = LEAF_WIDTH * 0.5f * rsize;
                float hh = LEAF_HEIGHT * rsize;

                var n = Normalize3(Cross(new float[] { rx, ry, rz }, dir));

                uint si = VertCount();

                AddVertex(cx - rx * hw, cy - ry * hw, cz - rz * hw, n[0], n[1], n[2], l1, w1, l2, w2Bot, 0f, leafPhase);
                AddVertex(cx + rx * hw, cy + ry * hw, cz + rz * hw, n[0], n[1], n[2], l1, w1, l2, w2Bot, 0f, leafPhase);
                AddVertex(cx - rx * hw + dir[0] * hh, cy - ry * hw + dir[1] * hh, cz - rz * hw + dir[2] * hh,
                          n[0], n[1], n[2], l1, w1, l2, w2Top, 1f, leafPhase);
                AddVertex(cx + rx * hw + dir[0] * hh, cy + ry * hw + dir[1] * hh, cz + rz * hw + dir[2] * hh,
                          n[0], n[1], n[2], l1, w1, l2, w2Top, 1f, leafPhase);

                // 앞면 + 뒷면
                _indices.Add(si + 0); _indices.Add(si + 1); _indices.Add(si + 2);
                _indices.Add(si + 1); _indices.Add(si + 3); _indices.Add(si + 2);
                _indices.Add(si + 2); _indices.Add(si + 1); _indices.Add(si + 0);
                _indices.Add(si + 2); _indices.Add(si + 3); _indices.Add(si + 1);
            }
        }

        // ── 튜브 ─────────────────────────────────────────────────────
        private struct WindAttr
        {
            public Level L1; public float W1;
            public Level L2; public float W2;
        }

        private void BuildTube(float[] origin, float[] dirIn, float length, float radius,
                               int segs, int rings, Func<float, WindAttr> windAt)
        {
            var dir = Normalize3(dirIn);
            var perp = GetPerp(dir);
            var up2 = Cross(dir, perp);
            uint start = VertCount();

            for (int ring = 0; ring <= rings; ring++)
            {
                float t = ring / (float)rings;
                float r = radius * (1f - t * 0.6f);
                var w = windAt(t);

                float cx = origin[0] + dir[0] * length * t;
                float cy = origin[1] + dir[1] * length * t;
                float cz = origin[2] + dir[2] * length * t;

                for (int seg = 0; seg <= segs; seg++)
                {
                    float a = seg / (float)segs * MathF.Pi * 2f;
                    float nx = perp[0] * MathF.Cos(a) + up2[0] * MathF.Sin(a);
                    float ny = perp[1] * MathF.Cos(a) + up2[1] * MathF.Sin(a);
                    float nz = perp[2] * MathF.Cos(a) + up2[2] * MathF.Sin(a);

                    AddVertex(cx + nx * r, cy + ny * r, cz + nz * r, nx, ny, nz,
                              w.L1, w.W1, w.L2, w.W2, 0f, 0f);
                }
            }

            AddTubeIndices(start, segs, rings);
        }

        private void AddTubeIndices(uint start, int segs, int rings)
        {
            uint cols = (uint)(segs + 1);
            for (int ring = 0; ring < rings; ring++)
                for (int seg = 0; seg < segs; seg++)
                {
                    uint a = start + (uint)(ring * cols + seg);
                    uint b = a + 1, c = a + cols, d = c + 1;
                    _indices.Add(a); _indices.Add(b); _indices.Add(c);
                    _indices.Add(b); _indices.Add(d); _indices.Add(c);
                }
        }

        // ── GPU 업로드 ───────────────────────────────────────────────
        private void Upload()
        {
            float[] vArray = _verts.ToArray();
            uint[] iArray = _indices.ToArray();
            IndexCount = iArray.Length;

            Vao = Gl.GenVertexArray();
            Gl.BindVertexArray(Vao);

            _vbo = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.ArrayBuffer, _vbo);
            Gl.BufferData(BufferTarget.ArrayBuffer, (uint)(vArray.Length * sizeof(float)), vArray, BufferUsage.StaticDraw);

            _ebo = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.ElementArrayBuffer, _ebo);
            Gl.BufferData(BufferTarget.ElementArrayBuffer, (uint)(iArray.Length * sizeof(uint)), iArray, BufferUsage.StaticDraw);

            Attrib(0, 3, OFF_POSITION);
            Attrib(1, 3, OFF_NORMAL);
            Attrib(2, 4, OFF_PIVOT);
            Attrib(3, 3, OFF_BRANCHDIR);
            Attrib(4, 3, OFF_WIND);
            Attrib(5, 4, OFF_PIVOT2);
            Attrib(6, 4, OFF_BRANCHDIR2);

            Gl.BindVertexArray(0);
        }

        private static void Attrib(uint loc, int size, int offset)
        {
            Gl.EnableVertexAttribArray(loc);
            Gl.VertexAttribPointer(loc, size, VertexAttribType.Float, false, STRIDE, (IntPtr)offset);
        }

        // ── 정점 추가 ────────────────────────────────────────────────
        private void AddVertex(
            float px, float py, float pz,
            float nx, float ny, float nz,
            Level l1, float w1,
            Level l2, float w2,
            float leafW, float leafPhase)
        {
            _verts.Add(px); _verts.Add(py); _verts.Add(pz);                                       // 0
            _verts.Add(nx); _verts.Add(ny); _verts.Add(nz);                                       // 3
            _verts.Add(l1.Pivot[0]); _verts.Add(l1.Pivot[1]); _verts.Add(l1.Pivot[2]); _verts.Add(l1.Phase); // 6
            _verts.Add(l1.Dir[0]); _verts.Add(l1.Dir[1]); _verts.Add(l1.Dir[2]);                  // 10
            _verts.Add(w1); _verts.Add(leafW); _verts.Add(leafPhase);                             // 13
            _verts.Add(l2.Pivot[0]); _verts.Add(l2.Pivot[1]); _verts.Add(l2.Pivot[2]); _verts.Add(l2.Phase); // 16
            _verts.Add(l2.Dir[0]); _verts.Add(l2.Dir[1]); _verts.Add(l2.Dir[2]); _verts.Add(w2);  // 20
        }

        // ── 수학 헬퍼 ────────────────────────────────────────────────
        private uint VertCount() => (uint)(_verts.Count / FLOATS);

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

        private static float[] GetPerp(float[] v)
        {
            float[] up = Math.Abs(v[2]) < 0.9f ? new float[] { 0f, 0f, 1f } : new float[] { 1f, 0f, 0f };
            return Normalize3(Cross(up, v));
        }

        // ── Dispose ──────────────────────────────────────────────────
        public void Dispose()
        {
            if (Vao != 0) { Gl.DeleteVertexArrays(Vao); Vao = 0; }
            if (_vbo != 0) { Gl.DeleteBuffers(_vbo); _vbo = 0; }
            if (_ebo != 0) { Gl.DeleteBuffers(_ebo); _ebo = 0; }
        }
    }
}