using Common;
using Geometry;
using System;
using System.Collections.Generic;
using Terrain.Loader2;

namespace Terrain
{
    /// <summary>
    /// 7×7 타일 윈도우의 집합 관리, GPU AABB 업로드(페이드인/아웃 포함),
    /// 로드된 타일 중 최대 내접 사각형 탐색을 담당한다.
    /// </summary>
    public sealed class TerrainTileManager
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const int TILE_RADIUS = Constants.TILE_RADIUS;
        private const float FADE_DURATION = Constants.FADE_DURATION;

        // ── 의존성 ───────────────────────────────────────────────────
        private readonly TerrainStreamingManager2 _streamingManager;
        private readonly TerrainGPUCuller _gpuCuller;

        // ── 페이드 타이머 ────────────────────────────────────────────
        private float _time = 0f;
        private float _fadeStartTime = 0f;
        private bool _isFirstLoad = true;

        // ── 타일 집합 (GC 방지용 재사용 버퍼 — Clear()로만 초기화) ──
        private HashSet<(int, int)> _prevTileSet = new HashSet<(int, int)>();
        private HashSet<(int, int)> _currentTileSet = new HashSet<(int, int)>();
        private readonly List<(int, int)> _fadeOutTiles = new List<(int, int)>();

        // ── 현재 타일 좌표 (UpdateTileCoords 시 갱신) ───────────────
        public int CurrentTileX { get; private set; } = int.MinValue;
        public int CurrentTileY { get; private set; } = int.MinValue;

        // ── 윈도우 좌하단 타일 좌표 (컬링 디스패치용) ────────────────
        public int MinTileX => CurrentTileX - TILE_RADIUS;
        public int MinTileY => CurrentTileY - TILE_RADIUS;

        // ── 페이드 상태 공개 ─────────────────────────────────────────
        public float Time => _time;
        public float FadeStartTime => _fadeStartTime;
        public float FadeDuration => FADE_DURATION;
        public bool HasFadeOutTiles => _fadeOutTiles.Count > 0;

        // ── 생성자 ───────────────────────────────────────────────────
        public TerrainTileManager(
            TerrainStreamingManager2 streamingManager,
            TerrainGPUCuller gpuCuller)
        {
            _streamingManager = streamingManager;
            _gpuCuller = gpuCuller;
        }

        // ── 매 프레임 시간 누적 ──────────────────────────────────────
        public void Tick(float duration)
        {
            _time += duration;
        }

        // ── 타일 좌표 갱신 ───────────────────────────────────────────
        /// <summary>
        /// 스트리밍 매니저의 현재 타일 좌표를 읽어 갱신한다.
        /// </summary>
        /// <returns>이전 프레임과 타일 좌표가 달라졌으면 true.</returns>
        public bool UpdateTileCoords()
        {
            int tileX = _streamingManager.CurrentTileX;
            int tileY = _streamingManager.CurrentTileY;

            bool changed = (tileX != CurrentTileX || tileY != CurrentTileY);

            CurrentTileX = tileX;
            CurrentTileY = tileY;
            return changed;
        }

        // ── 페이드아웃 완료 여부 ─────────────────────────────────────
        public bool IsFadeOutFinished()
            => _fadeOutTiles.Count > 0 && _time - _fadeStartTime >= FADE_DURATION;

        // ── 페이드 파라미터 전달 ─────────────────────────────────────
        /// <summary>렌더 직전 컬러 셰이더에 페이드 타이밍과 원거리 텍스처 핸들을 전달한다.</summary>
        public void ApplyFadeParams(ulong farHandle, ulong farNormalHandle)
            => _gpuCuller.SetFadeParams(_time, _fadeStartTime, FADE_DURATION, farHandle, farNormalHandle);

        // ── AABB 업로드 ──────────────────────────────────────────────
        /// <param name="isWindowChange">
        /// true  = 타일 윈도우가 이동한 직후 (페이드인/아웃 계산 포함)<br/>
        /// false = 단순 재업로드 (페이드아웃 완료 후 49개만 다시 올릴 때)
        /// </param>
        public void UploadAabbs(bool isWindowChange = true)
        {
            const int COUNT = (TILE_RADIUS * 2 + 1) * (TILE_RADIUS * 2 + 1); // 7×7 = 49

            // ── 1. 현재 윈도우 타일 집합 ────────────────────────────
            _currentTileSet.Clear();
            for (int dy = -TILE_RADIUS; dy <= TILE_RADIUS; dy++)
                for (int dx = -TILE_RADIUS; dx <= TILE_RADIUS; dx++)
                    _currentTileSet.Add((CurrentTileX + dx, CurrentTileY + dy));

            // ── 2. 페이드아웃 대상 수집 (이전 윈도우에만 있던 타일) ──
            _fadeOutTiles.Clear();
            if (isWindowChange && !_isFirstLoad)
                foreach (var key in _prevTileSet)
                    if (!_currentTileSet.Contains(key))
                        _fadeOutTiles.Add(key);

            // ── 3. GPU 업로드 배열 할당 ──────────────────────────────
            int total = COUNT + _fadeOutTiles.Count;
            var aabbs = new TerrainGPUCuller.AABB[total];
            var elevHandles = new ulong[total];
            var normHandles = new ulong[total];
            var tileStates = new int[total];

            // ── 4. 타일 1개 기록 헬퍼 ───────────────────────────────
            int idx = 0;
            void AddTile(int tileX, int tileY, int state)
            {
                ulong elevHandle = _streamingManager.GetElevHandle(tileX, tileY);
                AABB3f aabb = _streamingManager.GetTileAABB(tileX, tileY);

                aabbs[idx] = new TerrainGPUCuller.AABB(
                    aabb.Min, aabb.Max,
                    heightMapIndex: elevHandle != 0 ? idx : -1,
                    tileX: tileX, tileY: tileY);

                elevHandles[idx] = elevHandle;
                normHandles[idx] = _streamingManager.GetNormalHandle(tileX, tileY);
                tileStates[idx] = state;
                idx++;
            }

            // ── 5. 현재 윈도우 타일 (state 0=유지, 1=페이드인) ──────
            for (int dy = -TILE_RADIUS; dy <= TILE_RADIUS; dy++)
            {
                for (int dx = -TILE_RADIUS; dx <= TILE_RADIUS; dx++)
                {
                    var key = (CurrentTileX + dx, CurrentTileY + dy);
                    bool isNew = isWindowChange && !_isFirstLoad && !_prevTileSet.Contains(key);
                    AddTile(key.Item1, key.Item2, isNew ? 1 : 0);
                }
            }

            // ── 6. 페이드아웃 타일 (state 2) ─────────────────────────
            foreach (var key in _fadeOutTiles)
                AddTile(key.Item1, key.Item2, 2);

            // ── 7. GPU 버퍼 업로드 ───────────────────────────────────
            _gpuCuller.SetData(aabbs, idx);
            _gpuCuller.Upload();
            _gpuCuller.UploadHeightMapHandles(elevHandles, idx);   // 바인딩 4
            _gpuCuller.UploadNormalMapHandles(normHandles, idx);   // 바인딩 5
            _gpuCuller.UploadTileStates(tileStates, idx);          // 바인딩 10

            // ── 8. 단순 재업로드면 상태 갱신 없이 종료 ───────────────
            if (!isWindowChange) return;

            // ── 9. 타일 집합 스왑 ────────────────────────────────────
            (_prevTileSet, _currentTileSet) = (_currentTileSet, _prevTileSet);

            // ── 10. 페이드 타이머 ────────────────────────────────────
            if (_isFirstLoad) _isFirstLoad = false;
            else _fadeStartTime = _time;
        }

        // ── 최대 내접 로드 사각형 ────────────────────────────────────
        /// <summary>
        /// 7×7 윈도우 안에서 높이맵이 정상 로드된 타일들로 이루어진
        /// 가장 큰 축-정렬 내접 사각형을 구한다.
        /// 반환 좌표는 타일 절대 좌표이며 MaxX/Y는 exclusive.
        /// </summary>
        public bool TryGetLargestLoadedRect(
            out int bestMinX, out int bestMinY,
            out int bestMaxX, out int bestMaxY)
        {
            const int D = TILE_RADIUS * 2 + 1; // 7

            // 1. 7×7 로드 상태 비트맵
            Span<int> grid = stackalloc int[D * D];
            for (int dy = 0; dy < D; dy++)
                for (int dx = 0; dx < D; dx++)
                {
                    int tx = MinTileX + dx;
                    int ty = MinTileY + dy;
                    grid[dy * D + dx] = _streamingManager.GetElevHandle(tx, ty) != 0 ? 1 : 0;
                }

            // 2. 히스토그램 기반 최대 사각형 탐색
            Span<int> heights = stackalloc int[D];
            heights.Clear();

            int bestArea = 0;
            bestMinX = bestMinY = bestMaxX = bestMaxY = 0;

            for (int row = 0; row < D; row++)
            {
                for (int col = 0; col < D; col++)
                    heights[col] = grid[row * D + col] == 1 ? heights[col] + 1 : 0;

                LargestRectInHistogram(heights, D, row,
                    ref bestArea,
                    ref bestMinX, ref bestMinY,
                    ref bestMaxX, ref bestMaxY);
            }

            if (bestArea == 0) return false;

            // 타일 절대 좌표로 변환
            bestMinX += MinTileX;
            bestMaxX += MinTileX;
            bestMinY += MinTileY;
            bestMaxY += MinTileY;
            return true;
        }

        /// <summary>
        /// 단일 행의 히스토그램에서 최대 직사각형을 스택 없이 탐색한다.
        /// (GC 없음 — stackalloc 사용)
        /// </summary>
        private static void LargestRectInHistogram(
            Span<int> heights, int D, int bottomRow,
            ref int bestArea,
            ref int bestMinX, ref int bestMinY,
            ref int bestMaxX, ref int bestMaxY)
        {
            Span<int> stackIdx = stackalloc int[D + 1];
            int top = -1;

            for (int i = 0; i <= D; i++)
            {
                int h = (i == D) ? 0 : heights[i];

                while (top >= 0 && heights[stackIdx[top]] > h)
                {
                    int height = heights[stackIdx[top--]];
                    int left = top < 0 ? 0 : stackIdx[top] + 1;
                    int area = height * (i - left);

                    if (area > bestArea)
                    {
                        bestArea = area;
                        bestMinX = left;
                        bestMaxX = i;                  // exclusive
                        bestMaxY = bottomRow + 1;      // exclusive
                        bestMinY = bestMaxY - height;
                    }
                }

                if (top < 0 || heights[stackIdx[top]] <= h)
                    stackIdx[++top] = i;
            }
        }
    }
}