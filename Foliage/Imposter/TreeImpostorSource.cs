using Foliage.LSystem;
using BillBoard;
using OpenGL;
using System;

namespace Foliage
{
    /// <summary>
    /// 나무 한 그루를 임포스터로 굽기 위한 소스 (BillBoard.IImpostorBakeSource).
    ///
    /// 기본은 CPU 굽기 (IImpostorCpuBakeSource): 메시와 텍스처 픽셀만으로 그리며 OpenGL 을 쓰지 않는다.
    ///   → 렌더러가 남긴 GL 상태·드라이버·굽는 시점과 무관하게 같은 결과가 나온다.
    ///   규칙은 TreeImpostorBake.vert / .frag 와 같다 (직교 투영, 깊이 테스트, 잎 알파 테스트, 뒷면 법선 뒤집기).
    /// GPU 굽기 (ImpostorBaker.PreferCpu = false) 는 굽기 전용 VAO 를 직접 만들어 쓴다 (위치 0 · 법선 1 · UV 7).
    /// 줄기 = 인덱스 [0, stemIndexCount), 잎 = 그 뒤. 바람 없는 정지 자세.
    /// </summary>
    public sealed class TreeImpostorSource : IImpostorCpuBakeSource
    {
        private readonly TreeImpostorBakeShader _shader;
        private readonly TreeMeshData _mesh;
        private uint _bakeVao, _bakeVbo, _bakeIbo;     // BeginBake ~ EndBake 동안만
        private readonly int _stemIndexCount;
        private readonly int _leafIndexCount;
        private readonly uint _barkTexture;
        private readonly uint _leafTexture;
        private readonly float _treeHeight;
        private readonly float _barkTileU, _barkTileV;
        private readonly float _alphaCutoff;
        private readonly Vertex3f _min, _max;

        // CPU 굽기용: 정점 속성 (위치 3 · 법선 3 · UV 2) 과 텍스처 밉 사슬 (BGRA, 없으면 null → 단색)
        private readonly float[] _pos, _nrm, _uv;
        private readonly byte[][] _barkMips, _leafMips;
        private readonly int _texSize;

        public string Name { get; }

        /// <param name="mesh">바운딩 박스·높이·인덱스 수를 얻을 CPU 메시 (vao 와 같은 메시)</param>
        /// <param name="vao">쓰지 않음 (호환용). 굽기 VAO 는 mesh 로 직접 만든다.</param>
        /// <param name="shader">GPU 굽기용 (CPU 굽기만 쓰면 null 가능)</param>
        /// <param name="barkTexture">GPU 굽기용 껍질 Texture2D (0 = 단색)</param>
        /// <param name="leafTexture">GPU 굽기용 잎 Texture2D (0 = 단색)</param>
        /// <param name="barkPixels">CPU 굽기용 껍질 픽셀 (BGRA, texSize × texSize, 첫 행 = v 0). null = 단색</param>
        /// <param name="leafPixels">CPU 굽기용 잎 픽셀 (같은 형식). null = 단색</param>
        /// <param name="texSize">픽셀 배열 한 변 (2의 거듭제곱)</param>
        public TreeImpostorSource(string name, TreeImpostorBakeShader shader, TreeMeshData mesh, uint vao,
            uint barkTexture, uint leafTexture, float barkTileU, float barkTileV, float alphaCutoff,
            byte[] barkPixels = null, byte[] leafPixels = null, int texSize = 0)
        {
            if (mesh == null || mesh.Vertices == null || mesh.Indices == null)
                throw new ArgumentException("[TreeImpostor] 메시가 없습니다.", nameof(mesh));

            Name = name;
            _shader = shader;
            _mesh = mesh;
            _stemIndexCount = Math.Max(0, Math.Min(mesh.StemIndexCount, mesh.Indices.Length));
            _leafIndexCount = mesh.Indices.Length - _stemIndexCount;
            _barkTexture = barkTexture;
            _leafTexture = leafTexture;
            _treeHeight = mesh.TreeHeight;
            _barkTileU = barkTileU;
            _barkTileV = barkTileV;
            _alphaCutoff = alphaCutoff;

            ComputeBounds(mesh, out _min, out _max);

            // ── CPU 굽기용 데이터 ─────────────────────────────────────
            int stride = 0;
            foreach (int c in mesh.SplitOpt) stride += c;
            int uvOffset = stride - mesh.SplitOpt[mesh.SplitOpt.Length - 1];      // 마지막 속성 = UV
            int count = mesh.Vertices.Length / stride;
            _pos = new float[count * 3];
            _nrm = new float[count * 3];
            _uv = new float[count * 2];
            for (int i = 0; i < count; i++)
            {
                int o = i * stride;
                _pos[i * 3] = mesh.Vertices[o]; _pos[i * 3 + 1] = mesh.Vertices[o + 1]; _pos[i * 3 + 2] = mesh.Vertices[o + 2];
                _nrm[i * 3] = mesh.Vertices[o + 3]; _nrm[i * 3 + 1] = mesh.Vertices[o + 4]; _nrm[i * 3 + 2] = mesh.Vertices[o + 5];
                _uv[i * 2] = mesh.Vertices[o + uvOffset]; _uv[i * 2 + 1] = mesh.Vertices[o + uvOffset + 1];
            }

            bool sizeOk = texSize > 0 && (texSize & (texSize - 1)) == 0;
            _texSize = sizeOk ? texSize : 0;
            _barkMips = sizeOk && barkPixels != null && barkPixels.Length == texSize * texSize * 4 ? BuildMips(barkPixels, texSize) : null;
            _leafMips = sizeOk && leafPixels != null && leafPixels.Length == texSize * texSize * 4 ? BuildMips(leafPixels, texSize) : null;
        }

        /// <summary>정점 위치(앞 3 float)의 최소·최대.</summary>
        private static void ComputeBounds(TreeMeshData mesh, out Vertex3f min, out Vertex3f max)
        {
            int stride = 0;
            foreach (int c in mesh.SplitOpt) stride += c;
            if (stride <= 0) stride = 26;

            float[] v = mesh.Vertices;
            float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
            float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;
            for (int i = 0; i + 2 < v.Length; i += stride)
            {
                float x = v[i], y = v[i + 1], z = v[i + 2];
                if (x < minX) minX = x; if (x > maxX) maxX = x;
                if (y < minY) minY = y; if (y > maxY) maxY = y;
                if (z < minZ) minZ = z; if (z > maxZ) maxZ = z;
            }
            if (minX > maxX) { minX = minY = minZ = 0f; maxX = maxY = maxZ = 1f; }

            min = new Vertex3f(minX, minY, minZ);
            max = new Vertex3f(maxX, maxY, maxZ);
        }

        public void GetBounds(out Vertex3f min, out Vertex3f max)
        {
            min = _min;
            max = _max;
        }

        // =================================================================
        //  CPU 굽기 — TreeImpostorBake.vert / .frag 와 같은 규칙
        // =================================================================

        [ThreadStatic] private static float[] t_screen;     // 정점마다 (화면 x, 화면 y, 깊이 z, 시선 거리)

        public void RasterizeForBake(in ImpostorBakeView view, int size, byte[] albedo, byte[] normalDepth, float[] depth)
        {
            int vertexCount = _pos.Length / 3;
            float[] sc = t_screen;
            if (sc == null || sc.Length < vertexCount * 4) t_screen = sc = new float[vertexCount * 4];

            // 행렬의 열 = 기저 벡터를 변환한 결과 (행렬 원소 접근 방식에 기대지 않는다)
            Vertex4f c0 = view.ViewProjection * new Vertex4f(1f, 0f, 0f, 0f);
            Vertex4f c1 = view.ViewProjection * new Vertex4f(0f, 1f, 0f, 0f);
            Vertex4f c2 = view.ViewProjection * new Vertex4f(0f, 0f, 1f, 0f);
            Vertex4f c3 = view.ViewProjection * new Vertex4f(0f, 0f, 0f, 1f);
            Vertex4f v0 = view.View * new Vertex4f(1f, 0f, 0f, 0f);
            Vertex4f v1 = view.View * new Vertex4f(0f, 1f, 0f, 0f);
            Vertex4f v2 = view.View * new Vertex4f(0f, 0f, 1f, 0f);
            Vertex4f v3 = view.View * new Vertex4f(0f, 0f, 0f, 1f);

            float half = size * 0.5f;
            for (int i = 0; i < vertexCount; i++)
            {
                float x = _pos[i * 3], y = _pos[i * 3 + 1], z = _pos[i * 3 + 2];
                float cw = c0.w * x + c1.w * y + c2.w * z + c3.w;
                float iw = Math.Abs(cw) > 1e-12f ? 1f / cw : 0f;           // 직교 투영이면 1
                sc[i * 4] = ((c0.x * x + c1.x * y + c2.x * z + c3.x) * iw + 1f) * half;
                sc[i * 4 + 1] = ((c0.y * x + c1.y * y + c2.y * z + c3.y) * iw + 1f) * half;
                sc[i * 4 + 2] = (c0.z * x + c1.z * y + c2.z * z + c3.z) * iw;
                sc[i * 4 + 3] = -(v0.z * x + v1.z * y + v2.z * z + v3.z);  // 시선 거리 = −(View × 위치).z
            }

            float depthNear = view.DepthNear;
            float invRange = 1f / Math.Max(view.DepthRange, 1e-6f);
            uint[] idx = _mesh.Indices;
            int total = _stemIndexCount + _leafIndexCount;

            for (int t = 0; t + 2 < total; t += 3)
            {
                bool leaf = t >= _stemIndexCount;
                int i0 = (int)idx[t], i1 = (int)idx[t + 1], i2 = (int)idx[t + 2];

                float x0 = sc[i0 * 4], y0 = sc[i0 * 4 + 1];
                float x1 = sc[i1 * 4], y1 = sc[i1 * 4 + 1];
                float x2 = sc[i2 * 4], y2 = sc[i2 * 4 + 1];

                float area = (x1 - x0) * (y2 - y0) - (x2 - x0) * (y1 - y0);
                if (area == 0f || float.IsNaN(area)) continue;
                bool front = area > 0f;                     // 반시계 = 앞면 (gl_FrontFacing)
                float inv = 1f / area;

                int minX = Math.Max(0, (int)Math.Floor(Math.Min(x0, Math.Min(x1, x2))));
                int maxX = Math.Min(size - 1, (int)Math.Floor(Math.Max(x0, Math.Max(x1, x2))));
                int minY = Math.Max(0, (int)Math.Floor(Math.Min(y0, Math.Min(y1, y2))));
                int maxY = Math.Min(size - 1, (int)Math.Floor(Math.Max(y0, Math.Max(y1, y2))));
                if (minX > maxX || minY > maxY) continue;

                float z0 = sc[i0 * 4 + 2], z1 = sc[i1 * 4 + 2], z2 = sc[i2 * 4 + 2];
                float d0 = sc[i0 * 4 + 3], d1 = sc[i1 * 4 + 3], d2 = sc[i2 * 4 + 3];

                // UV (줄기: 높이 정규화 × 타일, 잎: 위아래 뒤집기) — 픽셀의 첫 행이 그림의 위쪽이라 숲 셰이더(TreeWindInstanced.vert)와 같이 뒤집는다
                float u0 = _uv[i0 * 2], w0v = _uv[i0 * 2 + 1];
                float u1 = _uv[i1 * 2], w1v = _uv[i1 * 2 + 1];
                float u2 = _uv[i2 * 2], w2v = _uv[i2 * 2 + 1];
                if (leaf) { w0v = 1f - w0v; w1v = 1f - w1v; w2v = 1f - w2v; }
                else
                {
                    float vs = _barkTileV / Math.Max(_treeHeight, 1e-3f);
                    u0 *= _barkTileU; u1 *= _barkTileU; u2 *= _barkTileU;
                    w0v *= vs; w1v *= vs; w2v *= vs;
                }

                // 밉 레벨: 화면 1픽셀당 텍셀 수 (삼각형 안에서 일정 — 직교 투영 + 선형 UV)
                byte[][] mips = leaf ? _leafMips : _barkMips;
                float lod = 0f;
                if (mips != null)
                {
                    float du1 = (u1 - u0) * _texSize, du2 = (u2 - u0) * _texSize;
                    float dv1 = (w1v - w0v) * _texSize, dv2 = (w2v - w0v) * _texSize;
                    float dudx = (du1 * (y2 - y0) - du2 * (y1 - y0)) * inv, dudy = (du2 * (x1 - x0) - du1 * (x2 - x0)) * inv;
                    float dvdx = (dv1 * (y2 - y0) - dv2 * (y1 - y0)) * inv, dvdy = (dv2 * (x1 - x0) - dv1 * (x2 - x0)) * inv;
                    float rho2 = Math.Max(dudx * dudx + dvdx * dvdx, dudy * dudy + dvdy * dvdy);
                    if (rho2 > 1f) lod = Math.Min(0.5f * (float)Math.Log(rho2, 2.0), mips.Length - 1);
                }

                float n0x = _nrm[i0 * 3], n0y = _nrm[i0 * 3 + 1], n0z = _nrm[i0 * 3 + 2];
                float n1x = _nrm[i1 * 3], n1y = _nrm[i1 * 3 + 1], n1z = _nrm[i1 * 3 + 2];
                float n2x = _nrm[i2 * 3], n2y = _nrm[i2 * 3 + 1], n2z = _nrm[i2 * 3 + 2];

                for (int py = minY; py <= maxY; py++)
                {
                    float sy = py + 0.5f;
                    for (int px = minX; px <= maxX; px++)
                    {
                        float sx = px + 0.5f;
                        float b0 = ((x1 - sx) * (y2 - sy) - (x2 - sx) * (y1 - sy)) * inv;
                        float b1 = ((x2 - sx) * (y0 - sy) - (x0 - sx) * (y2 - sy)) * inv;
                        float b2 = 1f - b0 - b1;
                        if (b0 < 0f || b1 < 0f || b2 < 0f) continue;

                        float z = b0 * z0 + b1 * z1 + b2 * z2;
                        if (z < -1f || z > 1f) continue;            // 근·원 평면
                        int p = py * size + px;
                        if (!(z < depth[p])) continue;              // 깊이 테스트 (LESS)

                        float r, g, b;
                        if (mips != null)
                        {
                            Sample(mips, _texSize, lod, b0 * u0 + b1 * u1 + b2 * u2, b0 * w0v + b1 * w1v + b2 * w2v,
                                   !leaf, out r, out g, out b, out float a);
                            if (leaf && a < _alphaCutoff * 255f) continue;      // 알파 테스트
                        }
                        else if (leaf) { r = 0.18f * 255f; g = 0.52f * 255f; b = 0.12f * 255f; }   // 숲 셰이더와 같은 단색
                        else { r = 0.45f * 255f; g = 0.30f * 255f; b = 0.15f * 255f; }

                        float nx = b0 * n0x + b1 * n1x + b2 * n2x;
                        float ny = b0 * n0y + b1 * n1y + b2 * n2y;
                        float nz = b0 * n0z + b1 * n1z + b2 * n2z;
                        float nl = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
                        if (nl > 1e-12f) { nl = (front ? 0.5f : -0.5f) / nl; nx *= nl; ny *= nl; nz *= nl; }   // 뒷면이면 뒤집음
                        else { nx = ny = nz = 0f; }

                        float dist = b0 * d0 + b1 * d1 + b2 * d2;
                        float d01 = (dist - depthNear) * invRange;

                        depth[p] = z;
                        int o = p * 4;
                        albedo[o] = ToByte(r); albedo[o + 1] = ToByte(g); albedo[o + 2] = ToByte(b); albedo[o + 3] = 255;
                        normalDepth[o] = ToByte((nx + 0.5f) * 255f);
                        normalDepth[o + 1] = ToByte((ny + 0.5f) * 255f);
                        normalDepth[o + 2] = ToByte((nz + 0.5f) * 255f);
                        normalDepth[o + 3] = ToByte(d01 * 255f);
                    }
                }
            }
        }

        private static byte ToByte(float v) => v <= 0f ? (byte)0 : v >= 255f ? (byte)255 : (byte)(v + 0.5f);

        /// <summary>밉 사슬 (2×2 평균). [0] = 원본.</summary>
        private static byte[][] BuildMips(byte[] level0, int size)
        {
            int levels = 1;
            for (int s = size; s > 1; s >>= 1) levels++;
            var mips = new byte[levels][];
            mips[0] = level0;
            int srcSize = size;
            for (int l = 1; l < levels; l++)
            {
                int dstSize = srcSize >> 1;
                byte[] src = mips[l - 1], dst = new byte[dstSize * dstSize * 4];
                for (int y = 0; y < dstSize; y++)
                {
                    for (int x = 0; x < dstSize; x++)
                    {
                        int a = ((y * 2) * srcSize + x * 2) * 4, b = a + 4, c = a + srcSize * 4, d = c + 4, o = (y * dstSize + x) * 4;
                        for (int k = 0; k < 4; k++)
                            dst[o + k] = (byte)((src[a + k] + src[b + k] + src[c + k] + src[d + k] + 2) >> 2);
                    }
                }
                mips[l] = dst;
                srcSize = dstSize;
            }
            return mips;
        }

        /// <summary>삼선형 필터 (GL_LINEAR_MIPMAP_LINEAR). 픽셀은 BGRA, 결과는 0~255.</summary>
        private static void Sample(byte[][] mips, int size, float lod, float u, float v, bool repeat,
            out float r, out float g, out float b, out float a)
        {
            int l0 = (int)lod;
            if (l0 >= mips.Length - 1) { Bilinear(mips[mips.Length - 1], 1, u, v, repeat, out r, out g, out b, out a); return; }
            float f = lod - l0;
            Bilinear(mips[l0], size >> l0, u, v, repeat, out r, out g, out b, out a);
            if (f <= 0.001f) return;
            Bilinear(mips[l0 + 1], size >> (l0 + 1), u, v, repeat, out float r1, out float g1, out float b1, out float a1);
            r += (r1 - r) * f; g += (g1 - g) * f; b += (b1 - b) * f; a += (a1 - a) * f;
        }

        private static void Bilinear(byte[] px, int size, float u, float v, bool repeat,
            out float r, out float g, out float b, out float a)
        {
            float fx = u * size - 0.5f, fy = v * size - 0.5f;
            int x0 = (int)Math.Floor(fx), y0 = (int)Math.Floor(fy);
            float tx = fx - x0, ty = fy - y0;
            int x1 = x0 + 1, y1 = y0 + 1;
            if (repeat)
            {
                int m = size - 1;                           // size 는 2의 거듭제곱
                x0 &= m; x1 &= m; y0 &= m; y1 &= m;
            }
            else
            {
                x0 = x0 < 0 ? 0 : x0 >= size ? size - 1 : x0; x1 = x1 < 0 ? 0 : x1 >= size ? size - 1 : x1;
                y0 = y0 < 0 ? 0 : y0 >= size ? size - 1 : y0; y1 = y1 < 0 ? 0 : y1 >= size ? size - 1 : y1;
            }
            int i00 = (y0 * size + x0) * 4, i10 = (y0 * size + x1) * 4, i01 = (y1 * size + x0) * 4, i11 = (y1 * size + x1) * 4;
            float w00 = (1f - tx) * (1f - ty), w10 = tx * (1f - ty), w01 = (1f - tx) * ty, w11 = tx * ty;
            b = px[i00] * w00 + px[i10] * w10 + px[i01] * w01 + px[i11] * w11;
            g = px[i00 + 1] * w00 + px[i10 + 1] * w10 + px[i01 + 1] * w01 + px[i11 + 1] * w11;
            r = px[i00 + 2] * w00 + px[i10 + 2] * w10 + px[i01 + 2] * w01 + px[i11 + 2] * w11;
            a = px[i00 + 3] * w00 + px[i10 + 3] * w10 + px[i01 + 3] * w01 + px[i11 + 3] * w11;
        }

        // =================================================================
        //  GPU 굽기 (ImpostorBaker.PreferCpu = false 일 때만)
        // =================================================================

        public void BeginBake()
        {
            if (_shader == null) throw new InvalidOperationException("[TreeImpostor] GPU 굽기에는 굽기 셰이더가 필요합니다.");
            _shader.Bind();
            _shader.UploadTreeShape(_treeHeight, _barkTileU, _barkTileV);
            _shader.UploadAlphaCutoff(_alphaCutoff);
            CreateBakeVao();
            Gl.BindVertexArray(_bakeVao);
            Gl.ActiveTexture(TextureUnit.Texture0 + TreeImpostorBakeShader.TEXTURE_UNIT);
        }

        /// <summary>굽기 전용 VAO: TreeLoader 정점 레이아웃 중 위치(0)·법선(1)·UV(7) 만 연결.</summary>
        private void CreateBakeVao()
        {
            int stride = 0;
            foreach (int c in _mesh.SplitOpt) stride += c;
            int[] offsets = new int[_mesh.SplitOpt.Length];
            for (int i = 1; i < offsets.Length; i++) offsets[i] = offsets[i - 1] + _mesh.SplitOpt[i - 1];
            int strideBytes = stride * sizeof(float);

            _bakeVao = Gl.GenVertexArray();
            Gl.BindVertexArray(_bakeVao);

            _bakeVbo = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.ArrayBuffer, _bakeVbo);
            GlBuffers.Data(BufferTarget.ArrayBuffer, _mesh.Vertices, _mesh.Vertices.Length, BufferUsage.StaticDraw);

            foreach (uint loc in new uint[] { 0, 1, 7 })
            {
                if (loc >= _mesh.SplitOpt.Length) continue;
                Gl.EnableVertexAttribArray(loc);
                Gl.VertexAttribPointer(loc, _mesh.SplitOpt[loc], VertexAttribType.Float, false,
                    strideBytes, new IntPtr(offsets[loc] * sizeof(float)));
            }

            _bakeIbo = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.ElementArrayBuffer, _bakeIbo);      // VAO 에 기록됨
            GlBuffers.Data(BufferTarget.ElementArrayBuffer, _mesh.Indices, _mesh.Indices.Length, BufferUsage.StaticDraw);

            Gl.BindBuffer(BufferTarget.ArrayBuffer, 0);
        }

        private void DeleteBakeVao()
        {
            Gl.BindVertexArray(0);
            if (_bakeIbo != 0) { Gl.DeleteBuffers(_bakeIbo); _bakeIbo = 0; }
            if (_bakeVbo != 0) { Gl.DeleteBuffers(_bakeVbo); _bakeVbo = 0; }
            if (_bakeVao != 0) { Gl.DeleteVertexArrays(_bakeVao); _bakeVao = 0; }
        }

        public void DrawForBake(in ImpostorBakeView view)
        {
            _shader.UploadView(view.View, view.Projection);
            _shader.UploadDepthRange(view.DepthNear, view.DepthRange);

            // ── 줄기 ─────────────────────────────────────────────────
            if (_stemIndexCount > 0)
            {
                BindBarkTexture(_barkTexture);
                _shader.UploadPass(leaf: false, hasTexture: _barkTexture != 0);
                Gl.DrawElements(PrimitiveType.Triangles, _stemIndexCount, DrawElementsType.UnsignedInt, IntPtr.Zero);
            }

            // ── 잎 ───────────────────────────────────────────────────
            if (_leafIndexCount > 0)
            {
                Gl.BindTexture(TextureTarget.Texture2d, _leafTexture);   // 한 그루 모드와 같은 상태 그대로 (wrap 변경 안 함)
                _shader.UploadPass(leaf: true, hasTexture: _leafTexture != 0);
                Gl.DrawElements(PrimitiveType.Triangles, _leafIndexCount, DrawElementsType.UnsignedInt,
                    (IntPtr)(_stemIndexCount * sizeof(uint)));
            }
        }

        /// <summary>껍질: 한 그루 모드(RenderSingleTree)와 같이 Repeat.</summary>
        private static void BindBarkTexture(uint texture)
        {
            Gl.BindTexture(TextureTarget.Texture2d, texture);
            if (texture == 0) return;
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, (int)TextureWrapMode.Repeat);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, (int)TextureWrapMode.Repeat);
        }

        public void EndBake()
        {
            Gl.BindTexture(TextureTarget.Texture2d, 0);
            DeleteBakeVao();
            _shader.Unbind();
        }
    }
}