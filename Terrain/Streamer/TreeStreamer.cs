using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace Terrain.Streamer
{
    /// <summary>
    /// 근거리 나무 타일 스트리머 (1단계: CPU 로드 + 콘솔 출력, GPU 업로드 없음).
    ///
    /// near_trees.pack (v2 가변 길이) → 백그라운드 읽기/파싱 → 메인 스레드에서 캐시 등록.
    /// 타일 좌표 = floor(world / worldTileSize) → ZoneStreamer 와 같은 키 (hgx, hgy).
    ///
    /// ┌ 반경 / 우선순위 (Chebyshev) ──────────────┐
    /// │ ≤1 Critical (3×3) · 2 High (5×5) · 3 Normal (7×7) │
    /// └────────────────────────────────────────────┘
    ///
    /// · pack 에 없는 타일 = 나무 없음 → 요청하지 않고 "준비 완료"로 센다.
    /// · 은퇴/TTL/페이드는 AsyncTileStreamerBase 를 그대로 쓴다.
    /// · GPU 단계에서는 ReleaseGpu / DrainUploadQueue 에 슬롯 할당·해제만 추가하면 된다.
    /// </summary>
    public sealed partial class TreeStreamer : AsyncTileStreamerBase<TreeTile>
    {
        // ── 반경 ─────────────────────────────────────────────────────
        public const int RADIUS_CRITICAL = 1;
        public const int RADIUS_HIGH = 2;
        public const int RADIUS_NORMAL = 3;

        private const int PRIORITY_COUNT = 3;
        private static readonly string[] PriorityName = { "Critical", "High", "Normal" };

        // ── 기반 클래스 설정 ─────────────────────────────────────────
        protected override int MaxRadius => RADIUS_NORMAL;
        protected override float RetireTtl => 3.0f;
        protected override float RetireMinAge => 0.5f;
        protected override int MaxRetiredCount => 14;   // 두 줄 정도

        // ── 로그 수준 ────────────────────────────────────────────────
        /// <summary>0: 끔 · 1: 요약 · 2: 타일별 · 3: 타일별 + 샘플 나무</summary>
        public int LogLevel { get; set; } = 2;

        // ── 백그라운드 결과 ──────────────────────────────────────────
        private sealed class LoadResult
        {
            public int Tx;
            public int Ty;
            public int Priority;
            public TreeTile Tile;      // 성공 시
            public string Error;       // 실패 시
            public int Bytes;
            public double Ms;
        }

        // ── 큐 / 스레드 ──────────────────────────────────────────────
        private readonly ConcurrentQueue<(int, int)>[] _requestQueues;
        private readonly ConcurrentQueue<LoadResult> _resultQueue = new ConcurrentQueue<LoadResult>();
        private readonly AutoResetEvent _wake = new AutoResetEvent(false);
        private readonly Thread _worker;
        private readonly float _worldTileSizeF;

        // ── 실패 타일 (손상 데이터 등) — 다시 요청하지 않고 준비 판정에서 제외 ──
        private readonly HashSet<(int, int)> _failedKeys = new HashSet<(int, int)>();

        // ── 통계 ─────────────────────────────────────────────────────
        private int _loadedCount;
        private int _failedCount;
        private int _discardedCount;

        public int LoadedCount => _loadedCount;
        public int FailedCount => _failedCount;

        // ── 생성자 ───────────────────────────────────────────────────
        public TreeStreamer(string basePath, int worldTileSize, TilePackReader packReader)
            : base(basePath, worldTileSize, packReader)
        {
            _worldTileSizeF = worldTileSize;

            _requestQueues = new ConcurrentQueue<(int, int)>[PRIORITY_COUNT];
            for (int i = 0; i < PRIORITY_COUNT; i++)
                _requestQueues[i] = new ConcurrentQueue<(int, int)>();

            if (packReader == null)
            {
                Console.WriteLine("[Tree] pack 없음 — 나무 없이 동작합니다.");
            }
            else
            {
                Console.WriteLine(
                    $"[Tree] pack 열림: v{packReader.Version}" +
                    $"{(packReader.IsVariableLength ? "(가변)" : "(고정)")}" +
                    $"  타일 {packReader.TileCount}개  최대 {packReader.TileBytes}B");
                if (!packReader.IsVariableLength)
                    Console.WriteLine("[Tree] ⚠ 고정 길이(v1) pack 입니다. RawVar(v2)로 다시 만드세요.");
            }

            _worker = new Thread(WorkerLoop)
            {
                IsBackground = true,
                Name = "TreeStreamer.BG",
            };
            _worker.Start();
        }

        // ── 공개 API ─────────────────────────────────────────────────

        /// <summary>
        /// 활성 범위(7×7) 안에서 pack 에 존재하는 타일이 모두 캐시에 올라왔으면 true.
        /// 나무 없는 타일과 로드 실패 타일은 준비 완료로 센다.
        /// </summary>
        public bool IsReady
        {
            get
            {
                if (_currentTileX == int.MinValue) return false;
                if (_packReader == null) return true;
                for (int dy = -MaxRadius; dy <= MaxRadius; dy++)
                    for (int dx = -MaxRadius; dx <= MaxRadius; dx++)
                    {
                        int tx = _currentTileX + dx, ty = _currentTileY + dy;
                        if (_packReader.HasTile(tx, ty) &&
                            !_cache.ContainsKey((tx, ty)) &&
                            !_failedKeys.Contains((tx, ty)))
                            return false;
                    }
                return true;
            }
        }

        /// <summary>캐시(활성 범위)에 있는 나무 총 그루 수.</summary>
        public int ActiveTreeCount
        {
            get
            {
                int n = 0;
                foreach (var t in _cache.Values) n += t.Count;
                return n;
            }
        }

        /// <summary>활성 범위 타일들 (메인 스레드 전용).</summary>
        public IEnumerable<TreeTile> ActiveTiles => _cache.Values;

        /// <summary>캐시 + 은퇴 목록에서 타일을 찾는다.</summary>
        public bool TryGetTreeTile(int tx, int ty, out TreeTile tile)
            => TryGetTile((tx, ty), out tile);

        /// <summary>현재 상태를 콘솔에 출력한다.</summary>
        public void PrintStatus()
        {
            Console.WriteLine(
                $"[Tree] 상태  중심=({_currentTileX},{_currentTileY})  " +
                $"캐시 {_cache.Count}타일/{ActiveTreeCount}그루  은퇴 {_retiring.Count}  " +
                $"대기 {_pendingLoads.Count}  요청큐 C{_requestQueues[0].Count}/H{_requestQueues[1].Count}/N{_requestQueues[2].Count}  " +
                $"로드 {_loadedCount}  실패 {_failedCount}(타일 {_failedKeys.Count})  폐기 {_discardedCount}  준비={IsReady}");
        }

        /// <summary>타일의 나무를 최대 maxLines 개까지 콘솔에 출력한다.</summary>
        public void DumpTile(int tx, int ty, int maxLines = 10)
        {
            if (!TryGetTile((tx, ty), out TreeTile tile))
            {
                bool inPack = _packReader != null && _packReader.HasTile(tx, ty);
                Console.WriteLine($"[Tree] ({tx},{ty}) 캐시에 없음 (pack {(inPack ? "있음" : "없음")})");
                return;
            }

            Console.WriteLine($"[Tree] ({tx},{ty}) {tile.Count}그루  원점=({tile.OriginX},{tile.OriginY})");
            int n = Math.Min(maxLines, tile.Count);
            for (int i = 0; i < n; i++)
            {
                TreeInstance t = tile.GetInstance(i);
                Console.WriteLine(
                    $"   #{i,4}  x={t.WorldX,10:F2}  y={t.WorldY,10:F2}  " +
                    $"yaw={t.Yaw * 57.29578f,6:F1}°  scale={t.Scale01:F2}  sp={t.Species}");
            }
            if (tile.Count > n) Console.WriteLine($"   ... 외 {tile.Count - n}그루");
        }

        // ── AsyncTileStreamerBase 구현 ───────────────────────────────

        protected override void RefreshVisibleTiles()
        {
            int requested = 0, revived = 0, empty = 0;

            for (int radius = 0; radius <= MaxRadius; radius++)
            {
                int p = PriorityOf(radius);
                for (int dy = -radius; dy <= radius; dy++)
                    for (int dx = -radius; dx <= radius; dx++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != radius) continue;

                        var key = (_currentTileX + dx, _currentTileY + dy);

                        if (_cache.ContainsKey(key)) continue;

                        if (_retiring.TryGetValue(key, out RetiredEntry r))
                        {
                            _retiring.Remove(key);
                            _cache[key] = r.Tile;
                            revived++;
                            continue;
                        }

                        if (_pendingLoads.Contains(key)) continue;
                        if (_failedKeys.Contains(key)) continue;

                        if (_packReader == null || !_packReader.HasTile(key.Item1, key.Item2))
                        {
                            empty++;
                            continue;
                        }

                        _pendingLoads.Add(key);
                        _requestQueues[p].Enqueue(key);
                        requested++;
                    }
            }

            if (requested > 0) _wake.Set();

            if (LogLevel >= 1)
                Console.WriteLine(
                    $"[Tree] 중심 ({_currentTileX},{_currentTileY})  요청 {requested}  재사용 {revived}  " +
                    $"빈 타일 {empty}  캐시 {_cache.Count}  은퇴 {_retiring.Count}");
        }

        protected override void FlushRequestQueues()
        {
            // 아직 백그라운드가 꺼내지 않은 요청만 취소한다.
            // 이미 처리 중인 키는 _pendingLoads 에 남아 결과 도착 시 정리된다.
            foreach (var q in _requestQueues)
                while (q.TryDequeue(out var key))
                    _pendingLoads.Remove(key);
        }

        protected override void DrainUploadQueue()
        {
            while (_resultQueue.TryDequeue(out LoadResult res))
            {
                var key = (res.Tx, res.Ty);
                _pendingLoads.Remove(key);

                if (res.Error != null)
                {
                    _failedCount++;
                    _failedKeys.Add(key);
                    Console.WriteLine($"[Tree] ✕ ({res.Tx},{res.Ty}) 로드 실패: {res.Error}");
                    continue;
                }

                if (_currentTileX == int.MinValue || !IsInRange(key) || _cache.ContainsKey(key))
                {
                    _discardedCount++;
                    if (LogLevel >= 2)
                        Console.WriteLine($"[Tree] ({res.Tx},{res.Ty}) 범위 밖/중복 → 폐기");
                    continue;
                }

                _retiring.Remove(key);   // 혹시 남아 있으면 새 데이터로 대체
                _cache[key] = res.Tile;
                _loadedCount++;

                if (LogLevel >= 2)
                {
                    Console.WriteLine(
                        $"[Tree] 로드 ({res.Tx},{res.Ty}) {PriorityName[res.Priority],-8} " +
                        $"{res.Tile.Count,5}그루  {res.Bytes,6}B  {res.Ms:F2}ms");
                }
                if (LogLevel >= 3 && res.Tile.Count > 0)
                {
                    TreeInstance t = res.Tile.GetInstance(0);
                    Console.WriteLine(
                        $"        첫 나무 x={t.WorldX:F2} y={t.WorldY:F2} " +
                        $"yaw={t.Yaw * 57.29578f:F1}° scale={t.Scale01:F2} sp={t.Species}");
                }
            }
        }

        /// <summary>GPU 단계 전이라 CPU 데이터만 놓아준다 (GC 수거).</summary>
        protected override void ReleaseGpu(TreeTile tile)
        {
            if (tile == null) return;
            if (LogLevel >= 2)
                Console.WriteLine($"[Tree] 해제 ({tile.Tx},{tile.Ty}) {tile.Count}그루");
        }

        // ── 백그라운드 ───────────────────────────────────────────────

        private void WorkerLoop()
        {
            while (!_disposed)
            {
                bool found = false;
                for (int p = 0; p < PRIORITY_COUNT; p++)
                {
                    if (_requestQueues[p].TryDequeue(out var key))
                    {
                        _resultQueue.Enqueue(Load(key.Item1, key.Item2, p));
                        found = true;
                        break;
                    }
                }
                if (!found) _wake.WaitOne(50);
            }
        }

        private LoadResult Load(int tx, int ty, int priority)
        {
            var res = new LoadResult { Tx = tx, Ty = ty, Priority = priority };
            var sw = Stopwatch.StartNew();
            byte[] buf = null;
            try
            {
                buf = _packReader?.RentAndRead(tx, ty, out res.Bytes);
                if (buf == null)
                {
                    res.Error = "pack 읽기 실패";
                }
                else if (!TreeTile.TryParse(tx, ty, buf, res.Bytes, _worldTileSizeF,
                            out res.Tile, out string err))
                {
                    res.Error = err;
                }
                else
                {
                    // 충돌 색인 (백그라운드). 타일이 결과 큐로 넘어가기 전에 붙이므로 메인 스레드는 완성본만 본다
                    res.Tile.Collision = TreeCollisionIndex.Build(res.Tile, _worldTileSizeF);
                }
            }
            catch (Exception ex)
            {
                res.Error = ex.GetType().Name + ": " + ex.Message;
            }
            finally
            {
                if (buf != null) ArrayPool<byte>.Shared.Return(buf);
            }
            res.Ms = sw.Elapsed.TotalMilliseconds;
            return res;
        }

        private static int PriorityOf(int radius)
            => radius <= RADIUS_CRITICAL ? 0 : (radius <= RADIUS_HIGH ? 1 : 2);

        // ── Dispose ──────────────────────────────────────────────────
        public override void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _wake.Set();
            // 백그라운드가 pack 을 읽는 중일 수 있으므로 끝날 때까지 기다린다.
            // (Manager 가 pack 리더를 닫기 전에 이 Dispose 가 먼저 불려야 한다)
            if (!_worker.Join(2000))
                Console.WriteLine("[Tree] ⚠ 백그라운드 스레드 종료 대기 시간 초과");

            while (_resultQueue.TryDequeue(out _)) { }
            base.Dispose();
            _wake.Dispose();
        }
    }
}