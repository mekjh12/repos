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
        private const float MAP_SIZE = 9216f;                   // 리전 크기
        private const float WORLD_OFFSET_BASE = 4096f;
        private const float WORLD_OFFSET_EXTRA = 512f;
        private const int FLOATS_PER_VERTEX = 5;                     // x, y, z, u, v
        private const int LOD_COUNT = 3;
        private const int PATCHES_PER_SIDE = 9;   // 9 × 1024 = 9216 → 패치 = 근거리 타일 크기
        private const float PATCH_SIZE = MAP_SIZE / PATCHES_PER_SIDE;   // 1152m

        private uint _vao, _vbo, _ibo;
        private int _indexCount;

        // === 렌더링 리소스 (LOD별) ===
        //private readonly uint[] _vao = new uint[LOD_COUNT];
        //private readonly uint[] _vbo = new uint[LOD_COUNT];
        //private readonly uint[] _ibo = new uint[LOD_COUNT];
        //private readonly int[] _indexCount = new int[LOD_COUNT];

        private static readonly int[] GridCountPerLod =
        {
            GRID_COUNT_LOD0,   // LOD0
            GRID_COUNT_LOD1,   // LOD1
            GRID_COUNT_LOD2,   // LOD2
        };

        // === 리전 상수 ===
        private const int REGION_DIVISION = 9;
        private const float REGION_SIZE = MAP_SIZE;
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
            CreatePatchMesh();
            Console.WriteLine($"[FarTerrainMesh] 패치 {PATCHES_PER_SIDE}x{PATCHES_PER_SIDE} / 패치 크기 {PATCH_SIZE}m");

            Console.WriteLine($"[FarTerrainMesh] 초기화 완료");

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
        private void CreatePatchMesh()
        {
            int vertCount = PATCHES_PER_SIDE + 1;
            float[] verts = new float[vertCount * vertCount * 3];

            int vi = 0;
            for (int y = 0; y < vertCount; y++)
                for (int x = 0; x < vertCount; x++)
                {
                    verts[vi++] = x * PATCH_SIZE;   // 리전 로컬 [0, 9216]
                    verts[vi++] = y * PATCH_SIZE;
                    verts[vi++] = 0f;
                }

            // 패치당 4정점: LB, RB, RT, LT (TCS 코너 순서와 일치)
            uint[] indices = new uint[PATCHES_PER_SIDE * PATCHES_PER_SIDE * 4];
            int ii = 0;
            for (int y = 0; y < PATCHES_PER_SIDE; y++)
                for (int x = 0; x < PATCHES_PER_SIDE; x++)
                {
                    indices[ii++] = (uint)(y * vertCount + x);
                    indices[ii++] = (uint)(y * vertCount + x + 1);
                    indices[ii++] = (uint)((y + 1) * vertCount + x + 1);
                    indices[ii++] = (uint)((y + 1) * vertCount + x);
                }
            _indexCount = indices.Length;

            _vao = Gl.GenVertexArray();
            _vbo = Gl.GenBuffer();
            _ibo = Gl.GenBuffer();

            Gl.BindVertexArray(_vao);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, _vbo);
            Gl.BufferData(BufferTarget.ArrayBuffer, (uint)(verts.Length * sizeof(float)), verts, BufferUsage.StaticDraw);
            Gl.BindBuffer(BufferTarget.ElementArrayBuffer, _ibo);
            Gl.BufferData(BufferTarget.ElementArrayBuffer, (uint)(indices.Length * sizeof(uint)), indices, BufferUsage.StaticDraw);

            Gl.EnableVertexAttribArray(0);
            Gl.VertexAttribPointer(0, 3, VertexAttribType.Float, false, 3 * sizeof(float), IntPtr.Zero);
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
        public void Render()
        {
            Gl.PatchParameter(PatchParameterName.PatchVertices, 4);
            Gl.BindVertexArray(_vao);
            Gl.DrawElements(PrimitiveType.Patches, _indexCount, DrawElementsType.UnsignedInt, IntPtr.Zero);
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