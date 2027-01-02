using System;
using System.Collections.Generic;
using Landscape;
using OpenGL;
using Structures;

namespace KoreaVillage
{
    /// <summary>
    /// # 나루의 자리 찾기 (FerryPlanner)
    /// 다리를 놓지 못한 길의 양쪽 물가와, 강가 마을에서 가까운 물가에 나루터를 짠다. 놓는 것은 `WorldBridgeMaker` 가 한다
    ///
    /// | 곳 | 나루터 | 배 |
    /// |---|---|---|
    /// | 길이 강에서 끊긴 곳 | 양쪽 물가에 하나씩 | 나루터마다 한 척 |
    /// | 강가 마을 | 집과 길에서 가까운 물가에 하나 | 한 척 |
    ///
    /// - 배를 댈 수 있는 자리에만 놓는다. 강이 `MIN_RIVER` 보다 좁으면 놓지 않는다
    /// - 둘레 `KNOWN_REACH` 안에 나루터가 이미 있으면 놓지 않는다. 손으로 놓은 것도 센다
    ///
    /// > 백그라운드 스레드에서 쓴다. 구조물과 배는 따로 읽은 사본이어야 한다
    /// </summary>
    internal sealed class FerryPlanner
    {
        public const float VILLAGE_REACH = 150.0f;      // 집에서 물가까지 가장 먼 거리 (m)

        private const float KNOWN_REACH = 120.0f;       // 이 안에 나루터가 있으면 놓지 않는다 (m)
        private const float MIN_RIVER = 30.0f;          // 나루를 둘 만한 강의 너비 (m)
        private const float START_BACK = 4.0f;          // 물가에서 이만큼 물러나 짜기 시작한다 (m)
        private const float SCAN = 10.0f;               // 마을 둘레에서 물가를 찾는 간격 (m)
        private const float BANK = 8.0f;                // 물가에서 이만큼 밖까지를 물가로 본다 (m)
        private const float SLOPE = 4.0f;               // 강 쪽을 잴 때 앞뒤의 거리 (m)
        private const float WAY_WEIGHT = 0.5f;          // 길에서 1 m 먼 것을 집에서 이만큼 먼 것으로 친다 (m)
        private const float WAY_LIMIT = 80.0f;          // 길이 이보다 멀면 더 나쁘게 보지 않는다 (m)
        private const int MAX_TRIES = 60;               // 마을마다 짜 보는 물가의 수
        private const float WALL_GAP = 3.0f;            // 성벽을 살피는 간격 (m)
        private static readonly float[] SIDE_STEPS = { 0.0f, 6.0f, -6.0f, 12.0f, -12.0f, 20.0f, -20.0f, 30.0f, -30.0f };      // 길의 끝에 놓을 수 없을 때 물가를 따라 옮겨 보는 거리 (m)

        /// <summary>마을 둘레의 물가 한 곳</summary>
        private struct Bank
        {
            public float X;         // 월드 X
            public float Y;         // 월드 Y
            public float Cost;      // 작은 것부터 짜 본다 (m)
        }

        private readonly StructureStore _store;         // 둘레의 구조물 (사본)
        private readonly BridgePlanner _planner;        // 나루터 짜기
        private readonly RiverMap _map;                 // 강의 지도
        private readonly PackVillageGround _ground;     // 높이와 길
        private readonly List<Piece> _near = new List<Piece>();     // 둘레의 조각 (재사용)

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="store">둘레의 구조물. 짠 것을 여기에 더한다</param>
        /// <param name="planner">같은 구조물을 보는 다리 짜기. `Boats` 를 여기서 채운다</param>
        /// <param name="map">강의 지도</param>
        /// <param name="ground">높이와 길</param>
        /// <param name="boats">이미 있는 배의 사본</param>
        public FerryPlanner(StructureStore store, BridgePlanner planner, RiverMap map, PackVillageGround ground, IReadOnlyList<Boat> boats)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _planner = planner ?? throw new ArgumentNullException(nameof(planner));
            _map = map ?? throw new ArgumentNullException(nameof(map));
            _ground = ground ?? throw new ArgumentNullException(nameof(ground));

            BoatStore copies = new BoatStore("");       // 파일이 없는 저장소. 저장하지 않는다
            for (int i = 0; i < boats.Count; i++) copies.Add(boats[i]);
            _planner.Boats = new BoatField(copies, (x, y) => _map.GetLevel(x, y, _store.ZoneSize), _ground.SampleHeight, IsBlocked, (x, y) => new Vertex2f());
        }

        /// <summary>길이 강에서 끊긴 곳의 양쪽에 나루터를 짠다</summary>
        /// <param name="crossing">다리를 놓지 못한 곳</param>
        /// <param name="output">짠 나루터를 더할 목록</param>
        /// <returns>양쪽 모두에 나루터가 있거나 놓았으면 true. 한쪽이라도 놓을 수 없으면 아무것도 놓지 않고 false</returns>
        public bool TryPlanCrossing(RoadCrossing crossing, List<BridgePlan> output)
        {
            if (crossing.Length < MIN_RIVER) return false;

            float dirX = (float)((crossing.X1 - crossing.X0) / crossing.Length), dirY = (float)((crossing.Y1 - crossing.Y0) / crossing.Length);
            bool isNearKnown = HasLanding((float)crossing.X0, (float)crossing.Y0), isFarKnown = HasLanding((float)crossing.X1, (float)crossing.Y1);
            BridgePlan near = isNearKnown ? null : PlanEnd((float)crossing.X0, (float)crossing.Y0, dirX, dirY);
            if (!isNearKnown && near == null) return false;
            BridgePlan far = isFarKnown ? null : PlanEnd((float)crossing.X1, (float)crossing.Y1, -dirX, -dirY);
            if (!isFarKnown && far == null) return false;

            if (near != null) Accept(near, output);
            if (far != null) Accept(far, output);
            return true;
        }

        /// <summary>마을에서 가까운 물가에 나루터 하나를 짠다</summary>
        /// <param name="houses">마을의 집 (월드)</param>
        /// <param name="output">짠 나루터를 더할 목록</param>
        /// <param name="isKnown">둘레에 나루터가 이미 있는가</param>
        /// <returns>둘레에 강이 없으면 null, 나루터를 놓았거나 이미 있으면 true, 놓을 수 없으면 false</returns>
        public bool? TryPlanVillage(IReadOnlyList<Vertex2f> houses, List<BridgePlan> output, out bool isKnown)
        {
            isKnown = false;
            List<Bank> banks = CollectBanks(houses);
            if (banks.Count == 0) return null;

            for (int i = 0; i < houses.Count; i++)
                if (HasLanding(houses[i].x, houses[i].y))
                {
                    isKnown = true;
                    return true;
                }

            banks.Sort((a, b) => a.Cost.CompareTo(b.Cost));
            for (int i = 0; i < Math.Min(MAX_TRIES, banks.Count); i++)
            {
                if (HasLanding(banks[i].X, banks[i].Y))
                {
                    isKnown = true;
                    return true;
                }
                if (!TryGetRiverSide(banks[i].X, banks[i].Y, out float dirX, out float dirY)) continue;

                BridgePlan plan = PlanAt(banks[i].X, banks[i].Y, dirX, dirY);
                if (plan == null) continue;
                Accept(plan, output);
                return true;
            }
            return false;
        }

        /// <summary>집에서 `VILLAGE_REACH` 안의 물가를 모은다. 집과 길에서 가까울수록 좋다</summary>
        private List<Bank> CollectBanks(IReadOnlyList<Vertex2f> houses)
        {
            List<Bank> banks = new List<Bank>();
            float left = float.MaxValue, bottom = float.MaxValue, right = float.MinValue, top = float.MinValue;
            for (int i = 0; i < houses.Count; i++)
            {
                left = Math.Min(left, houses[i].x);
                right = Math.Max(right, houses[i].x);
                bottom = Math.Min(bottom, houses[i].y);
                top = Math.Max(top, houses[i].y);
            }
            for (float y = bottom - VILLAGE_REACH; y <= top + VILLAGE_REACH; y += SCAN)
                for (float x = left - VILLAGE_REACH; x <= right + VILLAGE_REACH; x += SCAN)
                {
                    if (!_map.TrySample(x, y, _store.ZoneSize, out _, out _, out float shore) || shore < 0.0f || shore > BANK) continue;

                    float nearest = float.MaxValue;
                    for (int i = 0; i < houses.Count; i++) nearest = Math.Min(nearest, (houses[i].x - x) * (houses[i].x - x) + (houses[i].y - y) * (houses[i].y - y));
                    nearest = (float)Math.Sqrt(nearest);
                    if (nearest <= VILLAGE_REACH) banks.Add(new Bank { X = x, Y = y, Cost = nearest + Math.Min(WAY_LIMIT, Math.Max(0.0f, _ground.GetWayDistance(x, y))) * WAY_WEIGHT });
                }
            return banks;
        }

        /// <summary>길의 끝 하나. 물가를 따라 조금씩 옮겨 본다. 안 되면 null</summary>
        private BridgePlan PlanEnd(float x, float y, float dirX, float dirY)
        {
            foreach (float side in SIDE_STEPS)
            {
                float placeX = x - dirY * side, placeY = y + dirX * side;
                // 강이 비스듬하면 길을 따라가지 않고 강 쪽을 똑바로 본다. 반대쪽을 보게 되면 길을 따른다
                if (!TryGetRiverSide(placeX, placeY, out float riverX, out float riverY) || riverX * dirX + riverY * dirY < 0.3f)
                {
                    riverX = dirX;
                    riverY = dirY;
                }
                BridgePlan plan = PlanAt(placeX, placeY, riverX, riverY);
                if (plan != null) return plan;
            }
            return null;
        }

        /// <summary>물가 한 곳에서 강 쪽으로 나루터를 짠다. 배를 댈 수 없거나 강이 좁거나 성벽에 걸리면 null</summary>
        private BridgePlan PlanAt(float x, float y, float dirX, float dirY)
        {
            float startX = x - dirX * START_BACK, startY = y - dirY * START_BACK;
            if (!_planner.TryPlan(BridgeKind.Landing, startX, startY, dirX, dirY, out BridgePlan plan, out _) || !plan.HasDock) return null;
            if (!IsWide(plan.DockX, plan.DockY, dirX, dirY)) return null;
            foreach (Piece piece in plan.Pieces)
                if (!IsOutsideWalls(piece)) return null;
            return plan;
        }

        /// <summary>댈 자리에서 건너편까지와 이쪽 물가까지를 더한 너비가 `MIN_RIVER` 를 넘는가</summary>
        private bool IsWide(float x, float y, float dirX, float dirY)
        {
            float width = 0.0f;
            for (int side = -1; side <= 1; side += 2)
                for (float t = 1.0f; width < MIN_RIVER && IsWater(x + dirX * t * side, y + dirY * t * side); t += 1.0f) width += 1.0f;
            return width >= MIN_RIVER;
        }

        private bool IsOutsideWalls(Piece piece)
        {
            double x = piece.ZoneX * (double)_store.ZoneSize + piece.LocalX, y = piece.ZoneY * (double)_store.ZoneSize + piece.LocalY;
            return _ground.IsOpen(x, y) && _ground.IsOpen(x + WALL_GAP, y) && _ground.IsOpen(x - WALL_GAP, y);
        }

        /// <summary>다음 것이 피하도록 사본에 더하고, 목록에 넣는다</summary>
        private void Accept(BridgePlan plan, List<BridgePlan> output)
        {
            foreach (Piece piece in plan.Pieces) _store.Add(piece);
            _planner.Boats.Store.Add(new Boat(BoatKind.Ferry, plan.DockX, plan.DockY, _map.GetLevel(plan.DockX, plan.DockY, _store.ZoneSize) ?? 0.0f, plan.DockYaw));
            output.Add(plan);
        }

        /// <summary>둘레에 나루터가 이미 있는가</summary>
        private bool HasLanding(float x, float y)
        {
            _store.CollectNear(x, y, KNOWN_REACH, KNOWN_REACH, _near);
            for (int i = 0; i < _near.Count; i++)
            {
                if (_near[i].Kind != KoreaPieces.LandingDeck) continue;
                double dx = _near[i].ZoneX * (double)_store.ZoneSize + _near[i].LocalX - x, dy = _near[i].ZoneY * (double)_store.ZoneSize + _near[i].LocalY - y;
                if (dx * dx + dy * dy < KNOWN_REACH * KNOWN_REACH) return true;
            }
            return false;
        }

        /// <summary>그 물가에서 강이 있는 쪽 (길이 1). 알 수 없으면 false</summary>
        private bool TryGetRiverSide(float x, float y, out float dirX, out float dirY)
        {
            dirX = dirY = 0.0f;
            int size = _store.ZoneSize;
            if (!_map.TrySample(x - SLOPE, y, size, out _, out _, out float west) || !_map.TrySample(x + SLOPE, y, size, out _, out _, out float east)
                || !_map.TrySample(x, y - SLOPE, size, out _, out _, out float south) || !_map.TrySample(x, y + SLOPE, size, out _, out _, out float north)) return false;

            dirX = west - east;
            dirY = south - north;
            float length = (float)Math.Sqrt(dirX * dirX + dirY * dirY);
            if (length < 1.0f) return false;
            dirX /= length;
            dirY /= length;
            return true;
        }

        private bool IsWater(float x, float y) => _map.TrySample(x, y, _store.ZoneSize, out _, out _, out float shore) && shore < 0.0f;

        /// <summary>그 자리의 수면에 다리나 다른 조각이 있는가</summary>
        private bool IsBlocked(float x, float y, float level)
        {
            const float REACH = 2.0f;       // 둘레의 조각을 찾는 거리 (m). 가장 큰 조각의 반보다 크게
            const float HEADROOM = 2.5f;    // 수면에서 이 높이 아래의 조각에 걸린다 (m)
            _store.CollectNear(x, y, REACH, REACH, _near);
            Footprint point = new Footprint(x, y, 0.0f, 0.0f, 0.0f);
            for (int i = 0; i < _near.Count; i++)
                if (_near[i].BottomZ < level + HEADROOM && _near[i].HighestZ > level - 0.2f && Footprint.Of(_near[i], _store.ZoneSize).IsOverlapping(point, 0.0f)) return true;
            return false;
        }
    }
}
