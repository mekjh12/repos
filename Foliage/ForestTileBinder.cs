using Common;
using Foliage;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using Terrain.Streamer;

namespace Foliage
{
    /// <summary>
    /// TreeStreamer 의 활성 타일 → TreeForestRenderer 슬롯 연결.
    /// 타일 하나가 슬롯 하나를 차지하고, 지형 높이가 준비되면 나무 높이(z)를 구워서 올린다.
    /// 메인 스레드(GL 컨텍스트 현재)에서 Update() 를 매 프레임 불러야 한다.
    /// </summary>
    public sealed class ForestTileBinder
    {
        // ── 상수 ─────────────────────────────────────────────────────
        /// <summary>슬롯 수 = 7×7. TreeStreamer 캐시는 매 프레임 제거를 추가보다 먼저 처리하므로 49개를 넘지 않는다.</summary>
        public const int SLOT_COUNT = 49;
        /// <summary>프레임당 새로 굽는 타일 수 상한 (성공 기준)</summary>
        public const int MAX_BAKE_PER_FRAME = 2;
        /// <summary>프레임당 TryBake 시도 상한 (실패 포함). 실패도 예산을 쓰게 해서 헛도는 비용을 막는다.</summary>
        public const int MAX_ATTEMPTS_PER_FRAME = 4;
        /// <summary>프레임당 저해상도 → 고해상도 다시 굽기 상한</summary>
        public const int MAX_REBAKE_PER_FRAME = 1;
        /// <summary>실패한 타일의 첫 재시도 대기 [프레임]. 실패할 때마다 두 배로 늘린다.</summary>
        public const int BACKOFF_BASE_FRAMES = 4;
        /// <summary>재시도 대기 상한 [프레임]</summary>
        public const int BACKOFF_MAX_FRAMES = 60;
        /// <summary>나무 뿌리를 땅에 살짝 묻는 높이 오프셋 [m]</summary>
        public const float HEIGHT_OFFSET = -0.1f;
        /// <summary>줄기 주변 지형 높이를 재는 반경 [m] (스케일 곱해서 사용, 가장 낮은 값을 뿌리 높이로)</summary>
        public const float TRUNK_PROBE_RADIUS = 0.5f;
        /// <summary>Scale01 (0~1) → 실제 스케일 기본 범위 (수종별 범위를 안 주면 사용)</summary>
        public const float SCALE_MIN = 0.8f, SCALE_MAX = 1.2f;
        /// <summary>데이터 수종 번호 범위 (레코드 u8)</summary>
        private const int DATA_SPECIES_RANGE = 256;
        /// <summary>진단 (임시): 실패 로그 전체 상한 (타일당 첫 실패 1줄)</summary>
        private const int MAX_FAIL_LOGS = 40;

        // ── 연결 대상 ────────────────────────────────────────────────
        private readonly TreeForestRenderer _forest;
        private readonly TerrainStreamingManager2 _terrain;
        private readonly int _speciesCount;                                   // 렌더러 수종 수

        // ── 수종 (다수종) ────────────────────────────────────────────
        private readonly byte[] _speciesLut = new byte[DATA_SPECIES_RANGE];   // 데이터 수종 번호 → 렌더러 수종 번호
        private readonly float[] _scaleMin;                                   // [렌더러 수종]
        private readonly float[] _scaleMax;
        private readonly float _maxProbeRadius;                               // 모든 수종 중 가장 큰 측정 반경 [m]
        private readonly int[][] _slotSpeciesCounts = new int[SLOT_COUNT][];  // [슬롯][렌더러 수종] 그루 수
        private readonly int[] _bakeSpeciesCounts;                            // TryBake 결과 (업로드 시 슬롯으로 복사)
        private readonly int[] _speciesTotals;                                // 활성 슬롯 전체 수종별 그루 수

        // ── 슬롯 상태 ────────────────────────────────────────────────
        private readonly TreeTile[] _slotTile = new TreeTile[SLOT_COUNT];
        private readonly bool[] _slotHiRes = new bool[SLOT_COUNT];      // 타일 중심에 고해상도 존 높이가 있었는가
        private readonly Stack<int> _freeSlots = new Stack<int>();
        private readonly Dictionary<TreeTile, int> _tileToSlot = new Dictionary<TreeTile, int>();   // 참조 비교
        private readonly HashSet<TreeTile> _seen = new HashSet<TreeTile>();                         // 매 프레임 재사용

        // ── 굽기 대기열 (FIFO) ───────────────────────────────────────
        private readonly List<TreeTile> _pending = new List<TreeTile>();
        private readonly HashSet<TreeTile> _pendingSet = new HashSet<TreeTile>();

        // ── 재시도 대기 (백오프) ─────────────────────────────────────
        private struct RetryState
        {
            public int NextFrame;   // 이 프레임부터 다시 시도
            public int Fails;       // 연속 실패 수
        }
        private readonly Dictionary<TreeTile, RetryState> _retry = new Dictionary<TreeTile, RetryState>();
        private readonly List<TreeTile> _retryRemove = new List<TreeTile>();   // 매 프레임 재사용
        private int _frame;

        private readonly GpuInstance[] _scratch = new GpuInstance[TreeTile.SLOT_CAPACITY];
        private int _rebakeCursor;
        private bool _noSlotLogged;

        // ── 진단 (임시) ──────────────────────────────────────────────
        private readonly HashSet<TreeTile> _failLogged = new HashSet<TreeTile>();
        private int _failLogCount;

        // ── 통계 ─────────────────────────────────────────────────────
        public int ActiveSlotCount => _tileToSlot.Count;
        public int PendingCount => _pending.Count;
        public int LowResSlotCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < SLOT_COUNT; i++)
                    if (_slotTile[i] != null && !_slotHiRes[i]) n++;
                return n;
            }
        }
        /// <summary>렌더러 수종별 그루 수 (활성 슬롯 합계). 읽기 전용으로 쓸 것.</summary>
        public int[] SpeciesTreeCounts => _speciesTotals;
        /// <summary>SpeciesTreeCounts 가 바뀔 때마다 1 증가 (HUD 갱신 판단용)</summary>
        public int SpeciesCountsVersion { get; private set; }
        public int SpeciesCount => _speciesCount;

        // ── 측정 (임시) : 매 Update() 시작 때 0 으로 초기화 ─────────────
        private readonly Stopwatch _statWatch = new Stopwatch();
        /// <summary>이번 프레임 Update() 소요 시간 [ms]</summary>
        public double StatUpdateMs { get; private set; }
        /// <summary>이번 프레임 TryBake 호출 수 (새 굽기 + 다시 굽기)</summary>
        public int StatTryBake { get; private set; }
        /// <summary>이번 프레임 TryBake 실패 수</summary>
        public int StatFail { get; private set; }
        /// <summary>실패 중 중심점(h0) 높이가 없던 경우</summary>
        public int StatFailCenter { get; private set; }
        /// <summary>실패 중 중심점은 있고 주변 측정점만 없던 경우</summary>
        public int StatFailEdge { get; private set; }
        /// <summary>이번 프레임 TryBake 안의 SampleHeight 호출 수</summary>
        public int StatSamples { get; private set; }
        /// <summary>이번 프레임 사전 검사의 SampleHeight 호출 수</summary>
        public int StatPrecheckSamples { get; private set; }
        /// <summary>이번 프레임 SampleZoneHeight 호출 수 (HasZoneHeightAtCenter)</summary>
        public int StatZoneSamples { get; private set; }
        /// <summary>사전 검사에서 걸러진 타일 수 (TryBake 안 함)</summary>
        public int StatSkipPrecheck { get; private set; }
        /// <summary>재시도 대기 중이라 건너뛴 타일 수</summary>
        public int StatSkipBackoff { get; private set; }
        /// <summary>이번 프레임 성공한 새 굽기 / 다시 굽기 수</summary>
        public int StatBaked { get; private set; }
        public int StatRebaked { get; private set; }

        public int TotalTrees
        {
            get
            {
                int n = 0;
                for (int i = 0; i < SLOT_COUNT; i++)
                    if (_slotTile[i] != null) n += _slotTile[i].Count;
                return n;
            }
        }

        /// <summary>1수종용: 데이터 수종 번호 n → 렌더러 수종 min(n, speciesCount-1), 스케일은 기본 범위.</summary>
        public ForestTileBinder(TreeForestRenderer forest, TerrainStreamingManager2 terrain, int speciesCount)
            : this(forest, terrain, null, Fill(Math.Max(1, speciesCount), SCALE_MIN), Fill(Math.Max(1, speciesCount), SCALE_MAX))
        {
        }

        /// <summary>
        /// 다수종.
        /// </summary>
        /// <param name="dataToRenderer">
        /// [데이터 수종 번호] = 렌더러 수종 번호 (SetSpeciesStreaming 목록 순서).
        /// 표 밖의 번호는 (번호 % 표 길이) 로 접는다. null 이면 min(번호, 수종 수 - 1).
        /// </param>
        /// <param name="scaleMin">[렌더러 수종] 인스턴스 스케일 최솟값. 길이 = 렌더러 수종 수</param>
        /// <param name="scaleMax">[렌더러 수종] 인스턴스 스케일 최댓값</param>
        public ForestTileBinder(TreeForestRenderer forest, TerrainStreamingManager2 terrain,
            int[] dataToRenderer, float[] scaleMin, float[] scaleMax)
        {
            if (forest == null) throw new ArgumentNullException(nameof(forest));
            if (terrain == null) throw new ArgumentNullException(nameof(terrain));
            if (scaleMin == null || scaleMax == null || scaleMin.Length == 0 || scaleMin.Length != scaleMax.Length)
                throw new ArgumentException("수종별 스케일 범위 배열 길이가 맞지 않습니다.");
            if (forest.SlotCount < SLOT_COUNT)
                throw new InvalidOperationException($"숲 슬롯 수 부족: {forest.SlotCount} < {SLOT_COUNT}");
            if (forest.SlotSize < TreeTile.SLOT_CAPACITY)
                throw new InvalidOperationException($"숲 슬롯 크기 부족: {forest.SlotSize} < {TreeTile.SLOT_CAPACITY}");

            _forest = forest;
            _terrain = terrain;
            _speciesCount = scaleMin.Length;
            _scaleMin = (float[])scaleMin.Clone();
            _scaleMax = (float[])scaleMax.Clone();

            float maxScale = 0f;
            for (int s = 0; s < _speciesCount; s++)
                maxScale = Math.Max(maxScale, Math.Max(_scaleMin[s], _scaleMax[s]));
            _maxProbeRadius = TRUNK_PROBE_RADIUS * maxScale;

            // 데이터 수종 번호 → 렌더러 수종 번호 표 (256칸, 굽기에서 바로 찾기)
            for (int id = 0; id < DATA_SPECIES_RANGE; id++)
            {
                int r;
                if (dataToRenderer == null || dataToRenderer.Length == 0) r = id;
                else r = dataToRenderer[id % dataToRenderer.Length];
                _speciesLut[id] = (byte)Math.Max(0, Math.Min(r, _speciesCount - 1));
            }

            for (int i = 0; i < SLOT_COUNT; i++) _slotSpeciesCounts[i] = new int[_speciesCount];
            _bakeSpeciesCounts = new int[_speciesCount];
            _speciesTotals = new int[_speciesCount];

            ResetFreeSlots();
        }

        private static float[] Fill(int n, float v)
        {
            var a = new float[n];
            for (int i = 0; i < n; i++) a[i] = v;
            return a;
        }

        private void ResetFreeSlots()
        {
            _freeSlots.Clear();
            for (int i = SLOT_COUNT - 1; i >= 0; i--) _freeSlots.Push(i);   // 0 번부터 꺼내 쓴다
        }

        // =================================================================
        //  매 프레임
        // =================================================================

        public void Update()
        {
            _frame++;

            // 측정 초기화 (임시)
            _statWatch.Restart();
            StatTryBake = StatFail = StatFailCenter = StatFailEdge = 0;
            StatSamples = StatPrecheckSamples = StatZoneSamples = 0;
            StatSkipPrecheck = StatSkipBackoff = StatBaked = StatRebaked = 0;

            // ── 1. 활성 타일 수집 → 새 타일은 대기열로 ───────────────
            _seen.Clear();
            foreach (TreeTile tile in _terrain.NearTreeStreamer.ActiveTiles)
            {
                _seen.Add(tile);
                if (!_tileToSlot.ContainsKey(tile) && _pendingSet.Add(tile))
                    _pending.Add(tile);
            }

            // ── 2. 사라진 타일 제거 (슬롯 반납) ──────────────────────
            for (int slot = 0; slot < SLOT_COUNT; slot++)
            {
                TreeTile tile = _slotTile[slot];
                if (tile == null || _seen.Contains(tile)) continue;

                _forest.ClearSlot(slot);
                _tileToSlot.Remove(tile);
                _slotTile[slot] = null;
                _slotHiRes[slot] = false;
                SetSlotSpeciesCounts(slot, null);   // 수종 통계에서 빼기
                _freeSlots.Push(slot);
            }
            for (int i = _pending.Count - 1; i >= 0; i--)
            {
                TreeTile tile = _pending[i];
                if (_seen.Contains(tile)) continue;
                _pending.RemoveAt(i);
                _pendingSet.Remove(tile);
            }
            // 사라진 타일의 재시도 상태 정리
            if (_retry.Count > 0)
            {
                _retryRemove.Clear();
                foreach (TreeTile tile in _retry.Keys)
                    if (!_seen.Contains(tile)) _retryRemove.Add(tile);
                for (int i = 0; i < _retryRemove.Count; i++) _retry.Remove(_retryRemove[i]);
            }

            // ── 3. 새 타일 굽기 ──────────────────────────────────────
            //   성공 상한(MAX_BAKE) 과 시도 상한(MAX_ATTEMPTS, 실패 포함) 을 둘 다 지킨다.
            //   대기 중인 타일은 건너뛰고, 사전 검사에서 걸리면 TryBake 없이 대기로 보낸다.
            int baked = 0;
            int attempts = 0;
            for (int i = 0; i < _pending.Count;)
            {
                if (baked >= MAX_BAKE_PER_FRAME || attempts >= MAX_ATTEMPTS_PER_FRAME) break;

                TreeTile tile = _pending[i];
                if (!IsRetryDue(tile)) { StatSkipBackoff++; i++; continue; }

                if (_freeSlots.Count == 0)
                {
                    if (!_noSlotLogged)
                    {
                        _noSlotLogged = true;
                        Console.WriteLine("[ForestBinder] 빈 슬롯 없음");
                    }
                    break;
                }

                // 싼 사전 검사: 타일 중심 + 안쪽 네 귀퉁이 (5점). 없으면 나무를 돌지 않는다.
                if (tile.Count > 0 && !HasHeightOverTile(tile))
                {
                    StatSkipPrecheck++;
                    ScheduleRetry(tile);
                    i++;
                    continue;
                }

                attempts++;
                bool hiRes;
                if (TryBake(tile, out hiRes))
                {
                    int slot = _freeSlots.Pop();
                    _forest.UploadSlot(slot, _scratch, tile.Count);
                    _slotTile[slot] = tile;
                    _slotHiRes[slot] = hiRes;
                    _tileToSlot[tile] = slot;
                    SetSlotSpeciesCounts(slot, _bakeSpeciesCounts);

                    _pending.RemoveAt(i);      // i 는 그대로 (다음 타일이 당겨짐)
                    _pendingSet.Remove(tile);
                    _retry.Remove(tile);
                    baked++;
                }
                else
                {
                    ScheduleRetry(tile);       // 제자리에 두고 대기
                    i++;
                }
            }

            // ── 4. 저해상도로 구운 슬롯을 고해상도 높이로 다시 굽기 ──
            int rebaked = 0;
            for (int n = 0; n < SLOT_COUNT && rebaked < MAX_REBAKE_PER_FRAME; n++)
            {
                int slot = (_rebakeCursor + n) % SLOT_COUNT;
                TreeTile tile = _slotTile[slot];
                if (tile == null || _slotHiRes[slot]) continue;
                if (!IsRetryDue(tile)) continue;
                if (!HasZoneHeightAtCenter(tile)) continue;

                _rebakeCursor = (slot + 1) % SLOT_COUNT;   // 실패해도 다음 슬롯부터 (굶지 않게)
                rebaked++;

                bool hiRes;
                if (TryBake(tile, out hiRes))
                {
                    _forest.UploadSlot(slot, _scratch, tile.Count);
                    _slotHiRes[slot] = hiRes;
                    SetSlotSpeciesCounts(slot, _bakeSpeciesCounts);
                    _retry.Remove(tile);
                    StatRebaked++;
                }
                else
                {
                    ScheduleRetry(tile);
                }
            }

            StatBaked = baked;
            StatUpdateMs = _statWatch.Elapsed.TotalMilliseconds;   // 측정 (임시)
        }

        /// <summary>모든 슬롯을 비우고 상태를 초기화한다 (해제·다시 불러오기용).</summary>
        public void Clear()
        {
            for (int slot = 0; slot < SLOT_COUNT; slot++)
            {
                if (_slotTile[slot] != null) _forest.ClearSlot(slot);
                _slotTile[slot] = null;
                _slotHiRes[slot] = false;
                Array.Clear(_slotSpeciesCounts[slot], 0, _speciesCount);
            }
            Array.Clear(_speciesTotals, 0, _speciesCount);
            SpeciesCountsVersion++;
            _tileToSlot.Clear();
            _seen.Clear();
            _pending.Clear();
            _pendingSet.Clear();
            _retry.Clear();
            _failLogged.Clear();
            _failLogCount = 0;
            ResetFreeSlots();
            _rebakeCursor = 0;
            _noSlotLogged = false;
        }

        // =================================================================
        //  재시도 대기 (백오프)
        // =================================================================

        private bool IsRetryDue(TreeTile tile)
        {
            RetryState st;
            return !_retry.TryGetValue(tile, out st) || _frame >= st.NextFrame;
        }

        /// <summary>실패한 타일을 대기시킨다. 대기 = BASE × 2^(실패-1), 상한 MAX.</summary>
        private void ScheduleRetry(TreeTile tile)
        {
            RetryState st;
            _retry.TryGetValue(tile, out st);
            st.Fails++;
            int shift = Math.Min(st.Fails - 1, 5);
            int wait = Math.Min(BACKOFF_BASE_FRAMES << shift, BACKOFF_MAX_FRAMES);
            st.NextFrame = _frame + wait;
            _retry[tile] = st;
        }

        // =================================================================
        //  굽기
        // =================================================================

        /// <summary>슬롯의 수종별 그루 수를 바꾸고 합계를 갱신한다. counts == null 이면 0 으로.</summary>
        private void SetSlotSpeciesCounts(int slot, int[] counts)
        {
            int[] cur = _slotSpeciesCounts[slot];
            bool changed = false;
            for (int s = 0; s < _speciesCount; s++)
            {
                int v = counts != null ? counts[s] : 0;
                if (cur[s] == v) continue;
                _speciesTotals[s] += v - cur[s];
                cur[s] = v;
                changed = true;
            }
            if (changed) SpeciesCountsVersion++;
        }

        private bool HasZoneHeightAtCenter(TreeTile tile)
        {
            float half = Constants.TERRAIN_ZONE_SIZE * 0.5f;
            StatZoneSamples++;   // 측정 (임시)
            return _terrain.SampleZoneHeight(tile.OriginX + half, tile.OriginY + half).HasValue;
        }

        /// <summary>
        /// 사전 검사: 타일 중심과, 최대 측정 반경만큼 안쪽으로 들인 네 귀퉁이의 높이가 모두 있는가.
        /// 타일 크기 = TERRAIN_ZONE_SIZE 로 본다 (HasZoneHeightAtCenter 와 같은 가정).
        /// 통과해도 TryBake 가 실패할 수는 있다 (경계 측정점). 그 경우는 백오프가 맡는다.
        /// </summary>
        private bool HasHeightOverTile(TreeTile tile)
        {
            float size = Constants.TERRAIN_ZONE_SIZE;
            float inset = Math.Min(Math.Max(_maxProbeRadius, 0.01f), size * 0.25f);
            float x0 = tile.OriginX + inset, x1 = tile.OriginX + size - inset;
            float y0 = tile.OriginY + inset, y1 = tile.OriginY + size - inset;
            float cx = tile.OriginX + size * 0.5f, cy = tile.OriginY + size * 0.5f;

            StatPrecheckSamples += 5;   // 측정 (임시)
            return _terrain.SampleHeight(cx, cy).HasValue
                && _terrain.SampleHeight(x0, y0).HasValue
                && _terrain.SampleHeight(x1, y0).HasValue
                && _terrain.SampleHeight(x0, y1).HasValue
                && _terrain.SampleHeight(x1, y1).HasValue;
        }

        /// <summary>
        /// 타일의 나무를 _scratch 에 채운다 (업로드는 호출 측).
        /// 나무 하나라도 높이를 못 구하면 타일 전체를 포기한다 (0 으로 대체하지 않음).
        /// </summary>
        private bool TryBake(TreeTile tile, out bool hiRes)
        {
            hiRes = false;
            StatTryBake++;   // 측정 (임시)
            int count = tile.Count;
            byte[] rec = tile.Records;
            Array.Clear(_bakeSpeciesCounts, 0, _speciesCount);

            for (int i = 0; i < count; i++)
            {
                TreeInstance t = tile.GetInstance(i);
                int sp = _speciesLut[t.Species];   // 데이터 수종 번호 → 렌더러 수종
                float scale = _scaleMin[sp] + t.Scale01 * (_scaleMax[sp] - _scaleMin[sp]);
                float r = TRUNK_PROBE_RADIUS * scale;
                float x = t.WorldX, y = t.WorldY;

                // 줄기 주변 5점 중 가장 낮은 높이 → 경사면에서도 뿌리가 공중에 뜨지 않게
                float? h0 = _terrain.SampleHeight(x, y);
                float? h1 = _terrain.SampleHeight(x + r, y);
                float? h2 = _terrain.SampleHeight(x - r, y);
                float? h3 = _terrain.SampleHeight(x, y + r);
                float? h4 = _terrain.SampleHeight(x, y - r);
                StatSamples += 5;   // 측정 (임시)
                if (!h0.HasValue || !h1.HasValue || !h2.HasValue || !h3.HasValue || !h4.HasValue)
                {
                    StatFail++;   // 측정 (임시)
                    if (!h0.HasValue) StatFailCenter++;
                    else StatFailEdge++;
                    LogFirstFail(tile, i, x, y, r, h0, h1, h2, h3, h4);   // 진단 (임시)
                    return false;
                }

                float zMin = Math.Min(Math.Min(Math.Min(h0.Value, h1.Value), Math.Min(h2.Value, h3.Value)), h4.Value);

                // 타일 로컬 양자화 좌표 (u16 little-endian) → 같은 나무는 항상 같은 바람 위상
                int o = i * TreeTile.RECORD_BYTES;
                int qx = rec[o] | (rec[o + 1] << 8);
                int qy = rec[o + 2] | (rec[o + 3] << 8);
                uint h = Hash(tile.Tx, tile.Ty, qx, qy);

                _scratch[i] = new GpuInstance
                {
                    X = x,
                    Y = y,
                    Z = zMin + HEIGHT_OFFSET,
                    Scale = scale,
                    RotZ = t.Yaw,
                    TimeOffset = (h & 0xFFFF) / 65535f * 10f,
                    WindScale = 0.85f + ((h >> 16) & 0xFFFF) / 65535f * 0.3f,
                    Species = sp,
                };
                _bakeSpeciesCounts[sp]++;
            }

            hiRes = HasZoneHeightAtCenter(tile);
            return true;
        }

        // =================================================================
        //  진단 (임시)
        // =================================================================

        /// <summary>
        /// 타일마다 첫 실패 1줄만 찍는다 (전체 MAX_FAIL_LOGS 줄 상한).
        /// 존로컬 = 존 안의 좌표, 경계거리 = 가장 가까운 존 경계까지 [m].
        /// 빠진 측정점이 중심점과 같은 존이면 '같은존' → 로드된 존 안에서 SampleHeight 가 null (샘플러 문제 의심).
        /// 다른 존이면 '다른존' → 옆 존이 아직 없음 (로드 범위 문제).
        /// 존 격자는 원점 0 기준으로 정렬돼 있다고 본다.
        /// </summary>
        private void LogFirstFail(TreeTile tile, int index, float x, float y, float r,
            float? h0, float? h1, float? h2, float? h3, float? h4)
        {
            if (_failLogCount >= MAX_FAIL_LOGS || !_failLogged.Add(tile)) return;
            _failLogCount++;

            float zone = Constants.TERRAIN_ZONE_SIZE;
            float lx = x - tile.OriginX, ly = y - tile.OriginY;
            float zx = Mod(x, zone), zy = Mod(y, zone);
            float edge = Math.Min(Math.Min(zx, zone - zx), Math.Min(zy, zone - zy));

            string miss = "";
            if (!h0.HasValue) miss += " 중심";
            if (!h1.HasValue) miss += " +X";
            if (!h2.HasValue) miss += " -X";
            if (!h3.HasValue) miss += " +Y";
            if (!h4.HasValue) miss += " -Y";

            // 빠진 첫 측정점이 중심점과 같은 존인가
            string sameZone = "-";
            if (h0.HasValue)
            {
                float mx = x, my = y;
                if (!h1.HasValue) mx = x + r;
                else if (!h2.HasValue) mx = x - r;
                else if (!h3.HasValue) my = y + r;
                else my = y - r;
                bool same = ZoneIndex(mx, zone) == ZoneIndex(x, zone) && ZoneIndex(my, zone) == ZoneIndex(y, zone);
                sameZone = same ? "같은존" : "다른존";
            }

            Console.WriteLine(
                $"[ForestFail] 타일({tile.Tx},{tile.Ty}) 나무 {index}/{tile.Count}  " +
                $"월드({x:F1},{y:F1})  타일로컬({lx:F2},{ly:F2})  존로컬({zx:F2},{zy:F2})/{zone:F0}  " +
                $"경계거리 {edge:F2}m  r={r:F2}  없음[{miss} ]  {sameZone}");
        }

        private static float Mod(float v, float m)
        {
            float a = v % m;
            return a < 0f ? a + m : a;
        }

        private static int ZoneIndex(float v, float zone) => (int)Math.Floor(v / zone);

        /// <summary>정수 4개 → 32비트 해시 (곱셈 + xorshift 혼합).</summary>
        private static uint Hash(int a, int b, int c, int d)
        {
            unchecked
            {
                uint h = 2166136261u;
                h = (h ^ (uint)a) * 16777619u;
                h = (h ^ (uint)b) * 16777619u;
                h = (h ^ (uint)c) * 16777619u;
                h = (h ^ (uint)d) * 16777619u;

                // 최종 섞기 (murmur3 계열 finalizer 와 비슷한 구조)
                h ^= h >> 16;
                h *= 0x7feb352du;
                h ^= h >> 15;
                h *= 0x846ca68bu;
                h ^= h >> 16;
                return h;
            }
        }
    }
}