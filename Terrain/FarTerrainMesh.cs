using Common;
using Common.Abstractions;
using Geometry;
using Occlusion;
using OpenGL;
using System;
using System.Collections.Generic;

namespace Terrain
{
    public class FarTerrainMesh
    {
        // === 구성 상수 (Configuration Constants) ===
        private const float GRID_SIZE = 128f;                     // LOD0 기준 셀 크기
        private const int GRID_COUNT_LOD0 = 72;                       // LOD0: 72x72
        private const int GRID_COUNT_LOD1 = GRID_COUNT_LOD0 / 2;     // LOD1: 36x36
        private const int GRID_COUNT_LOD2 = GRID_COUNT_LOD0 / 4;     // LOD2: 18x18
        private const float MAP_SIZE = GRID_COUNT_LOD0 * GRID_SIZE; // 전체 맵 크기 (9216m)
        private const float WORLD_OFFSET_BASE = 4096f;
        private const float WORLD_OFFSET_EXTRA = 512f;
        private const int FLOATS_PER_VERTEX = 5;                     // x, y, z, u, v
        private const int LOD_COUNT = 3;

        // === 렌더링 리소스 (LOD별) ===
        private readonly uint[] _vao = new uint[LOD_COUNT];
        private readonly uint[] _vbo = new uint[LOD_COUNT];
        private readonly uint[] _ibo = new uint[LOD_COUNT];
        private readonly int[] _indexCount = new int[LOD_COUNT];

        private static readonly int[] GridCountPerLod =
        {
            GRID_COUNT_LOD0,   // LOD0
            GRID_COUNT_LOD1,   // LOD1
            GRID_COUNT_LOD2,   // LOD2
        };

        // === 리전 상수 ===
        private const int REGION_DIVISION = 9;
        private const float REGION_SIZE = 9124.0f;
        private const float REGION_HEIGHT_MIN = 0f;
        private const float REGION_HEIGHT_MAX = 6000f;
        private const int VISIBLE_LIST_CAPACITY = 49;

        // === 리전 AABB / 가시 목록 ===
        private readonly AABB3f[,] _regionAABBs = new AABB3f[REGION_DIVISION, REGION_DIVISION];
        private readonly List<(int X, int Y)> _visibleRegions = new List<(int, int)>(VISIBLE_LIST_CAPACITY);

        public IReadOnlyList<(int X, int Y)> VisibleRegions => _visibleRegions;

        // ─────────────────────────────────────────
        public void Initialize()
        {
            for (int lod = 0; lod < LOD_COUNT; lod++)
                CreateMesh(lod);

            Console.WriteLine($"[FarTerrainMesh] 초기화 완료");
            Console.WriteLine($"- 전체 맵: {MAP_SIZE}m x {MAP_SIZE}m");
            for (int lod = 0; lod < LOD_COUNT; lod++)
            {
                int gc = GridCountPerLod[lod];
                float cs = MAP_SIZE / gc;
                Console.WriteLine($"- LOD{lod}: 그리드 {gc}x{gc} / 셀 {cs}m / 버텍스 {(gc + 1) * (gc + 1)} / 인덱스 {_indexCount[lod]}");
            }

            // 리전 AABB 초기화 (9×9 = 81개)
            for (int ry = 0; ry < REGION_DIVISION; ry++)
            {
                for (int rx = 0; rx < REGION_DIVISION; rx++)
                {
                    float minX = ((rx - 4) * REGION_SIZE);
                    float minY = ((ry - 4) * REGION_SIZE);
                    float maxX = minX + REGION_SIZE;
                    float maxY = minY + REGION_SIZE;

                    _regionAABBs[rx, ry] = new AABB3f(
                        new Vertex3f(minX, minY, REGION_HEIGHT_MIN),
                        new Vertex3f(maxX, maxY, REGION_HEIGHT_MAX)
                    );
                }
            }
        }

        // ─────────────────────────────────────────
        private void CreateMesh(int lod)
        {
            int gridCount = GridCountPerLod[lod];
            int numVertices = (gridCount + 1) * (gridCount + 1);
            float halfMap = MAP_SIZE / 2.0f;
            float totalOffset = WORLD_OFFSET_BASE + WORLD_OFFSET_EXTRA;

            float[] vertices = new float[numVertices * FLOATS_PER_VERTEX];

            // 1. 버텍스 데이터 생성 (Position + UV)
            int vi = 0;
            for (int y = 0; y <= gridCount; y++)
            {
                for (int x = 0; x <= gridCount; x++)
                {
                    float u = (float)x / gridCount;
                    float v = (float)y / gridCount;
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
            int numIndices = gridCount * gridCount * 6;
            uint[] indices = new uint[numIndices];

            int ii = 0;
            for (int y = 0; y < gridCount; y++)
            {
                for (int x = 0; x < gridCount; x++)
                {
                    uint lt = (uint)(y * (gridCount + 1) + x);
                    uint rt = (uint)(y * (gridCount + 1) + x + 1);
                    uint lb = (uint)((y + 1) * (gridCount + 1) + x);
                    uint rb = (uint)((y + 1) * (gridCount + 1) + x + 1);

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

            _indexCount[lod] = numIndices;

            // 3. OpenGL 버퍼 바인딩
            _vao[lod] = Gl.GenVertexArray();
            _vbo[lod] = Gl.GenBuffer();
            _ibo[lod] = Gl.GenBuffer();

            Gl.BindVertexArray(_vao[lod]);

            Gl.BindBuffer(BufferTarget.ArrayBuffer, _vbo[lod]);
            Gl.BufferData(BufferTarget.ArrayBuffer,
                (uint)(vertices.Length * sizeof(float)), vertices, BufferUsage.StaticDraw);

            Gl.BindBuffer(BufferTarget.ElementArrayBuffer, _ibo[lod]);
            Gl.BufferData(BufferTarget.ElementArrayBuffer,
                (uint)(indices.Length * sizeof(uint)), indices, BufferUsage.StaticDraw);

            int stride = FLOATS_PER_VERTEX * sizeof(float);

            // Location 0: Position (vec3)
            Gl.EnableVertexAttribArray(0);
            Gl.VertexAttribPointer(0, 3, VertexAttribType.Float, false, stride, IntPtr.Zero);

            // Location 1: UV (vec2)
            Gl.EnableVertexAttribArray(1);
            Gl.VertexAttribPointer(1, 2, VertexAttribType.Float, false, stride, (IntPtr)(3 * sizeof(float)));

            Gl.BindVertexArray(0);
        }

        public void Update(Camera camera, Polyhedron viewFrustum)
        {
            float near = camera.NEAR;
            float far = camera.FAR;

            camera.NEAR = 50.0f;
            camera.FAR = 40_000;

            Polyhedron polyhedron = ViewFrustum.BuildFrustumPolyhedron(camera);

            _visibleRegions.Clear();

            Plane[] planes = polyhedron.Planes;

            for (int ry = 0; ry < REGION_DIVISION; ry++)
            {
                for (int rx = 0; rx < REGION_DIVISION; rx++)
                {
                    AABB3f regionAABB = _regionAABBs[rx, ry];
                    if (regionAABB.Visible(planes))
                    {
                        _visibleRegions.Add((rx, ry));
                    }
                }
            }

            camera.FAR = far;
            camera.NEAR = near;
        }

        // ─────────────────────────────────────────
        /// <param name="lod">0 = 고해상도 / 1 = 중간 / 2 = 저해상도</param>
        public void Render(int lod = 0)
        {
            if ((uint)lod >= LOD_COUNT) return;

            Gl.BindVertexArray(_vao[lod]);
            Gl.DrawElements(PrimitiveType.Triangles, _indexCount[lod],
                DrawElementsType.UnsignedInt, IntPtr.Zero);
            Gl.BindVertexArray(0);
        }

        public void Dispose()
        {
            for (int lod = 0; lod < LOD_COUNT; lod++)
            {
                if (_vbo[lod] != 0) Gl.DeleteBuffers(_vbo[lod]);
                if (_ibo[lod] != 0) Gl.DeleteBuffers(_ibo[lod]);
                if (_vao[lod] != 0) Gl.DeleteVertexArrays(_vao[lod]);
            }
        }
    }
}