using Common;
using Foliage;
using Foliage.LSystem;
using System;
using System.Collections.Generic;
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
        /// <summary>프레임당 새로 굽는 타일 수 상한</summary>
        public const int MAX_BAKE_PER_FRAME = 2;
        /// <summary>프레임당 저해상도 → 고해상도 다시 굽기 상한</summary>
        public const int MAX_REBAKE_PER_FRAME = 1;
        /// <summary>나무 뿌리를 땅에 살짝 묻는 높이 오프셋 [m]</summary>
        public const float HEIGHT_OFFSET = -0.1f;
        /// <summary>줄기 주변 지형 높이를 재는 반경 [m] (스케일 곱해서 사용, 가장 낮은 값을 뿌리 높이로)</summary>
        public const float TRUNK_PROBE_RADIUS = 0.5f;
        /// <summary>Scale01 (0~1) → 실제 스케일 범위</summary>
        public const float SCALE_MIN = 0.8f, SCALE_MAX = 1.2f;

        // ── 연결 대상 ────────────────────────────────────────────────
        private readonly TreeForestRenderer _forest;
        private readonly TerrainStreamingManager2 _terrain;
        private readonly int _speciesCount;

        // ── 슬롯 상태 ────────────────────────────────────────────────
        private readonly TreeTile[] _slotTile = new TreeTile[SLOT_COUNT];
        private readonly bool[] _slotHiRes = new bool[SLOT_COUNT];      // 타일 중심에 고해상도 존 높이가 있었는가
        private readonly Stack<int> _freeSlots = new Stack<int>();
        private readonly Dictionary<TreeTile, int> _tileToSlot = new Dictionary<TreeTile, int>();   // 참조 비교
        private readonly HashSet<TreeTile> _seen = new HashSet<TreeTile>();                         // 매 프레임 재사용

        // ── 굽기 대기열 (FIFO) ───────────────────────────────────────
        private readonly List<TreeTile> _pending = new List<TreeTile>();
        private readonly HashSet<TreeTile> _pendingSet = new HashSet<TreeTile>();

        private readonly GpuInstance[] _scratch = new GpuInstance[TreeTile.SLOT_CAPACITY];
        private int _rebakeCursor;
        private bool _noSlotLogged;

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

        public ForestTileBinder(TreeForestRenderer forest, TerrainStreamingManager2 terrain, int speciesCount)
        {
            if (forest == null) throw new ArgumentNullException(nameof(forest));
            if (terrain == null) throw new ArgumentNullException(nameof(terrain));
            if (forest.SlotCount < SLOT_COUNT)
                throw new InvalidOperationException($"숲 슬롯 수 부족: {forest.SlotCount} < {SLOT_COUNT}");
            if (forest.SlotSize < TreeTile.SLOT_CAPACITY)
                throw new InvalidOperationException($"숲 슬롯 크기 부족: {forest.SlotSize} < {TreeTile.SLOT_CAPACITY}");

            _forest = forest;
            _terrain = terrain;
            _speciesCount = Math.Max(1, speciesCount);
            ResetFreeSlots();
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
                _freeSlots.Push(slot);
            }
            for (int i = _pending.Count - 1; i >= 0; i--)
            {
                TreeTile tile = _pending[i];
                if (_seen.Contains(tile)) continue;
                _pending.RemoveAt(i);
                _pendingSet.Remove(tile);
            }

            // ── 3. 새 타일 굽기 (프레임당 상한) ──────────────────────
            int baked = 0;
            int attempts = _pending.Count;   // 한 프레임에 대기열을 한 바퀴까지만
            while (baked < MAX_BAKE_PER_FRAME && attempts-- > 0 && _pending.Count > 0)
            {
                if (_freeSlots.Count == 0)
                {
                    if (!_noSlotLogged)
                    {
                        _noSlotLogged = true;
                        Console.WriteLine("[ForestBinder] 빈 슬롯 없음");
                    }
                    break;
                }

                TreeTile tile = _pending[0];
                bool hiRes;
                if (TryBake(tile, out hiRes))
                {
                    int slot = _freeSlots.Pop();
                    _forest.UploadSlot(slot, _scratch, tile.Count);
                    _slotTile[slot] = tile;
                    _slotHiRes[slot] = hiRes;
                    _tileToSlot[tile] = slot;

                    _pending.RemoveAt(0);
                    _pendingSet.Remove(tile);
                    baked++;
                }
                else
                {
                    // 높이를 아직 못 구함 → 뒤로 보내고 다음 타일 (대기열이 막히지 않게)
                    _pending.RemoveAt(0);
                    _pending.Add(tile);
                }
            }

            // ── 4. 저해상도로 구운 슬롯을 고해상도 높이로 다시 굽기 ──
            int rebaked = 0;
            for (int n = 0; n < SLOT_COUNT && rebaked < MAX_REBAKE_PER_FRAME; n++)
            {
                int slot = (_rebakeCursor + n) % SLOT_COUNT;
                TreeTile tile = _slotTile[slot];
                if (tile == null || _slotHiRes[slot]) continue;
                if (!HasZoneHeightAtCenter(tile)) continue;

                _rebakeCursor = (slot + 1) % SLOT_COUNT;   // 실패해도 다음 슬롯부터 (굶지 않게)
                rebaked++;

                bool hiRes;
                if (TryBake(tile, out hiRes))
                {
                    _forest.UploadSlot(slot, _scratch, tile.Count);
                    _slotHiRes[slot] = hiRes;
                }
            }
        }

        /// <summary>모든 슬롯을 비우고 상태를 초기화한다 (해제·다시 불러오기용).</summary>
        public void Clear()
        {
            for (int slot = 0; slot < SLOT_COUNT; slot++)
            {
                if (_slotTile[slot] != null) _forest.ClearSlot(slot);
                _slotTile[slot] = null;
                _slotHiRes[slot] = false;
            }
            _tileToSlot.Clear();
            _seen.Clear();
            _pending.Clear();
            _pendingSet.Clear();
            ResetFreeSlots();
            _rebakeCursor = 0;
            _noSlotLogged = false;
        }

        // =================================================================
        //  굽기
        // =================================================================

        private bool HasZoneHeightAtCenter(TreeTile tile)
        {
            float half = Constants.TERRAIN_ZONE_SIZE * 0.5f;
            return _terrain.SampleZoneHeight(tile.OriginX + half, tile.OriginY + half).HasValue;
        }

        /// <summary>
        /// 타일의 나무를 _scratch 에 채운다 (업로드는 호출 측).
        /// 나무 하나라도 높이를 못 구하면 타일 전체를 포기한다 (0 으로 대체하지 않음).
        /// </summary>
        private bool TryBake(TreeTile tile, out bool hiRes)
        {
            hiRes = false;
            int count = tile.Count;
            byte[] rec = tile.Records;

            for (int i = 0; i < count; i++)
            {
                TreeInstance t = tile.GetInstance(i);
                float scale = SCALE_MIN + t.Scale01 * (SCALE_MAX - SCALE_MIN);
                float r = TRUNK_PROBE_RADIUS * scale;
                float x = t.WorldX, y = t.WorldY;

                // 줄기 주변 5점 중 가장 낮은 높이 → 경사면에서도 뿌리가 공중에 뜨지 않게
                float? h0 = _terrain.SampleHeight(x, y);
                float? h1 = _terrain.SampleHeight(x + r, y);
                float? h2 = _terrain.SampleHeight(x - r, y);
                float? h3 = _terrain.SampleHeight(x, y + r);
                float? h4 = _terrain.SampleHeight(x, y - r);
                if (!h0.HasValue || !h1.HasValue || !h2.HasValue || !h3.HasValue || !h4.HasValue)
                    return false;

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
                    Species = Math.Min((int)t.Species, _speciesCount - 1),
                };
            }

            hiRes = HasZoneHeightAtCenter(tile);
            return true;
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