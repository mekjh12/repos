using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace Terrain.Streamer
{
    /// <summary>
    /// # 근거리 나무 타일 스트리머 (TreeStreamer)
    /// 근거리 나무 타일을 읽어 캐시에 올린다. 1단계: CPU 로드 + 콘솔 출력, GPU 업로드 없음
    ///
    /// ## 흐름
    /// 1. 백그라운드 스레드가 `near_trees.pack` (v2 가변 길이) 에서 타일을 읽고 해석한다
    /// 2. 같은 스레드에서 충돌 격자(`TreeCellGrid`)를 붙인다
    /// 3. 메인 스레드가 결과를 캐시에 등록한다
    ///
    /// ## 반경과 우선순위 (Chebyshev)
    /// | 반경 | 우선순위 | 범위 |
    /// |---|---|---|
    /// | 1 이하 | Critical | 3×3 |
    /// | 2 | High | 5×5 |
    /// | 3 | Normal | 7×7 |
    ///
    /// ---
    /// > 타일 좌표 = floor(월드 / 월드 타일 크기). `ZoneStreamer` 와 같은 키 (hgx, hgy)
    /// > pack 에 없는 타일 = 나무 없음 -> 요청하지 않고 "준비 완료" 로 센다
    /// > 은퇴, TTL, 페이드는 `AsyncTileStreamerBase` 를 그대로 쓴다
    /// > 충돌 질의(`ResolveCircle`, `QueryCylinders`)는 partial 로 나뉘어 있다
    /// TODO: GPU 단계에서는 `ReleaseGpu` / `DrainUploadQueue` 에 슬롯 할당과 해제만 추가한다
    /// </summary>
    public sealed partial class TreeStreamer : AsyncTileStreamerBase<TreeTile>
    {
        // =================================================================
        //  상수
        // =================================================================

        public const int RADIUS_CRITICAL = 1;       // 가장 먼저 읽는 반경 (타일). 3×3
        public const int RADIUS_HIGH = 2;           // 그다음 반경 (타일). 5×5
        public const int RADIUS_NORMAL = 3;         // 마지막 반경 (타일). 7×7, 활성 범위의 끝

        private const int PRIORITY_COUNT = 3;       // 우선순위 단계 수 (Critical, High, Normal)
        private static readonly string[] PriorityName = { "Critical", "High", "Normal" };   // 우선순위 번호 -> 이름 (로그용)

        // =================================================================
        //  중첩 타입
        // =================================================================

        /// <summary>
        /// 백그라운드 로드 결과 하나. 성공이면 `Tile`, 실패면 `Error` 가 채워진다.
        /// </summary>
        private sealed class LoadResult
        {
            public int Tx;             // 타일 X
            public int Ty;             // 타일 Y
            public int Priority;       // 요청 우선순위 (0 Critical, 1 High, 2 Normal)
            public TreeTile Tile;      // 성공 시 타일
            public string Error;       // 실패 시 사유
            public int Bytes;          // 읽은 바이트 수
            public double Ms;          // 읽고 해석하는 데 걸린 시간 (ms)
        }

        // =================================================================
        //  멤버변수
        // =================================================================

        private readonly ConcurrentQueue<(int, int)>[] _requestQueues;                                   // 우선순위별 요청 큐 (0 Critical, 1 High, 2 Normal). 메인이 넣고 백그라운드가 꺼낸다
        private readonly ConcurrentQueue<LoadResult> _resultQueue = new ConcurrentQueue<LoadResult>();   // 백그라운드 로드 결과. 메인이 `DrainUploadQueue` 에서 꺼낸다
        private readonly AutoResetEvent _wake = new AutoResetEvent(false);                             // 요청이 들어오면 백그라운드를 깨운다
        private readonly Thread _worker;                                                               // 백그라운드 로드 스레드
        private readonly float _worldTileSizeF;                                                        // 월드 타일 한 변 길이 (float)
        private readonly HashSet<(int, int)> _failedKeys = new HashSet<(int, int)>();                  // 실패 타일 (손상 데이터 등). 다시 요청하지 않고 준비 판정에서 제외한다

        private int _loadedCount;       // 지금까지 캐시에 올린 타일 수
        private int _failedCount;       // 로드 실패 수
        private int _discardedCount;    // 범위 밖이거나 중복이라 폐기한 수

        // =================================================================
        //  속성
        // =================================================================

        /// <summary>
        /// 로그 수준. 기본 2.
        /// - 0: 끔
        /// - 1: 요약
        /// - 2: 타일별
        /// - 3: 타일별 + 샘플 나무
        /// </summary>
        public int LogLevel { get; set; } = 2;

        /// <summary>지금까지 캐시에 올린 타일 수</summary>
        public int LoadedCount => _loadedCount;

        /// <summary>로드에 실패한 수</summary>
        public int FailedCount => _failedCount;

        /// <summary>
        /// 활성 범위(7×7) 안에서 pack 에 있는 타일이 모두 캐시에 올라왔으면 true.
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

        /// <summary>활성 범위 타일들 (메인 스레드 전용)</summary>
        public IEnumerable<TreeTile> ActiveTiles => _cache.Values;

        /// <summary>활성 범위 반지름 (타일, Chebyshev). 3 이면 7×7</summary>
        protected override int MaxRadius => RADIUS_NORMAL;

        /// <summary>은퇴 목록에 타일을 두는 시간 TTL (초). `AsyncTileStreamerBase` 가 쓴다</summary>
        protected override float RetireTtl => 3.0f;

        /// <summary>은퇴시키기 전에 타일이 살아 있어야 하는 최소 시간 (초). `AsyncTileStreamerBase` 가 쓴다</summary>
        protected override float RetireMinAge => 0.5f;

        /// <summary>은퇴 목록에 둘 수 있는 최대 타일 수. 14 = 두 줄(7×2) 정도</summary>
        protected override int MaxRetiredCount => 14;

        // =================================================================
        //  생성자
        // =================================================================

        /// <summary>
        /// 생성자. 백그라운드 로드 스레드를 바로 시작한다.
        /// </summary>
        /// <param name="basePath">기본 경로</param>
        /// <param name="worldTileSize">월드 타일 한 변 길이</param>
        /// <param name="packReader">pack 읽기 (null 이면 나무 없이 동작)</param>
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

        // =================================================================
        //  공개함수
        // =================================================================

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

        /// <summary>
        /// 백그라운드 스레드를 끝내고 정리한다.
        /// - 백그라운드가 pack 을 읽는 중일 수 있으므로 끝날 때까지 기다린다 (2초)
        /// ! Manager 가 pack 리더를 닫기 전에 이 Dispose 가 먼저 불려야 한다
        /// </summary>
        public override void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _wake.Set();
            // 백그라운드가 pack 을 읽는 중일 수 있으므로 끝날 때까지 기다린다
            if (!_worker.Join(2000))
                Console.WriteLine("[Tree] ⚠ 백그라운드 스레드 종료 대기 시간 초과");

            while (_resultQueue.TryDequeue(out _)) { }
            SaveEdits();
            base.Dispose();
            _wake.Dispose();
        }

        // =================================================================
        //  기반 클래스 구현 (protected)
        // =================================================================

        /// <summary>
        /// 현재 중심 둘레(`MaxRadius`)를 안쪽 반경부터 훑어 없는 타일을 요청한다.
        /// - 은퇴 목록에 있으면 되살린다
        /// - pack 에 없는 타일은 빈 타일로 센다
        /// - 이미 요청 중이거나 실패한 타일은 건너뛴다
        /// </summary>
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
                            if (!TryAddPlantedTile(key.Item1, key.Item2)) empty++;      // 원본에 나무가 없어도 심은 것이 있을 수 있다 (TreeStreamer.Edit.cs)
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

        /// <summary>
        /// 아직 백그라운드가 꺼내지 않은 요청을 모두 취소한다.
        /// </summary>
        protected override void FlushRequestQueues()
        {
            // 이미 처리 중인 키는 _pendingLoads 에 남아 결과가 도착할 때 정리된다
            foreach (var q in _requestQueues)
                while (q.TryDequeue(out var key))
                    _pendingLoads.Remove(key);
        }

        /// <summary>
        /// 백그라운드 결과를 메인 스레드에서 캐시에 올린다.
        /// - 실패하면 실패 타일로 기록한다
        /// - 범위 밖이거나 중복이면 폐기한다
        /// </summary>
        protected override void DrainUploadQueue()
        {
            _edits?.SaveChanged(false);     // 고친 지 조금 지난 존을 저장한다
            UpdateGenerated();              // 마을 나무를 지우고, 바뀐 타일을 몇 개씩 바꾼다 (TreeStreamer.Edit.cs)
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
                _cache[key] = ApplyEdits(res.Tile);     // 심은 것과 벤 것을 합친다 (TreeStreamer.Edit.cs)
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

        /// <summary>
        /// GPU 단계 전이라 해제할 GPU 자원이 없다. 로그만 남기고 데이터는 GC 가 수거한다.
        /// </summary>
        protected override void ReleaseGpu(TreeTile tile)
        {
            if (tile == null) return;
            if (LogLevel >= 2)
                Console.WriteLine($"[Tree] 해제 ({tile.Tx},{tile.Ty}) {tile.Count}그루");
        }

        // =================================================================
        //  비공개함수
        // =================================================================

        /// <summary>
        /// 백그라운드 스레드 본체. 우선순위 높은 큐부터 하나씩 꺼내 읽고, 없으면 50ms 쉰다.
        /// </summary>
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

        /// <summary>
        /// 타일 하나를 읽고 해석해서 충돌 격자를 붙인다 (백그라운드 스레드).
        /// - 실패하면 예외를 던지지 않고 `Error` 에 담는다
        /// </summary>
        /// <param name="tx">타일 X</param>
        /// <param name="ty">타일 Y</param>
        /// <param name="priority">요청 우선순위 (0 Critical, 1 High, 2 Normal)</param>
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
                    // 충돌 격자 (백그라운드). 타일이 결과 큐로 넘어가기 전에 붙이므로 메인 스레드는 완성본만 본다
                    res.Tile.Collision = TreeCellGrid.Build(res.Tile, _worldTileSizeF);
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

        // =================================================================
        //  정적함수
        // =================================================================

        /// <summary>
        /// 반경 -> 우선순위 번호 (0 Critical, 1 High, 2 Normal)
        /// </summary>
        private static int PriorityOf(int radius)
            => radius <= RADIUS_CRITICAL ? 0 : (radius <= RADIUS_HIGH ? 1 : 2);
    }
}