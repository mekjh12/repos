using Common;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Landscape;
using OpenGL;
using Terrain.Streamer;
using Structures;

namespace KoreaVillage
{
    /// <summary>
    /// # 월드의 길에 다리 놓기 (WorldBridgeMaker)
    /// 길이 강을 건너는 곳(`RoadCrossingFinder`)마다 다리(`BridgePlanner`)를 하나씩 놓는다. 캐릭터에서 가까운 곳부터 한다
    ///
    /// | 길 | 놓는 다리 |
    /// |---|---|
    /// | 작은 길, 짧고 얕은 물 | 징검다리. 놓을 수 없으면 섶다리 |
    /// | 큰길, 넓거나 깊은 물 | 섶다리 |
    /// | 다리를 놓을 수 없거나 `BRIDGE_LENGTH` 보다 넓은 강 | 양쪽 물가에 나루터와 나룻배 (`FerryPlanner`) |
    ///
    /// 다리를 다 놓은 뒤에는 월드의 마을을 보고, 강가 마을마다 나루터와 나룻배를 하나 놓는다
    ///
    /// ## 순서 (중거리 타일 하나)
    /// 1. 백그라운드: 길과 물의 그림에서 건너는 곳을 찾고, 정밀한 높이로 다리를 짠다. 저장된 구조물을 읽어 집과 부딪히지 않게 한다
    /// 2. 메인 스레드: 조각을 넣는다. 올라와 있는 존은 저장소에, 나머지는 존 파일에 넣는다
    ///
    /// - 나란히 `MIN_GAP` 안에 다리가 이미 있으면 건너뛴다. 멈췄다가 다시 해도 겹치지 않고, 손으로 놓은 다리도 그대로 둔다
    /// - 강 밖의 타일은 보지 않는다. 마을은 `VillageSiteFinder` 의 칸마다 하나로 본다
    /// - 놓은 조각에는 `IsGenerated` 표시가 남는다. 지울 때는 그 표시가 있는 다리와 배만 지운다. 마을 지우기는 다리를 지우지 않는다
    ///
    /// ---
    /// > 공개 함수는 메인 스레드에서 부른다
    /// ! `Dispose` 는 지형의 pack 과 `StructureStreamer` 를 닫기 전에 부른다
    /// </summary>
    public sealed class WorldBridgeMaker : IDisposable
    {
        private const int TILE_SIZE = Constants.TERRAIN_TILE_SIZE_LOW;      // 한 번에 살피는 네모 (m)
        private const int ZONE_SIZE = Constants.TERRAIN_ZONE_SIZE;          // 존 한 변 (m)
        private const int ZONES = TILE_SIZE / ZONE_SIZE;                    // 타일 한 변의 존 수
        private const int REMOVE_BATCH = 64;            // 지울 때 한 번에 읽는 존의 수
        private const float MIN_GAP = 25.0f;            // 나란한 다리 사이의 가장 짧은 거리 (m)
        private const float STONES_LENGTH = 45.0f;      // 이보다 긴 곳에는 징검다리를 놓지 않는다 (m)
        private const float START_BACK = 3.0f;          // 물가에서 이만큼 물러나 짜기 시작한다 (m)
        private const float BRIDGE_LENGTH = 215.0f;     // 이보다 넓은 강에는 다리를 놓지 않는다 (m). `BridgePlanner` 의 섶다리보다 짧게
        private const int CELL_SIZE = VillageSiteFinder.CELL_SIZE;          // 마을을 찾는 칸 한 변 (m)
        private const int CELL_ZONES = CELL_SIZE / ZONE_SIZE;               // 그 칸 한 변의 존 수
        private const int MIN_HOUSES = 3;               // 저절로 놓은 집이 이보다 적으면 마을로 보지 않는다
        private const float SLACK = 12.0f;              // 짠 다리가 건너는 곳보다 이만큼까지 길어도 된다 (m). 더 길면 엉뚱한 물가에 닿은 것이다
        private static readonly float[] SIDE_STEPS = { 0.0f, 3.0f, -3.0f, 6.0f, -6.0f, 10.0f, -10.0f };      // 놓을 수 없을 때 길의 옆으로 옮겨 보는 거리 (m)

        /// <summary>백그라운드에서 한 일의 결과</summary>
        private sealed class Result
        {
            public readonly List<BridgePlan> Plans = new List<BridgePlan>();            // 놓을 다리
            public readonly List<StructureZone> Cleared = new List<StructureZone>();    // 다리를 뺀 존
            public int Known;           // 다리가 이미 있던 곳의 수
            public int Failed;          // 놓을 수 없던 곳의 수
        }

        private readonly StructureStore _store;                 // 캐릭터 둘레의 구조물
        private readonly StructureStreamer _streamer;           // 존 파일
        private readonly PackVillageGround _ground;             // 높이와 길, 물. 백그라운드에서만 쓴다 (null = 고도 파일 없음)
        private readonly RoadCrossingFinder _finder;            // 건너는 곳 찾기. 백그라운드에서만 쓴다
        private List<(int x, int y)> _targets = new List<(int x, int y)>();     // 할 일: 살필 타일, 또는 지울 존
        private int _tileCount;                                 // 할 일 가운데 다리를 놓을 타일의 수. 그 뒤는 마을을 찾을 칸이다
        private RiverMap _map;                                  // 강의 지도
        private BoatStore _boats;                               // 나루터에 대는 배를 넣는 곳
        private Task<Result> _task;                             // 백그라운드에서 하는 일 (null = 없음)

        /// <summary>하는 중인가</summary>
        public bool IsRunning { get; private set; }

        /// <summary>지우는 중인가. 아니면 놓는 중이다</summary>
        public bool IsRemoving { get; private set; }

        /// <summary>끝낸 타일이나 존의 수</summary>
        public int DoneCount { get; private set; }

        /// <summary>모든 타일이나 존의 수</summary>
        public int TotalCount => _targets.Count;

        /// <summary>이번에 놓은 징검다리의 수</summary>
        public int StoneCount { get; private set; }

        /// <summary>이번에 놓은 섶다리의 수</summary>
        public int BrushCount { get; private set; }

        /// <summary>이번에 놓은 나루터의 수</summary>
        public int LandingCount { get; private set; }

        /// <summary>이번에 놓거나 지운 배의 수</summary>
        public int BoatCount { get; private set; }

        /// <summary>다리나 나루터가 이미 있어 건너뛴 곳의 수</summary>
        public int KnownCount { get; private set; }

        /// <summary>다리도 나루터도 놓을 수 없던 곳의 수. 까닭은 콘솔에 나온다</summary>
        public int FailedCount { get; private set; }

        /// <summary>이번에 지운 조각의 수</summary>
        public int RemovedCount { get; private set; }

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="store">캐릭터 둘레의 구조물</param>
        /// <param name="streamer">존 파일을 읽고 저장하는 스트리머</param>
        /// <param name="terrain">지형. 고도, 길, 물의 파일을 함께 쓴다</param>
        public WorldBridgeMaker(StructureStore store, StructureStreamer streamer, TerrainStreamingManager2 terrain)
        {
            if (terrain == null) throw new ArgumentNullException(nameof(terrain));

            _store = store ?? throw new ArgumentNullException(nameof(store));
            _streamer = streamer ?? throw new ArgumentNullException(nameof(streamer));
            if (terrain.NearElevationPack == null || terrain.MidFeaturePack == null) return;

            ZoneStreamer zones = terrain.NearZoneStreamer;
            _ground = new PackVillageGround(terrain.NearElevationPack, terrain.MidElevationPack, terrain.MidFeaturePack, zones.EditFolder, zones.Land, zones.Shaper);
            _finder = new RoadCrossingFinder(_ground.SampleFeatures);
        }

        /// <summary>다리 놓기를 시작한다. 지형 파일이 없으면 false.</summary>
        /// <param name="map">강의 지도</param>
        /// <param name="boats">나루터에 대는 배를 넣는 곳</param>
        /// <param name="ramparts">놓인 성벽. 나루터가 피한다. 없으면 null</param>
        /// <param name="worldX">캐릭터의 월드 X. 가까운 곳부터 놓는다</param>
        /// <param name="worldY">캐릭터의 월드 Y</param>
        public bool Start(RiverMap map, BoatStore boats, RampartField ramparts, double worldX, double worldY)
        {
            if (map == null) throw new ArgumentNullException(nameof(map));
            if (boats == null) throw new ArgumentNullException(nameof(boats));

            Stop();
            if (_ground == null) return false;

            List<(int x, int y)> targets = CollectSquares(map, TILE_SIZE, worldX, worldY);
            int tileCount = targets.Count;
            targets.AddRange(CollectSquares(map, CELL_SIZE, worldX, worldY));
            _ground.CopyWalls(ramparts);
            _map = map;
            _boats = boats;
            Begin(targets, false);
            _tileCount = tileCount;
            return true;
        }

        /// <summary>월드에서 저절로 놓은 다리와 나루터, 배를 모두 지우기 시작한다. 손으로 놓은 것은 남는다.</summary>
        /// <param name="boats">배의 저장소</param>
        public void StartRemoval(BoatStore boats)
        {
            if (boats == null) throw new ArgumentNullException(nameof(boats));

            Stop();
            _streamer.SaveNow();
            Begin(_streamer.CollectSavedZones(), true);
            BoatCount = boats.RemoveGenerated();
            if (BoatCount > 0) boats.Save();
        }

        /// <summary>그만둔다. 이미 놓은 것은 남는다. 백그라운드에서 하던 일이 끝나기를 잠깐 기다린다.</summary>
        public void Stop()
        {
            IsRunning = false;
            if (_task == null) return;

            try
            {
                _task.Wait();
            }
            catch (AggregateException ex)
            {
                Console.WriteLine($"[Bridge] 멈추는 중 오류: {ex.InnerException}");
            }
            _task = null;
        }

        /// <summary>끝난 일을 넣고 다음 일을 맡긴다. 매 프레임 부른다.</summary>
        public void Update()
        {
            if (!IsRunning) return;

            if (_task != null)
            {
                if (!_task.IsCompleted) return;
                if (_task.IsFaulted) Console.WriteLine($"[Bridge] ({_targets[DoneCount].x}, {_targets[DoneCount].y}) 를 건너뜀: {_task.Exception.InnerException}");
                else Finish(_task.Result);
                _task = null;
                DoneCount = Math.Min(_targets.Count, DoneCount + (IsRemoving ? REMOVE_BATCH : 1));
            }
            if (DoneCount >= _targets.Count)
            {
                IsRunning = false;
                return;
            }

            _streamer.SaveNow();        // 방금 지은 것도 백그라운드가 보게 한다
            int index = DoneCount;
            IReadOnlyList<Boat> boats = IsRemoving ? null : CopyBoats();
            if (IsRemoving) _task = Task.Run(() => RemoveBatch(index));
            else if (index < _tileCount) _task = Task.Run(() => PlanTile(_targets[index].x, _targets[index].y, boats));
            else _task = Task.Run(() => PlanVillage(_targets[index].x, _targets[index].y, boats));
        }

        public void Dispose() => Stop();

        private void Begin(List<(int x, int y)> targets, bool isRemoving)
        {
            _targets = targets;
            IsRemoving = isRemoving;
            DoneCount = StoneCount = BrushCount = LandingCount = BoatCount = KnownCount = FailedCount = RemovedCount = 0;
            IsRunning = true;
        }

        /// <summary>다 짠 다리를 넣거나, 다리를 뺀 존을 바꾼다.</summary>
        private void Finish(Result result)
        {
            bool hasNewBoat = false;
            foreach (BridgePlan plan in result.Plans)
            {
                Place(plan);
                if (plan.Kind == BridgeKind.Stones) StoneCount++;
                else if (plan.Kind == BridgeKind.Brush) BrushCount++;
                else
                {
                    LandingCount++;
                    float level = _map.GetLevel(plan.DockX, plan.DockY, ZONE_SIZE) ?? 0.0f;
                    _boats.Add(new Boat(BoatKind.Ferry, plan.DockX, plan.DockY, level, plan.DockYaw) { IsGenerated = true });
                    BoatCount++;
                    hasNewBoat = true;
                }
            }
            if (hasNewBoat) _boats.Save();
            KnownCount += result.Known;
            FailedCount += result.Failed;

            foreach (StructureZone zone in result.Cleared)
            {
                if (_streamer.IsLoaded(zone.ZoneX, zone.ZoneY)) RemoveLoaded(zone.ZoneX, zone.ZoneY);
                else
                {
                    StructureZone saved = _streamer.ReadSavedZone(zone.ZoneX, zone.ZoneY);
                    if (saved == null) continue;
                    RemovedCount += Clear(saved);
                    _streamer.ReplaceZone(saved);
                }
            }
        }

        /// <summary>다리 하나의 조각을 넣는다.</summary>
        private void Place(BridgePlan plan)
        {
            Dictionary<(int, int), StructureZone> saved = new Dictionary<(int, int), StructureZone>();      // 올라와 있지 않은 존
            foreach (Piece piece in plan.Pieces)
            {
                piece.IsGenerated = true;
                if (_streamer.IsLoaded(piece.ZoneX, piece.ZoneY))
                {
                    _store.Add(piece);
                    continue;
                }
                if (!saved.TryGetValue((piece.ZoneX, piece.ZoneY), out StructureZone zone))
                {
                    zone = _streamer.ReadSavedZone(piece.ZoneX, piece.ZoneY) ?? new StructureZone(piece.ZoneX, piece.ZoneY, ZONE_SIZE);
                    saved.Add((piece.ZoneX, piece.ZoneY), zone);
                }
                zone.Add(piece);
            }
            foreach (StructureZone zone in saved.Values) _streamer.ReplaceZone(zone);
        }

        /// <summary>올라와 있는 존에서 저절로 놓은 다리를 지운다.</summary>
        private void RemoveLoaded(int zoneX, int zoneY)
        {
            StructureZone zone = _store.FindZone(zoneX, zoneY);
            if (zone == null) return;
            List<Piece> pieces = CollectGenerated(zone);
            foreach (Piece piece in pieces) _store.Remove(piece);
            RemovedCount += pieces.Count;
        }

        /// <summary>(백그라운드) 타일 하나에서 건너는 곳을 찾아 다리를 짠다.</summary>
        private Result PlanTile(int tileX, int tileY, IReadOnlyList<Boat> boats)
        {
            Result result = new Result();
            try
            {
                double left = tileX * (double)TILE_SIZE, bottom = tileY * (double)TILE_SIZE;
                _ground.Prepare(left + TILE_SIZE * 0.5, bottom + TILE_SIZE * 0.5, TILE_SIZE * 0.5f + RoadCrossingFinder.MARGIN);
                List<RoadCrossing> crossings = new List<RoadCrossing>();
                _finder.Find(left, bottom, TILE_SIZE, crossings);
                if (crossings.Count == 0) return result;

                StructureStore store = LoadAround(tileX * ZONES, tileY * ZONES, ZONES);
                BridgePlanner planner = new BridgePlanner(store, _ground.SampleHeight) { Map = _map };
                FerryPlanner ferries = new FerryPlanner(store, planner, _map, _ground, boats);
                List<RoadCrossing> open = new List<RoadCrossing>();         // 다리를 놓지 못한 곳
                List<string> reasons = new List<string>();                  // 그 까닭
                foreach (RoadCrossing crossing in crossings)
                {
                    if (HasBridge(store, crossing))
                    {
                        result.Known++;
                        continue;
                    }
                    BridgePlan plan = Plan(planner, crossing, out string problem);
                    if (plan == null)
                    {
                        open.Add(crossing);
                        reasons.Add(problem);
                        continue;
                    }
                    foreach (Piece piece in plan.Pieces) store.Add(piece);      // 다음 다리가 이것을 피한다. 번호는 넣을 때 새로 받는다
                    result.Plans.Add(plan);
                }
                for (int i = 0; i < open.Count; i++)
                {
                    int before = result.Plans.Count;
                    if (!ferries.TryPlanCrossing(open[i], result.Plans))
                    {
                        result.Failed++;
                        Console.WriteLine($"[Bridge] 놓지 못함 ({(open[i].X0 + open[i].X1) * 0.5:F0}, {(open[i].Y0 + open[i].Y1) * 0.5:F0}) 폭 {open[i].Length:F0} m: {reasons[i]}");
                    }
                    else if (result.Plans.Count == before) result.Known++;
                }
                foreach (BridgePlan plan in result.Plans)
                    foreach (Piece piece in plan.Pieces) piece.Id = 0;
                return result;
            }
            finally
            {
                _ground.Clear();
            }
        }

        /// <summary>(백그라운드) 칸 하나의 마을이 강가에 있으면 나루터를 짠다.</summary>
        private Result PlanVillage(int cellX, int cellY, IReadOnlyList<Boat> boats)
        {
            Result result = new Result();
            try
            {
                StructureStore store = LoadAround(cellX * CELL_ZONES, cellY * CELL_ZONES, CELL_ZONES);
                List<Vertex2f> houses = new List<Vertex2f>();
                foreach (StructureZone zone in store.Zones)
                {
                    if ((int)Math.Floor(zone.ZoneX / (double)CELL_ZONES) != cellX || (int)Math.Floor(zone.ZoneY / (double)CELL_ZONES) != cellY) continue;
                    foreach (Building building in zone.Buildings)
                        if (building.IsGenerated) houses.Add(new Vertex2f(zone.ZoneX * (float)ZONE_SIZE + building.LocalX, zone.ZoneY * (float)ZONE_SIZE + building.LocalY));
                }
                if (houses.Count < MIN_HOUSES) return result;

                float left = float.MaxValue, bottom = float.MaxValue, right = float.MinValue, top = float.MinValue;
                foreach (Vertex2f house in houses)
                {
                    left = Math.Min(left, house.x);
                    right = Math.Max(right, house.x);
                    bottom = Math.Min(bottom, house.y);
                    top = Math.Max(top, house.y);
                }
                _ground.Prepare((left + right) * 0.5, (bottom + top) * 0.5, Math.Max(right - left, top - bottom) * 0.5f + FerryPlanner.VILLAGE_REACH);

                BridgePlanner planner = new BridgePlanner(store, _ground.SampleHeight) { Map = _map };
                FerryPlanner ferries = new FerryPlanner(store, planner, _map, _ground, boats);
                bool? isPlanned = ferries.TryPlanVillage(houses, result.Plans, out bool isKnown);
                if (isKnown) result.Known++;
                if (isPlanned == false) Console.WriteLine($"[Bridge] 강가 마을에 나루터를 놓지 못함 ({(left + right) * 0.5f:F0}, {(bottom + top) * 0.5f:F0})");
                foreach (BridgePlan plan in result.Plans)
                    foreach (Piece piece in plan.Pieces) piece.Id = 0;
                return result;
            }
            finally
            {
                _ground.Clear();
            }
        }

        /// <summary>건너는 곳 하나의 다리를 짠다. 안 되면 길의 옆으로 조금씩 옮겨 본다. 끝내 안 되면 null.</summary>
        private static BridgePlan Plan(BridgePlanner planner, RoadCrossing crossing, out string problem)
        {
            float dirX = (float)((crossing.X1 - crossing.X0) / crossing.Length), dirY = (float)((crossing.Y1 - crossing.Y0) / crossing.Length);
            bool canStones = !crossing.IsMainRoad && crossing.Length <= STONES_LENGTH;
            problem = null;
            if (crossing.Length > BRIDGE_LENGTH)
            {
                problem = "강이 너무 넓음";
                return null;
            }
            for (int kind = canStones ? 0 : 1; kind < 2; kind++)
                foreach (float side in SIDE_STEPS)
                {
                    float x = (float)crossing.X0 - dirX * START_BACK - dirY * side, y = (float)crossing.Y0 - dirY * START_BACK + dirX * side;
                    if (planner.TryPlan((BridgeKind)kind, x, y, dirX, dirY, out BridgePlan plan, out string reason))
                    {
                        if (plan.Length <= crossing.Length + SLACK) return plan;
                        reason = "맞은편 물가를 찾지 못함";
                    }
                    if (side == 0.0f) problem = reason;
                }
            return null;
        }

        /// <summary>건너는 곳의 가운데 부분에 다리가 이미 있는가. 물가만 보면 섬 저쪽의 다리를 이쪽의 것으로 잘못 안다.</summary>
        private static bool HasBridge(StructureStore store, RoadCrossing crossing)
        {
            double dirX = (crossing.X1 - crossing.X0) / crossing.Length, dirY = (crossing.Y1 - crossing.Y0) / crossing.Length;
            float reach = MIN_GAP + crossing.Length * 0.25f;
            List<Piece> near = new List<Piece>();
            store.CollectNear((crossing.X0 + crossing.X1) * 0.5, (crossing.Y0 + crossing.Y1) * 0.5, reach, reach, near);
            foreach (Piece piece in near)
            {
                if (piece.Kind.Role != PieceRole.Bridge) continue;
                double x = piece.ZoneX * (double)ZONE_SIZE + piece.LocalX - crossing.X0, y = piece.ZoneY * (double)ZONE_SIZE + piece.LocalY - crossing.Y0;
                double along = x * dirX + y * dirY;
                if (along > crossing.Length * 0.25 && along < crossing.Length * 0.75 && Math.Abs(x * dirY - y * dirX) < MIN_GAP) return true;
            }
            return false;
        }

        /// <summary>(백그라운드) 네모와 둘레의 존을 새 저장소에 읽는다.</summary>
        /// <param name="firstX">네모의 첫 존 X</param>
        /// <param name="firstY">네모의 첫 존 Y</param>
        /// <param name="count">네모 한 변의 존 수</param>
        private StructureStore LoadAround(int firstX, int firstY, int count)
        {
            StructureStore store = new StructureStore(ZONE_SIZE);
            for (int y = -1; y <= count; y++)
                for (int x = -1; x <= count; x++)
                {
                    StructureZone zone = _streamer.ReadSavedZone(firstX + x, firstY + y);
                    if (zone != null) store.AddZone(zone);
                }
            return store;
        }

        /// <summary>(백그라운드) 존 여러 개에서 저절로 놓은 다리가 있는 존을 찾는다.</summary>
        private Result RemoveBatch(int first)
        {
            Result result = new Result();
            for (int i = first; i < Math.Min(first + REMOVE_BATCH, _targets.Count); i++)
            {
                StructureZone zone = _streamer.ReadSavedZone(_targets[i].x, _targets[i].y);
                if (zone != null && CollectGenerated(zone).Count > 0) result.Cleared.Add(zone);
            }
            return result;
        }

        /// <summary>존에서 저절로 놓은 다리를 빼고 뺀 수를 돌려준다.</summary>
        private static int Clear(StructureZone zone)
        {
            List<Piece> pieces = CollectGenerated(zone);
            foreach (Piece piece in pieces) zone.Remove(piece);
            return pieces.Count;
        }

        /// <summary>지금 있는 배를 베낀다. 백그라운드가 피해서 놓는다</summary>
        private List<Boat> CopyBoats()
        {
            List<Boat> boats = new List<Boat>(_boats.Boats.Count);
            foreach (Boat boat in _boats.Boats) boats.Add(new Boat(boat.Kind, boat.X, boat.Y, boat.Z, boat.Yaw));
            return boats;
        }

        /// <summary>강이 지나는 네모를 가까운 것부터 모은다</summary>
        /// <param name="size">네모 한 변 (m). 존의 배수여야 한다</param>
        private static List<(int x, int y)> CollectSquares(RiverMap map, int size, double worldX, double worldY)
        {
            double zones = size / ZONE_SIZE;
            HashSet<(int x, int y)> found = new HashSet<(int x, int y)>();
            foreach (RiverMap.Zone zone in map.Zones) found.Add(((int)Math.Floor(zone.X / zones), (int)Math.Floor(zone.Y / zones)));
            List<(int x, int y)> squares = new List<(int x, int y)>(found);
            double GetDistance((int x, int y) square)
            {
                double dx = (square.x + 0.5) * size - worldX, dy = (square.y + 0.5) * size - worldY;
                return dx * dx + dy * dy;
            }
            squares.Sort((a, b) => GetDistance(a).CompareTo(GetDistance(b)));
            return squares;
        }

        private static List<Piece> CollectGenerated(StructureZone zone)
        {
            List<Piece> pieces = new List<Piece>();
            for (int i = 0; i < zone.Pieces.Count; i++)
                if (zone.Pieces[i].IsGenerated && zone.Pieces[i].Kind.Role == PieceRole.Bridge) pieces.Add(zone.Pieces[i]);
            return pieces;
        }
    }
}
