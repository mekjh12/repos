using Common;
using System;
using System.Collections.Generic;
using Terrain.Loader2;
using Terrain.Streamer;

namespace Terrain
{
    /// <summary>
    /// 7×7 슬라이딩 윈도우의 이동을 감지하고 진입·이탈 타일을 Stable/FadeIn/FadeOut으로 분류한다.<br/>
    /// 분류 결과를 바탕으로 AABB·높이맵 핸들·법선맵 핸들·SDF 핸들·TileState SSBO를
    /// <see cref="TerrainGPUCuller"/>에 업로드하고,<br/>
    /// 페이드 타이머를 관리해 FadeOut 완료 시 이탈 타일을 자동 해제한다.<br/>
    /// 부가 기능으로 높이맵 로드 완료 타일 기준의 최대 내접 사각형(히스토그램 알고리즘)을 탐색한다.
    /// </summary>
    public sealed class TerrainTileWindowUploader
    {
        // ────────────────────────────────────────────────────────────────────
        //  상수
        // ────────────────────────────────────────────────────────────────────

        private const int TILE_RADIUS = Constants.TILE_RADIUS;
        private const float FADE_DURATION = Constants.FADE_DURATION;

        private const int WINDOW_SIZE = TILE_RADIUS * 2 + 1;       // 7
        private const int TILE_COUNT = WINDOW_SIZE * WINDOW_SIZE;  // 49

        /// <summary>
        /// 업로드 배열 용량. 현재 윈도우 49개 + 페이드아웃 타일.
        /// 윈도우가 한 번에 크게 점프하면 이전 49개가 전부 페이드아웃이 될 수 있어
        /// 두 배로 잡는다.
        /// </summary>
        private const int MAX_UPLOAD_COUNT = TILE_COUNT * 2;        // 98

        private const int TILE_STATE_STABLE = 0;
        private const int TILE_STATE_FADE_IN = 1;
        private const int TILE_STATE_FADE_OUT = 2;

        // ────────────────────────────────────────────────────────────────────
        //  의존성
        // ────────────────────────────────────────────────────────────────────

        private readonly TerrainStreamingManager2 _streamingManager;
        private readonly TerrainGPUCuller _gpuCuller;

        // ────────────────────────────────────────────────────────────────────
        //  페이드 타이머
        // ────────────────────────────────────────────────────────────────────

        private float _time = 0f;
        private float _fadeStartTime = 0f;
        private bool _isFirstLoad = true;

        // ────────────────────────────────────────────────────────────────────
        //  재사용 버퍼 (GC 방지 — 매 업로드마다 새로 할당하지 않는다)
        // ────────────────────────────────────────────────────────────────────

        private readonly TerrainGPUCuller.AABB[] _aabbs = new TerrainGPUCuller.AABB[MAX_UPLOAD_COUNT];
        private readonly ulong[] _elevHandles = new ulong[MAX_UPLOAD_COUNT];
        private readonly ulong[] _normHandles = new ulong[MAX_UPLOAD_COUNT];
        private readonly ulong[] _sdfHandles = new ulong[MAX_UPLOAD_COUNT];  // R=강 G=강줄기 B=고속도로 A=도로
        private readonly int[] _tileStates = new int[MAX_UPLOAD_COUNT];
        private readonly ulong[] _waterHandles = new ulong[MAX_UPLOAD_COUNT];

        // 타일 집합 (Clear()로만 초기화)
        private HashSet<(int, int)> _prevTileSet = new HashSet<(int, int)>();
        private HashSet<(int, int)> _currentTileSet = new HashSet<(int, int)>();
        private readonly List<(int, int)> _fadeOutTiles = new List<(int, int)>();

        // ────────────────────────────────────────────────────────────────────
        //  공개 프로퍼티
        // ────────────────────────────────────────────────────────────────────

        public int CurrentTileX { get; private set; } = int.MinValue;
        public int CurrentTileY { get; private set; } = int.MinValue;

        /// <summary>7×7 윈도우 X축 최솟값 타일 좌표 — GPU SSBO 인덱스 기준점(MinTileX)으로 사용된다.</summary>
        public int MinTileX => CurrentTileX - TILE_RADIUS;

        /// <summary>7×7 윈도우 Y축 최솟값 타일 좌표 — GPU SSBO 인덱스 기준점(MinTileY)으로 사용된다.</summary>
        public int MinTileY => CurrentTileY - TILE_RADIUS;

        public float Time => _time;
        public float FadeStartTime => _fadeStartTime;
        public float FadeDuration => FADE_DURATION;
        public bool HasFadeOutTiles => _fadeOutTiles.Count > 0;

        // ────────────────────────────────────────────────────────────────────
        //  생성자
        // ────────────────────────────────────────────────────────────────────

        public TerrainTileWindowUploader(
            TerrainStreamingManager2 streamingManager,
            TerrainGPUCuller gpuCuller)
        {
            _streamingManager = streamingManager;
            _gpuCuller = gpuCuller;
        }

        // ────────────────────────────────────────────────────────────────────
        //  공개 메서드
        // ────────────────────────────────────────────────────────────────────

        /// <summary>매 프레임 경과 시간을 누적한다.</summary>
        public float Tick(float duration) => _time += duration;

        /// <summary>
        /// 스트리밍 매니저의 현재 타일 좌표를 읽어 갱신한다.
        /// </summary>
        /// <returns>이전 프레임과 타일 좌표가 달라졌으면 true.</returns>
        public bool UpdateTileCoords()
        {
            int tileX = _streamingManager.CurrentTileX;
            int tileY = _streamingManager.CurrentTileY;

            bool changed = tileX != CurrentTileX || tileY != CurrentTileY;
            CurrentTileX = tileX;
            CurrentTileY = tileY;
            return changed;
        }

        /// <summary>
        /// 슬롯 배치·페이드 상태는 그대로 두고 SDF 핸들만 다시 읽어 바뀌었으면 올린다.
        /// 슬롯 순서는 UploadAabbs와 동일(윈도우 49개 → _fadeOutTiles 순).
        /// </summary>
        public void RefreshSdfHandles()
        {
            bool changed = false;
            int idx = 0;

            for (int dy = -TILE_RADIUS; dy <= TILE_RADIUS; dy++)
                for (int dx = -TILE_RADIUS; dx <= TILE_RADIUS; dx++)
                    changed |= RefreshSdf(CurrentTileX + dx, CurrentTileY + dy, idx++);

            foreach (var key in _fadeOutTiles)
            {
                if (idx >= MAX_UPLOAD_COUNT) break;
                changed |= RefreshSdf(key.Item1, key.Item2, idx++);
            }

            if (changed) _gpuCuller.UploadSdfMapHandles(_sdfHandles, idx);
        }

        private bool RefreshSdf(int tx, int ty, int i)
        {
            ulong h = _streamingManager.GetSdfHandle(tx, ty);
            if (h == _sdfHandles[i]) return false;
            _sdfHandles[i] = h;
            return true;
        }

        /// <summary>페이드아웃 타일이 존재하고 지속 시간이 끝났으면 true.</summary>
        public bool IsFadeOutFinished()
            => _fadeOutTiles.Count > 0 && _time - _fadeStartTime >= FADE_DURATION;

        /// <summary>
        /// 현재 윈도우의 AABB와 텍스처 핸들을 GPU에 업로드한다.
        ///
        /// 핸들이 0인 타일은 아직 로드되지 않은 것이며, 셰이더가 그 값을 보고
        /// 샘플링을 건너뛴다. 따라서 미로드 타일을 걸러낼 필요는 없다.
        /// </summary>
        /// <param name="isWindowChange">
        /// true  = 타일 윈도우가 이동한 직후 (페이드인/아웃 계산 포함)<br/>
        /// false = 단순 재업로드 (페이드아웃 완료 후 49개만 다시 올릴 때)
        /// </param>
        public void UploadAabbs(bool isWindowChange = true)
        {
            // 1. 현재 윈도우 타일 집합 구성
            _currentTileSet.Clear();
            for (int dy = -TILE_RADIUS; dy <= TILE_RADIUS; dy++)
                for (int dx = -TILE_RADIUS; dx <= TILE_RADIUS; dx++)
                    _currentTileSet.Add((CurrentTileX + dx, CurrentTileY + dy));

            // 2. 페이드아웃 대상 수집 (이전 윈도우에만 있던 타일)
            _fadeOutTiles.Clear();
            if (isWindowChange && !_isFirstLoad)
                foreach (var key in _prevTileSet)
                    if (!_currentTileSet.Contains(key))
                        _fadeOutTiles.Add(key);

            // 3. 현재 윈도우 타일 기록 (Stable=0 / FadeIn=1)
            int idx = 0;
            for (int dy = -TILE_RADIUS; dy <= TILE_RADIUS; dy++)
                for (int dx = -TILE_RADIUS; dx <= TILE_RADIUS; dx++)
                {
                    var key = (CurrentTileX + dx, CurrentTileY + dy);
                    bool isNew = isWindowChange && !_isFirstLoad && !_prevTileSet.Contains(key);
                    WriteTile(key.Item1, key.Item2,
                              isNew ? TILE_STATE_FADE_IN : TILE_STATE_STABLE, idx++);
                }

            // 4. 페이드아웃 타일 기록 (FadeOut=2)
            foreach (var key in _fadeOutTiles)
            {
                if (idx >= MAX_UPLOAD_COUNT) break;   // 용량 초과분은 버린다
                WriteTile(key.Item1, key.Item2, TILE_STATE_FADE_OUT, idx++);
            }

            // 5. GPU 버퍼 업로드
            _gpuCuller.SetData(_aabbs, idx);
            _gpuCuller.Upload();
            _gpuCuller.UploadHeightMapHandles(_elevHandles, idx);
            _gpuCuller.UploadNormalMapHandles(_normHandles, idx);
            _gpuCuller.UploadSdfMapHandles(_sdfHandles, idx);    // binding=6  R=강 G=강줄기 B=고속도로 A=도로
            _gpuCuller.UploadWaterMapHandles(_waterHandles, idx);
            _gpuCuller.UploadTileStates(_tileStates, idx);

            if (!isWindowChange) return;

            // 6. 타일 집합 스왑 및 페이드 타이머 갱신
            (_prevTileSet, _currentTileSet) = (_currentTileSet, _prevTileSet);

            if (_isFirstLoad) _isFirstLoad = false;
            else _fadeStartTime = _time;
        }

        /// <summary>
        /// 한 타일의 AABB와 핸들들을 업로드 버퍼의 i번 슬롯에 기록한다.
        /// 여기서 정한 슬롯 순서가 셰이더의 tileIdx 와 1:1로 대응한다.
        /// </summary>
        private void WriteTile(int tileX, int tileY, int state, int i)
        {
            ulong elevHandle = _streamingManager.GetElevHandle(tileX, tileY);
            AABB3f aabb = _streamingManager.GetTileAABB(tileX, tileY);

            _aabbs[i] = new TerrainGPUCuller.AABB(
                aabb.Min, aabb.Max,
                heightMapIndex: elevHandle != 0 ? i : -1,
                tileX: tileX,
                tileY: tileY);

            _elevHandles[i] = elevHandle;
            _normHandles[i] = _streamingManager.GetNormalHandle(tileX, tileY);
            _sdfHandles[i] = _streamingManager.GetSdfHandle(tileX, tileY);
            _waterHandles[i] = _streamingManager.MidWaterTileStreamer.GetWaterHandle(tileX, tileY);
            _tileStates[i] = state;
        }

        // ────────────────────────────────────────────────────────────────────
        //  최대 내접 로드 사각형
        // ────────────────────────────────────────────────────────────────────

        /// <summary>
        /// 7×7 윈도우 안에서 높이맵이 정상 로드된 타일들로 이루어진
        /// 가장 큰 축-정렬 내접 사각형을 구한다.
        /// 반환 좌표는 타일 절대 좌표이며 MaxX/Y는 exclusive.
        /// </summary>
        public bool TryGetLargestLoadedRect(
            out int bestMinX, out int bestMinY,
            out int bestMaxX, out int bestMaxY)
        {
            const int D = WINDOW_SIZE;  // 7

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

                LargestRectInHistogram(
                    heights, D, row,
                    ref bestArea,
                    ref bestMinX, ref bestMinY,
                    ref bestMaxX, ref bestMaxY);
            }

            if (bestArea == 0) return false;

            // 3. 타일 절대 좌표로 변환
            bestMinX += MinTileX;
            bestMaxX += MinTileX;
            bestMinY += MinTileY;
            bestMaxY += MinTileY;
            return true;
        }

        // ────────────────────────────────────────────────────────────────────
        //  비공개 헬퍼
        // ────────────────────────────────────────────────────────────────────


        /// <summary>
        /// 단일 행의 히스토그램에서 최대 직사각형을 탐색한다.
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
                int h = i == D ? 0 : heights[i];

                while (top >= 0 && heights[stackIdx[top]] > h)
                {
                    int height = heights[stackIdx[top--]];
                    int left = top < 0 ? 0 : stackIdx[top] + 1;
                    int area = height * (i - left);

                    if (area > bestArea)
                    {
                        bestArea = area;
                        bestMinX = left;
                        bestMaxX = i;              // exclusive
                        bestMaxY = bottomRow + 1;  // exclusive
                        bestMinY = bestMaxY - height;
                    }
                }

                if (top < 0 || heights[stackIdx[top]] <= h)
                    stackIdx[++top] = i;
            }
        }
    }
}