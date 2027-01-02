using Common;
using Common.Abstractions;
using System;
using System.Collections.Generic;
using Terrain.Streamer;
using Structures;

namespace Landscape
{
    /// <summary>
    /// # 저절로 난 바위 (RockField)
    /// 캐릭터 둘레의 존에 바위를 깔고, 땅이나 집, 비워 둔 땅(논밭)이 바뀌면 그 존만 다시 깐다. 어디에 나는지는 `RockPlanner` 가 정한다
    ///
    /// ## 저장
    /// 바위는 저장하지 않는다. 땅에서 다시 구하면 같은 것이 나온다. 사용자가 지운 것만 번호로 저장한다 (`StructureStore.RemoveWild`)
    ///
    /// ## 다시 까는 때
    /// 존마다 아래의 것을 섞은 값(`GetStamp`)을 적어 두고, 달라지면 다시 깐다. 한 프레임에 존 하나씩, 가까운 것부터 한다
    /// - 둘레의 구조물, 비워 둔 땅, 파거나 닦은 땅
    /// - 이웃 존의 정밀한 높이가 올라왔는가 (경계에서는 옆 존의 땅도 본다)
    /// - 지운 바위의 수
    /// - 강의 지도가 생겼는가
    ///
    /// ---
    /// > 집이나 담장을 놓으면 그 자리의 바위가 비켜난다. 지우면 되돌아온다
    /// ! 메인 스레드 전용이다. 구조물을 읽은 뒤(`StructureStreamer.Update`)에 부른다
    /// </summary>
    public sealed class RockField : IDisposable
    {
        private const int LOAD_RADIUS = ZoneStreamer.RADIUS_NORMAL;     // 까는 거리 (존)
        private const int UNLOAD_RADIUS = LOAD_RADIUS + 1;              // 이보다 멀면 치운다 (존)
        private const float FEATURE_REACH = 20.0f;                      // 존 밖으로 길과 물을 더 읽는 거리 (m)
        private const float RESERVED_GAP = 1.0f;                        // 비워 둔 땅에서 띄우는 거리 (m)
        private const float BUILDING_GAP = 2.5f;                        // 집에서 띄우는 거리 (m)
        private const float PIECE_GAP = 0.6f;                           // 담장과 살림, 놓은 바위에서 띄우는 거리 (m)
        private const float TREE_GAP = 0.3f;                            // 나무 줄기에서 띄우는 거리 (m)
        private const int REST_FRAMES = 8;                              // 깔 것이 없을 때 다시 살피기까지 쉬는 프레임 수
        private const byte YARD_LIMIT = 40;                             // 마당의 흙이 이보다 짙으면 비운다 (0 ~ 255)
        private const int YARD_PIXELS = Constants.TERRAIN_ZONE_SIZE + 1;    // 마당 그림 한 변의 텍셀 수

        private readonly StructureStore _store;                         // 구조물 저장소
        private readonly StructureStore _rocks;                         // 저절로 난 바위
        private readonly StructureStreamer _streamer;                   // 구조물 스트리머
        private readonly TerrainStreamingManager2 _terrain;             // 지형
        private readonly IGroundCover _cover;                           // 마당과 고샅
        private readonly IReservedLand _reserved;                       // 비워 둔 땅
        private readonly FeatureField _features;                        // 길과 물의 거리
        private readonly RockPlanner _planner;                          // 자리 정하기
        private RiverBed _river;                                        // 강. 여울에 바위를 박는다 (null = 강에는 놓지 않는다)
        private readonly Dictionary<(int, int), int> _stamps = new Dictionary<(int, int), int>();   // 깔아 둔 존과, 깔 때의 `GetStamp`
        private readonly List<(int, int)> _keys = new List<(int, int)>();                           // 치울 존 (재사용)
        private readonly List<Piece> _pieces = new List<Piece>();       // 둘레의 조각 (재사용)
        private readonly List<Building> _buildings = new List<Building>();      // 둘레의 건물 (재사용)
        private readonly byte[] _yard = new byte[YARD_PIXELS * YARD_PIXELS];    // 지금 까는 존의 마당 그림
        private int _rest;                                              // 남은 쉬는 프레임 수
        private bool _hasYard;                                          // 지금 까는 존에 마당이 있는가
        private float[] _rapids;                                        // 지금 까는 존의 여울의 세기 (null = 강이 없다)
        private int _zoneX;                                             // 지금 까는 존 X
        private int _zoneY;                                             // 지금 까는 존 Y

        /// <summary>깔아 둔 바위의 수</summary>
        public int Count => _rocks.Count;

        /// <summary>바위의 양 (배). 테마가 정한다. 까는 도중에 바꾸면 이미 깐 존은 그대로이다</summary>
        public float Density
        {
            get => _planner.Density;
            set => _planner.Density = value;
        }

        /// <summary>존의 바위를 깔 때 함께 까는 것 (산길의 돌계단, 길가의 것). 존, 존 한 변의 길이, 지운 번호를 받는다</summary>
        public Action<StructureZone, int, ICollection<uint>> Extra { get; set; }

        /// <summary>존의 `Extra` 를 깔 준비가 되었는가. 아니면 그 존은 다음에 깐다. null 이면 언제나 깐다</summary>
        public Func<int, int, bool> IsExtraReady { get; set; }

        /// <summary>`Extra` 가 까는 것이 모두 바뀔 때마다 달라지는 값. null 이면 바뀌지 않는다</summary>
        public Func<int> ExtraVersion { get; set; }

        /// <summary>강의 수면을 아는 것. 지도가 생기면 여울에 바위를 박는다</summary>
        public RiverBed River
        {
            get => _river;
            set
            {
                _river = value;
                _planner.WaterLevel = (x, y) => _river?.Map?.GetLevel(x, y, _store.ZoneSize);
                _planner.Rapids = GetRapids;
            }
        }

        /// <summary>
        /// 생성자. 저장소의 `Wild` 에 이 바위를 넣는다.
        /// </summary>
        /// <param name="store">구조물 저장소</param>
        /// <param name="streamer">구조물 스트리머. 다 읽은 존에만 깐다</param>
        /// <param name="terrain">지형</param>
        /// <param name="cover">마당과 고샅</param>
        /// <param name="reserved">비워 둔 땅. 논밭처럼 바위가 없어야 하는 곳</param>
        public RockField(StructureStore store, StructureStreamer streamer, TerrainStreamingManager2 terrain, IGroundCover cover, IReservedLand reserved)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _streamer = streamer ?? throw new ArgumentNullException(nameof(streamer));
            _terrain = terrain ?? throw new ArgumentNullException(nameof(terrain));
            _cover = cover ?? throw new ArgumentNullException(nameof(cover));
            _reserved = reserved ?? throw new ArgumentNullException(nameof(reserved));
            _features = new FeatureField(terrain.MidFeaturePack);
            _planner = new RockPlanner((x, y) => _terrain.SampleHeight(x, y), (x, y) => _features.Sample(x, y).Water,
                (x, y) => _features.Sample(x, y).WayEdge, IsBlocked);
            _rocks = new StructureStore(store.ZoneSize);
            _store.Wild = _rocks;
        }

        /// <summary>멀어진 존을 치우고, 새로 다가온 존이나 바뀐 존 하나에 바위를 깐다. 매 프레임 부른다.</summary>
        /// <param name="worldX">캐릭터의 월드 X</param>
        /// <param name="worldY">캐릭터의 월드 Y</param>
        public void Update(float worldX, float worldY)
        {
            if (_rest-- > 0) return;
            _rest = 0;
            int centerX = _store.ToZone(worldX), centerY = _store.ToZone(worldY);
            RemoveFar(centerX, centerY);

            bool isWaiting = false;
            for (int radius = 0; radius <= LOAD_RADIUS; radius++)
            {
                for (int dy = -radius; dy <= radius; dy++)
                {
                    for (int dx = -radius; dx <= radius; dx++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != radius) continue;

                        int zoneX = centerX + dx, zoneY = centerY + dy;
                        if (!_streamer.IsLoaded(zoneX, zoneY) || !HasHeight(zoneX, zoneY)) continue;
                        int stamp = GetStamp(zoneX, zoneY);
                        if (_stamps.TryGetValue((zoneX, zoneY), out int known) && known == stamp) continue;

                        float half = _store.ZoneSize * 0.5f;
                        if (!_features.Prepare(zoneX * (double)_store.ZoneSize + half, zoneY * (double)_store.ZoneSize + half, half + FEATURE_REACH))
                        {
                            isWaiting = true;       // 길과 물을 백그라운드에서 읽는 중이다
                            continue;
                        }
                        if (IsExtraReady != null && !IsExtraReady(zoneX, zoneY))
                        {
                            isWaiting = true;
                            continue;
                        }
                        Lay(zoneX, zoneY);
                        _stamps[(zoneX, zoneY)] = stamp;
                        return;
                    }
                }
            }
            if (isWaiting) return;
            _features.Clear();      // 모두 깔았다. 타일마다 2 MB 이므로 버린다
            _rest = REST_FRAMES;
        }

        /// <summary>바위를 모두 치우고 저장소에서 떼어 낸다.</summary>
        public void Dispose()
        {
            _store.Wild = null;
            _stamps.Clear();
            _features.Clear();
        }

        /// <summary>존 하나의 바위를 새로 깐다.</summary>
        private void Lay(int zoneX, int zoneY)
        {
            _zoneX = zoneX;
            _zoneY = zoneY;
            _hasYard = _cover.FillYards(zoneX, zoneY, _yard, YARD_PIXELS);
            RiverMap map = _river?.Map;
            RiverMap.Zone water = map?.Find(zoneX, zoneY);
            _rapids = water == null ? null : RiverRapids.Make(map, water);
            StructureZone known = _store.FindZone(zoneX, zoneY);
            HashSet<uint> removed = new HashSet<uint>(known?.RemovedIds ?? new uint[0]);
            StructureZone zone = _planner.Plan(zoneX, zoneY, _store.ZoneSize, removed);
            Extra?.Invoke(zone, _store.ZoneSize, removed);

            _rocks.RemoveZone(zoneX, zoneY);
            if (zone.Pieces.Count > 0) _rocks.AddZone(zone);
        }

        private void RemoveFar(int centerX, int centerY)
        {
            _keys.Clear();
            foreach ((int x, int y) key in _stamps.Keys)
                if (Math.Max(Math.Abs(key.x - centerX), Math.Abs(key.y - centerY)) > UNLOAD_RADIUS) _keys.Add(key);

            foreach ((int x, int y) key in _keys)
            {
                _stamps.Remove(key);
                _rocks.RemoveZone(key.x, key.y);
            }
        }

        /// <summary>바위의 자리를 바꾸는 것들을 섞은 값</summary>
        private int GetStamp(int zoneX, int zoneY)
        {
            int stamp = _cover.GetVersion(zoneX, zoneY);
            unchecked
            {
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++) stamp = stamp * 31 + (HasHeight(zoneX + dx, zoneY + dy) ? 1 : 0);
                stamp = stamp * 31 + (ExtraVersion?.Invoke() ?? 0);
                stamp = stamp * 31 + _terrain.GetZoneEditVersion(zoneX, zoneY);
                stamp = stamp * 31 + _reserved.GetVersion(zoneX, zoneY);
                stamp = stamp * 31 + (_store.FindZone(zoneX, zoneY)?.RemovedIds.Length ?? 0);
                stamp = stamp * 31 + (_river?.Map?.Find(zoneX, zoneY) == null ? 0 : 1);
                stamp = stamp * 31 + (_terrain.NearTreeStreamer == null || _terrain.NearTreeStreamer.IsReady ? 1 : 0);
            }
            return stamp;
        }

        /// <summary>존의 정밀한 높이가 올라와 있는가</summary>
        private bool HasHeight(int zoneX, int zoneY)
        {
            return _terrain.SampleZoneHeight((zoneX + 0.5f) * _store.ZoneSize, (zoneY + 0.5f) * _store.ZoneSize).HasValue;
        }

        /// <summary>그 자리의 여울의 세기 (0 ~ 1). 가장 가까운 칸의 값이다 (지금 까는 존 안에서만 부른다)</summary>
        private float GetRapids(float worldX, float worldY)
        {
            if (_rapids == null) return 0.0f;
            int x = Math.Max(0, Math.Min(RiverMap.SIDE - 1, (int)Math.Round((worldX - _zoneX * _store.ZoneSize) / RiverMap.CELL)));
            int y = Math.Max(0, Math.Min(RiverMap.SIDE - 1, (int)Math.Round((worldY - _zoneY * _store.ZoneSize) / RiverMap.CELL)));
            return _rapids[y * RiverMap.SIDE + x];
        }

        /// <summary>그 자리에 마당, 비워 둔 땅, 집, 놓은 조각, 나무가 있는가 (지금 까는 존 안에서만 부른다)</summary>
        private bool IsBlocked(float worldX, float worldY, float radius)
        {
            if (_hasYard)
            {
                int x = Math.Max(0, Math.Min(YARD_PIXELS - 1, (int)Math.Round(worldX - _zoneX * _store.ZoneSize)));
                int y = Math.Max(0, Math.Min(YARD_PIXELS - 1, (int)Math.Round(worldY - _zoneY * _store.ZoneSize)));
                if (_yard[y * YARD_PIXELS + x] > YARD_LIMIT) return true;
            }
            if (_reserved.IsReserved(worldX, worldY, radius + RESERVED_GAP)) return true;

            float side = radius * 2.0f;
            Footprint area = new Footprint(worldX, worldY, side, side, 0.0f);
            _store.CollectBuildingsNear(worldX, worldY, radius + BUILDING_GAP, radius + BUILDING_GAP, _buildings);
            for (int i = 0; i < _buildings.Count; i++)
                if (area.IsOverlapping(Footprint.Of(_buildings[i], _store.ZoneSize), -BUILDING_GAP)) return true;

            _store.CollectNear(worldX, worldY, radius + PIECE_GAP, radius + PIECE_GAP, _pieces);
            for (int i = 0; i < _pieces.Count; i++)
                if (area.IsOverlapping(Footprint.Of(_pieces[i], _store.ZoneSize), -PIECE_GAP)) return true;

            return _terrain.NearTreeStreamer != null && _terrain.NearTreeStreamer.HasTreeNear(worldX, worldY, radius * 0.7f + TREE_GAP);
        }
    }
}
