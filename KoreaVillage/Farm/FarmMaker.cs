using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;
using Terrain.Streamer;
using Structures;

namespace KoreaVillage
{
    /// <summary>
    /// # 마을마다 논밭 만들기 (FarmMaker)
    /// 월드에 저장된 마을을 모두 찾아, 논밭이 없는 마을의 둘레에 논밭을 만든다
    ///
    /// ## 차례
    /// 1. 메인 스레드: 바뀐 구조물의 저장을 맡기고, 심은 나무의 자리를 모은다
    /// 2. 백그라운드: 구조물 파일을 모두 읽어 자동으로 놓은 집을 마을로 묶는다. 90 m 안에 있으면 한 마을이다
    /// 3. 백그라운드: 캐릭터에 가까운 마을부터 배미를 나눈다 (`FarmPlanner`)
    /// 4. 메인 스레드: 만든 논밭을 하나씩 더한다. 땅은 `ZoneStreamer` 가 저절로 닦는다
    ///
    /// - 이미 논밭이 있는 마을은 건너뛴다 -> 멈췄다가 다시 해도 된다
    /// - 마을을 만들 때가 아니라 만든 뒤에 하므로, 전에 만든 마을에도 논밭을 더할 수 있다
    /// > 공개 함수는 메인 스레드에서 부른다
    /// ! `Dispose` 는 지형의 pack 과 `StructureStreamer` 를 닫기 전에 부른다
    /// </summary>
    public sealed class FarmMaker : IDisposable
    {
        private const float VILLAGE_GAP = 90.0f;        // 집 사이가 이보다 가까우면 한 마을로 본다 (m)
        private const int MIN_HOUSES = 3;               // 집이 이보다 적으면 마을로 보지 않는다
        private const float FARM_GAP = 200.0f;          // 이 안에 가운데가 있는 논밭이 있으면 이미 만든 마을이다 (m)
        private const float BUILDING_MARGIN = 6.0f;     // 집 둘레로 비우는 거리 (m)
        private const float PIECE_MARGIN = 5.0f;        // 울타리와 살림 둘레로 비우는 거리 (m)
        private const float TREE_SIZE = 4.0f;           // 심은 나무의 둘레로 비우는 네모의 한 변 (m)

        private readonly StructureStreamer _streamer;   // 존 파일
        private readonly TreeStreamer _treeStreamer;    // 심은 나무 (null = 나무 없음)
        private readonly FarmStore _farms;              // 월드의 논밭
        private readonly PackVillageGround _ground;     // 땅 (null = 고도 파일 없음). 백그라운드에서만 쓴다
        private readonly ConcurrentQueue<Farmland> _results = new ConcurrentQueue<Farmland>();     // 만든 논밭 (백그라운드 -> 메인)
        private Task _task;                             // 백그라운드에서 하는 일 (null = 없음)
        private volatile bool _isStopping;              // 백그라운드에게 그만두라고 알린다
        private volatile int _doneCount;                // 살펴본 마을의 수
        private volatile int _totalCount;               // 살펴볼 마을의 수

        /// <summary>놓인 성벽. 논밭을 그 둘레에 두지 않는다. 없으면 null</summary>
        public RampartField Ramparts { get; set; }

        /// <summary>하는 중인가</summary>
        public bool IsRunning => _task != null;

        /// <summary>살펴본 마을의 수</summary>
        public int DoneCount => _doneCount;

        /// <summary>살펴볼 마을의 수. 구조물을 읽는 동안은 0</summary>
        public int TotalCount => _totalCount;

        /// <summary>이번에 논밭을 만든 마을의 수</summary>
        public int FarmCount { get; private set; }

        /// <summary>이번에 만든 배미의 수</summary>
        public int PlotCount { get; private set; }

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="streamer">존 파일을 읽고 저장하는 스트리머</param>
        /// <param name="terrain">지형</param>
        /// <param name="farms">만든 논밭을 더할 저장소</param>
        public FarmMaker(StructureStreamer streamer, TerrainStreamingManager2 terrain, FarmStore farms)
        {
            if (terrain == null) throw new ArgumentNullException(nameof(terrain));

            _streamer = streamer ?? throw new ArgumentNullException(nameof(streamer));
            _treeStreamer = terrain.NearTreeStreamer;
            _farms = farms ?? throw new ArgumentNullException(nameof(farms));
            if (terrain.NearElevationPack != null) _ground = new PackVillageGround(terrain.NearElevationPack, null, terrain.MidFeaturePack, terrain.NearZoneStreamer.EditFolder, _farms, terrain.NearZoneStreamer.Shaper);
        }

        /// <summary>논밭을 만들기 시작한다. 고도 파일이 없으면 false.</summary>
        /// <param name="worldX">캐릭터의 월드 X. 가까운 마을부터 만든다</param>
        /// <param name="worldY">캐릭터의 월드 Y</param>
        public bool Start(double worldX, double worldY)
        {
            Stop();
            if (_ground == null) return false;

            _ground.CopyWalls(Ramparts);
            _streamer.SaveNow();
            List<(int x, int y)> zones = _streamer.CollectSavedZones();
            List<(double x, double y)> trees = new List<(double x, double y)>();
            _treeStreamer?.CollectPlanted(trees);
            Farmland[] farms = new Farmland[_farms.Count];
            for (int i = 0; i < farms.Length; i++) farms[i] = _farms.Farms[i];

            FarmCount = 0;
            PlotCount = 0;
            _doneCount = 0;
            _totalCount = 0;
            _task = Task.Run(() => MakeAll(zones, trees, farms, worldX, worldY));
            return true;
        }

        /// <summary>만든 논밭을 더한다. 매 프레임 부른다.</summary>
        public void Update()
        {
            if (_task == null) return;

            bool isDone = _task.IsCompleted;        // 먼저 본다. 뒤에 보면 그사이 들어온 것을 놓칠 수 있다
            if (_results.TryDequeue(out Farmland farm))
            {
                Add(farm);
                return;
            }
            if (!isDone) return;

            if (_task.IsFaulted) Console.WriteLine($"[Farm] 논밭을 만들지 못함: {_task.Exception.InnerException}");
            _task = null;
        }

        /// <summary>그만둔다. 이미 만든 것은 더한다. 백그라운드에서 하던 일이 끝나기를 잠깐 기다린다.</summary>
        public void Stop()
        {
            if (_task == null) return;

            _isStopping = true;
            try
            {
                _task.Wait();
            }
            catch (AggregateException ex)
            {
                Console.WriteLine($"[Farm] 멈추는 중 오류: {ex.InnerException}");
            }
            _task = null;
            _isStopping = false;
            while (_results.TryDequeue(out Farmland farm)) Add(farm);
        }

        public void Dispose()
        {
            Stop();
        }

        private void Add(Farmland farm)
        {
            _farms.Add(farm);
            FarmCount++;
            PlotCount += farm.Plots.Count;
        }

        /// <summary>(백그라운드) 마을을 찾아 하나씩 논밭을 만든다.</summary>
        private void MakeAll(List<(int x, int y)> zones, List<(double x, double y)> trees, Farmland[] farms, double worldX, double worldY)
        {
            List<Footprint> houses = new List<Footprint>();
            List<FarmObstacle> obstacles = new List<FarmObstacle>();
            for (int i = 0; i < zones.Count && !_isStopping; i++) ReadZone(zones[i].x, zones[i].y, houses, obstacles);
            for (int i = 0; i < trees.Count; i++) obstacles.Add(new FarmObstacle { Area = new Footprint(trees[i].x, trees[i].y, TREE_SIZE, TREE_SIZE, 0.0f), Margin = 0.0f });

            List<List<Footprint>> villages = GroupVillages(houses);
            List<(double x, double y, List<Footprint> houses)> targets = new List<(double x, double y, List<Footprint> houses)>();
            foreach (List<Footprint> village in villages)
            {
                double x = 0.0, y = 0.0;
                for (int i = 0; i < village.Count; i++)
                {
                    x += village[i].X / village.Count;
                    y += village[i].Y / village.Count;
                }
                if (village.Count >= MIN_HOUSES && !HasFarmNear(farms, x, y)) targets.Add((x, y, village));
            }
            targets.Sort((a, b) => GetSquared(a.x - worldX, a.y - worldY).CompareTo(GetSquared(b.x - worldX, b.y - worldY)));
            _totalCount = targets.Count;

            List<FarmPlot> plots = new List<FarmPlot>();
            foreach (Farmland farm in farms) plots.AddRange(farm.Plots);
            FarmPlanner planner = new FarmPlanner(_ground);
            for (int i = 0; i < targets.Count && !_isStopping; i++)
            {
                try
                {
                    _ground.Prepare(targets[i].x, targets[i].y, FarmPlanner.REACH);
                    Farmland farm = planner.Plan(targets[i].x, targets[i].y, targets[i].houses, obstacles, plots, GetSeed(targets[i].x, targets[i].y));
                    if (farm != null)
                    {
                        plots.AddRange(farm.Plots);
                        _results.Enqueue(farm);
                    }
                }
                finally
                {
                    _ground.Clear();
                }
                _doneCount = i + 1;
            }
        }

        /// <summary>존 하나의 집과, 비워야 할 자리를 모은다.</summary>
        private void ReadZone(int zoneX, int zoneY, List<Footprint> houses, List<FarmObstacle> obstacles)
        {
            StructureZone zone = _streamer.ReadSavedZone(zoneX, zoneY);
            if (zone == null) return;

            for (int i = 0; i < zone.Buildings.Count; i++)
            {
                Footprint area = Footprint.Of(zone.Buildings[i], Common.Constants.TERRAIN_ZONE_SIZE);
                obstacles.Add(new FarmObstacle { Area = area, Margin = BUILDING_MARGIN });
                if (zone.Buildings[i].IsGenerated) houses.Add(area);
            }
            for (int i = 0; i < zone.Pieces.Count; i++)
                obstacles.Add(new FarmObstacle { Area = Footprint.Of(zone.Pieces[i], Common.Constants.TERRAIN_ZONE_SIZE), Margin = PIECE_MARGIN });
        }

        /// <summary>가까운 집끼리 묶는다.</summary>
        private static List<List<Footprint>> GroupVillages(List<Footprint> houses)
        {
            List<List<Footprint>> villages = new List<List<Footprint>>();
            List<Footprint> left = new List<Footprint>(houses);
            while (left.Count > 0)
            {
                List<Footprint> village = new List<Footprint> { left[left.Count - 1] };
                left.RemoveAt(left.Count - 1);
                for (int i = 0; i < village.Count; i++)
                    for (int k = left.Count - 1; k >= 0; k--)
                    {
                        if (GetSquared(village[i].X - left[k].X, village[i].Y - left[k].Y) > VILLAGE_GAP * VILLAGE_GAP) continue;
                        village.Add(left[k]);
                        left.RemoveAt(k);
                    }
                villages.Add(village);
            }
            return villages;
        }

        private static bool HasFarmNear(Farmland[] farms, double x, double y)
        {
            for (int i = 0; i < farms.Length; i++)
                if (!farms[i].IsHandMade && GetSquared(farms[i].X - x, farms[i].Y - y) < FARM_GAP * FARM_GAP) return true;
            return false;
        }

        /// <summary>마을의 자리로 정하는 씨앗. 지우고 다시 만들면 같은 논밭이 나온다</summary>
        private static int GetSeed(double x, double y)
        {
            return unchecked((int)Math.Floor(x) * 73856093 ^ (int)Math.Floor(y) * 19349663) & int.MaxValue;
        }

        private static double GetSquared(double x, double y) => x * x + y * y;
    }
}