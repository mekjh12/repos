using Common;
using Model3d;
using OpenGL;
using System;

namespace Terrain
{
    public static class TerrainPatchMeshFactory
    {
        private static RawModel3d _zoneMesh = null;
        private static RawModel3d _tileMesh = null;

        public const int QUAD_ORDERS = 4;           // 인덱스 버퍼에 이어 담은 그리는 순서의 수. 순서 하나가 indexCount 개이고, 0 번이 기본이다

        // QuadPatch 캐시
        private static uint _quadVao = 0;
        private static uint _quadVbo = 0;
        private static uint _quadEbo = 0;
        private static int _quadIndexCount = 0;

        /// <summary>
        /// 패치를 앞에서부터 그리는 순서의 번호를 고른다. 드로우의 첫 인덱스는 (번호 x indexCount) 이다
        /// </summary>
        /// <param name="isXDescending">x 가 큰 패치부터 그리는가</param>
        /// <param name="isYDescending">y 가 큰 줄부터 그리는가</param>
        public static int GetQuadOrder(bool isXDescending, bool isYDescending)
        {
            return (isXDescending ? 1 : 0) + (isYDescending ? 2 : 0);
        }

        public static void QuadPatchMesh(out uint vao, out uint ebo, out int indexCount, int divisions = 16)
        {
            if (_quadVao == 0)
                CreateQuadPatchVAO(divisions);

            vao = _quadVao;
            ebo = _quadEbo;
            indexCount = _quadIndexCount;
        }

        private static void CreateQuadPatchVAO(int divisions = 16)
        {
            int vertCount = divisions + 1;

            float[] verts = new float[vertCount * vertCount * 3];
            int vi = 0;
            for (int row = 0; row < vertCount; row++)
                for (int col = 0; col < vertCount; col++)
                {
                    verts[vi++] = col / (float)divisions;
                    verts[vi++] = row / (float)divisions;
                    verts[vi++] = 0f;
                }

            uint[] indices = new uint[divisions * divisions * 4 * QUAD_ORDERS];
            int ii = 0;
            for (int i = 0; i < divisions * divisions * QUAD_ORDERS; i++)
            {
                int order = i / (divisions * divisions);
                int row = i / divisions % divisions, col = i % divisions;
                if ((order & 1) != 0) col = divisions - 1 - col;
                if ((order & 2) != 0) row = divisions - 1 - row;
                uint lb = (uint)(row * vertCount + col);
                uint rb = (uint)(row * vertCount + col + 1);
                uint rt = (uint)((row + 1) * vertCount + col + 1);
                uint lt = (uint)((row + 1) * vertCount + col);
                indices[ii++] = lb;
                indices[ii++] = rb;
                indices[ii++] = rt;
                indices[ii++] = lt;
            }

            _quadVao = Gl.GenVertexArray();
            _quadVbo = Gl.GenBuffer();
            _quadEbo = Gl.GenBuffer();

            Gl.BindVertexArray(_quadVao);

            Gl.BindBuffer(BufferTarget.ArrayBuffer, _quadVbo);
            Gl.BufferData(BufferTarget.ArrayBuffer,
                (uint)(verts.Length * sizeof(float)), verts, BufferUsage.StaticDraw);

            Gl.BindBuffer(BufferTarget.ElementArrayBuffer, _quadEbo);
            Gl.BufferData(BufferTarget.ElementArrayBuffer,
                (uint)(indices.Length * sizeof(uint)), indices, BufferUsage.StaticDraw);

            Gl.EnableVertexAttribArray(0);
            Gl.VertexAttribPointer(0, 3, VertexAttribType.Float, false,
                3 * sizeof(float), IntPtr.Zero);

            Gl.BindVertexArray(0);

            _quadIndexCount = indices.Length / QUAD_ORDERS;
        }
    }
}
