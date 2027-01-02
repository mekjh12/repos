using Common;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Terrain.Edit;
using Terrain.Streamer;
using Structures;

namespace KoreaVillage
{
    /// <summary>
    /// # 월드 곳곳에 마을 놓기 (WorldVillageMaker)
    /// 월드를 2 km 칸으로 나누어 칸마다 마을 하나를 놓는다. 캐릭터에서 가까운 칸부터 한다
    ///
    /// ## 순서 (칸 하나)
    /// 1. 메인 스레드: 바뀐 존의 저장을 먼저 맡긴다. 그래야 백그라운드가 방금 지은 집도 본다
    /// 2. 백그라운드: 칸 안의 존을 읽는다. 자동으로 놓은 집이 이미 있으면 건너뛴다
    /// 3. 백그라운드: 자리(`VillageSiteFinder`)를 찾아 따로 둔 저장소에 마을(`VillageMaker`)을 만든다
    /// 4. 메인 스레드: 바뀐 존을 합친다. 올라와 있는 존에는 새것만 더하고, 나머지는 존을 통째로 저장한다. 마을 나무도 심는다
    ///
    /// ## 다시 하기
    /// - 멈췄다가 다시 시작하면 마을이 있는 칸을 건너뛰므로 하던 곳부터 이어진다
    /// - 씨앗이 칸마다 정해져 있어, 지우고 다시 놓으면 같은 마을이 나온다
    /// - 백그라운드에서 만드는 동안 사용자가 그 칸을 고쳤으면 버리고 다시 만든다
    ///
    /// ---
    /// > 공개 함수는 메인 스레드에서 부른다
    /// ! `Dispose` 는 지형의 pack 과 `StructureStreamer` 를 닫기 전에 부른다
    /// </summary>
    public sealed class WorldVillageMaker : IDisposable
    {
        private const int ZONES_PER_CELL = VillageSiteFinder.CELL_SIZE / Constants.TERRAIN_ZONE_SIZE;     // 칸 한 변의 존 수
        private const int MIN_HOUSEHOLDS = 3;           // 집이 이보다 적게 들어선 자리는 버린다
        private const int REMOVE_BATCH = 64;            // 지울 때 한 번에 읽는 존의 수
        private const double STEP_MS = 20.0;            // 백그라운드에서 멈추라는 말이 있는지 보는 간격 (ms)

        /// <summary>백그라운드에서 바꾼 존 하나</summary>
        private struct ChangedZone
        {
            public StructureZone Zone;      // 바뀐 내용 전체
            public int FirstBuilding;       // 새 건물이 시작하는 자리 (`Zone.Buildings`)
            public int FirstPiece;          // 새 조각이 시작하는 자리 (`Zone.Pieces`)
        }

        /// <summary>백그라운드에서 한 일의 결과</summary>
        private sealed class Result
        {
            public readonly List<ChangedZone> Zones = new List<ChangedZone>();     // 바뀐 존
            public readonly List<GeneratedTree> Trees = new List<GeneratedTree>(); // 심을 나무
            public int Households;          // 놓은 살림집의 수. 0 이면 마을을 놓지 않았다
            public int Removed;             // 지운 집의 수
        }

        private readonly StructureStore _store;                 // 캐릭터 둘레의 구조물
        private readonly StructureStreamer _streamer;           // 존 파일
        private readonly TreeStreamer _treeStreamer;            // 마을 나무를 심고 지우는 곳 (null = 나무 없음)
        private readonly TilePackReader _nearElevation;         // 정밀한 높이 (null = 파일 없음)
        private readonly PackVillageGround _ground;             // 땅. 백그라운드에서만 쓴다
        private readonly VillageSiteFinder _finder;             // 자리 찾기. 백그라운드에서만 쓴다
        private readonly HashSet<(int x, int y)> _touched = new HashSet<(int x, int y)>();      // 백그라운드에서 일하는 동안 바뀐 존
        private readonly List<Building> _buildings = new List<Building>();      // 지울 건물 (재사용)
        private readonly List<Piece> _pieces = new List<Piece>();               // 지울 조각 (재사용)
        private List<(int x, int y)> _targets = new List<(int x, int y)>();     // 할 일: 마을을 놓을 칸, 또는 지울 존
        private Blueprint[] _blueprints;                        // 쓸 도면. 시작할 때의 사본이다
        private Task<Result> _task;                             // 백그라운드에서 하는 일 (null = 없음)
        private volatile bool _isStopping;                      // 백그라운드에게 그만두라고 알린다

        /// <summary>놓인 성벽. 집을 그 둘레에 놓지 않는다. 없으면 null</summary>
        public RampartField Ramparts { get; set; }

        /// <summary>하는 중인가</summary>
        public bool IsRunning { get; private set; }

        /// <summary>지우는 중인가. 아니면 놓는 중이다</summary>
        public bool IsRemoving { get; private set; }

        /// <summary>끝낸 칸이나 존의 수</summary>
        public int DoneCount { get; private set; }

        /// <summary>모든 칸이나 존의 수</summary>
        public int TotalCount => _targets.Count;

        /// <summary>이번에 놓은 마을의 수</summary>
        public int VillageCount { get; private set; }

        /// <summary>이번에 놓거나 지운 집의 수. 놓을 때는 살림집만 센다</summary>
        public int HouseCount { get; private set; }

        /// <summary>이번에 심은 나무의 수</summary>
        public int TreeCount { get; private set; }

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="store">캐릭터 둘레의 구조물</param>
        /// <param name="streamer">존 파일을 읽고 저장하는 스트리머</param>
        /// <param name="terrain">지형. 고도, 길, 물의 파일을 함께 쓴다</param>
        public WorldVillageMaker(StructureStore store, StructureStreamer streamer, TerrainStreamingManager2 terrain)
        {
            if (terrain == null) throw new ArgumentNullException(nameof(terrain));

            _store = store ?? throw new ArgumentNullException(nameof(store));
            _streamer = streamer ?? throw new ArgumentNullException(nameof(streamer));
            _treeStreamer = terrain.NearTreeStreamer;
            _nearElevation = terrain.NearElevationPack;
            if (_nearElevation != null)
            {
                _ground = new PackVillageGround(_nearElevation, terrain.MidElevationPack, terrain.MidFeaturePack, terrain.NearZoneStreamer.EditFolder, terrain.NearZoneStreamer.Land, terrain.NearZoneStreamer.Shaper);
                _finder = new VillageSiteFinder(_ground);
            }
            _store.ZoneChanged += OnZoneChanged;
        }

        /// <summary>마을 놓기를 시작한다. 고도 파일이나 살림집 도면이 없으면 false.</summary>
        /// <param name="blueprints">도면 목록</param>
        /// <param name="worldX">캐릭터의 월드 X. 가까운 칸부터 놓는다</param>
        /// <param name="worldY">캐릭터의 월드 Y</param>
        public bool Start(IReadOnlyList<Blueprint> blueprints, double worldX, double worldY)
        {
            if (blueprints == null) throw new ArgumentNullException(nameof(blueprints));

            Stop();
            if (_nearElevation == null || !new VillageBlueprints(blueprints).HasHouse) return false;

            _ground.CopyWalls(Ramparts);
            _blueprints = new Blueprint[blueprints.Count];
            for (int i = 0; i < _blueprints.Length; i++) _blueprints[i] = blueprints[i];
            Begin(VillageSiteFinder.CollectCells(_nearElevation, worldX, worldY), false);
            return true;
        }

        /// <summary>월드에서 자동으로 놓은 것을 모두 지우기 시작한다. `VillageMaker` 로 놓은 마을도 지운다.</summary>
        public void StartRemoval()
        {
            Stop();
            _streamer.SaveNow();
            Begin(_streamer.CollectSavedZones(), true);
        }

        /// <summary>그만둔다. 이미 놓은 것은 남는다. 백그라운드에서 하던 일이 끝나기를 잠깐 기다린다.</summary>
        public void Stop()
        {
            IsRunning = false;
            if (_task == null) return;

            _isStopping = true;
            try
            {
                _task.Wait();
            }
            catch (AggregateException ex)
            {
                Console.WriteLine($"[Village] 멈추는 중 오류: {ex.InnerException}");
            }
            _task = null;
            _isStopping = false;
        }

        /// <summary>끝난 일을 합치고 다음 일을 맡긴다. 매 프레임 부른다.</summary>
        /// <param name="worldX">캐릭터의 월드 X. 그 자리에는 집을 놓지 않는다</param>
        /// <param name="worldY">캐릭터의 월드 Y</param>
        public void Update(double worldX, double worldY)
        {
            if (!IsRunning) return;

            if (_task != null)
            {
                if (!_task.IsCompleted) return;
                Finish(_task);
                _task = null;
            }
            if (DoneCount >= _targets.Count)
            {
                if (IsRemoving) _treeStreamer?.RemoveGenerated(null);
                IsRunning = false;
                return;
            }

            _streamer.SaveNow();
            _touched.Clear();
            int index = DoneCount;
            if (IsRemoving) _task = Task.Run(() => RemoveBatch(index));
            else _task = Task.Run(() => BuildCell(_targets[index].x, _targets[index].y, worldX, worldY));
        }

        public void Dispose()
        {
            Stop();
            _store.ZoneChanged -= OnZoneChanged;
        }

        private void Begin(List<(int x, int y)> targets, bool isRemoving)
        {
            _targets = targets;
            IsRemoving = isRemoving;
            DoneCount = 0;
            VillageCount = 0;
            HouseCount = 0;
            TreeCount = 0;
            IsRunning = true;
        }

        private void OnZoneChanged(int zoneX, int zoneY)
        {
            if (IsRunning) _touched.Add((zoneX, zoneY));
        }

        /// <summary>끝난 일을 합친다. 그사이 사용자가 고친 곳이면 버리고, 다음에 같은 일을 다시 한다.</summary>
        private void Finish(Task<Result> task)
        {
            int count = IsRemoving ? Math.Min(REMOVE_BATCH, _targets.Count - DoneCount) : 1;
            if (task.IsFaulted)
            {
                Console.WriteLine($"[Village] ({_targets[DoneCount].x}, {_targets[DoneCount].y}) 를 건너뜀: {task.Exception.InnerException}");
                DoneCount += count;
                return;
            }

            Result result = task.Result;
            for (int i = 0; i < result.Zones.Count; i++)
                if (IsTouched(result.Zones[i].Zone)) return;

            for (int i = 0; i < result.Zones.Count; i++)
            {
                ChangedZone changed = result.Zones[i];
                if (!_streamer.IsLoaded(changed.Zone.ZoneX, changed.Zone.ZoneY)) _streamer.ReplaceZone(changed.Zone);
                else if (IsRemoving) RemoveLoaded(changed.Zone.ZoneX, changed.Zone.ZoneY);
                else AddLoaded(changed);
            }
            if (_treeStreamer != null) TreeCount += _treeStreamer.PlantGenerated(result.Trees);
            DoneCount += count;
            HouseCount += result.Households + result.Removed;
            if (result.Households > 0) VillageCount++;
        }

        /// <summary>그사이 사용자가 고친 존인가. 놓을 때는 둘레의 존까지 본다 (경계에 걸친 집과 겹치지 않게)</summary>
        private bool IsTouched(StructureZone zone)
        {
            if (_touched.Count == 0) return false;

            int reach = IsRemoving ? 0 : 1;
            for (int y = -reach; y <= reach; y++)
                for (int x = -reach; x <= reach; x++)
                    if (_touched.Contains((zone.ZoneX + x, zone.ZoneY + y))) return true;
            return false;
        }

        /// <summary>올라와 있는 존에 새로 놓은 것만 더한다. 번호는 새로 받는다.</summary>
        private void AddLoaded(ChangedZone changed)
        {
            for (int i = changed.FirstBuilding; i < changed.Zone.Buildings.Count; i++)
            {
                changed.Zone.Buildings[i].Id = 0;
                _store.AddBuilding(changed.Zone.Buildings[i]);
            }
            for (int i = changed.FirstPiece; i < changed.Zone.Pieces.Count; i++)
            {
                changed.Zone.Pieces[i].Id = 0;
                _store.Add(changed.Zone.Pieces[i]);
            }
        }

        /// <summary>올라와 있는 존에서 자동으로 놓은 것을 지운다.</summary>
        private void RemoveLoaded(int zoneX, int zoneY)
        {
            StructureZone zone = _store.FindZone(zoneX, zoneY);
            if (zone == null) return;

            CollectGenerated(zone, _buildings, _pieces);
            for (int i = 0; i < _buildings.Count; i++) _store.RemoveBuilding(_buildings[i]);
            for (int i = 0; i < _pieces.Count; i++) _store.Remove(_pieces[i]);
        }

        /// <summary>(백그라운드) 칸 하나에 마을을 만든다.</summary>
        private Result BuildCell(int cellX, int cellY, double playerX, double playerY)
        {
            Result result = new Result();
            try
            {
                List<(double x, double y)> sites = new List<(double x, double y)>();
                if (HasVillage(LoadCell(cellX, cellY, null))) return result;

                _finder.Find(cellX, cellY, sites);
                for (int i = 0; i < sites.Count && !_isStopping; i++)
                {
                    Dictionary<(int, int), ChangedZone> before = new Dictionary<(int, int), ChangedZone>();
                    StructureStore store = LoadCell(cellX, cellY, before);
                    PiecePlacer piecePlacer = new PiecePlacer(store, _ground.SampleHeight);
                    VillageMaker maker = new VillageMaker(store, new BuildingPlacer(store, piecePlacer), piecePlacer, _ground);
                    if (!maker.Start(_blueprints, sites[i].x, sites[i].y, null, VillageSiteFinder.GetSeed(cellX, cellY) + i)) return result;

                    maker.KeepClear(playerX, playerY);
                    while (maker.IsRunning && !_isStopping) maker.Step(STEP_MS);
                    if (maker.IsRunning || maker.PlacedCount < MIN_HOUSEHOLDS) continue;

                    CollectChanged(store, before, result.Zones);
                    result.Trees.AddRange(maker.Trees);
                    result.Households = maker.PlacedCount;
                    break;
                }
                return result;
            }
            finally
            {
                _ground.Clear();
            }
        }

        /// <summary>(백그라운드) 칸 안의 존을 새 저장소에 읽는다.</summary>
        /// <param name="before">읽은 존의 건물과 조각 수를 적을 곳. 필요 없으면 null</param>
        private StructureStore LoadCell(int cellX, int cellY, Dictionary<(int, int), ChangedZone> before)
        {
            StructureStore store = new StructureStore(Constants.TERRAIN_ZONE_SIZE);
            for (int i = 0; i < ZONES_PER_CELL * ZONES_PER_CELL && !_isStopping; i++)
            {
                int zoneX = cellX * ZONES_PER_CELL + i % ZONES_PER_CELL, zoneY = cellY * ZONES_PER_CELL + i / ZONES_PER_CELL;
                StructureZone zone = _streamer.ReadSavedZone(zoneX, zoneY);
                if (zone == null) continue;

                store.AddZone(zone);
                before?.Add((zoneX, zoneY), new ChangedZone { Zone = zone, FirstBuilding = zone.Buildings.Count, FirstPiece = zone.Pieces.Count });
            }
            return store;
        }

        /// <summary>(백그라운드) 존 여러 개에서 자동으로 놓은 것을 지운다.</summary>
        private Result RemoveBatch(int first)
        {
            Result result = new Result();
            List<Building> buildings = new List<Building>();
            List<Piece> pieces = new List<Piece>();
            for (int i = first; i < Math.Min(first + REMOVE_BATCH, _targets.Count) && !_isStopping; i++)
            {
                StructureZone zone = _streamer.ReadSavedZone(_targets[i].x, _targets[i].y);
                if (zone == null) continue;

                CollectGenerated(zone, buildings, pieces);
                if (buildings.Count == 0 && pieces.Count == 0) continue;

                for (int k = 0; k < buildings.Count; k++) zone.RemoveBuilding(buildings[k]);
                for (int k = 0; k < pieces.Count; k++) zone.Remove(pieces[k]);
                result.Zones.Add(new ChangedZone { Zone = zone });
                result.Removed += buildings.Count;
            }
            return result;
        }

        /// <summary>자동으로 놓은 집이 있는가</summary>
        private static bool HasVillage(StructureStore store)
        {
            foreach (StructureZone zone in store.Zones)
                for (int i = 0; i < zone.Buildings.Count; i++)
                    if (zone.Buildings[i].IsGenerated) return true;
            return false;
        }

        /// <summary>새로 놓은 것이 있는 존을 모은다. 새것은 언제나 목록의 뒤에 붙는다.</summary>
        private static void CollectChanged(StructureStore store, Dictionary<(int, int), ChangedZone> before, List<ChangedZone> output)
        {
            foreach (StructureZone zone in store.Zones)
            {
                before.TryGetValue((zone.ZoneX, zone.ZoneY), out ChangedZone changed);      // 없던 존이면 0 부터 모두 새것이다
                changed.Zone = zone;
                if (changed.FirstBuilding < zone.Buildings.Count || changed.FirstPiece < zone.Pieces.Count) output.Add(changed);
            }
        }

        /// <summary>자동으로 놓은 건물과 조각을 모은다. (목록을 먼저 비운다)</summary>
        private static void CollectGenerated(StructureZone zone, List<Building> buildings, List<Piece> pieces)
        {
            buildings.Clear();
            pieces.Clear();
            for (int i = 0; i < zone.Buildings.Count; i++) if (zone.Buildings[i].IsGenerated) buildings.Add(zone.Buildings[i]);
            for (int i = 0; i < zone.Pieces.Count; i++) if (zone.Pieces[i].IsGenerated && zone.Pieces[i].Kind.Role != PieceRole.Bridge) pieces.Add(zone.Pieces[i]);     // 다리는 `WorldBridgeMaker` 의 것이다
        }
    }
}