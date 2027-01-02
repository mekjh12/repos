using System;
using System.Collections.Generic;
using System.Diagnostics;
using Terrain.Edit;
using Structures;

namespace KoreaVillage
{
    /// <summary>
    /// # 마을 만들기 (VillageMaker)
    /// 한 곳의 둘레에 마을 하나를 만든다. 땅을 보고 마을의 성격(`VillageCharacter`)을 정한 뒤, 집터를 길을 따라 늘어놓는다
    ///
    /// ## 순서
    /// 1. 길과 물을 읽고 성격을 정한다: 큰 비탈이면 산골, 길이 있으면 가끔 주막거리, 나머지는 농촌이나 반촌
    /// 2. 가운데에 우물
    /// 3. 어귀(길이 마을을 벗어나는 곳)에 장승과 솟대, 돌탑, 홍살문
    /// 4. 사당은 뒤쪽 높은 곳, 정자는 물가나 높은 곳
    /// 5. 집터(`HouseholdBuilder`): 큰 집부터
    /// 6. 나무(`VillageTreePlanner`): 성격에 맞는 자리를 고르기만 한다. 다 만든 뒤 부른 쪽이 `Trees` 를 심는다
    ///
    /// ## 집터의 자리
    /// - 길이 있으면: 길가에 앞을 길 쪽으로 두고 놓는다. 그 뒤로 몇 줄을 더 놓는다
    /// - 길이 없으면: 첫 집은 내리막을 보게 놓고, 다음 집은 이미 놓은 집의 옆, 뒤, 맞은편에 나란히 놓는다
    ///
    /// ---
    /// > 한 번에 다 놓지 않고 프레임마다 정한 시간만큼만 한다 (`Step`)
    /// > 놓은 것에는 모두 `IsGenerated` 표시가 남는다. `RemoveAll` 은 그것만 지운다
    /// </summary>
    public sealed class VillageMaker
    {
        private const float SLOPE_REACH = 8.0f;         // 기울기를 재는 거리 (m)
        private const float MOUNTAIN_SLOPE = 0.2f;      // 둘레의 평균 기울기가 이보다 크면 산골이 된다
        private const float FLAT_SLOPE = 0.02f;         // 이보다 완만하면 남쪽을 본다
        private const float WAY_REACH = 120.0f;         // 길이 이 안에 있어야 길을 보고 집을 놓는다 (m)
        private const float LANE = 5.0f;                // 마주 보는 집 사이의 안길 (m)
        private const float ALLEY = 3.0f;               // 앞줄과 뒷줄 사이의 고샅 (m)
        private const float MAX_GATE_WAY = 7.0f;        // 홍살문을 세울 수 있는 길 폭의 절반 (m). 큰길에는 세우지 않는다
        private const int WELL_TRIES = 70;              // 우물이 살펴보는 자리 수
        private const int FACILITY_TRIES = 80;          // 사당과 정자가 살펴보는 자리 수

        private readonly StructureStore _store;                         // 구조물 저장소
        private readonly IVillageGround _ground;                        // 땅
        private readonly HouseholdBuilder _builder;                     // 집터 하나 짓기
        private readonly VillageTreePlanner _treePlanner;               // 나무의 자리 고르기
        private readonly Stopwatch _clock = new Stopwatch();            // 이번 프레임에 쓴 시간
        private readonly List<VillageLot> _lots = new List<VillageLot>();           // 쓴 땅 (집터와 시설)
        private readonly List<VillageLot> _households = new List<VillageLot>();     // 살림집의 집터
        private readonly List<VillagePlace> _places = new List<VillagePlace>();     // 나무를 심을 기준이 되는 곳
        private readonly Queue<HouseRole> _roles = new Queue<HouseRole>();          // 앞으로 놓을 집
        private readonly Queue<Func<bool>> _tasks = new Queue<Func<bool>>();        // 할 일. true 를 돌려주면 끝난 것이다
        private VillageBlueprints _blueprints;                          // 쓸 도면
        private VillageCharacter _wanted;                               // 부탁받은 성격 (null = 땅을 보고 정한다)
        private Random _random;                                         // 난수
        private int _seed;                                              // 난수의 씨앗
        private double _centerX;                                        // 마을의 가운데 X (월드)
        private double _centerY;                                        // 마을의 가운데 Y (월드)
        private int _tries;                                             // 지금 하는 일에서 살펴본 자리 수
        private VillageLot _bestLot;                                    // 지금까지 찾은 가장 좋은 시설 자리
        private double _bestScore;                                      // 그 점수

        /// <summary>만드는 중인가</summary>
        public bool IsRunning => _tasks.Count > 0;

        /// <summary>마을의 성격. 땅을 다 읽기 전에는 null</summary>
        public VillageCharacter Character { get; private set; }

        /// <summary>놓으려는 집터의 수</summary>
        public int TargetCount { get; private set; }

        /// <summary>이번에 놓은 집터의 수</summary>
        public int PlacedCount => _households.Count;

        /// <summary>마을에 심을 나무. 다 만든 뒤에 읽어 `TreeStreamer.PlantGenerated` 에 넘긴다</summary>
        public IReadOnlyList<GeneratedTree> Trees => _treePlanner.Trees;

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="store">구조물 저장소</param>
        /// <param name="buildingPlacer">건물 놓기</param>
        /// <param name="piecePlacer">부재 놓기 (울타리와 살림)</param>
        /// <param name="ground">지형의 높이, 길, 물</param>
        public VillageMaker(StructureStore store, BuildingPlacer buildingPlacer, PiecePlacer piecePlacer, IVillageGround ground)
        {
            if (buildingPlacer == null) throw new ArgumentNullException(nameof(buildingPlacer));
            if (piecePlacer == null) throw new ArgumentNullException(nameof(piecePlacer));

            _store = store ?? throw new ArgumentNullException(nameof(store));
            _ground = ground ?? throw new ArgumentNullException(nameof(ground));
            _builder = new HouseholdBuilder(store, buildingPlacer, piecePlacer, ground);
            _treePlanner = new VillageTreePlanner(store, ground);
        }

        /// <summary>마을 만들기를 시작한다. 살림집 도면이 하나도 없으면 false.</summary>
        /// <param name="blueprints">도면 목록. 맡을 일은 부재를 보고 나눈다 (`VillageBlueprints`)</param>
        /// <param name="centerX">가운데 X (월드)</param>
        /// <param name="centerY">가운데 Y (월드)</param>
        /// <param name="character">마을의 성격. null 이면 땅을 보고 정한다</param>
        /// <param name="seed">난수의 씨앗. 땅과 씨앗이 같으면 같은 마을이 나온다</param>
        public bool Start(IReadOnlyList<Blueprint> blueprints, double centerX, double centerY, VillageCharacter character, int seed)
        {
            Stop();
            _blueprints = new VillageBlueprints(blueprints);
            if (!_blueprints.HasHouse) return false;

            _seed = seed;
            _random = new Random(seed);
            _centerX = centerX;
            _centerY = centerY;
            _wanted = character;
            Character = null;
            TargetCount = 0;
            _lots.Clear();
            _households.Clear();
            _places.Clear();
            _roles.Clear();
            _treePlanner.Clear();
            BeginTask(PrepareGround);
            return true;
        }

        /// <summary>한 자리를 비워 둔다. `Start` 바로 뒤에 부른다. (캐릭터가 서 있는 곳)</summary>
        public void KeepClear(double worldX, double worldY)
        {
            const float SIZE = 4.0f;        // 비워 두는 한 변 (m)
            _lots.Add(new VillageLot(worldX, worldY, SIZE, SIZE, 0.0f));
        }

        /// <summary>정한 시간만큼 일한다. 만드는 동안 매 프레임 부른다.</summary>
        /// <param name="milliseconds">쓸 시간 (ms). 집터 하나를 짓는 동안은 조금 넘을 수 있다</param>
        public void Step(double milliseconds)
        {
            _clock.Restart();
            while (IsRunning && _clock.Elapsed.TotalMilliseconds < milliseconds)
            {
                bool wasWaiting = Character == null;
                if (_tasks.Peek()())
                {
                    if (_tasks.Count > 0) _tasks.Dequeue();
                    _tries = 0;
                    _bestLot = null;
                }
                else if (wasWaiting) return;    // 땅을 읽는 중. 다음 프레임에 다시 본다
            }
            if (!IsRunning) _ground.Release();
        }

        /// <summary>그만둔다. 놓은 것은 남는다.</summary>
        public void Stop()
        {
            _tasks.Clear();
            _ground.Release();
        }

        /// <summary>자동으로 놓은 것을 모두 지우고 집의 수를 돌려준다. 저장소에 올라와 있는 존의 것만 지운다.</summary>
        public int RemoveAll()
        {
            Stop();
            List<Building> buildings = new List<Building>();
            List<Piece> pieces = new List<Piece>();
            foreach (StructureZone zone in _store.Zones)
            {
                for (int i = 0; i < zone.Buildings.Count; i++) if (zone.Buildings[i].IsGenerated) buildings.Add(zone.Buildings[i]);
                for (int i = 0; i < zone.Pieces.Count; i++) if (zone.Pieces[i].IsGenerated && zone.Pieces[i].Kind.Role != PieceRole.Bridge) pieces.Add(zone.Pieces[i]);     // 다리는 `WorldBridgeMaker` 의 것이다
            }
            for (int i = 0; i < buildings.Count; i++) _store.RemoveBuilding(buildings[i]);
            for (int i = 0; i < pieces.Count; i++) _store.Remove(pieces[i]);
            return buildings.Count;
        }

        /// <summary>길과 물을 읽고, 다 읽으면 성격과 할 일을 정한다.</summary>
        private bool PrepareGround()
        {
            float reach = 0.0f;
            for (int i = 0; i < VillageCharacter.All.Count; i++) reach = Math.Max(reach, VillageCharacter.All[i].Radius);
            if (_wanted != null) reach = Math.Max(reach, _wanted.Radius);
            if (!_ground.Prepare(_centerX, _centerY, reach + 40.0f)) return false;

            Character = _wanted ?? ChooseCharacter();
            _lots.Add(new VillageLot(_centerX, _centerY, 4.0f, 4.0f, 0.0f));     // 캐릭터가 서 있는 자리는 비운다
            if (Character.HasWell) BeginTask(PlaceWell);
            if (!Character.IsWalled) BeginTask(PlaceEntrances);     // 도성은 성문이 어귀이다
            if (Character.HasShrine && _blueprints.Has(HouseRole.Shrine)) BeginTask(() => PlaceFacility(HouseRole.Shrine));
            if (Character.HasPavilion && _blueprints.Has(HouseRole.Pavilion)) BeginTask(() => PlaceFacility(HouseRole.Pavilion));

            // 큰 집부터 자리를 잡는다
            int manors = (int)Math.Round(Character.Households * Character.ManorShare);
            int rowHouses = (int)Math.Round(Character.Households * Character.RowHouseShare);
            AddRoles(HouseRole.Inn, Character.Inns);
            AddRoles(HouseRole.Manor, manors);
            AddRoles(HouseRole.RowHouse, rowHouses);
            AddRoles(HouseRole.Cottage, Character.Households - Character.Inns - manors - rowHouses);
            TargetCount = _roles.Count;
            BeginTask(PlaceHouseholds);
            BeginTask(BeginTrees);
            BeginTask(_treePlanner.PlanNext);
            return true;
        }

        /// <summary>도면이 없는 일은 있는 것으로 바꿔 넣는다.</summary>
        private void AddRoles(HouseRole role, int count)
        {
            if (!_blueprints.Has(role)) role = _blueprints.Has(HouseRole.Cottage) ? HouseRole.Cottage : _blueprints.Has(HouseRole.RowHouse) ? HouseRole.RowHouse : HouseRole.Manor;
            for (int i = 0; i < count; i++) _roles.Enqueue(role);
        }

        private void BeginTask(Func<bool> task)
        {
            _tasks.Enqueue(task);
        }

        /// <summary>둘레의 기울기와 길을 보고 성격을 정한다.</summary>
        private VillageCharacter ChooseCharacter()
        {
            const int SAMPLES = 40;
            double slopes = 0.0;
            int counted = 0, nearWay = 0;
            for (int i = 0; i < SAMPLES; i++)
            {
                PickInside(100.0f, out double x, out double y);
                if (TryGetDownhill(x, y, out _, out _, out float slope))
                {
                    slopes += slope;
                    counted++;
                }
                if (_ground.GetWayDistance(x, y) < 30.0f) nearWay++;
            }
            if (counted > 0 && slopes / counted > MOUNTAIN_SLOPE) return VillageCharacter.Mountain;

            double value = _random.NextDouble();
            if (nearWay > SAMPLES / 4 && value < 0.25) return VillageCharacter.Roadside;
            return value < 0.6 ? VillageCharacter.Farming : VillageCharacter.Scholar;
        }

        /// <summary>가운데의 평평한 곳에 우물을 놓는다.</summary>
        private bool PlaceWell()
        {
            const float PLAZA = 7.0f;       // 우물 둘레에 비워 두는 한 변 (m)
            PickInside(15.0f + _tries, out double x, out double y);
            VillageLot lot = new VillageLot(x, y, PLAZA, PLAZA, (float)(_random.NextDouble() * Math.PI));
            if (_ground.GetWayDistance(x, y) < 14.0f || _tries > WELL_TRIES / 2 || !IsNearWay(x, y))
                if (IsFree(lot, 1.0f) && _builder.IsGroundGood(lot, 1.0f) && _builder.TryAddPiece(KoreaPieces.Well, x, y, lot.Yaw, 0.6f, out _))
                {
                    _lots.Add(lot);
                    _places.Add(new VillagePlace(VillagePlaceKind.Well, lot));
                    return true;
                }
            return ++_tries >= WELL_TRIES;
        }

        /// <summary>길이 마을을 벗어나는 곳에 장승, 솟대, 돌탑, 홍살문을 놓는다. 길이 없으면 내리막 쪽에 놓는다.</summary>
        private bool PlaceEntrances()
        {
            const int ANGLES = 90;
            const int MAX_ENTRANCES = 2;
            float ring = Character.Radius * 0.85f;
            int placed = 0;
            double firstAngle = 0.0;
            int offset = _random.Next(ANGLES);
            for (int i = 0; i < ANGLES && placed < MAX_ENTRANCES; i++)
            {
                double angle = (i + offset) * Math.PI * 2.0 / ANGLES;
                double x = _centerX + Math.Cos(angle) * ring, y = _centerY + Math.Sin(angle) * ring;
                if (_ground.GetWayDistance(x, y) > 0.0f) continue;
                if (placed > 0 && Math.Cos(angle - firstAngle) > 0.3) continue;     // 두 어귀는 서로 떨어져 있어야 한다
                if (!PlaceEntrance(x, y)) continue;

                if (placed == 0) firstAngle = angle;
                placed++;
            }
            if (placed == 0 && TryGetDownhill(_centerX, _centerY, out float downX, out float downY, out _))
                PlaceMarkers(_centerX + downX * ring * 0.8f, _centerY + downY * ring * 0.8f, downX, downY, -downY, downX);
            return true;
        }

        /// <summary>길 위의 한 곳을 어귀로 삼는다.</summary>
        private bool PlaceEntrance(double x, double y)
        {
            if (!TryGetWayDirection(x, y, out float awayX, out float awayY)) return false;

            // 길을 따라 마을 밖으로 나가는 방향
            float outX = -awayY, outY = awayX;
            if (outX * (x - _centerX) + outY * (y - _centerY) < 0.0)
            {
                outX = -outX;
                outY = -outY;
            }
            if (Character.HasRedGate)
            {
                // 길의 가운데를 찾아 길을 가로질러 세운다
                double midX = x, midY = y;
                for (int i = 0; i < 12; i++)
                {
                    double nextX = midX - awayX, nextY = midY - awayY;
                    if (_ground.GetWayDistance(nextX, nextY) >= _ground.GetWayDistance(midX, midY)) break;
                    midX = nextX;
                    midY = nextY;
                }
                if (_ground.GetWayDistance(midX, midY) > -MAX_GATE_WAY && _builder.TryAddPiece(KoreaPieces.RedGate, midX, midY, (float)Math.Atan2(awayY, awayX), 1.0f, out _))
                {
                    _places.Add(new VillagePlace(VillagePlaceKind.Entrance, new VillageLot(midX, midY, 4.0f, 4.0f, (float)Math.Atan2(outX, -outY))));
                    return true;
                }
            }

            // 길 가장자리에서 조금 밖
            float edge = _ground.GetWayDistance(x, y) - 1.6f;
            PlaceMarkers(x - awayX * edge, y - awayY * edge, outX, outY, awayX, awayY);
            return true;
        }

        /// <summary>장승은 마을 밖을 보고, 솟대는 그 뒤에, 돌탑은 옆에 선다.</summary>
        private void PlaceMarkers(double x, double y, float outX, float outY, float sideX, float sideY)
        {
            // 부재의 앞(-y)을 (outX, outY) 로 돌리는 방향
            float yaw = (float)Math.Atan2(outX, -outY);
            if (Character.HasGuardians)
            {
                _builder.TryAddPiece(KoreaPieces.Guardians, x + sideX * 0.4, y + sideY * 0.4, yaw, 0.6f, out _);
                _builder.TryAddPiece(KoreaPieces.SpiritPole, x - outX * 1.8 + sideX, y - outY * 1.8 + sideY, yaw, 0.6f, out _);
            }
            if (Character.HasStoneTower) _builder.TryAddPiece(KoreaPieces.StoneTower, x - outX * 4.5 + sideX, y - outY * 4.5 + sideY, yaw, 0.7f, out _);
            VillageLot lot = new VillageLot(x - outX * 2.0, y - outY * 2.0, 9.0f, 9.0f, yaw);
            _lots.Add(lot);
            _places.Add(new VillagePlace(VillagePlaceKind.Entrance, lot));
        }

        /// <summary>사당이나 정자의 자리를 찾는다. 여러 곳을 살펴보고 가장 좋은 곳에 놓는다.</summary>
        private bool PlaceFacility(HouseRole role)
        {
            if (_tries++ < FACILITY_TRIES)
            {
                PickInside(Character.Radius, out double x, out double y);
                if (!TryGetDownhill(x, y, out float downX, out float downY, out float slope)) return false;

                Blueprint blueprint = _blueprints.Pick(role, _random);
                float yaw = slope > FLAT_SLOPE ? (float)Math.Atan2(downX, -downY) : 0.0f;
                VillageLot lot = new VillageLot(x, y, blueprint.Width + 3.0f, blueprint.Depth + 3.0f, yaw);
                double score = GetFacilityScore(role, x, y, slope);
                if ((_bestLot != null && score <= _bestScore) || !IsFree(lot, 3.0f) || !_builder.IsGroundGood(lot, 2.5f)) return false;

                _bestLot = lot;
                _bestScore = score;
                return false;
            }
            if (_bestLot == null) return true;

            for (int i = 0; i < 4; i++)
            {
                Blueprint blueprint = _blueprints.Pick(role, _random);
                if (blueprint.Width + 1.0f > _bestLot.Width || blueprint.Depth + 1.0f > _bestLot.Depth) continue;
                if (_builder.IsOccupied(_bestLot.Area, 1.0f) || !_builder.TryAddBuilding(blueprint, _bestLot, 0.0f, 0.0f, 0.0f, out _)) continue;

                _lots.Add(_bestLot);
                _places.Add(new VillagePlace(role == HouseRole.Shrine ? VillagePlaceKind.Shrine : VillagePlaceKind.Pavilion, _bestLot));
                break;
            }
            return true;
        }

        /// <summary>시설 자리의 점수. 사당은 높고 외진 곳, 정자는 물가나 높은 곳이 좋다.</summary>
        private double GetFacilityScore(HouseRole role, double x, double y, float slope)
        {
            float rise = (_ground.SampleHeight((float)x, (float)y) ?? 0.0f) - (_ground.SampleHeight((float)_centerX, (float)_centerY) ?? 0.0f);
            double away = Math.Sqrt((x - _centerX) * (x - _centerX) + (y - _centerY) * (y - _centerY)) / Character.Radius;
            if (role == HouseRole.Shrine) return rise * 0.15 + away * 2.0 - slope * 4.0;

            float water = _ground.GetWaterDistance(x, y);
            return rise * 0.1 - slope * 4.0 + (water < 45.0f ? 5.0 - water * 0.05 : 0.0);
        }

        /// <summary>집터 하나를 놓아 본다. 남은 집이 없으면 true.</summary>
        private bool PlaceHouseholds()
        {
            if (_roles.Count == 0) return true;

            HouseRole role = _roles.Peek();
            HouseholdPlan plan = HouseholdPlan.Create(role, _blueprints, Character, _random);
            if (plan != null && TryPickSpot(plan, out double x, out double y, out float yaw))
            {
                VillageLot lot = new VillageLot(x, y, plan.Width, plan.Depth, yaw);
                if (IsFree(lot, Character.Gap) && _builder.TryBuild(plan, lot, _random))
                {
                    _lots.Add(lot);
                    _households.Add(lot);
                    _places.Add(new VillagePlace(VillagePlaceKind.Household, lot, plan));
                    _roles.Dequeue();
                    _tries = 0;
                    return false;
                }
            }
            if (++_tries < Character.SpotTries) return false;

            // 자리를 찾지 못했다. 큰 집이면 초가로 바꿔 맨 뒤에서 다시 해 본다
            _tries = 0;
            _roles.Dequeue();
            if (role == HouseRole.Manor && _blueprints.Has(HouseRole.Cottage)) _roles.Enqueue(HouseRole.Cottage);
            return false;
        }

        /// <summary>집을 다 놓았으므로 나무의 자리를 고르기 시작한다.</summary>
        private bool BeginTrees()
        {
            _treePlanner.Begin(Character, _places, _lots, _centerX, _centerY, _seed);
            return true;
        }

        /// <summary>집터의 자리와 방향을 고른다.</summary>
        private bool TryPickSpot(HouseholdPlan plan, out double x, out double y, out float yaw)
        {
            yaw = 0.0f;
            PickInside(Character.Radius, out x, out y);
            if (IsNearWay(x, y))
            {
                int row = plan.Role == HouseRole.Inn ? 0 : _random.Next(Character.MaxRow + 1);
                float target = plan.Depth * 0.5f + 1.5f + (float)_random.NextDouble() * 1.5f + row * (plan.Depth + ALLEY);
                return TryFollowWay(target, ref x, ref y, out yaw) && IsInside(x, y);
            }
            if (Character == VillageCharacter.Roadside && HasWay()) return false;      // 주막거리는 길가에만 놓는다

            if (_households.Count == 0)
            {
                PickInside(Math.Min(Character.Radius, 30.0f + _tries * 2.0f), out x, out y);
                if (!TryGetDownhill(x, y, out float downX, out float downY, out float slope)) return false;
                if (slope > FLAT_SLOPE) yaw = (float)Math.Atan2(downX, -downY);
                return true;
            }

            // 이미 놓은 집의 옆(열에 여섯), 뒤, 맞은편
            VillageLot neighbor = _households[_random.Next(_households.Count)];
            double kind = _random.NextDouble();
            float u = 0.0f, v;
            yaw = neighbor.Yaw + ((float)_random.NextDouble() - 0.5f) * 0.16f;
            if (kind < 0.6)
            {
                u = (_random.Next(2) * 2 - 1) * ((neighbor.Width + plan.Width) * 0.5f + Character.Gap + 0.5f + (float)_random.NextDouble() * 2.0f);
                v = (plan.Depth - neighbor.Depth) * 0.5f;       // 앞을 나란히 맞춘다
            }
            else if (kind < 0.8) v = (neighbor.Depth + plan.Depth) * 0.5f + Math.Max(ALLEY, Character.Gap) + 0.5f;
            else
            {
                v = -(neighbor.Depth + plan.Depth) * 0.5f - LANE;
                yaw += (float)Math.PI;
            }
            neighbor.ToWorld(u, v, out x, out y);
            return IsInside(x, y);
        }

        /// <summary>길 가장자리에서 target 만큼 떨어진 자리로 옮기고, 앞이 길을 보게 한다.</summary>
        private bool TryFollowWay(float target, ref double x, ref double y, out float yaw)
        {
            const int STEPS = 5;
            const float TOLERANCE = 0.8f;
            yaw = 0.0f;
            for (int i = 0; i < STEPS; i++)
            {
                if (!TryGetWayDirection(x, y, out float awayX, out float awayY)) return false;

                float error = target - _ground.GetWayDistance(x, y);
                x += awayX * error;
                y += awayY * error;
                yaw = (float)Math.Atan2(-awayX, awayY);     // 앞 (sin, -cos) 이 길 쪽 (-away) 을 본다
            }
            return Math.Abs(_ground.GetWayDistance(x, y) - target) < TOLERANCE;
        }

        /// <summary>길에서 멀어지는 방향 (길이 1). 길이 멀거나 길 한가운데라 정할 수 없으면 false.</summary>
        private bool TryGetWayDirection(double x, double y, out float awayX, out float awayY)
        {
            const double REACH = 3.0;       // 기울기를 재는 거리 (m)
            awayX = (float)((_ground.GetWayDistance(x + REACH, y) - _ground.GetWayDistance(x - REACH, y)) / (2.0 * REACH));
            awayY = (float)((_ground.GetWayDistance(x, y + REACH) - _ground.GetWayDistance(x, y - REACH)) / (2.0 * REACH));
            float length = (float)Math.Sqrt(awayX * awayX + awayY * awayY);
            if (length < 0.2f) return false;

            awayX /= length;
            awayY /= length;
            return true;
        }

        private bool IsNearWay(double x, double y)
        {
            return _ground.GetWayDistance(x, y) < WAY_REACH;
        }

        /// <summary>마을 안에 길이 있는가</summary>
        private bool HasWay()
        {
            return _ground.GetWayDistance(_centerX, _centerY) < Math.Min(WAY_REACH, Character.Radius);
        }

        private bool IsInside(double x, double y)
        {
            double dx = x - _centerX, dy = y - _centerY;
            return dx * dx + dy * dy <= Character.Radius * (double)Character.Radius;
        }

        /// <summary>이번 마을에서 이미 쓴 땅과 gap 만큼 떨어져 있는가</summary>
        private bool IsFree(VillageLot lot, float gap)
        {
            for (int i = 0; i < _lots.Count; i++)
                if (lot.Area.IsOverlapping(_lots[i].Area, -gap)) return false;
            return true;
        }

        /// <summary>가운데에서 radius 안의 한 곳을 넓이마다 고르게 고른다.</summary>
        private void PickInside(float radius, out double x, out double y)
        {
            double angle = _random.NextDouble() * Math.PI * 2.0;
            double distance = Math.Sqrt(_random.NextDouble()) * radius;
            x = _centerX + Math.Cos(angle) * distance;
            y = _centerY + Math.Sin(angle) * distance;
        }

        /// <summary>내리막 방향(길이 1)과 기울기를 구한다. 지형 높이가 없으면 false.</summary>
        private bool TryGetDownhill(double worldX, double worldY, out float downX, out float downY, out float slope)
        {
            downX = 0.0f;
            downY = -1.0f;
            slope = 0.0f;
            float x = (float)worldX, y = (float)worldY;
            float? east = _ground.SampleHeight(x + SLOPE_REACH, y);
            float? west = _ground.SampleHeight(x - SLOPE_REACH, y);
            float? north = _ground.SampleHeight(x, y + SLOPE_REACH);
            float? south = _ground.SampleHeight(x, y - SLOPE_REACH);
            if (!east.HasValue || !west.HasValue || !north.HasValue || !south.HasValue) return false;

            float dx = (west.Value - east.Value) / (2.0f * SLOPE_REACH);
            float dy = (south.Value - north.Value) / (2.0f * SLOPE_REACH);
            slope = (float)Math.Sqrt(dx * dx + dy * dy);
            if (slope <= 1.0e-4f) return true;

            downX = dx / slope;
            downY = dy / slope;
            return true;
        }
    }
}