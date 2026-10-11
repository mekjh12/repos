using Common;
using Common.Abstractions;
using OpenGL;
using Shader;
using System;
using static Terrain.Loader2.RegionFeatureStreamer;

namespace Terrain
{
    public partial class TerrainRenderer2 : IDebugable
    {
        private TileGridDebugShader _tileGridDebugShader;
        private AABBBoxShader _boxShader;
        private uint _debugQuadVao = 0;
        private const int TILE_RADIUS = Constants.TILE_RADIUS;

        public bool ShowNormals { get; set; } = false;
        public float NormalLength { get; set; } = 0.3f;

        public void InitializeDebug()
        {
            _debugQuadVao = CreateFullscreenQuadVao();
            _tileGridDebugShader = new TileGridDebugShader(StrRes.PROJECT_PATH);
            _boxShader = new AABBBoxShader(StrRes.PROJECT_PATH);
        }

        private void zDEBUG_DrawRegionFeatureGrid(int x, int y, int w, int h, float px, float py)
        {
            var streamer = _streamingManager.RegionFeatureStreamer;
            if (streamer == null || _tileGridDebugShader == null) return;

            const int N = 9;
            const int HALF = N / 2;  // 4

            // 현재 플레이어가 속한 리전 좌표
            _streamingManager.GetRegionCoord(px, py, out int crx, out int cry);

            int[] cellColors = new int[N * N];

            for (int dy = -HALF; dy <= HALF; dy++)
            {
                for (int dx = -HALF; dx <= HALF; dx++)
                {
                    int col = dx + HALF;
                    int row = dy + HALF;
                    int flat = row * N + col;

                    int rx = crx + dx;
                    int ry = cry + dy;

                    // 현재 플레이어 리전 — 강조
                    if (dx == 0 && dy == 0)
                    {
                        cellColors[flat] = 1;   // 파랑 — 현재 위치
                        continue;
                    }

                    switch (streamer.GetState(rx, ry))
                    {
                        case RegionLoadState.Cached: cellColors[flat] = 14; break;  // 초록 — 캐시됨
                        case RegionLoadState.Pending: cellColors[flat] = 2; break;  // 주황 — 로드 중
                        case RegionLoadState.Retired: cellColors[flat] = 13; break;  // 노랑 — Retired
                        default: cellColors[flat] = 8; break;  // 회색 — 없음
                    }
                }
            }

            _tileGridDebugShader.Bind();
            _tileGridDebugShader.LoadGrid(x, y, w, h, N);
            _tileGridDebugShader.LoadCellColors(cellColors, N * N);

            Gl.Disable(EnableCap.DepthTest);
            Gl.Enable(EnableCap.Blend);
            Gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);

            Gl.BindVertexArray(_debugQuadVao);
            Gl.DrawElements(PrimitiveType.Triangles, 6, DrawElementsType.UnsignedInt, IntPtr.Zero);
            Gl.BindVertexArray(0);

            Gl.Disable(EnableCap.Blend);
            Gl.Enable(EnableCap.DepthTest);
            _tileGridDebugShader.Unbind();
        }

        private void zDEBUG_DrawZoneGrid( int x, int y, int w, int h)
        {
            int cx = _streamingManager.CurrentZoneX;
            int cy = _streamingManager.CurrentZoneY;
            var streamer = _streamingManager.ZoneStreamer;

            const int N = 15;
            int[] cellColors = new int[N * N];

            int Radius = N / 2; // 5
            for (int dy = -Radius; dy <= Radius; dy++)
            {
                for (int dx = -Radius; dx <= Radius; dx++)
                {
                    int col = dx + Radius;
                    int row = dy + Radius;
                    int flatIdx = row * N + col;

                    int zx = cx + dx;
                    int zy = cy + dy;

                    ulong elevHandle = _streamingManager.GetZoneElevHandle(zx, zy);

                    if (elevHandle == 0)
                    {
                        cellColors[flatIdx] = streamer.IsPending(zx, zy)
                            ? 2   // 주황 — 로드 중
                            : 15;  // 투명 — 없음
                    }
                    else
                    {
                        AABB3f aabb = _streamingManager.GetZoneAABB(zx, zy);
                        bool inFrustum = aabb.IsVisibleInFrustum(_frustumPlanes);
                        int maxDist = System.Math.Max(
                                               System.Math.Abs(dx),
                                               System.Math.Abs(dy));

                        if (maxDist <= 1)
                            cellColors[flatIdx] = 1;   // 파랑 — Critical
                        else if (inFrustum)
                            cellColors[flatIdx] = 13;  // 노랑 — 로드 완료 + 가시
                        else
                            cellColors[flatIdx] = 12;  // 어둠 — 로드 완료 + 비가시
                    }
                }
            }

            // w, h, x, y 를 직접 사용
            // x, y = 좌하단 픽셀 좌표
            // w, h = 그리드 전체 픽셀 크기
             _tileGridDebugShader.Bind();
            _tileGridDebugShader.LoadGrid(x, y, w, h, N);
            _tileGridDebugShader.LoadCellColors(cellColors, N * N);

            Gl.BindVertexArray(_debugQuadVao);
            Gl.DrawElements(PrimitiveType.Triangles, _indexCount,
                DrawElementsType.UnsignedInt, IntPtr.Zero);
            Gl.BindVertexArray(0);

            _tileGridDebugShader.Unbind();
        }

        /// <summary>
        ///   0 = 체커보드        : 테셀레이션 UV 확인<br/>
        ///   1 = 패치 거칠기     : TCS subPatchCurvature<br/>
        ///   2 = 법선맵 원본 RGB : 마젠타면 핸들 미장착<br/>
        ///   3 = 법선맵 디코딩   : 평지가 푸르면(+Z) 정상<br/>
        ///   4 = 피처맵 디코딩   : 강=파랑, 도로=종류별 색<br/>
        ///   5 = 타일 인덱스     : 타일 경계 확인<br/>
        ///   6 = Lit            : 실제 법선 + 중간 회색 → 디퍼드 라이팅 검증<br/>
        ///   7 = Normal         : 실제 지형 렌더링 (기본값)<br/>
        /// </summary>
        public void NextDebugMode(int setMode = -1)
        {
            int mode = ((int)_gpuCuller.DebugMode + 1) % 8;

            if (setMode >= 0 && setMode <= 6)
                mode = ((int)_gpuCuller.DebugMode != 7) ? 7 : setMode;

            string[] labels =
            {
                "체커보드        : 테셀레이션 UV 확인",
                "패치 거칠기     : TCS subPatchCurvature",
                "법선맵 원본 RGB : 마젠타면 핸들 미장착",
                "법선맵 디코딩   : 평지가 푸르면(+Z) 정상",
                "피처맵 디코딩   : 강=파랑, 도로=종류별 색",
                "타일 인덱스     : 타일 경계 확인",
                "Lit            : 실제 법선 + 중간 회색 → 디퍼드 라이팅 검증",
                "Normal         : 실제 지형 렌더링 (기본값)",
            };
            Console.WriteLine(labels[mode]);
            _gpuCuller.DebugMode = (TerrainRenderShader.DebugMode)mode;
        }

        public void SetDebugMode(TerrainRenderShader.DebugMode mode)
        {
            _gpuCuller.DebugMode = mode;
        }


        private uint CreateFullscreenQuadVao()
        {
            float[] vertices = {
                -1f, -1f,  0f, 0f,
                 1f, -1f,  1f, 0f,
                 1f,  1f,  1f, 1f,
                -1f,  1f,  0f, 1f,
            };
            uint[] indices = { 0, 1, 2, 2, 3, 0 };

            uint vao = Gl.GenVertexArray();
            uint vbo = Gl.GenBuffer();
            uint ibo = Gl.GenBuffer();

            Gl.BindVertexArray(vao);

            Gl.BindBuffer(BufferTarget.ArrayBuffer, vbo);
            Gl.BufferData(BufferTarget.ArrayBuffer,
                (uint)(vertices.Length * sizeof(float)),
                vertices, BufferUsage.StaticDraw);

            Gl.BindBuffer(BufferTarget.ElementArrayBuffer, ibo);
            Gl.BufferData(BufferTarget.ElementArrayBuffer,
                (uint)(indices.Length * sizeof(uint)),
                indices, BufferUsage.StaticDraw);

            Gl.EnableVertexAttribArray(0);
            Gl.VertexAttribPointer(0, 2, VertexAttribType.Float, false,
                4 * sizeof(float), IntPtr.Zero);

            Gl.EnableVertexAttribArray(1);
            Gl.VertexAttribPointer(1, 2, VertexAttribType.Float, false,
                4 * sizeof(float), (IntPtr)(2 * sizeof(float)));

            Gl.BindVertexArray(0);
            return vao;
        }

        // ── GPU readback 캐시 ─────────────────────────────────────────
        private int _debugReadbackFrame = 0;
        private const int DEBUG_READBACK_INTERVAL = 10;
        private uint[] _cachedVisibleIndices;
        private int _cachedVisibleCount = 0;
        private int[] _cellColorScratch = new int[256];

        /// <summary>GPU 컬링 통과 타일을 격자로 시각화합니다.</summary>
        public void zDEBUG_RenderGpuCulledTileGrid(int w, int h)
        {
            if (_gpuCuller == null || _tileGridDebugShader == null) return;

            int originX = _streamingManager.CurrentTileX;
            int originY = _streamingManager.CurrentTileY;
            int n = _streamingManager.LowTileRadius * 2 + 1;
            int totalCells = n * n;

            if (_cellColorScratch.Length < totalCells)
                _cellColorScratch = new int[totalCells];

            Array.Clear(_cellColorScratch, 0, totalCells);

            // ── 1단계: 전체 슬롯을 순회하며 로딩 상태 표시 ──
            for (int dy = -TILE_RADIUS; dy <= TILE_RADIUS; dy++)
                for (int dx = -TILE_RADIUS; dx <= TILE_RADIUS; dx++)
                {
                    int flat = ToFlat(originX + dx, originY + dy, originX, originY, n);
                    if (flat < 0 || flat >= totalCells) continue;

                    ulong handle = _streamingManager.GetElevHandle(originX + dx, originY + dy);
                    _cellColorScratch[flat] = handle != 0 ? 15 : 8; // 15=회색(로드됨+컬링), 8=어두운회색(미로드)
                }

            // ── 2단계: GPU readback으로 통과 타일만 초록으로 덮어씀 ──
            if (++_debugReadbackFrame >= DEBUG_READBACK_INTERVAL)
            {
                _debugReadbackFrame = 0;
                _cachedVisibleCount = _gpuCuller._zDEBUG_ReadBackVisibleIndices(out _cachedVisibleIndices);
            }

            if (_cachedVisibleIndices != null)
            {
                for (int vi = 0; vi < _cachedVisibleCount; vi++)
                {
                    int gpuIdx = (int)_cachedVisibleIndices[vi];
                    int dx = gpuIdx % n - TILE_RADIUS;
                    int dy = gpuIdx / n - TILE_RADIUS;
                    int flat = ToFlat(originX + dx, originY + dy, originX, originY, n);
                    if (flat >= 0 && flat < totalCells)
                        _cellColorScratch[flat] = 14; // 초록: 컬링 통과(보여짐)
                }
            }

            float cellPx = w * 0.05f / n;
            float widthPx = cellPx * n;
            float startX = w * 0.94f - widthPx / 2f;
            float startY = h * 0.94f - widthPx / 2f;

            _tileGridDebugShader.Bind();
            _tileGridDebugShader.LoadGrid(startX, startY, widthPx, widthPx, n);
            _tileGridDebugShader.LoadCellColors(_cellColorScratch, totalCells);

            Gl.Disable(EnableCap.DepthTest);
            Gl.Enable(EnableCap.Blend);
            Gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);

            Gl.BindVertexArray(_debugQuadVao);
            Gl.DrawElements(PrimitiveType.Triangles, 6, DrawElementsType.UnsignedInt, IntPtr.Zero);
            Gl.BindVertexArray(0);

            Gl.Disable(EnableCap.Blend);
            Gl.Enable(EnableCap.DepthTest);
            _tileGridDebugShader.Unbind();
        }

        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private static int ToFlat(int cx, int cy, int originX, int originY, int n)
        {
            int col = cx - (originX - n / 2);
            int row = cy - (originY - n / 2);
            return row * n + col;
        }
    }
}