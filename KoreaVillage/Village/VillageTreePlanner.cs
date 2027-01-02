using System;
using System.Collections.Generic;
using Terrain.Edit;
using Terrain.Streamer;
using Structures;

namespace KoreaVillage
{
    /// <summary>
    /// # 마을 나무의 자리 고르기 (VillageTreePlanner)
    /// 집과 시설을 다 놓은 마을에 성격에 맞는 나무(`VillageCharacter.Trees`)를 심을 자리를 고른다. 심지는 않고 목록(`Trees`)만 만든다
    ///
    /// ## 순서
    /// 1. 비워 둘 곳을 적는다: 대문 앞, 대문에서 집까지, 집 앞, 사당과 정자의 앞
    /// 2. 규칙마다 해당하는 곳을 찾아 자리를 몇 번씩 뽑아 본다. 심을 수 없으면 그 나무는 뺀다
    ///
    /// ## 심을 수 없는 자리
    /// - 길 위, 물속, 가파른 비탈, 읽지 않은 존
    /// - 남의 집터 안, 비워 둘 곳, 담장과 살림의 바로 옆
    /// - 건물 벽과 다른 나무에서 수종마다 정한 거리 안 (`TreeHabit`)
    ///
    /// ---
    /// > 난수를 마을과 따로 쓴다. 나무의 규칙을 바꿔도 집의 자리는 바뀌지 않는다
    /// > 백그라운드 스레드에서도 쓴다 (`WorldVillageMaker`)
    /// </summary>
    internal sealed class VillageTreePlanner
    {
        private const int SEED_MIX = 0x54524545;        // 마을의 씨앗에 섞는 값. 집과 다른 난수를 쓴다
        private const int SPOT_TRIES = 24;              // 나무 하나마다 뽑아 보는 자리의 수
        private const int VALLEY_SAMPLES = 5;           // 낮은 곳을 찾을 때 견주는 자리의 수
        private const float WAY_GAP = 0.8f;             // 길 가장자리에서 띄우는 거리 (m)
        private const float WATER_GAP = 1.2f;           // 물가에서 띄우는 거리 (m)
        private const float PIECE_GAP = 0.8f;           // 담장과 살림에서 띄우는 거리 (m)
        private const float LOT_GAP = 0.8f;             // 남의 집터에서 띄우는 거리 (m)
        private const float OPEN_GAP = 0.4f;            // 비워 둘 곳에서 띄우는 거리 (m)
        private const float GATE_REACH = 5.0f;          // 대문 밖으로 비워 두는 길이 (m)
        private const float FACILITY_REACH = 7.0f;      // 사당과 정자의 앞에 비워 두는 길이 (m)
        private const float WAYSIDE_GAP = 14.0f;        // 길가의 나무끼리 띄우는 거리 (m)
        private const float SLOPE_REACH = 1.5f;         // 비탈을 재는 거리 (m)
        private const float MAX_SLOPE = 0.7f;           // 심을 수 있는 가장 가파른 비탈 (0.7 = 35도)

        /// <summary>수종마다의 자리 습관</summary>
        private struct TreeHabit
        {
            public float WallGap;       // 건물 벽에서 띄우는 거리 (m). 가지가 지붕을 조금 넘는 만큼은 둔다
            public float Room;          // 차지하는 반지름 (m). 두 나무는 이 값의 합보다 멀리 선다
            public byte Clearing;       // 이 거리 안의 숲 나무를 숨긴다 (m)
            public byte MinScale;       // 가장 작은 크기 (0 ~ 255)
            public byte MaxScale;       // 가장 큰 크기 (0 ~ 255)

            public TreeHabit(float wallGap, float room, byte clearing, byte minScale, byte maxScale)
            {
                WallGap = wallGap;
                Room = room;
                Clearing = clearing;
                MinScale = minScale;
                MaxScale = maxScale;
            }
        }

        // 수종마다의 습관. 값은 게임에서의 폭(느티나무 19 ~ 28 m, 회화나무 14 ~ 20 m, 감나무 6 ~ 9 m ...)에 맞춘다
        private static readonly Dictionary<TreeSpecies, TreeHabit> HABITS = new Dictionary<TreeSpecies, TreeHabit>
        {
            { TreeSpecies.Zelkova, new TreeHabit(9.0f, 8.0f, 8, 110, 255) },
            { TreeSpecies.Sophora, new TreeHabit(5.5f, 6.0f, 6, 30, 190) },
            { TreeSpecies.Ginkgo, new TreeHabit(5.0f, 4.5f, 4, 90, 255) },
            { TreeSpecies.Willow, new TreeHabit(7.0f, 6.0f, 6, 0, 220) },
            { TreeSpecies.RedPine, new TreeHabit(4.0f, 2.6f, 3, 30, 255) },
            { TreeSpecies.Oak, new TreeHabit(6.0f, 4.0f, 4, 0, 230) },
            { TreeSpecies.Maple, new TreeHabit(3.5f, 2.6f, 3, 20, 255) },
            { TreeSpecies.Persimmon, new TreeHabit(2.0f, 2.8f, 3, 0, 200) },
            { TreeSpecies.Maehwa, new TreeHabit(1.6f, 2.2f, 2, 20, 255) },
            { TreeSpecies.Bamboo, new TreeHabit(2.8f, 1.5f, 2, 30, 255) },
            { TreeSpecies.Mulberry, new TreeHabit(2.2f, 2.4f, 2, 0, 220) },
            { TreeSpecies.CrapeMyrtle, new TreeHabit(2.4f, 2.4f, 2, 0, 220) }
        };

        private readonly StructureStore _store;                                     // 구조물 저장소
        private readonly IVillageGround _ground;                                    // 땅
        private readonly List<GeneratedTree> _trees = new List<GeneratedTree>();    // 고른 나무
        private readonly List<Footprint> _open = new List<Footprint>();             // 비워 둘 곳
        private readonly Queue<Action> _tasks = new Queue<Action>();                // 할 일: 규칙 하나를 한 곳에
        private readonly List<Piece> _pieces = new List<Piece>();                   // 둘레의 조각 (재사용)
        private readonly List<Building> _buildings = new List<Building>();          // 둘레의 건물 (재사용)
        private IReadOnlyList<VillageLot> _lots;                                    // 마을이 쓴 땅
        private Random _random;                                                     // 난수
        private double _centerX;                                                    // 마을의 가운데 X (월드)
        private double _centerY;                                                    // 마을의 가운데 Y (월드)
        private float _radius;                                                      // 마을의 반지름 (m)

        /// <summary>고른 나무</summary>
        public IReadOnlyList<GeneratedTree> Trees => _trees;

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="store">구조물 저장소</param>
        /// <param name="ground">지형의 높이, 길, 물</param>
        public VillageTreePlanner(StructureStore store, IVillageGround ground)
        {
            _store = store;
            _ground = ground;
        }

        /// <summary>앞에서 고른 것을 버린다.</summary>
        public void Clear()
        {
            _trees.Clear();
            _open.Clear();
            _tasks.Clear();
        }

        /// <summary>자리 고르기를 준비한다. 집을 모두 놓은 뒤에 부른다.</summary>
        /// <param name="character">마을의 성격</param>
        /// <param name="places">놓은 집과 시설</param>
        /// <param name="lots">마을이 쓴 땅. 남의 집터에는 심지 않는다</param>
        /// <param name="centerX">마을의 가운데 X (월드)</param>
        /// <param name="centerY">마을의 가운데 Y (월드)</param>
        /// <param name="seed">마을의 씨앗</param>
        public void Begin(VillageCharacter character, IReadOnlyList<VillagePlace> places, IReadOnlyList<VillageLot> lots, double centerX, double centerY, int seed)
        {
            Clear();
            _lots = lots;
            _random = new Random(seed ^ SEED_MIX);
            _centerX = centerX;
            _centerY = centerY;
            _radius = character.Radius;
            for (int i = 0; i < places.Count; i++) KeepOpen(places[i]);

            // 규칙의 순서대로 심는다. 큰 나무가 먼저 자리를 잡는다
            for (int i = 0; i < character.Trees.Count; i++)
            {
                VillageTreeRule rule = character.Trees[i];
                if (rule.Place == VillagePlaceKind.Village)
                {
                    int count = _random.Next(rule.Min, rule.Max + 1);
                    for (int k = 0; k < count; k++) _tasks.Enqueue(() => TryPlant(rule, null, 0));
                    continue;
                }
                for (int k = 0; k < places.Count; k++)
                {
                    VillagePlace place = places[k];
                    if (place.Kind != rule.Place || (rule.Role != HouseRole.None && place.Plan?.Role != rule.Role)) continue;
                    if (_random.NextDouble() < rule.Share) _tasks.Enqueue(() => PlantAt(rule, place));
                }
            }
        }

        /// <summary>규칙 하나를 한 곳에 적용한다. 더 할 것이 없으면 true.</summary>
        public bool PlanNext()
        {
            if (_tasks.Count == 0) return true;

            _tasks.Dequeue()();
            return _tasks.Count == 0;
        }

        /// <summary>한 곳의 비워 둘 땅을 적는다.</summary>
        private void KeepOpen(VillagePlace place)
        {
            VillageLot lot = place.Lot;
            float front = -lot.Depth * 0.5f;
            if (place.Plan != null)
            {
                _open.Add(place.Plan.GetPathArea(lot));
                _open.Add(place.Plan.GetFrontArea(lot));
                _open.Add(lot.GetArea(place.Plan.GateU, front - GATE_REACH * 0.5f, HouseholdPlan.PATH_WIDTH, GATE_REACH, 0.0f));
            }
            else if (place.Kind == VillagePlaceKind.Shrine || place.Kind == VillagePlaceKind.Pavilion)
                _open.Add(lot.GetArea(0.0f, front - FACILITY_REACH * 0.5f + 1.0f, HouseholdPlan.PATH_WIDTH, FACILITY_REACH + 2.0f, 0.0f));
        }

        /// <summary>한 곳에 규칙의 수만큼 심는다.</summary>
        private void PlantAt(VillageTreeRule rule, VillagePlace place)
        {
            int count = _random.Next(rule.Min, rule.Max + 1);
            for (int i = 0; i < count; i++) TryPlant(rule, place, i);
        }

        /// <summary>자리를 몇 번 뽑아 보고, 심을 수 있는 첫 자리에 심는다.</summary>
        /// <param name="rule">규칙</param>
        /// <param name="place">기준이 되는 곳. 마을 전체이면 null</param>
        /// <param name="index">그곳에서 몇 번째 나무인가</param>
        private bool TryPlant(VillageTreeRule rule, VillagePlace place, int index)
        {
            TreeHabit habit = HABITS[rule.Species];
            bool isInside = rule.Spot == TreeSpot.Yard || rule.Spot == TreeSpot.BackYard;      // 자기 집터 안에 심는가
            for (int i = 0; i < SPOT_TRIES; i++)
            {
                if (!TryPickSpot(rule, place, index, out double x, out double y)) continue;
                if (!IsFree(x, y, habit, isInside ? place.Lot : null)) continue;
                if (rule.Spot == TreeSpot.Wayside && HasTreeNear(x, y, WAYSIDE_GAP, 0.0f)) continue;

                _trees.Add(new GeneratedTree
                {
                    X = x,
                    Y = y,
                    Species = (byte)rule.Species,
                    Yaw = (byte)_random.Next(256),
                    Scale = (byte)_random.Next(habit.MinScale, habit.MaxScale + 1),
                    Clearing = habit.Clearing
                });
                return true;
            }
            return false;
        }

        /// <summary>규칙에 맞는 자리 하나를 뽑는다. 심을 수 있는지는 보지 않는다. 뽑지 못했으면 false.</summary>
        private bool TryPickSpot(VillageTreeRule rule, VillagePlace place, int index, out double x, out double y)
        {
            x = y = 0.0;
            switch (rule.Spot)
            {
                case TreeSpot.Waterside:
                    PickInside(0.0f, 1.0f, out x, out y);
                    return TryApproach(_ground.GetWaterDistance, Range(1.5f, 5.0f), ref x, ref y);

                case TreeSpot.Wayside:
                    PickInside(0.0f, 1.0f, out x, out y);
                    return TryApproach(_ground.GetWayDistance, Range(1.0f, 2.2f), ref x, ref y);

                case TreeSpot.Outskirts:
                    PickInside(0.5f, 1.05f, out x, out y);
                    return true;

                case TreeSpot.Valley:
                    return TryPickValley(out x, out y);
            }

            VillageLot lot = place.Lot;
            HouseholdPlan plan = place.Plan;
            float halfW = lot.Width * 0.5f, halfD = lot.Depth * 0.5f;
            int side = _random.Next(2) * 2 - 1;
            switch (rule.Spot)
            {
                case TreeSpot.Yard:         // 울타리 가까이
                    if (plan == null) return false;
                    lot.ToWorld(side * Range(halfW * 0.4f, halfW - 1.0f), Range(1.0f - halfD, plan.FrontV), out x, out y);
                    return true;

                case TreeSpot.BackYard:
                    if (plan == null) return false;
                    lot.ToWorld(Range(1.0f - halfW, halfW - 1.0f), Range(plan.BackV, halfD - 0.9f), out x, out y);
                    return true;

                case TreeSpot.Gate:
                    if (plan == null) return false;
                    lot.ToWorld(plan.GateU + side * Range(2.4f, 6.0f), -halfD - Range(1.0f, 4.5f), out x, out y);
                    return true;

                case TreeSpot.Side:
                    lot.ToWorld(side * (halfW + Range(1.0f, 4.5f)), Range(-halfD, halfD), out x, out y);
                    return true;

                case TreeSpot.Behind:
                    lot.ToWorld(Range(-halfW, halfW), halfD + Range(1.0f, 9.0f), out x, out y);
                    return true;

                case TreeSpot.Front:
                    side = index % 2 == 0 ? -1 : 1;
                    lot.ToWorld(side * (halfW * 0.75f + Range(0.0f, 1.0f)), -halfD - Range(1.0f, 2.5f), out x, out y);
                    return true;

                default:                    // Around
                    double angle = _random.NextDouble() * Math.PI * 2.0;
                    double distance = Math.Max(halfW, halfD) + Range(1.5f, 11.0f);
                    x = lot.X + Math.Cos(angle) * distance;
                    y = lot.Y + Math.Sin(angle) * distance;
                    return true;
            }
        }

        /// <summary>여러 자리를 뽑아 가장 낮은 곳을 고른다.</summary>
        private bool TryPickValley(out double x, out double y)
        {
            x = y = 0.0;
            float lowest = float.MaxValue;
            for (int i = 0; i < VALLEY_SAMPLES; i++)
            {
                PickInside(0.3f, 1.05f, out double pickX, out double pickY);
                float? height = _ground.SampleHeight((float)pickX, (float)pickY);
                if (!height.HasValue || height.Value >= lowest) continue;

                lowest = height.Value;
                x = pickX;
                y = pickY;
            }
            return lowest < float.MaxValue;
        }

        /// <summary>물가나 길 가장자리에서 target 만큼 떨어진 자리로 옮긴다. 너무 멀거나 다가갈 방향을 알 수 없으면 false.</summary>
        private bool TryApproach(Func<double, double, float> getDistance, float target, ref double x, ref double y)
        {
            const int STEPS = 6;
            const double REACH = 3.0;           // 방향을 재는 거리 (m)
            const float TOLERANCE = 0.8f;
            for (int i = 0; i < STEPS; i++)
            {
                float error = target - getDistance(x, y);
                if (Math.Abs(error) < TOLERANCE * 0.5f) break;
                if (Math.Abs(error) > _radius) return false;

                double awayX = getDistance(x + REACH, y) - getDistance(x - REACH, y);
                double awayY = getDistance(x, y + REACH) - getDistance(x, y - REACH);
                double length = Math.Sqrt(awayX * awayX + awayY * awayY);
                if (length < REACH * 0.4) return false;

                x += awayX / length * error;
                y += awayY / length * error;
            }
            double dx = x - _centerX, dy = y - _centerY;
            return Math.Abs(target - getDistance(x, y)) < TOLERANCE && dx * dx + dy * dy < _radius * _radius * 1.1;
        }

        /// <summary>나무를 심을 수 있는 자리인가</summary>
        /// <param name="x">월드 X</param>
        /// <param name="y">월드 Y</param>
        /// <param name="habit">수종의 습관</param>
        /// <param name="ownLot">안에 심어도 되는 집터. 없으면 null</param>
        private bool IsFree(double x, double y, TreeHabit habit, VillageLot ownLot)
        {
            Footprint trunk = new Footprint(x, y, 0.0f, 0.0f, 0.0f);
            for (int i = 0; i < _open.Count; i++) if (trunk.IsOverlapping(_open[i], -OPEN_GAP)) return false;
            for (int i = 0; i < _lots.Count; i++) if (_lots[i] != ownLot && trunk.IsOverlapping(_lots[i].Area, -LOT_GAP)) return false;
            if (HasTreeNear(x, y, 0.0f, habit.Room) || !IsGroundGood(x, y)) return false;

            _store.CollectNear(x, y, PIECE_GAP, PIECE_GAP, _pieces);
            for (int i = 0; i < _pieces.Count; i++)
                if (trunk.IsOverlapping(Footprint.Of(_pieces[i], _store.ZoneSize), -PIECE_GAP)) return false;

            _store.CollectBuildingsNear(x, y, habit.WallGap, habit.WallGap, _buildings);
            for (int i = 0; i < _buildings.Count; i++)
                if (trunk.IsOverlapping(Footprint.Of(_buildings[i], _store.ZoneSize), -habit.WallGap)) return false;
            return true;
        }

        /// <summary>읽은 존이고, 길과 물을 피하고, 너무 가파르지 않은가</summary>
        private bool IsGroundGood(double worldX, double worldY)
        {
            if (!_ground.IsZoneLoaded(_store.ToZone(worldX), _store.ToZone(worldY))) return false;
            if (_ground.GetWayDistance(worldX, worldY) < WAY_GAP || _ground.GetWaterDistance(worldX, worldY) < WATER_GAP || !_ground.IsOpen(worldX, worldY)) return false;

            float x = (float)worldX, y = (float)worldY;
            float? east = _ground.SampleHeight(x + SLOPE_REACH, y), west = _ground.SampleHeight(x - SLOPE_REACH, y);
            float? north = _ground.SampleHeight(x, y + SLOPE_REACH), south = _ground.SampleHeight(x, y - SLOPE_REACH);
            if (!east.HasValue || !west.HasValue || !north.HasValue || !south.HasValue) return false;

            float dx = east.Value - west.Value, dy = north.Value - south.Value;
            return dx * dx + dy * dy < MAX_SLOPE * MAX_SLOPE * 4.0f * SLOPE_REACH * SLOPE_REACH;
        }

        /// <summary>고른 나무 가운데 하나가 gap, 또는 두 나무가 차지하는 반지름의 합보다 가까운가</summary>
        private bool HasTreeNear(double x, double y, float gap, float room)
        {
            for (int i = 0; i < _trees.Count; i++)
            {
                double reach = Math.Max(gap, room > 0.0f ? room + HABITS[(TreeSpecies)_trees[i].Species].Room : 0.0f);
                double dx = _trees[i].X - x, dy = _trees[i].Y - y;
                if (dx * dx + dy * dy < reach * reach) return true;
            }
            return false;
        }

        /// <summary>마을 반지름의 min ~ max 배 사이의 한 곳을 넓이마다 고르게 뽑는다.</summary>
        private void PickInside(float min, float max, out double x, out double y)
        {
            double angle = _random.NextDouble() * Math.PI * 2.0;
            double distance = Math.Sqrt(min * min + _random.NextDouble() * (max * max - min * min)) * _radius;
            x = _centerX + Math.Cos(angle) * distance;
            y = _centerY + Math.Sin(angle) * distance;
        }

        private float Range(float min, float max)
        {
            return min + (float)_random.NextDouble() * (max - min);
        }
    }
}