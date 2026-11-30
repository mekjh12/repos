using Common;
using Common.Abstractions;
using OpenGL;
using System;
using Terrain.Loader2;
using Terrain.Streamer;

namespace Terrain
{
    /// <summary>
    /// HiZ 깊이 피라미드 생성을 위해 지형을 Depth only로 렌더하는 클래스.
    ///
    /// [렌더 레이어 구성 및 순서]
    ///   1) Low  3×3 ( 9타일) : LowStreamer 저해상도 먼저 렌더 → 깊이 베이스 확보
    ///   2) High 3×3 ( 9존)  : ZoneStreamer 고해상도로 덮어쓰기 → 근거리 정밀도 향상
    ///
    /// 저해상도(Low)가 항상 먼저 그려지므로, 고해상도 존이 아직 로드되지 않아도
    /// HiZ 버퍼에 유효한 깊이값이 존재한다.
    ///
    /// 각 좌표계:
    ///   Low  : Tile 좌표 (CurrentTileX/Y), 단위 = TERRAIN_TILE_SIZE_LOW
    ///   High : Zone 좌표 (CurrentZoneX/Y), 단위 = TERRAIN_ZONE_SIZE
    /// </summary>
    public class HiZBufferRenderer : IHiZDepthRenderer, IDisposable
    {
        // ===================================================================
        // 내부 전용 데이터 구조
        // ===================================================================
        private struct DrawData
        {
            public uint HeightMapTexId;
            public float MinX, MinY, MinZ;
            public float MaxX, MaxY, MaxZ;
        }

        private class RenderLayer
        {
            public uint VAO;
            public int IndexCount;
            public int Count;

            private readonly DrawData[] _items;

            public RenderLayer(int capacity) => _items = new DrawData[capacity];

            public ref DrawData this[int i] => ref _items[i];
        }

        // ===================================================================
        // 상수
        // ===================================================================
        private const int PATCH_VERTICES = 4;
        private const int HALF = 1;
        private const int ZONE_COUNT = (HALF * 2 + 1) * (HALF * 2 + 1); // 9

        // ===================================================================
        // 외부 의존
        // ===================================================================
        private readonly TerrainStreamingManager2 _streamingManager;
        private readonly TerrainDepthShader _shader;

        // ===================================================================
        // GPU 리소스 (외부 공유 VAO)
        // ===================================================================
        private readonly uint _vao;
        private readonly int _indexCount;

        // ===================================================================
        // 캐시 추적
        // ===================================================================
        private int _trackedZoneX = int.MinValue;
        private int _trackedZoneY = int.MinValue;
        private int _trackedTileX = int.MinValue;
        private int _trackedTileY = int.MinValue;

        private readonly RenderLayer _lowLayer;   // 저해상도 3×3 Tile
        private readonly RenderLayer _highLayer;  // 고해상도 3×3 Zone

        private bool _isCacheReady;

        private bool IsZoneChanged =>
            _streamingManager.CurrentZoneX != _trackedZoneX ||
            _streamingManager.CurrentZoneY != _trackedZoneY;

        private bool IsTileChanged =>
            _streamingManager.CurrentTileX != _trackedTileX ||
            _streamingManager.CurrentTileY != _trackedTileY;

        // ===================================================================
        // 생성자
        // ===================================================================
        public HiZBufferRenderer(string projectPath,
                                 TerrainStreamingManager2 streamingManager,
                                 uint vao,
                                 int indexCount)
        {
            _streamingManager = streamingManager;
            _shader = new TerrainDepthShader(projectPath);
            _vao = vao;
            _indexCount = indexCount;

            _lowLayer = new RenderLayer(ZONE_COUNT);
            _highLayer = new RenderLayer(ZONE_COUNT);
        }

        // ===================================================================
        // Update — 카메라 이동 시 각 레이어를 독립적으로 갱신
        // ===================================================================
        public void Update(Camera camera)
        {
            if (IsTileChanged)
            {
                _trackedTileX = _streamingManager.CurrentTileX;
                _trackedTileY = _streamingManager.CurrentTileY;
                RefreshLowCache();
                _isCacheReady = true;
            }

            if (IsZoneChanged)
            {
                _trackedZoneX = _streamingManager.CurrentZoneX;
                _trackedZoneY = _streamingManager.CurrentZoneY;
                RefreshHighCache();
            }
        }

        // ===================================================================
        // Render — 저해상도 먼저, 고해상도로 덮어쓰기
        // ===================================================================
        public void Render(float duration)
        {
            if (!_isCacheReady) return;

            //RenderDepthPass(_lowLayer);   // 1) 저해상도 베이스
            RenderDepthPass(_highLayer);  // 2) 고해상도 덮어쓰기 (필요 시 활성화)
        }

        // ===================================================================
        // 해제 — HiZPass.Dispose() 에서 호출된다
        // ===================================================================
        public void Dispose()
        {
            (_shader as IDisposable)?.Dispose();
        }

        // ===================================================================
        // 내부 — 저해상도 3×3 Tile 캐시 갱신
        //         API: GetElevTexture / GetTileAABB (Tile 좌표계)
        // ===================================================================
        private void RefreshLowCache()
        {
            _lowLayer.VAO = _vao;
            _lowLayer.IndexCount = _indexCount;
            _lowLayer.Count = 0;

            for (int dx = -HALF; dx <= HALF; dx++)
                for (int dy = -HALF; dy <= HALF; dy++)
                {
                    int tx = _streamingManager.CurrentTileX + dx;
                    int ty = _streamingManager.CurrentTileY + dy;

                    AABB3f aabb = _streamingManager.GetTileAABB(tx, ty);

                    ref DrawData d = ref _lowLayer[_lowLayer.Count++];
                    d.HeightMapTexId = _streamingManager.GetElevTexture(tx, ty);
                    d.MinX = aabb.Min.x; d.MinY = aabb.Min.y; d.MinZ = aabb.Min.z;
                    d.MaxX = aabb.Max.x; d.MaxY = aabb.Max.y; d.MaxZ = aabb.Max.z;
                }
        }

        // ===================================================================
        // 내부 — 고해상도 3×3 Zone 캐시 갱신
        //         API: GetZoneElevTexture / GetZoneAABB (Zone 좌표계)
        // ===================================================================
        private void RefreshHighCache()
        {
            _highLayer.VAO = _vao;
            _highLayer.IndexCount = _indexCount;
            _highLayer.Count = 0;

            for (int dx = -HALF; dx <= HALF; dx++)
            {
                for (int dy = -HALF; dy <= HALF; dy++)
                {
                    int zx = _streamingManager.CurrentZoneX + dx;
                    int zy = _streamingManager.CurrentZoneY + dy;

                    AABB3f aabb = _streamingManager.GetZoneAABB(zx, zy);

                    ref DrawData d = ref _highLayer[_highLayer.Count++];
                    d.HeightMapTexId = _streamingManager.GetZoneElevTexture(zx, zy);
                    d.MinX = aabb.Min.x; d.MinY = aabb.Min.y; d.MinZ = aabb.Min.z;
                    d.MaxX = aabb.Max.x; d.MaxY = aabb.Max.y; d.MaxZ = aabb.Max.z;
                }
            }
        }

        // ===================================================================
        // 내부 — GPU Depth Pass 실행
        // ===================================================================
        private void RenderDepthPass(RenderLayer layer)
        {
            if (layer.Count == 0) return;

            _shader.Bind();
            Gl.PatchParameter(PatchParameterName.PatchVertices, PATCH_VERTICES);

            // 테셀레이션 파라미터는 레이어 전체 공통 → 루프 밖에서 1회만 업로드
            _shader.LoadTessParams(
                Constants.HIZ_BUFFER_TESS_MIN,
                Constants.HIZ_BUFFER_TESS_MAX,
                Constants.HIZ_BUFFER_DIST_MIN,
                Constants.HIZ_BUFFER_DIST_MAX);

            Gl.BindVertexArray(layer.VAO);

            for (int i = 0; i < layer.Count; i++)
            {
                ref DrawData d = ref layer[i];
                if (d.HeightMapTexId == 0) continue;

                _shader.LoadWorldBounds(
                    d.MinX, d.MinY, d.MinZ,
                    d.MaxX, d.MaxY, d.MaxZ);

                _shader.LoadHeightMap(TextureUnit.Texture0, d.HeightMapTexId);

                Gl.DrawElements(PrimitiveType.Patches,
                                layer.IndexCount,
                                DrawElementsType.UnsignedInt,
                                IntPtr.Zero);
            }

            Gl.BindVertexArray(0);
            _shader.Unbind();
        }
    }
}