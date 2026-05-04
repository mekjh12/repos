using OpenGL;
using System;

namespace Terrain
{
    public class FarTerrainMesh
    {
        // === 구성 상수 (Configuration Constants) ===
        private const float MAP_SIZE = 82_944f;             // 전체 맵 크기
        private const int MESH_SIZE = 512;                  // 격자 해상도 (512x512)
        private const float WORLD_OFFSET_BASE = 4096f;      // 기본 월드 변환 오프셋
        private const float WORLD_OFFSET_EXTRA = 512f;      // 추가 보정 오프셋
        private const int FLOATS_PER_VERTEX = 5;            // x, y, z, u, v

        // === 렌더링 리소스 ===
        private uint _vao;
        private uint _vbo;
        private uint _ibo;
        private int _indexCount;

        public void Initialize()
        {
            CreateMesh();
            Console.WriteLine($"[FarTerrainMesh] 초기화 완료");
            Console.WriteLine($"- 범위: {MAP_SIZE}m x {MAP_SIZE}m");
            Console.WriteLine($"- 버텍스: {(MESH_SIZE + 1) * (MESH_SIZE + 1)} / 인덱스: {_indexCount}");
        }

        private void CreateMesh()
        {
            int numVertices = (MESH_SIZE + 1) * (MESH_SIZE + 1);
            float[] vertices = new float[numVertices * FLOATS_PER_VERTEX];

            float halfMap = MAP_SIZE / 2.0f;
            float totalOffset = WORLD_OFFSET_BASE + WORLD_OFFSET_EXTRA;

            // 1. 버텍스 데이터 생성 (Position + UV)
            int vi = 0;
            for (int y = 0; y <= MESH_SIZE; y++)
            {
                for (int x = 0; x <= MESH_SIZE; x++)
                {
                    float u = (float)x / MESH_SIZE;
                    float v = (float)y / MESH_SIZE;

                    // 좌표 계산: 중심 정렬 후 오프셋 적용
                    float wx = (u * MAP_SIZE) - halfMap + totalOffset;
                    float wy = (v * MAP_SIZE) - halfMap + totalOffset;

                    vertices[vi++] = wx;
                    vertices[vi++] = wy;
                    vertices[vi++] = 0.0f; // Height (Z)
                    vertices[vi++] = u;    // UV.u
                    vertices[vi++] = v;    // UV.v
                }
            }

            // 2. 인덱스 데이터 생성 (삼각형 리스트)
            int numIndices = MESH_SIZE * MESH_SIZE * 6;
            uint[] indices = new uint[numIndices];

            int ii = 0;
            for (int y = 0; y < MESH_SIZE; y++)
            {
                for (int x = 0; x < MESH_SIZE; x++)
                {
                    uint lt = (uint)(y * (MESH_SIZE + 1) + x);
                    uint rt = (uint)(y * (MESH_SIZE + 1) + x + 1);
                    uint lb = (uint)((y + 1) * (MESH_SIZE + 1) + x);
                    uint rb = (uint)((y + 1) * (MESH_SIZE + 1) + x + 1);

                    // Triangle 1
                    indices[ii++] = lt;
                    indices[ii++] = rt;
                    indices[ii++] = lb;

                    // Triangle 2
                    indices[ii++] = rt;
                    indices[ii++] = rb;
                    indices[ii++] = lb;
                }
            }

            _indexCount = numIndices;

            // 3. OpenGL 버퍼 바인딩
            _vao = Gl.GenVertexArray();
            _vbo = Gl.GenBuffer();
            _ibo = Gl.GenBuffer();

            Gl.BindVertexArray(_vao);

            // VBO 설정
            Gl.BindBuffer(BufferTarget.ArrayBuffer, _vbo);
            Gl.BufferData(BufferTarget.ArrayBuffer, (uint)(vertices.Length * sizeof(float)), vertices, BufferUsage.StaticDraw);

            // IBO 설정
            Gl.BindBuffer(BufferTarget.ElementArrayBuffer, _ibo);
            Gl.BufferData(BufferTarget.ElementArrayBuffer, (uint)(indices.Length * sizeof(uint)), indices, BufferUsage.StaticDraw);

            // 속성 정의 (Layout)
            int stride = FLOATS_PER_VERTEX * sizeof(float);

            // Location 0: Position (vec3)
            Gl.EnableVertexAttribArray(0);
            Gl.VertexAttribPointer(0, 3, VertexAttribType.Float, false, stride, IntPtr.Zero);

            // Location 1: UV (vec2)
            Gl.EnableVertexAttribArray(1);
            Gl.VertexAttribPointer(1, 2, VertexAttribType.Float, false, stride, (IntPtr)(3 * sizeof(float)));

            Gl.BindVertexArray(0);
        }

        public void Render()
        {
            Gl.BindVertexArray(_vao);
            Gl.DrawElements(PrimitiveType.Triangles, _indexCount, DrawElementsType.UnsignedInt, IntPtr.Zero);
            Gl.BindVertexArray(0);
        }

        public void Dispose()
        {
            if (_vbo != 0) Gl.DeleteBuffers(_vbo);
            if (_ibo != 0) Gl.DeleteBuffers(_ibo);
            if (_vao != 0) Gl.DeleteVertexArrays(_vao);
        }
    }
}