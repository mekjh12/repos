using Common;
using OpenGL;
using System;
using System.Collections.Generic;
using System.IO;

namespace Terrain.Loader
{
    /// <summary>
    /// 타일별 수면 메시(VAO/VBO/IBO)를 스트리밍 관리합니다.
    ///
    /// RAW 파일 포맷 (buildWaterMesh 쿼드트리 출력):
    ///   [0]  uint32  vertexCount  — 가변 (쿼드트리 리프 코너 중복 제거)
    ///   [4]  uint32  indexCount   — 가변 (강 리프 셀 수 × 6, 강 없으면 0)
    ///   [8]  float32 × (vertexCount×3)  — x, y, z 순서
    ///          x, y = 0~1 정규화 좌표 (월드매트릭스로 타일 크기 스케일)
    ///          z    = 실제 수면 높이(미터)
    ///   [8 + VC×12]  uint32 × indexCount
    ///
    /// ※ 이전 고정격자(257×257=66049)와 달리 쿼드트리 방식이므로
    ///    vertexCount는 파일마다 다릅니다.
    ///
    /// VAO 버텍스 레이아웃:
    ///   attrib 0: vec3(x, y, z)  stride=12  offset=0
    /// </summary>
    public class WaterMeshStreamer
    {
        // ── 캐시 항목 ────────────────────────────────────────
        private struct MeshEntry
        {
            public uint Vao;
            public uint Vbo;
            public uint Ibo;
            public uint IndexCount;
            public uint VertexCount;   // 디버그용
        }

        private readonly Dictionary<(int, int), MeshEntry> _cache
            = new Dictionary<(int, int), MeshEntry>();

        private readonly string _basePath;
        private readonly int _tileRadius;

        private int _currentTileX = int.MinValue;
        private int _currentTileY = int.MinValue;

        public WaterMeshStreamer(string basePath, int tileRadius)
        {
            _basePath = basePath;
            _tileRadius = tileRadius;
        }

        // ── 매 프레임 업데이트 ───────────────────────────────
        public void UpdateStreaming(float worldX, float worldY)
        {
            GetTileCoord(worldX, worldY, out int newTileX, out int newTileY);
            if (newTileX == _currentTileX && newTileY == _currentTileY) return;

            _currentTileX = newTileX;
            _currentTileY = newTileY;

            // 반경 내 타일 로드
            for (int dy = -_tileRadius; dy <= _tileRadius; dy++)
                for (int dx = -_tileRadius; dx <= _tileRadius; dx++)
                {
                    int tx = _currentTileX + dx;
                    int ty = _currentTileY + dy;
                    if (!_cache.ContainsKey((tx, ty)))
                        LoadTile(tx, ty);
                }

            // 반경 밖 타일 언로드
            var toRemove = new List<(int, int)>();
            foreach (var key in _cache.Keys)
            {
                if (Math.Abs(key.Item1 - _currentTileX) > _tileRadius ||
                    Math.Abs(key.Item2 - _currentTileY) > _tileRadius)
                    toRemove.Add(key);
            }
            foreach (var key in toRemove)
                UnloadTile(key.Item1, key.Item2);
        }

        // ── 타일 로드 ────────────────────────────────────────
        private void LoadTile(int tileX, int tileY)
        {
            string path = GetTilePath(tileX, tileY);
            if (!File.Exists(path))
            {
                // Console.WriteLine($"[WaterMesh] 파일 없음: {path}");
                return;
            }

            try
            {
                using (var br = new BinaryReader(File.OpenRead(path)))
                {
                    uint vertexCount = br.ReadUInt32();
                    uint indexCount = br.ReadUInt32();

                    // 강 없는 타일 (쿼드트리가 리프를 아무것도 못 찾은 경우)
                    if (indexCount == 0) return;

                    // 최소 유효성 검사
                    // — vertexCount는 이제 가변이므로 고정값 비교 제거
                    // — 단, 비정상적으로 크거나 0인 경우는 차단
                    if (vertexCount == 0)
                    {
                        Console.WriteLine($"[WaterMesh] vertexCount=0: tile_{tileX}_{tileY}");
                        return;
                    }

                    // 파일 크기로 정합성 재확인
                    // 예상 크기 = 8 + VC*12 + IC*4
                    long expectedBytes = 8L + vertexCount * 12L + indexCount * 4L;
                    long actualBytes = br.BaseStream.Length;
                    if (actualBytes != expectedBytes)
                    {
                        Console.WriteLine(
                            $"[WaterMesh] 파일 크기 불일치: tile_{tileX}_{tileY} " +
                            $"expected={expectedBytes}  actual={actualBytes}");
                        return;
                    }

                    // 버텍스 읽기: x, y, z (float × 3 × VC)
                    float[] vertices = new float[vertexCount * 3];
                    for (int i = 0; i < vertices.Length; i++)
                        vertices[i] = br.ReadSingle();

                    // 인덱스 읽기
                    uint[] indices = new uint[indexCount];
                    for (int i = 0; i < indices.Length; i++)
                        indices[i] = br.ReadUInt32();

                    // ── VAO 생성 ──────────────────────────────
                    uint vao = Gl.GenVertexArray();
                    Gl.BindVertexArray(vao);

                    // VBO
                    uint vbo = Gl.GenBuffer();
                    Gl.BindBuffer(BufferTarget.ArrayBuffer, vbo);
                    Gl.BufferData(
                        BufferTarget.ArrayBuffer,
                        (uint)(vertexCount * 3 * sizeof(float)),
                        vertices,
                        BufferUsage.StaticDraw);

                    // attrib 0: vec3(x, y, z)  stride=12  offset=0
                    Gl.EnableVertexAttribArray(0);
                    Gl.VertexAttribPointer(0, 3, VertexAttribType.Float, false, 12, IntPtr.Zero);

                    // IBO — VAO 바인딩 상태에서 묶어야 VAO에 기록됨
                    uint ibo = Gl.GenBuffer();
                    Gl.BindBuffer(BufferTarget.ElementArrayBuffer, ibo);
                    Gl.BufferData(
                        BufferTarget.ElementArrayBuffer,
                        (uint)(indexCount * sizeof(uint)),
                        indices,
                        BufferUsage.StaticDraw);

                    // VAO 먼저 언바인드, 그 다음 버퍼 언바인드
                    Gl.BindVertexArray(0);
                    Gl.BindBuffer(BufferTarget.ArrayBuffer, 0);
                    Gl.BindBuffer(BufferTarget.ElementArrayBuffer, 0);

                    _cache[(tileX, tileY)] = new MeshEntry
                    {
                        Vao = vao,
                        Vbo = vbo,
                        Ibo = ibo,
                        IndexCount = indexCount,
                        VertexCount = vertexCount,
                    };

                    Console.WriteLine(
                        $"[WaterMesh] 로드 완료: tile_{tileX}_{tileY} " +
                        $"V={vertexCount}  I={indexCount}  활성셀={indexCount / 6}");
                }
            }
            catch (Exception e)
            {
                Console.WriteLine($"[WaterMesh] 로드 실패: tile_{tileX}_{tileY} — {e.Message}");
            }
        }

        // ── 타일 언로드 ──────────────────────────────────────
        private void UnloadTile(int tileX, int tileY)
        {
            if (!_cache.TryGetValue((tileX, tileY), out MeshEntry mesh)) return;

            Gl.DeleteVertexArrays(mesh.Vao);
            Gl.DeleteBuffers(mesh.Vbo);
            Gl.DeleteBuffers(mesh.Ibo);
            _cache.Remove((tileX, tileY));

            Console.WriteLine($"[WaterMesh] 언로드: tile_{tileX}_{tileY}");
        }

        // ── 메시 조회 (렌더러에서 호출) ─────────────────────
        /// <summary>
        /// 렌더 호출 예시:
        ///   if (TryGetMesh(tx, ty, out uint vao, out uint indexCount))
        ///   {
        ///       Gl.BindVertexArray(vao);
        ///       Gl.DrawElements(PrimitiveType.Triangles, (int)indexCount,
        ///           DrawElementsType.UnsignedInt, IntPtr.Zero);
        ///       Gl.BindVertexArray(0);
        ///   }
        /// </summary>
        public bool TryGetMesh(
            int tileX, int tileY,
            out uint vao, out uint indexCount)
        {
            if (_cache.TryGetValue((tileX, tileY), out MeshEntry mesh))
            {
                vao = mesh.Vao;
                indexCount = mesh.IndexCount;
                return true;
            }
            vao = indexCount = 0;
            return false;
        }

        // ── 유틸 ─────────────────────────────────────────────
        private void GetTileCoord(float worldX, float worldY, out int tileX, out int tileY)
        {
            int size = Constants.TERRAIN_TILE_SIZE;
            const float WORLD_POSITION_OFFSET = 0.0f; // ← TerrainStreamer와 동일하게 맞춤
            tileX = (int)Math.Floor((worldX + WORLD_POSITION_OFFSET) / size);
            tileY = (int)Math.Floor((worldY + WORLD_POSITION_OFFSET) / size);
        }

        private string GetTilePath(int tileX, int tileY)
            => Path.Combine(_basePath, $"tile_{tileX}_{tileY}_water_mesh.raw");

        public void Cleanup()
        {
            foreach (var key in new List<(int, int)>(_cache.Keys))
                UnloadTile(key.Item1, key.Item2);
        }
    }
}