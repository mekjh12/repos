using Landscape;
using Structures;
using System;
using System.Collections.Generic;
using Terrain.Edit;

namespace KoreaVillage
{
    /// <summary>
    /// # 길가에 주막 놓기 (InnPlacer)
    /// 둘레의 나루터와 큰길의 갈림목을 가까운 것부터 살펴, 외딴 주막을 한 채씩 놓는다
    ///
    /// - 짓는 일은 `VillageMaker` 가 한다. 집이 한 채뿐인 마을(`VillageCharacter.Inn`)이다
    /// - 마을 안이거나 `INN_GAP` 안에 주막이 있으면 건너뛴다
    /// - 놓은 것은 마을처럼 저장되고 "마을 지우기"로 지운다
    /// </summary>
    public sealed class InnPlacer
    {
        // ── 상수 ─────────────────────────────────────────────────────
        public const float REACH = 600.0f;              // 살피는 거리 (m). 둘레의 땅과 구조물이 이쯤까지 올라와 있다
        private const int MAX_INNS = 4;                 // 한 번에 놓는 주막의 최대 수
        private const float INN_GAP = 300.0f;           // 주막 사이의 거리 (m)
        private const float VILLAGE_REACH = 80.0f;      // 마을 안인지 살피는 거리 (m)
        private const int VILLAGE_HOUSES = 3;           // 그 안에 집이 이만큼 있으면 마을로 본다
        private const float LANDING_GAP = 40.0f;        // 이 안의 나루터의 조각은 한 나루터로 본다 (m)

        // ── 멤버변수 ─────────────────────────────────────────────────
        private readonly StructureStore _store;                         // 구조물 저장소
        private readonly RoadsideField _roadside;                       // 갈림목 찾기
        private readonly VillageMaker _maker;                           // 짓기
        private readonly List<RoadPoint> _spots = new List<RoadPoint>();        // 남은 자리. 뒤가 가깝다
        private readonly List<RoadPoint> _inns = new List<RoadPoint>();         // 있는 주막의 자리
        private readonly List<GeneratedTree> _trees = new List<GeneratedTree>();        // 주막 곁에 심을 나무
        private IReadOnlyList<Blueprint> _blueprints;                   // 도면
        private double _centerX, _centerY;                              // 찾는 가운데 (월드)
        private bool _isSearching;                                      // 길을 되살리기를 기다리는 중인가
        private RoadPoint _spot;                                        // 지금 짓는 자리

        // ── 속성 ─────────────────────────────────────────────────────
        /// <summary>놓는 중인가</summary>
        public bool IsRunning { get; private set; }

        /// <summary>살핀 자리의 수</summary>
        public int SpotCount { get; private set; }

        /// <summary>놓은 주막의 수</summary>
        public int PlacedCount { get; private set; }

        /// <summary>심을 나무. 다 놓은 뒤에 `TreeStreamer.PlantGenerated` 에 넘긴다</summary>
        public IReadOnlyList<GeneratedTree> Trees => _trees;

        // ── 생성자 ───────────────────────────────────────────────────
        /// <param name="maker">집을 놓는 것. 마을 만들기와 함께 쓰지 않는다</param>
        public InnPlacer(StructureStore store, RoadsideField roadside, VillageMaker maker)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _roadside = roadside ?? throw new ArgumentNullException(nameof(roadside));
            _maker = maker ?? throw new ArgumentNullException(nameof(maker));
        }

        // ── 공개함수 ─────────────────────────────────────────────────
        /// <summary>둘레에 주막을 놓기 시작한다. 주막 도면(마루가 있는 초가)이 없으면 false</summary>
        public bool Start(IReadOnlyList<Blueprint> blueprints, double worldX, double worldY)
        {
            Stop();
            if (!new VillageBlueprints(blueprints).Has(HouseRole.Inn)) return false;

            _blueprints = blueprints;
            _centerX = worldX;
            _centerY = worldY;
            _spots.Clear();
            _trees.Clear();
            SpotCount = PlacedCount = 0;
            IsRunning = _isSearching = true;
            return true;
        }

        /// <summary>정한 시간만큼 일한다. `IsRunning` 이 false 가 되면 끝난 것이다</summary>
        /// <param name="milliseconds">쓸 시간 (ms)</param>
        public void Step(double milliseconds)
        {
            if (!IsRunning) return;
            if (_isSearching)
            {
                _isSearching = !TryFindSpots();
                return;
            }
            if (_maker.IsRunning)
            {
                _maker.Step(milliseconds);
                if (_maker.IsRunning) return;
                if (_maker.PlacedCount > 0)
                {
                    PlacedCount++;
                    _inns.Add(_spot);
                    _trees.AddRange(_maker.Trees);
                }
            }
            while (_spots.Count > 0 && PlacedCount < MAX_INNS)
            {
                _spot = _spots[_spots.Count - 1];
                _spots.RemoveAt(_spots.Count - 1);
                if (_inns.Exists(inn => GetGap(inn, _spot) < INN_GAP) || IsVillage(_spot)) continue;

                // 씨앗을 자리로 정해, 같은 자리에는 같은 주막이 선다
                int seed = unchecked((int)Math.Round(_spot.X) * 73856093 ^ (int)Math.Round(_spot.Y) * 19349663);
                if (_maker.Start(_blueprints, _spot.X, _spot.Y, VillageCharacter.Inn, seed)) return;
            }
            IsRunning = false;
        }

        /// <summary>그만둔다. 놓은 것은 남는다</summary>
        public void Stop()
        {
            if (!IsRunning) return;
            IsRunning = false;
            _maker.Stop();
        }

        // ── 비공개함수 ───────────────────────────────────────────────
        /// <summary>나루터와 갈림목, 있는 주막을 모은다. 길을 아직 되살리는 중이면 false</summary>
        private bool TryFindSpots()
        {
            List<RoadJunction> junctions = new List<RoadJunction>();
            if (!_roadside.TryFindJunctions(_centerX, _centerY, REACH, junctions)) return false;

            foreach (RoadJunction junction in junctions) _spots.Add(new RoadPoint(junction.X, junction.Y));
            List<Piece> pieces = new List<Piece>();
            _store.CollectNear(_centerX, _centerY, REACH, REACH, pieces);
            List<RoadPoint> landings = new List<RoadPoint>();
            foreach (Piece piece in pieces)
            {
                if (piece.Kind != KoreaPieces.LandingDeck) continue;
                RoadPoint at = new RoadPoint(piece.ZoneX * (double)_store.ZoneSize + piece.LocalX, piece.ZoneY * (double)_store.ZoneSize + piece.LocalY);
                if (!landings.Exists(known => GetGap(known, at) < LANDING_GAP)) landings.Add(at);
            }
            _spots.AddRange(landings);
            SpotCount = _spots.Count;

            RoadPoint center = new RoadPoint(_centerX, _centerY);
            _spots.Sort((a, b) => GetGap(b, center).CompareTo(GetGap(a, center)));

            _inns.Clear();
            List<Building> buildings = new List<Building>();
            _store.CollectBuildingsNear(_centerX, _centerY, REACH + INN_GAP, REACH + INN_GAP, buildings);
            foreach (Building building in buildings)
                if (VillageBlueprints.Classify(building.Blueprint) == HouseRole.Inn) _inns.Add(ToPoint(building));
            return true;
        }

        private bool IsVillage(RoadPoint spot)
        {
            List<Building> buildings = new List<Building>();
            _store.CollectBuildingsNear(spot.X, spot.Y, VILLAGE_REACH, VILLAGE_REACH, buildings);
            return buildings.Count >= VILLAGE_HOUSES;
        }

        private RoadPoint ToPoint(Building building)
        {
            return new RoadPoint(building.ZoneX * (double)_store.ZoneSize + building.LocalX, building.ZoneY * (double)_store.ZoneSize + building.LocalY);
        }

        // ── 정적함수 ─────────────────────────────────────────────────
        private static double GetGap(RoadPoint a, RoadPoint b)
        {
            return Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
        }
    }
}
