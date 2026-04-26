using OpenGL;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Terrain
{
    public class FarTerrainMesh
    {
        private uint _vao;
        private uint _vbo;
        private uint _ibo;
        private int _indexCount;

        // 전체 맵 크기 (51200m = 51.2km)
        private const float MAP_SIZE = 82_944;
        private const int MESH_SIZE = 256 * 2;

        /// <summary>
        /// 512×512 버텍스 격자 메시 생성
        /// 월드 원점(0,0)에서 MAP_SIZE×MAP_SIZE 크기
        /// </summary>
        public void Initialize()
        {
            CreateMesh();
            Console.WriteLine($"[FarTerrainMesh] 초기화 완료 — 버텍스: {(MESH_SIZE + 1) * (MESH_SIZE + 1)}, 인덱스: {_indexCount}");
        }

        private void CreateMesh()
        {
            int vertCount = (MESH_SIZE + 1) * (MESH_SIZE + 1);
            float[] vertices = new float[vertCount * 5]; // x, y, z, u, v

            float halfMap = MAP_SIZE / 2.0f;
            float world_transform_offset = 4608;

            // 버텍스 생성
            int vi = 0;
            for (int y = 0; y <= MESH_SIZE; y++)
            {
                for (int x = 0; x <= MESH_SIZE; x++)
                {
                    float u = (float)x / MESH_SIZE;
                    float v = (float)y / MESH_SIZE;

                    float wx = u * MAP_SIZE;
                    float wy = v * MAP_SIZE;

                    vertices[vi++] = wx - halfMap + world_transform_offset;
                    vertices[vi++] = wy - halfMap + world_transform_offset;
                    vertices[vi++] = 0;
                    vertices[vi++] = u;
                    vertices[vi++] = v;
                }
            }

            // 인덱스 생성 (삼각형 스트립)
            int idxCount = MESH_SIZE * MESH_SIZE * 6;
            uint[] indices = new uint[idxCount];

            int ii = 0;
            for (int y = 0; y < MESH_SIZE; y++)
            {
                for (int x = 0; x < MESH_SIZE; x++)
                {
                    uint lt = (uint)(y * (MESH_SIZE + 1) + x);       // 왼쪽 위
                    uint rt = (uint)(y * (MESH_SIZE + 1) + x + 1);   // 오른쪽 위
                    uint lb = (uint)((y + 1) * (MESH_SIZE + 1) + x); // 왼쪽 아래
                    uint rb = (uint)((y + 1) * (MESH_SIZE + 1) + x + 1); // 오른쪽 아래

                    // 수정 (앞면이 렌더링됨)
                    indices[ii++] = lt;
                    indices[ii++] = rt;
                    indices[ii++] = lb;

                    indices[ii++] = rt;
                    indices[ii++] = rb;
                    indices[ii++] = lb;
                }
            }

            _indexCount = idxCount;

            // VAO, VBO, IBO 생성
            _vao = Gl.GenVertexArray();
            _vbo = Gl.GenBuffer();
            _ibo = Gl.GenBuffer();

            Gl.BindVertexArray(_vao);

            // VBO
            Gl.BindBuffer(BufferTarget.ArrayBuffer, _vbo);
            Gl.BufferData(BufferTarget.ArrayBuffer,
                (uint)(vertices.Length * sizeof(float)),
                vertices, BufferUsage.StaticDraw);

            // IBO
            Gl.BindBuffer(BufferTarget.ElementArrayBuffer, _ibo);
            Gl.BufferData(BufferTarget.ElementArrayBuffer,
                (uint)(indices.Length * sizeof(uint)),
                indices, BufferUsage.StaticDraw);

            // position (location = 0)
            Gl.EnableVertexAttribArray(0);
            Gl.VertexAttribPointer(0, 3, VertexAttribType.Float, false,
                5 * sizeof(float), IntPtr.Zero);

            // uv (location = 1)
            Gl.EnableVertexAttribArray(1);
            Gl.VertexAttribPointer(1, 2, VertexAttribType.Float, false,
                5 * sizeof(float), (IntPtr)(3 * sizeof(float)));

            Gl.BindVertexArray(0);
        }

        public void Render()
        {
            Gl.BindVertexArray(_vao);
            Gl.DrawElements(PrimitiveType.Triangles, _indexCount,
                DrawElementsType.UnsignedInt, IntPtr.Zero);
            Gl.BindVertexArray(0);
        }

        public void Dispose()
        {
            Gl.DeleteBuffers(_vbo);
            Gl.DeleteBuffers(_ibo);
            Gl.DeleteVertexArrays(_vao);
        }
    }
}
