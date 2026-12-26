using Common;
using Foliage.LSystem;
using OpenGL;
using System;
using System.Collections.Generic;

namespace Foliage
{
    /// <summary>메가 버퍼 안의 메시 하나 (수종 × LOD 하나).</summary>
    public struct TreeMeshEntry
    {
        /// <summary>메가 VBO 안에서 이 메시의 첫 정점 (간접 명령 baseVertex)</summary>
        public int BaseVertex;
        /// <summary>메가 IBO 안에서 줄기 인덱스 시작 / 개수</summary>
        public int FirstIndexStem, StemIndexCount;
        /// <summary>메가 IBO 안에서 잎 인덱스 시작 / 개수</summary>
        public int FirstIndexLeaf, LeafIndexCount;
        /// <summary>로컬 바운딩 구 (xyz = 중심, w = 반지름). 바람 여유는 포함하지 않음.</summary>
        public Vertex4f BoundSphere;
        /// <summary>수관 구 = 잎 정점만의 바운딩 구 (xyz = 중심, w = 반지름). 잎이 없으면 BoundSphere.
        /// 잎 노말을 수관 중심에서 바깥으로 향하게 섞는 데 쓴다.</summary>
        public Vertex4f CrownSphere;
        /// <summary>줄기 축(Z)에서 가장 먼 정점까지의 수평 거리 → 배치 간격 기준</summary>
        public float XYRadius;
        /// <summary>가장 낮은 정점과 가장 높은 정점의 높이. XYRadius 와 함께 나무를 감싸는 원기둥이 된다 (HiZ 컬링)</summary>
        public float MinZ, MaxZ;
        public float TreeHeight;
    }

    /// <summary>
    /// 여러 나무 메시를 VBO 하나 / IBO 하나 / VAO 하나로 합친다.
    /// 간접 명령은 baseVertex · firstIndex 로 구간만 다르게 지정한다.
    ///
    /// VAO 속성
    ///   0~7 : TreeLoader 레이아웃 (stride 26 float, 인터리브)
    ///   8   : 인스턴스 번호 — visible 버퍼를 divisor 1 로 읽음 (정수 속성, uint)
    ///
    /// ! 합친 크기의 배열을 CPU 에 만들지 않는다. 버퍼를 먼저 잡고 메시를 하나씩 올린다.
    /// > LOD0 이 실제 잎과 가지라서 12종을 합치면 정점만 약 144 MB 이고, 이어진 빈자리가 없으면 메모리 부족 예외가 났다
    /// </summary>
    public sealed class TreeMeshAtlas : IDisposable
    {
        public const int STRIDE_FLOATS = 26;
        public const uint INSTANCE_INDEX_LOCATION = 8;
        private static readonly int[] EXPECTED_SPLIT = { 3, 3, 4, 3, 3, 4, 4, 2 };

        private uint _vao, _vbo, _ibo;
        private readonly List<TreeMeshEntry> _entries = new List<TreeMeshEntry>();

        public uint VAO => _vao;
        public IReadOnlyList<TreeMeshEntry> Entries => _entries;
        public int TotalVertexCount { get; private set; }
        public int TotalIndexCount { get; private set; }

        /// <summary>
        /// 메시들을 합쳐 GPU에 올린다. 결과 Entries 순서 = meshes 순서.
        /// </summary>
        /// <param name="instanceIndexBuffer">visible 버퍼 (속성 8). 크기는 나중에 바뀌어도 된다.</param>
        public void Build(IList<TreeMeshData> meshes, uint instanceIndexBuffer)
        {
            if (meshes == null || meshes.Count == 0)
                throw new ArgumentException("메시가 없습니다.", nameof(meshes));

            DeleteBuffers();
            _entries.Clear();

            // ── ① 크기 계산 + 검증 ──────────────────────────────────
            int totalV = 0, totalI = 0;
            foreach (TreeMeshData m in meshes)
            {
                Validate(m);
                totalV += m.VertexCount;
                totalI += m.Indices.Length;
            }

            // ── ② 빈 버퍼 잡기 ──────────────────────────────────────
            int strideBytes = STRIDE_FLOATS * sizeof(float);

            _vao = Gl.GenVertexArray();
            Gl.BindVertexArray(_vao);

            _vbo = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.ArrayBuffer, _vbo);
            GlBuffers.Allocate(BufferTarget.ArrayBuffer, totalV * strideBytes, BufferUsage.StaticDraw);

            _ibo = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.ElementArrayBuffer, _ibo);     // VAO 에 기록됨
            GlBuffers.Allocate(BufferTarget.ElementArrayBuffer, totalI * sizeof(uint), BufferUsage.StaticDraw);
            GlErrorLog.Check($"나무 메시 버퍼 잡기 ({(totalV * (long)strideBytes + totalI * sizeof(uint)) / 1048576} MB)");

            // ── ③ 메시를 하나씩 제자리에 올리기 (인덱스는 메시 로컬 그대로, baseVertex 로 보정) ─
            int vOff = 0, iOff = 0;

            foreach (TreeMeshData m in meshes)
            {
                GlBuffers.SubData(BufferTarget.ArrayBuffer, m.Vertices, m.VertexCount * STRIDE_FLOATS, vOff * strideBytes);
                GlBuffers.SubData(BufferTarget.ElementArrayBuffer, m.Indices, m.Indices.Length, iOff * sizeof(uint));

                int stem = Math.Max(0, Math.Min(m.StemIndexCount, m.Indices.Length));
                ComputeBounds(m, out Vertex4f sphere, out float xyRadius, out float lowest, out float highest);
                Vertex4f crown = ComputeCrownSphere(m, stem, sphere);

                _entries.Add(new TreeMeshEntry
                {
                    BaseVertex = vOff,
                    FirstIndexStem = iOff,
                    StemIndexCount = stem,
                    FirstIndexLeaf = iOff + stem,
                    LeafIndexCount = m.Indices.Length - stem,
                    BoundSphere = sphere,
                    CrownSphere = crown,
                    XYRadius = xyRadius,
                    MinZ = lowest,
                    MaxZ = highest,
                    TreeHeight = m.TreeHeight > 1e-3f ? m.TreeHeight : 1f,
                });

                vOff += m.VertexCount;
                iOff += m.Indices.Length;
            }

            GlErrorLog.Check("나무 메시 올리기");
            TotalVertexCount = totalV;
            TotalIndexCount = totalI;

            // ── ④ 정점 속성 ─────────────────────────────────────────
            int offset = 0;
            for (uint loc = 0; loc < EXPECTED_SPLIT.Length; loc++)
            {
                int comps = EXPECTED_SPLIT[loc];
                Gl.EnableVertexAttribArray(loc);
                Gl.VertexAttribPointer(loc, comps, VertexAttribType.Float, false,
                    strideBytes, new IntPtr(offset * sizeof(float)));
                offset += comps;
            }

            // ── ⑤ 인스턴스 번호 (visible 버퍼, divisor 1) ───────────
            //   명령의 baseInstance 가 이 속성의 시작 오프셋이 된다 (GL 4.2+)
            Gl.BindBuffer(BufferTarget.ArrayBuffer, instanceIndexBuffer);
            Gl.EnableVertexAttribArray(INSTANCE_INDEX_LOCATION);
            Gl.VertexAttribIPointer(INSTANCE_INDEX_LOCATION, 1, VertexAttribType.UnsignedInt,
                sizeof(uint), IntPtr.Zero);
            Gl.VertexAttribDivisor(INSTANCE_INDEX_LOCATION, 1);

            Gl.BindVertexArray(0);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, 0);
            Gl.BindBuffer(BufferTarget.ElementArrayBuffer, 0);
        }

        private static void Validate(TreeMeshData m)
        {
            if (m == null || m.Vertices == null || m.Indices == null)
                throw new ArgumentException("TreeMeshData 가 비어 있습니다.");

            int[] split = m.SplitOpt;
            bool same = split != null && split.Length == EXPECTED_SPLIT.Length;
            for (int i = 0; same && i < split.Length; i++)
                same = split[i] == EXPECTED_SPLIT[i];
            if (!same)
                throw new NotSupportedException(
                    "정점 레이아웃이 TreeLoader 기본값(3,3,4,3,3,4,4,2)과 다릅니다.");
        }

        private static void ComputeBounds(TreeMeshData m, out Vertex4f sphere, out float xyRadius, out float lowest, out float highest)
        {
            float[] v = m.Vertices;
            int n = m.VertexCount;
            if (n == 0) { sphere = new Vertex4f(0, 0, 0, 1); xyRadius = 1f; lowest = 0f; highest = 1f; return; }

            float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
            float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;
            float maxXY2 = 0f;

            for (int i = 0; i < n; i++)
            {
                int b = i * STRIDE_FLOATS;
                float x = v[b], y = v[b + 1], z = v[b + 2];
                if (x < minX) minX = x; if (x > maxX) maxX = x;
                if (y < minY) minY = y; if (y > maxY) maxY = y;
                if (z < minZ) minZ = z; if (z > maxZ) maxZ = z;
                float xy2 = x * x + y * y;
                if (xy2 > maxXY2) maxXY2 = xy2;
            }

            float cx = (minX + maxX) * 0.5f, cy = (minY + maxY) * 0.5f, cz = (minZ + maxZ) * 0.5f;
            float r2 = 0f;
            for (int i = 0; i < n; i++)
            {
                int b = i * STRIDE_FLOATS;
                float dx = v[b] - cx, dy = v[b + 1] - cy, dz = v[b + 2] - cz;
                float d2 = dx * dx + dy * dy + dz * dz;
                if (d2 > r2) r2 = d2;
            }

            sphere = new Vertex4f(cx, cy, cz, Math.Max((float)Math.Sqrt(r2), 1e-3f));
            xyRadius = Math.Max((float)Math.Sqrt(maxXY2), 1e-3f);
            lowest = minZ;
            highest = maxZ;
        }

        /// <summary>
        /// 잎 인덱스(stem 이후)가 가리키는 정점만으로 바운딩 구를 구한다.
        /// 중심 = 잎 AABB 중심, 반지름 = 중심에서 가장 먼 잎 정점까지. 잎이 없으면 fallback.
        /// </summary>
        private static Vertex4f ComputeCrownSphere(TreeMeshData m, int stemIndexCount, Vertex4f fallback)
        {
            float[] v = m.Vertices;
            uint[] idx = m.Indices;
            int n = m.VertexCount;
            if (stemIndexCount >= idx.Length) return fallback;

            float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
            float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;
            int used = 0;

            for (int k = stemIndexCount; k < idx.Length; k++)
            {
                int i = (int)idx[k];
                if (i >= n) continue;
                int b = i * STRIDE_FLOATS;
                float x = v[b], y = v[b + 1], z = v[b + 2];
                if (x < minX) minX = x; if (x > maxX) maxX = x;
                if (y < minY) minY = y; if (y > maxY) maxY = y;
                if (z < minZ) minZ = z; if (z > maxZ) maxZ = z;
                used++;
            }
            if (used == 0) return fallback;

            float cx = (minX + maxX) * 0.5f, cy = (minY + maxY) * 0.5f, cz = (minZ + maxZ) * 0.5f;
            float r2 = 0f;
            for (int k = stemIndexCount; k < idx.Length; k++)
            {
                int i = (int)idx[k];
                if (i >= n) continue;
                int b = i * STRIDE_FLOATS;
                float dx = v[b] - cx, dy = v[b + 1] - cy, dz = v[b + 2] - cz;
                float d2 = dx * dx + dy * dy + dz * dz;
                if (d2 > r2) r2 = d2;
            }
            return new Vertex4f(cx, cy, cz, Math.Max((float)Math.Sqrt(r2), 1e-3f));
        }

        private void DeleteBuffers()
        {
            if (_vao != 0) { Gl.DeleteVertexArrays(_vao); _vao = 0; }
            if (_vbo != 0) { Gl.DeleteBuffers(_vbo); _vbo = 0; }
            if (_ibo != 0) { Gl.DeleteBuffers(_ibo); _ibo = 0; }
        }

        public void Dispose()
        {
            DeleteBuffers();
            _entries.Clear();
        }
    }
}