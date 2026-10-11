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

        // QuadPatch 캐시
        private static uint _quadVao = 0;
        private static uint _quadVbo = 0;
        private static uint _quadEbo = 0;
        private static int _quadIndexCount = 0;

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

            uint[] indices = new uint[divisions * divisions * 4];
            int ii = 0;
            for (int row = 0; row < divisions; row++)
                for (int col = 0; col < divisions; col++)
                {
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

            _quadIndexCount = indices.Length;
        }
    }
}
