using Common;
using Common.Abstractions;
using Foliage;
using System;
using System.Collections.Generic;
using Terrain.Streamer;

namespace Foliage
{
    /// <summary>
    /// TreeStreamer 의 활성 타일 → TreeForestRenderer 슬롯 연결.
    /// 타일 하나가 슬롯 하나를 차지하고, 지형 높이가 준비되면 나무 높이(z)를 구워서 올린다.
    /// 구조물이 선 자리와 마당, 고샅(GroundCover), 비워 둔 땅(ReservedLand)의 나무는 빼고 굽는다. 구조물이나 비워 둔 땅이 바뀌면 그 타일만 다시 굽는다. 무엇을 뺄지는 TreeClearing 이 정한다.
    /// 땅을 파거나 터를 닦은 존도 편집이 멈추면 다시 굽는다. 나무가 바뀐 땅에 맞춰 선다.
    /// 메인 스레드(GL 컨텍스트 현재)에서 Update() 를 매 프레임 불러야 한다.
    /// 측정·진단 코드는 ForestTileBinder.Debug.cs 에 있다.
    /// </summary>
    public sealed partial class ForestTileBinder
    {
        // =================================================================
        //  상수
        // =================================================================

        public const int SLOT_COUNT = 49;                  // 슬롯 수 = 7×7. TreeStreamer 캐시는 매 프레임 제거를 추가보다 먼저 처리하므로 49개를 넘지 않는다
        public const int MAX_BAKE_PER_FRAME = 2;           // 프레임당 새로 굽는 타일 수 상한 (성공 기준)
        public const int MAX_ATTEMPTS_PER_FRAME = 4;       // 프레임당 TryBake 시도 상한 (실패 포함). 실패도 예산을 써서 헛도는 비용을 막는다
        public const int MAX_REBAKE_PER_FRAME = 1;         // 프레임당 다시 굽기 상한 (저해상도 → 고해상도, 구조물이 바뀜)
        public const int BACKOFF_BASE_FRAMES = 4;          // 실패한 타일의 첫 재시도 대기 [프레임]. 실패할 때마다 두 배
        public const int BACKOFF_MAX_FRAMES = 60;          // 재시도 대기 상한 [프레임]
        public const float HEIGHT_OFFSET = -0.1f;          // 나무 뿌리를 땅에 살짝 묻는 높이 오프셋 [m]
        public const float TRUNK_PROBE_RADIUS = 0.5f;      // 줄기 주변 지형 높이를 재는 반경 [m]. 스케일을 곱해 쓰고, 가장 낮은 값을 뿌리 높이로
        public const float SCALE_MIN = 0.8f;               // Scale01(0~1) → 실제 스케일 기본 최솟값 (수종별 범위를 안 주면 사용)
        public const float SCALE_MAX = 1.2f;               // 같은 기본 최댓값

        // =================================================================
        //  구조체
        // =================================================================

        /// <summary>굽기에 실패한 타일의 재시도 상태 (백오프). 성공하면 항목을 지운다.</summary>
        private struct RetryState
        {
            public int NextFrame;   // 이 프레임부터 다시 시도 (_frame 이 이 값 이상이면 시도 가능)
            public int Fails;       // 연속 실패 수. 대기 = BASE × 2^(실패-1), 상한 MAX
        }

        // =================================================================
        //  멤버변수
        // =================================================================

        // ── 연결 대상 ────────────────────────────────────────────────
        private readonly TreeForestRenderer _forest;                           // 나무를 GPU 슬롯에 올리는 렌더러
        private readonly TerrainStreamingManager2 _terrain;                    // 활성 타일 목록과 지형 높이 샘플링 제공
        private readonly int _speciesCount;                                    // 렌더러 수종 수

        // ── 수종 (다수종) ────────────────────────────────────────────
        private readonly byte[] _speciesLut;                                   // 데이터 수종 번호 → 렌더러 수종 번호 (256칸, 굽기에서 바로 찾기). 충돌 표와 같은 함수로 만든다.
        private readonly float[] _scaleMin;                                    // [렌더러 수종] 인스턴스 스케일 최솟값
        private readonly float[] _scaleMax;                                    // [렌더러 수종] 인스턴스 스케일 최댓값
        private readonly float _maxProbeRadius;                                // 모든 수종 중 가장 큰 측정 반경 [m] (사전 검사에서 귀퉁이를 안쪽으로 들이는 데 사용)
        private readonly int[][] _slotSpeciesCounts = new int[SLOT_COUNT][];   // [슬롯][렌더러 수종] 그루 수
        private readonly int[] _bakeSpeciesCounts;                             // TryBake 결과 수종별 그루 수 (업로드 성공 시 슬롯으로 복사)
        private readonly int[] _speciesTotals;                                 // 활성 슬롯 전체의 수종별 그루 수 합계

        // ── 슬롯 상태 ────────────────────────────────────────────────
        // 슬롯 = TreeForestRenderer 가 가진 GPU 버퍼 칸 (49칸). 타일 하나가 한 칸을 차지한다.
        private readonly TreeTile[] _slotTile = new TreeTile[SLOT_COUNT];      // [슬롯] → 그 칸을 쓰는 타일. null 이면 빈 칸
        private readonly bool[] _slotHiRes = new bool[SLOT_COUNT];             // [슬롯] 구울 때 타일 중심에 고해상도 존 높이가 있었는가. false 면 저해상도로 구운 것 → 다시 굽기 대상 (Update 4단계)
        private readonly int[] _slotCount = new int[SLOT_COUNT];               // [슬롯] 올린 그루 수. 구조물 자리의 나무를 뺀 수
        private readonly int[] _slotCoverVersion = new int[SLOT_COUNT];        // [슬롯] 구울 때의 구조물 버전. 지금과 다르면 다시 굽는다
        private readonly int[] _slotEditVersion = new int[SLOT_COUNT];         // [슬롯] 구울 때의 지형 편집 버전. 지금과 다르면 다시 굽는다
        private readonly Stack<int> _freeSlots = new Stack<int>();             // 비어 있는 슬롯 번호 (0번부터 꺼냄). 굽기 성공 때 Pop, 타일이 사라지면 Push
        private readonly Dictionary<TreeTile, int> _tileToSlot = new Dictionary<TreeTile, int>();   // 타일 → 슬롯 (_slotTile 의 반대 방향). 이미 올라간 타일인지 확인, 참조 비교
        private readonly HashSet<TreeTile> _seen = new HashSet<TreeTile>();    // 이번 프레임 ActiveTiles 목록. 사라진 타일을 찾는 기준. 매 프레임 비우고 재사용

        // ── 굽기 대기열 (FIFO) ───────────────────────────────────────
        // 활성 타일이 되었지만 아직 슬롯을 못 받은 타일들. 앞에서부터 굽는다 (Update 3단계).
        private readonly List<TreeTile> _pending = new List<TreeTile>();       // 순서 유지용. 앞에서부터 굽고, 성공하면 제거
        private readonly HashSet<TreeTile> _pendingSet = new HashSet<TreeTile>();   // _pending 에 이미 있는지 확인용 (중복 추가 방지)

        // ── 재시도 대기 (백오프) ─────────────────────────────────────
        // 굽기에 실패한 타일은 바로 다시 시도하지 않고, 실패할 때마다 대기 시간을 두 배로 늘린다 (4→8→16→32→60 프레임).
        private readonly Dictionary<TreeTile, RetryState> _retry = new Dictionary<TreeTile, RetryState>();   // 실패한 타일만 들어 있음 (새 굽기·다시 굽기 공용)
        private readonly List<TreeTile> _retryRemove = new List<TreeTile>();   // 사라진 타일의 _retry 항목을 지울 때 쓰는 임시 목록 (순회 중 삭제 방지). 매 프레임 재사용
        private int _frame;                                                    // Update() 호출 횟수. 백오프 시간 계산의 기준

        // ── 굽기 작업 ────────────────────────────────────────────────
        private readonly GpuInstance[] _scratch = new GpuInstance[TreeTile.SLOT_CAPACITY];   // TryBake 가 채우는 임시 배열. 성공하면 UploadSlot 으로 올린다
        private readonly float[] _scratchBaseZ = new float[TreeTile.SLOT_CAPACITY];          // TryBake 가 채우는 밑동 높이 (레코드 순서). 굽기가 끝까지 성공하면 타일의 충돌 색인에 복사
        private readonly TreeClearing _clearing = new TreeClearing();          // 지금 굽는 타일에서 나무를 뺄 자리 (재사용)
        private int _bakedCount;                                               // TryBake 가 _scratch 에 채운 그루 수
        private int _bakedCoverVersion;                                        // TryBake 때의 구조물 버전
        private int _bakedEditVersion;                                         // TryBake 때의 지형 편집 버전
        private int _rebakeCursor;                                             // 다시 굽기 검색 시작 슬롯. 실패해도 다음 슬롯부터 돌려 한 슬롯만 굶기지 않게 한다

        // =================================================================
        //  속성
        // =================================================================

        /// <summary>나무를 뺄 자리를 알려 주는 것 (null = 빼지 않음). 바꾸면 다음 갱신부터 다시 굽는다</summary>
        public IGroundCover GroundCover { get; set; }

        /// <summary>논밭처럼 숲을 비워 둘 땅 (null = 없음). 바꾸면 다음 갱신부터 다시 굽는다</summary>
        public IReservedLand ReservedLand { get; set; }

        /// <summary>지금 슬롯을 차지하고 있는 타일 수</summary>
        public int ActiveSlotCount => _tileToSlot.Count;

        /// <summary>굽기를 기다리는 타일 수 (재시도 대기 중인 타일 포함)</summary>
        public int PendingCount => _pending.Count;

        /// <summary>렌더러 수종 수</summary>
        public int SpeciesCount => _speciesCount;

        /// <summary>저해상도 높이로 구워져 다시 굽기를 기다리는 슬롯 수</summary>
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

        /// <summary>활성 슬롯 전체의 나무 수</summary>
        public int TotalTrees
        {
            get
            {
                int n = 0;
                for (int i = 0; i < SLOT_COUNT; i++)
                    if (_slotTile[i] != null) n += _slotCount[i];
                return n;
            }
        }

        /// <summary>렌더러 수종별 그루 수 (활성 슬롯 합계). 읽기 전용으로 쓸 것.</summary>
        public int[] SpeciesTreeCounts => _speciesTotals;

        /// <summary>SpeciesTreeCounts 가 바뀔 때마다 1 증가 (HUD 갱신 판단용)</summary>
        public int SpeciesCountsVersion { get; private set; }

        // =================================================================
        //  생성자
        // =================================================================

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

            // 데이터 수종 번호 → 렌더러 수종 번호 표 (256칸, 굽기에서 바로 찾기). 충돌 수종 표와 같은 함수
            _speciesLut = TreeCollisionSpecies.BuildSpeciesLut(dataToRenderer, _speciesCount);

            for (int i = 0; i < SLOT_COUNT; i++) _slotSpeciesCounts[i] = new int[_speciesCount];
            _bakeSpeciesCounts = new int[_speciesCount];
            _speciesTotals = new int[_speciesCount];

            ResetFreeSlots();
        }

        // =================================================================
        //  공개함수
        // =================================================================

        public void Update()
        {
            _frame++;
            StatBegin();   // 측정 (Debug.cs)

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
                    LogNoSlot();   // 진단 (Debug.cs)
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
                    _forest.UploadSlot(slot, _scratch, _bakedCount);
                    _slotCount[slot] = _bakedCount;
                    _slotCoverVersion[slot] = _bakedCoverVersion;
                    _slotEditVersion[slot] = _bakedEditVersion;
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

            // ── 4. 저해상도로 구웠거나 구조물이나 땅이 바뀐 슬롯을 다시 굽기 ──
            int rebaked = 0;
            for (int n = 0; n < SLOT_COUNT && rebaked < MAX_REBAKE_PER_FRAME; n++)
            {
                int slot = (_rebakeCursor + n) % SLOT_COUNT;
                TreeTile tile = _slotTile[slot];
                if (tile == null) continue;
                bool isChanged = tile.Count > 0 && (_slotCoverVersion[slot] != GetCoverVersion(tile)
                    || _slotEditVersion[slot] != _terrain.GetZoneEditVersion(tile.Tx, tile.Ty));
                if (_slotHiRes[slot] && !isChanged) continue;
                if (!IsRetryDue(tile)) continue;
                if (!isChanged && !HasZoneHeightAtCenter(tile)) continue;

                _rebakeCursor = (slot + 1) % SLOT_COUNT;   // 실패해도 다음 슬롯부터 (굶지 않게)
                rebaked++;

                bool hiRes;
                if (TryBake(tile, out hiRes))
                {
                    _forest.UploadSlot(slot, _scratch, _bakedCount);
                    _slotCount[slot] = _bakedCount;
                    _slotCoverVersion[slot] = _bakedCoverVersion;
                    _slotEditVersion[slot] = _bakedEditVersion;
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

            StatEnd(baked);   // 측정 (Debug.cs)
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
            ResetFreeSlots();
            _rebakeCursor = 0;
            ClearDebug();   // 진단 상태 초기화 (Debug.cs)
        }

        // =================================================================
        //  비공개함수
        // =================================================================

        private void ResetFreeSlots()
        {
            _freeSlots.Clear();
            for (int i = SLOT_COUNT - 1; i >= 0; i--) _freeSlots.Push(i);   // 0 번부터 꺼내 쓴다
        }

        // ── 재시도 대기 (백오프) ─────────────────────────────────────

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

        // ── 굽기 ─────────────────────────────────────────────────────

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

        /// <summary>타일 자리의 구조물과 비워 둔 땅의 버전. 타일은 존과 같은 칸이다.</summary>
        private int GetCoverVersion(TreeTile tile)
        {
            int cover = GroundCover != null ? GroundCover.GetVersion(tile.Tx, tile.Ty) : 0;
            int reserved = ReservedLand?.GetVersion(tile.Tx, tile.Ty) ?? 0;
            return unchecked(cover + reserved * 1000003);
        }

        private bool HasZoneHeightAtCenter(TreeTile tile)
        {
            float half = Constants.TERRAIN_ZONE_SIZE * 0.5f;
            StatZoneSamples++;   // 측정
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

            StatPrecheckSamples += 5;   // 측정
            return _terrain.SampleHeight(cx, cy).HasValue
                && _terrain.SampleHeight(x0, y0).HasValue
                && _terrain.SampleHeight(x1, y0).HasValue
                && _terrain.SampleHeight(x0, y1).HasValue
                && _terrain.SampleHeight(x1, y1).HasValue;
        }

        /// <summary>
        /// 타일의 나무를 _scratch 의 앞에서부터 _bakedCount 그루 채운다 (업로드는 호출 측).
        /// 구조물 자리와 흙바닥의 나무는 건너뛴다 (TreeClearing). 충돌 색인에는 밑동 높이를 NaN 으로 넣어 부딪히지 않게 한다.
        /// 나무 하나라도 높이를 못 구하면 타일 전체를 포기한다 (0 으로 대체하지 않음).
        /// </summary>
        private bool TryBake(TreeTile tile, out bool hiRes)
        {
            hiRes = false;
            StatTryBake++;   // 측정
            int count = tile.Count;
            byte[] rec = tile.Records;
            Array.Clear(_bakeSpeciesCounts, 0, _speciesCount);

            _bakedCount = 0;
            _bakedCoverVersion = GetCoverVersion(tile);
            _bakedEditVersion = _terrain.GetZoneEditVersion(tile.Tx, tile.Ty);
            _clearing.Collect(GroundCover, ReservedLand, tile);

            for (int i = 0; i < count; i++)
            {
                TreeInstance t = tile.GetInstance(i);
                if (_clearing.IsCleared(t))
                {
                    _scratchBaseZ[i] = float.NaN;
                    continue;
                }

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
                StatSamples += 5;   // 측정
                if (!h0.HasValue || !h1.HasValue || !h2.HasValue || !h3.HasValue || !h4.HasValue)
                {
                    StatBakeFail(tile, i, x, y, r, h0, h1, h2, h3, h4);   // 측정 + 진단 (Debug.cs)
                    return false;
                }

                float zMin = Math.Min(Math.Min(Math.Min(h0.Value, h1.Value), Math.Min(h2.Value, h3.Value)), h4.Value);
                float baseZ = zMin + HEIGHT_OFFSET;   // 화면에 그려지는 뿌리 높이 = 충돌 밑동 높이
                _scratchBaseZ[i] = baseZ;

                // 타일 로컬 양자화 좌표 (u16 little-endian) → 같은 나무는 항상 같은 바람 위상
                int o = i * TreeTile.RECORD_BYTES;
                int qx = rec[o] | (rec[o + 1] << 8);
                int qy = rec[o + 2] | (rec[o + 3] << 8);
                uint h = Hash(tile.Tx, tile.Ty, qx, qy);

                _scratch[_bakedCount++] = new GpuInstance
                {
                    X = x,
                    Y = y,
                    Z = baseZ,
                    Scale = scale,
                    RotZ = t.Yaw,
                    TimeOffset = (h & 0xFFFF) / 65535f * 10f,
                    WindScale = 0.85f + ((h >> 16) & 0xFFFF) / 65535f * 0.3f,
                    Species = sp,
                };
                _bakeSpeciesCounts[sp]++;
            }

            hiRes = HasZoneHeightAtCenter(tile);

            // 끝까지 성공했을 때만 충돌 색인에 넣는다 (중간에 실패하면 이전 값을 그대로 둔다).
            // 저해상도 → 고해상도 다시 굽기도 같은 경로라 화면의 나무와 충돌 높이가 항상 같다.
            tile.Collision?.CommitBaseZ(_scratchBaseZ);
            return true;
        }

        // =================================================================
        //  정적함수
        // =================================================================

        private static float[] Fill(int n, float v)
        {
            var a = new float[n];
            for (int i = 0; i < n; i++) a[i] = v;
            return a;
        }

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