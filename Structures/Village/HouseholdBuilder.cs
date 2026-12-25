using System;
using System.Collections.Generic;

namespace Structures
{
    /// <summary>
    /// # 살림집 짓기 (HouseholdBuilder)
    /// 집터 하나에 본채, 부속채, 울타리와 대문, 돌계단, 살림을 놓는다
    ///
    /// ## 순서
    /// 1. 땅을 살핀다: 물과 길에서 떨어졌는지, 너무 비탈지지 않은지, 다른 것이 없는지
    /// 2. 본채를 놓는다. 기초가 `MAX_FOUNDATION` 보다 높아지면 그만둔다
    /// 3. 부속채와 울타리. 울타리는 칸마다 그 자리의 땅에 맞춘다
    /// 4. 기단이 땅보다 높으면 방문 앞에 돌계단을 놓는다
    /// 5. 살림: 뒤꼍에 장독대와 굴뚝, 집 옆에 장작더미, 마당에 평상과 짚가리
    ///
    /// ---
    /// > 1과 2에서 그만두면 아무것도 놓지 않는다. 나머지는 놓을 수 없는 것만 뺀다
    /// > 대문에서 집까지와 집 앞은 비워 둔다
    /// </summary>
    internal sealed class HouseholdBuilder
    {
        private const float KAN = PieceKind.KAN;            // 울타리 한 칸
        private const float WATER_GAP = 8.0f;               // 물가에서 떨어지는 거리 (m)
        private const float WAY_GAP = 0.6f;                 // 길 가장자리에서 떨어지는 거리 (m)
        private const float MAX_DROP = 5.0f;                // 집터 안의 땅 높이 차이의 최대 (m)
        private const float MAX_FOUNDATION = 2.2f;          // 집 기초의 최대 높이 (m). 손으로 놓을 때(3 m)보다 낮게 잡는다
        private const float MAX_PROP_FOUNDATION = 0.7f;     // 살림 받침의 최대 높이 (m)
        private const float PATH_WIDTH = 2.0f;              // 대문에서 집까지 비워 두는 폭 (m)
        private const float FRONT_GAP = 1.6f;               // 집 앞에 비워 두는 깊이 (m)
        private const float STEP_HEIGHT = 0.4f;             // 계단 없이 오를 수 있는 높이 (m)
        private const int GROUND_SAMPLES = 6;               // 집터의 땅을 살피는 간격의 수 (한 변)
        private const int MAX_FLIGHTS = 3;                  // 이어 붙이는 돌계단의 최대 수
        private const float HALF_PI = (float)(Math.PI * 0.5);

        private readonly StructureStore _store;                         // 구조물 저장소
        private readonly BuildingPlacer _buildingPlacer;                // 집 놓기
        private readonly PiecePlacer _piecePlacer;                      // 부재 놓기
        private readonly IVillageGround _ground;                        // 땅
        private readonly List<Footprint> _used = new List<Footprint>(); // 집터 안에서 이미 쓴 자리와 비워 둘 자리
        private readonly List<KeyValuePair<double, Piece>> _stairFloors = new List<KeyValuePair<double, Piece>>();   // 계단을 놓을 기단과 거리의 제곱 (재사용)
        private readonly List<Piece> _near = new List<Piece>();         // 둘레의 조각 (재사용)
        private readonly List<Building> _nearBuildings = new List<Building>();     // 둘레의 건물 (재사용)

        /// <summary>
        /// 생성자
        /// </summary>
        public HouseholdBuilder(StructureStore store, BuildingPlacer buildingPlacer, PiecePlacer piecePlacer, IVillageGround ground)
        {
            _store = store;
            _buildingPlacer = buildingPlacer;
            _piecePlacer = piecePlacer;
            _ground = ground;
        }

        /// <summary>집터에 계획대로 짓는다. 본채를 놓을 수 없으면 아무것도 놓지 않고 false.</summary>
        public bool TryBuild(HouseholdPlan plan, VillageLot lot, Random random)
        {
            if (!IsGroundGood(lot, MAX_DROP) || IsOccupied(lot.Area, 1.0f)) return false;
            if (!TryAddBuilding(plan.House, lot, plan.HouseU, plan.HouseV, 0.0f, out Building house)) return false;

            _used.Clear();
            _used.Add(Footprint.Of(house, _store.ZoneSize));
            Building outbuilding = null;
            if (plan.Outbuilding != null && TryAddBuilding(plan.Outbuilding, lot, plan.OutbuildingU, plan.OutbuildingV, plan.OutbuildingYaw, out outbuilding))
                _used.Add(Footprint.Of(outbuilding, _store.ZoneSize));

            if (plan.IsFenced) AddFences(plan, lot);
            KeepPathClear(plan, lot);
            lot.ToWorld(plan.GateU, -lot.Depth * 0.5f, out double gateX, out double gateY);
            AddStairs(house, gateX, gateY);
            if (outbuilding != null) AddStairs(outbuilding, lot.X, lot.Y);
            AddProps(plan, lot, random);
            return true;
        }

        /// <summary>집터 전체가 마을을 놓을 만한 땅인가: 존을 읽었고, 물과 길을 피하고, 높이 차이가 maxDrop 안이다.</summary>
        public bool IsGroundGood(VillageLot lot, float maxDrop)
        {
            float lowest = float.MaxValue, highest = float.MinValue;
            for (int j = 0; j <= GROUND_SAMPLES; j++)
                for (int i = 0; i <= GROUND_SAMPLES; i++)
                {
                    lot.ToWorld((i / (float)GROUND_SAMPLES - 0.5f) * lot.Width, (j / (float)GROUND_SAMPLES - 0.5f) * lot.Depth, out double x, out double y);
                    if (!_ground.IsZoneLoaded(_store.ToZone(x), _store.ToZone(y))) return false;
                    if (_ground.GetWayDistance(x, y) < WAY_GAP || _ground.GetWaterDistance(x, y) < WATER_GAP) return false;

                    float? height = _ground.SampleHeight((float)x, (float)y);
                    if (!height.HasValue) return false;
                    lowest = Math.Min(lowest, height.Value);
                    highest = Math.Max(highest, height.Value);
                    if (highest - lowest > maxDrop) return false;
                }
            return true;
        }

        /// <summary>이 자리에 이미 놓인 것이 있는가. gap 만큼 떨어진 것까지 본다.</summary>
        public bool IsOccupied(Footprint area, float gap)
        {
            area.GetExtent(out float extentX, out float extentY);
            _store.CollectNear(area.X, area.Y, extentX + gap, extentY + gap, _near);
            for (int i = 0; i < _near.Count; i++)
                if (area.IsOverlapping(Footprint.Of(_near[i], _store.ZoneSize), -gap)) return true;

            _store.CollectBuildingsNear(area.X, area.Y, extentX + gap, extentY + gap, _nearBuildings);
            for (int i = 0; i < _nearBuildings.Count; i++)
                if (area.IsOverlapping(Footprint.Of(_nearBuildings[i], _store.ZoneSize), -gap)) return true;
            return false;
        }

        /// <summary>건물 하나를 집터 기준 자리에 놓는다. 놓을 수 없거나 기초가 너무 높으면 false.</summary>
        public bool TryAddBuilding(Blueprint blueprint, VillageLot lot, float u, float v, float yaw, out Building building)
        {
            lot.ToWorld(u, v, out double x, out double y);
            if (!_buildingPlacer.TryCreate(blueprint, x, y, lot.Yaw + yaw, out building, out _)) return false;
            if (building.BaseZ - building.BottomZ - PiecePlacer.FOUNDATION_DEPTH > MAX_FOUNDATION) return false;

            building.IsGenerated = true;
            _store.AddBuilding(building);
            return true;
        }

        /// <summary>부재 하나를 월드 자리에 놓는다. 땅에서 maxFoundation 보다 높이 뜨는 곳에는 놓지 않는다.</summary>
        public bool TryAddPiece(PieceKind kind, double x, double y, float yaw, float maxFoundation, out Piece piece)
        {
            piece = null;
            float? height = _ground.SampleHeight((float)x, (float)y);
            if (!height.HasValue || !_ground.IsZoneLoaded(_store.ToZone(x), _store.ToZone(y))) return false;
            if (!_piecePlacer.TryCreate(kind, x, y, yaw, height.Value, 0.0f, false, out piece)) return false;
            if (piece.TopZ - kind.Rise - piece.BottomZ - PiecePlacer.FOUNDATION_DEPTH > maxFoundation) return false;
            if (_piecePlacer.FindConflict(piece) != null) return false;

            piece.IsGenerated = true;
            _store.Add(piece);
            return true;
        }

        /// <summary>집터의 네 변에 울타리를 두르고 앞에 대문을 낸다.</summary>
        private void AddFences(HouseholdPlan plan, VillageLot lot)
        {
            PieceKind fence = plan.IsTiled ? PieceKind.YardWall : PieceKind.BrushFence;
            PieceKind gate = plan.IsTiled ? PieceKind.Gate : PieceKind.BrushGate;
            float halfW = lot.Width * 0.5f, halfD = lot.Depth * 0.5f;
            for (int i = 0; i < plan.Columns; i++)
            {
                float u = (i + 0.5f) * KAN - halfW;
                AddFence(i == plan.GateColumn ? gate : fence, lot, u, -halfD, 0.0f);
                AddFence(fence, lot, u, halfD, (float)Math.PI);
            }
            for (int i = 0; i < plan.Rows; i++)
            {
                float v = (i + 0.5f) * KAN - halfD;
                AddFence(fence, lot, -halfW, v, -HALF_PI);
                AddFence(fence, lot, halfW, v, HALF_PI);
            }
        }

        private void AddFence(PieceKind kind, VillageLot lot, float u, float v, float yaw)
        {
            lot.ToWorld(u, v, out double x, out double y);
            TryAddPiece(kind, x, y, lot.Yaw + yaw, float.MaxValue, out _);
        }

        /// <summary>대문에서 집까지, 그리고 집 앞을 비워 둘 자리로 적는다.</summary>
        private void KeepPathClear(HouseholdPlan plan, VillageLot lot)
        {
            float front = plan.HouseV - plan.House.Depth * 0.5f;        // 집 앞면의 v
            float start = -lot.Depth * 0.5f;
            _used.Add(lot.GetArea(plan.GateU, (start + front) * 0.5f, PATH_WIDTH, front - start, 0.0f));
            _used.Add(lot.GetArea(plan.HouseU, front - FRONT_GAP * 0.5f, plan.House.Width, FRONT_GAP, 0.0f));
        }

        /// <summary>
        /// 정면으로 난 문 앞의 기단이 땅보다 높으면 돌계단을 놓는다. (targetX, targetY) 에 가까운 문부터 해 보고, 한 곳에 놓으면 끝낸다.
        /// 안마당이 있는 집(ㅁ자)은 안마당으로 드는 통로의 앞뒤에도 놓는다.
        /// </summary>
        private void AddStairs(Building building, double targetX, double targetY)
        {
            if (TryFindPassage(building.Blueprint, out Piece front, out Piece back))
            {
                TryAddStairs(building, front, false);
                TryAddStairs(building, back, true);
            }
            FindStairFloors(building, targetX, targetY);
            for (int i = 0; i < _stairFloors.Count; i++)
                if (TryAddStairs(building, _stairFloors[i].Value, false)) return;
        }

        /// <summary>기단의 앞변(-y)이나 뒷변(+y)에서 땅까지 돌계단을 한 층씩 이어 내린다. 계단이 필요 없는 높이여도 true.</summary>
        private bool TryAddStairs(Building building, Piece edge, bool isBack)
        {
            int side = isBack ? 1 : -1;
            float yaw = isBack ? building.Yaw + (float)Math.PI : building.Yaw;
            float depth = PieceKind.StoneStairs.Depth;
            float flight = PieceKind.StoneStairs.StepCount * PieceKind.STAIR_RISE;
            for (int i = 0; i < MAX_FLIGHTS; i++)
            {
                ToWorld(building, edge.LocalX, edge.LocalY + side * (edge.Kind.Depth * 0.5f + depth * (i + 0.5f)), out double x, out double y);
                float? ground = _ground.SampleHeight((float)x, (float)y);
                float top = building.BaseZ + edge.TopZ - i * flight;
                if (!ground.HasValue || top - ground.Value <= STEP_HEIGHT) return true;
                if (!TryAddPiece(PieceKind.StoneStairs, x, y, yaw, float.MaxValue, out Piece stairs)) return i > 0;

                _used.Add(Footprint.Of(stairs, _store.ZoneSize));
            }
            return true;
        }

        /// <summary>정면으로 난 문마다 앞으로 나가 만나는 기단의 끝 칸을, (targetX, targetY) 에 가까운 순서로 모은다 (`_stairFloors`).</summary>
        private void FindStairFloors(Building building, double targetX, double targetY)
        {
            const float STRIDE = 0.3f;      // 앞으로 나가며 살피는 간격 (m)
            _stairFloors.Clear();
            IReadOnlyList<Piece> pieces = building.Blueprint.Pieces;
            for (int i = 0; i < pieces.Count; i++)
            {
                if (pieces[i].Kind.Role != PieceRole.Wall || pieces[i].Kind.OpeningWidth <= 0.0f) continue;
                if (Math.Abs(Math.IEEERemainder(pieces[i].Yaw, Math.PI * 2.0)) > 0.1) continue;

                Piece edge = null;
                bool isWalled = false;                                      // 앞이 다른 벽으로 막혔는가 (방과 방 사이의 문)
                for (float y = pieces[i].LocalY + 0.05f; !isWalled; y -= STRIDE)     // 문이 기단의 앞변에 선 집도 있다
                {
                    Piece floor = FindFloor(pieces, pieces[i].LocalX, y);
                    if (floor == null) break;
                    edge = floor;
                    isWalled = VillageBlueprints.HasWall(building.Blueprint, pieces[i], pieces[i].LocalX, y);
                }
                if (edge == null || isWalled) continue;

                ToWorld(building, pieces[i].LocalX, pieces[i].LocalY, out double doorX, out double doorY);
                double dx = doorX - targetX, dy = doorY - targetY;
                _stairFloors.Add(new KeyValuePair<double, Piece>(dx * dx + dy * dy, edge));
            }
            _stairFloors.Sort((a, b) => a.Key.CompareTo(b.Key));
        }

        /// <summary>앞에서 안마당까지 벽 없이 지나가는 통로를 찾는다. front 와 back 은 통로의 양 끝 기단이다. 안마당이 없으면 false.</summary>
        private static bool TryFindPassage(Blueprint blueprint, out Piece front, out Piece back)
        {
            const float STRIDE = 0.3f;      // 안으로 들어가며 살피는 간격 (m)
            front = back = null;
            IReadOnlyList<Piece> pieces = blueprint.Pieces;
            float minY = float.MaxValue, maxY = float.MinValue;
            for (int i = 0; i < pieces.Count; i++)
            {
                if (pieces[i].Kind.Role != PieceRole.Floor || !pieces[i].IsGrounded) continue;
                minY = Math.Min(minY, pieces[i].LocalY);
                maxY = Math.Max(maxY, pieces[i].LocalY);
            }
            for (int i = 0; i < pieces.Count; i++)
            {
                if (pieces[i].Kind.Role != PieceRole.Floor || !pieces[i].IsGrounded || pieces[i].LocalY > minY + STRIDE) continue;

                float x = pieces[i].LocalX;
                Piece last = pieces[i];
                for (float y = pieces[i].LocalY - pieces[i].Kind.Depth * 0.5f + 0.1f; ; y += STRIDE)
                {
                    if (VillageBlueprints.HasWall(blueprint, null, x, y)) break;

                    Piece floor = FindFloor(pieces, x, y);
                    if (floor != null)
                    {
                        last = floor;
                        continue;
                    }
                    if (last.LocalY > maxY - STRIDE) break;     // 집을 다 지나갔다. 안마당이 없다

                    front = pieces[i];
                    back = last;
                    return true;
                }
            }
            return false;
        }

        /// <summary>도면의 자리를 월드로 옮긴다.</summary>
        private void ToWorld(Building building, float localX, float localY, out double worldX, out double worldY)
        {
            double cos = Math.Cos(building.Yaw), sin = Math.Sin(building.Yaw);
            double x = localX - Blueprint.ORIGIN, y = localY - Blueprint.ORIGIN;
            worldX = building.ZoneX * (double)_store.ZoneSize + building.LocalX + x * cos - y * sin;
            worldY = building.ZoneY * (double)_store.ZoneSize + building.LocalY + x * sin + y * cos;
        }

        /// <summary>도면의 (x, y) 를 덮는, 땅에 닿는 기단. 없으면 null.</summary>
        private static Piece FindFloor(IReadOnlyList<Piece> pieces, float x, float y)
        {
            for (int i = 0; i < pieces.Count; i++)
            {
                if (pieces[i].Kind.Role != PieceRole.Floor || !pieces[i].IsGrounded) continue;
                if (Math.Abs(pieces[i].LocalX - x) <= pieces[i].Kind.Width * 0.5f && Math.Abs(pieces[i].LocalY - y) <= pieces[i].Kind.Depth * 0.5f) return pieces[i];
            }
            return null;
        }

        /// <summary>살림을 놓는다. 자리가 없는 것은 뺀다.</summary>
        private void AddProps(HouseholdPlan plan, VillageLot lot, Random random)
        {
            float halfW = lot.Width * 0.5f, halfD = lot.Depth * 0.5f;
            float houseHalf = plan.House.Width * 0.5f;
            float back = plan.HouseV + plan.House.Depth * 0.5f;         // 집 뒷면의 v
            float front = plan.HouseV - plan.House.Depth * 0.5f;        // 집 앞면의 v
            int side = plan.Side;
            bool isInn = plan.Role == HouseRole.Inn;

            // 뒤꼍: 굴뚝은 처마(0.9 m) 바깥에, 장독대는 그 반대쪽 울타리 앞에
            TryAddProp(PieceKind.Chimney, lot, plan.HouseU + side * houseHalf * 0.7f, back + 1.4f, 0.0f);
            for (int i = 0; i < 3; i++)
                if (TryAddProp(PieceKind.JarStand, lot, plan.HouseU - side * (houseHalf * 0.6f - i * houseHalf * 0.5f), halfD - 1.0f, 0.0f)) break;

            // 집 옆의 처마 밑
            if (!plan.IsTiled || random.Next(2) == 0)
                if (!TryAddProp(PieceKind.Firewood, lot, plan.HouseU - side * (houseHalf + 0.6f), plan.HouseV, HALF_PI))
                    TryAddProp(PieceKind.Firewood, lot, plan.HouseU + side * (houseHalf + 0.6f), plan.HouseV, HALF_PI);

            // 마당
            int tables = isInn ? 2 : random.Next(3) > 0 ? 1 : 0;
            for (int i = 0; i < tables; i++)
                TryAddAnywhere(PieceKind.LowTable, lot, -halfW + 1.6f, halfW - 1.6f, -halfD + 1.4f, front - FRONT_GAP - 0.9f, random);
            if (plan.Role == HouseRole.Cottage && random.NextDouble() < 0.5)
                if (!TryAddProp(PieceKind.Haystack, lot, -side * (halfW - 1.7f), -halfD + 1.7f, 0.0f))
                    TryAddProp(PieceKind.Haystack, lot, side * (halfW - 1.7f), -halfD + 1.7f, 0.0f);
            if (plan.Role == HouseRole.Manor && random.NextDouble() < 0.35)
                TryAddAnywhere(PieceKind.Well, lot, -halfW + 1.6f, halfW - 1.6f, -halfD + 1.6f, front - FRONT_GAP - 1.0f, random);
        }

        /// <summary>네모난 범위 안의 빈 곳을 몇 번 찾아 놓는다.</summary>
        private void TryAddAnywhere(PieceKind kind, VillageLot lot, float minU, float maxU, float minV, float maxV, Random random)
        {
            const int TRIES = 10;
            if (minU >= maxU || minV >= maxV) return;

            for (int i = 0; i < TRIES; i++)
            {
                float u = minU + (float)random.NextDouble() * (maxU - minU);
                float v = minV + (float)random.NextDouble() * (maxV - minV);
                if (TryAddProp(kind, lot, u, v, ((float)random.NextDouble() - 0.5f) * 0.5f)) return;
            }
        }

        /// <summary>살림 하나를 집터 안의 빈 곳에 놓는다.</summary>
        private bool TryAddProp(PieceKind kind, VillageLot lot, float u, float v, float yaw)
        {
            const float INSET = 0.25f;      // 울타리와 띄우는 거리 (m)
            const float GAP = 0.2f;         // 다른 것과 띄우는 거리 (m)
            Footprint local = new Footprint(u, v, kind.Width, kind.Depth, yaw);
            local.GetExtent(out float extentU, out float extentV);
            if (Math.Abs(u) + extentU > lot.Width * 0.5f - INSET || Math.Abs(v) + extentV > lot.Depth * 0.5f - INSET) return false;

            Footprint area = lot.GetArea(u, v, kind.Width, kind.Depth, yaw);
            for (int i = 0; i < _used.Count; i++)
                if (area.IsOverlapping(_used[i], -GAP)) return false;
            if (!TryAddPiece(kind, area.X, area.Y, area.Yaw, MAX_PROP_FOUNDATION, out _)) return false;

            _used.Add(area);
            return true;
        }
    }
}