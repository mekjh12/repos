using Foliage.LSystem;
using BillBoard;
using OpenGL;
using System;

namespace Foliage
{
    /// <summary>
    /// 나무 한 그루를 임포스터로 굽기 위한 소스 (BillBoard.IImpostorBakeSource).
    ///
    /// 이미 GPU 에 올라간 한 그루 모드 VAO (TreeLoader 레이아웃, location 0~7) 를 그대로 쓴다.
    /// 줄기 = 인덱스 [0, stemIndexCount), 잎 = 그 뒤. 바람 없는 정지 자세.
    /// </summary>
    public sealed class TreeImpostorSource : IImpostorBakeSource
    {
        private readonly TreeImpostorBakeShader _shader;
        private readonly uint _vao;
        private readonly int _stemIndexCount;
        private readonly int _leafIndexCount;
        private readonly uint _barkTexture;
        private readonly uint _leafTexture;
        private readonly float _treeHeight;
        private readonly float _barkTileU, _barkTileV;
        private readonly float _alphaCutoff;
        private readonly Vertex3f _min, _max;

        public string Name { get; }

        /// <param name="mesh">바운딩 박스·높이·인덱스 수를 얻을 CPU 메시 (vao 와 같은 메시)</param>
        /// <param name="vao">mesh 를 올린 VAO (TreeLoader.Upload 결과)</param>
        /// <param name="barkTexture">껍질 Texture2D (0 = 단색)</param>
        /// <param name="leafTexture">잎 Texture2D (0 = 단색)</param>
        public TreeImpostorSource(string name, TreeImpostorBakeShader shader, TreeMeshData mesh, uint vao,
            uint barkTexture, uint leafTexture, float barkTileU, float barkTileV, float alphaCutoff)
        {
            if (mesh == null || mesh.Vertices == null || mesh.Indices == null)
                throw new ArgumentException("[TreeImpostor] 메시가 없습니다.", nameof(mesh));
            if (vao == 0)
                throw new ArgumentException("[TreeImpostor] VAO 가 없습니다.", nameof(vao));

            Name = name;
            _shader = shader ?? throw new ArgumentNullException(nameof(shader));
            _vao = vao;
            _stemIndexCount = Math.Max(0, Math.Min(mesh.StemIndexCount, mesh.Indices.Length));
            _leafIndexCount = mesh.Indices.Length - _stemIndexCount;
            _barkTexture = barkTexture;
            _leafTexture = leafTexture;
            _treeHeight = mesh.TreeHeight;
            _barkTileU = barkTileU;
            _barkTileV = barkTileV;
            _alphaCutoff = alphaCutoff;

            ComputeBounds(mesh, out _min, out _max);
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

        public void BeginBake()
        {
            _shader.Bind();
            _shader.UploadTreeShape(_treeHeight, _barkTileU, _barkTileV);
            _shader.UploadAlphaCutoff(_alphaCutoff);
            Gl.BindVertexArray(_vao);
            Gl.ActiveTexture(TextureUnit.Texture0 + TreeImpostorBakeShader.TEXTURE_UNIT);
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
            Gl.BindVertexArray(0);
            _shader.Unbind();
        }
    }
}
