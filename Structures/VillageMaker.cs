using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Structures
{
    /// <summary>
    /// # 마을 만들기 (VillageMaker)
    /// 한 곳의 둘레에 도면을 골라 집을 여러 채 놓는다. 성능과 먼 집을 시험하는 데 쓴다
    ///
    /// ## 놓는 방법
    /// 1. 열에 여덟은 이미 놓은 집의 옆을, 나머지는 아무 곳이나 고른다. 그래서 집이 몇 무리로 모인다
    /// 2. 집의 정면(도면의 -y 쪽)이 내리막을 보게 돌린다. 평평하면 남쪽(-y)을 본다
    /// 3. 큰 도면일수록 드물게 고른다. 비탈이라 놓을 수 없으면 다른 도면으로 몇 번 더 해 본다
    /// 4. 놓을 수 있는지는 `BuildingPlacer` 가 정한다. 집끼리는 `GAP` 만큼 떼어 놓는다
    ///
    /// ---
    /// > 한 번에 다 놓지 않고 프레임마다 정한 시간만큼만 한다 (`Step`)
    /// > 놓은 집에는 `Building.IsGenerated` 표시가 남는다. `RemoveAll` 은 그 집만 지운다
    /// ! 물, 길, 나무는 살피지 않는다
    /// </summary>
    public sealed class VillageMaker
    {
        private const float GAP = 3.0f;                 // 집과 집 사이에 비워 두는 거리 (m)
        private const float MAX_YARD = 14.0f;           // 옆집과의 거리에 더하는 값의 최대 (m)
        private const float KEEP_AWAY = 6.0f;           // 가운데(캐릭터)에서 이만큼은 비워 둔다 (m)
        private const float SLOPE_REACH = 8.0f;         // 기울기를 재는 거리 (m)
        private const float MAX_SLOPE = 0.45f;          // 이보다 가파르면 도면을 대 보지 않는다
        private const float FLAT_SLOPE = 0.02f;         // 이보다 완만하면 남쪽을 본다
        private const float YAW_JITTER = 0.14f;         // 방향을 흩뜨리는 크기 (라디안, 약 8 도)
        private const double NEIGHBOR_CHANCE = 0.8;     // 이미 놓은 집의 옆을 고를 확률
        private const int BLUEPRINT_TRIES = 3;          // 한 자리에서 대 보는 도면 수
        private const int SPOT_TRIES = 60;              // 집 한 채마다 살펴볼 수 있는 자리 수

        private readonly StructureStore _store;                         // 구조물 저장소
        private readonly BuildingPlacer _placer;                        // 놓을 수 있는지 정하기
        private readonly Func<float, float, float?> _height;            // 정밀한 지형 높이
        private readonly Func<int, int, bool> _isZoneLoaded;            // 그 존의 구조물을 다 읽었는가
        private readonly Stopwatch _clock = new Stopwatch();            // 이번 프레임에 쓴 시간
        private readonly List<Building> _near = new List<Building>();   // 둘레의 건물 (재사용)
        private readonly List<Building> _placed = new List<Building>(); // 이번에 놓은 집
        private readonly List<Blueprint> _blueprints = new List<Blueprint>();   // 쓸 도면
        private readonly List<double> _weights = new List<double>();    // 도면마다의 뽑힐 비중을 앞에서부터 더한 값
        private Random _random;                                         // 난수
        private double _centerX;                                        // 마을의 가운데 X (월드)
        private double _centerY;                                        // 마을의 가운데 Y (월드)
        private float _radius;                                          // 마을의 반지름 (m)
        private int _spotsLeft;                                         // 더 살펴볼 수 있는 자리 수

        /// <summary>만드는 중인가</summary>
        public bool IsRunning { get; private set; }

        /// <summary>놓으려는 집의 수</summary>
        public int TargetCount { get; private set; }

        /// <summary>이번에 놓은 집의 수</summary>
        public int PlacedCount => _placed.Count;

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="store">구조물 저장소</param>
        /// <param name="placer">건물 놓기</param>
        /// <param name="height">월드 (x, y) 의 정밀한 지형 높이. 없으면 null</param>
        /// <param name="isZoneLoaded">그 존의 구조물을 다 읽었는가. 읽지 않은 존에는 놓지 않는다</param>
        public VillageMaker(StructureStore store, BuildingPlacer placer, Func<float, float, float?> height, Func<int, int, bool> isZoneLoaded)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _placer = placer ?? throw new ArgumentNullException(nameof(placer));
            _height = height ?? throw new ArgumentNullException(nameof(height));
            _isZoneLoaded = isZoneLoaded ?? throw new ArgumentNullException(nameof(isZoneLoaded));
        }

        /// <summary>마을 만들기를 시작한다. 지붕이 있는 도면이 하나도 없으면 false.</summary>
        /// <param name="blueprints">도면 목록. 지붕이 있는 것만 쓴다</param>
        /// <param name="centerX">가운데 X (월드)</param>
        /// <param name="centerY">가운데 Y (월드)</param>
        /// <param name="radius">반지름 (m)</param>
        /// <param name="count">놓을 집의 수. 자리가 모자라면 덜 놓는다</param>
        /// <param name="seed">난수의 씨앗. 땅과 씨앗이 같으면 같은 마을이 나온다</param>
        public bool Start(IReadOnlyList<Blueprint> blueprints, double centerX, double centerY, float radius, int count, int seed)
        {
            _blueprints.Clear();
            _weights.Clear();
            double total = 0.0;
            for (int i = 0; i < blueprints.Count; i++)
            {
                if (!HasRoof(blueprints[i])) continue;
                total += 1.0 / (blueprints[i].Width + blueprints[i].Depth);
                _blueprints.Add(blueprints[i]);
                _weights.Add(total);
            }
            if (_blueprints.Count == 0) return false;

            _placed.Clear();
            _random = new Random(seed);
            _centerX = centerX;
            _centerY = centerY;
            _radius = radius;
            TargetCount = count;
            _spotsLeft = count * SPOT_TRIES;
            IsRunning = count > 0;
            return true;
        }

        /// <summary>정한 시간만큼 집을 놓는다. 만드는 동안 매 프레임 부른다.</summary>
        /// <param name="milliseconds">쓸 시간 (ms). 집 한 채를 대 보는 동안은 조금 넘을 수 있다</param>
        public void Step(double milliseconds)
        {
            _clock.Restart();
            while (IsRunning && _clock.Elapsed.TotalMilliseconds < milliseconds)
            {
                _spotsLeft--;
                TryPlaceOne();
                if (_placed.Count >= TargetCount || _spotsLeft <= 0) IsRunning = false;
            }
        }

        /// <summary>그만둔다. 놓은 집은 남는다.</summary>
        public void Stop()
        {
            IsRunning = false;
        }

        /// <summary>자동으로 놓은 집을 모두 지우고 그 수를 돌려준다. 저장소에 올라와 있는 존의 것만 지운다.</summary>
        public int RemoveAll()
        {
            IsRunning = false;
            _placed.Clear();

            _near.Clear();
            foreach (StructureZone zone in _store.Zones)
                for (int i = 0; i < zone.Buildings.Count; i++)
                    if (zone.Buildings[i].IsGenerated) _near.Add(zone.Buildings[i]);

            int count = _near.Count;
            for (int i = 0; i < count; i++) _store.RemoveBuilding(_near[i]);
            _near.Clear();
            return count;
        }

        /// <summary>자리 하나를 골라 집을 놓아 본다.</summary>
        private void TryPlaceOne()
        {
            Blueprint blueprint = PickBlueprint();
            PickSpot(blueprint, out double x, out double y);
            double dx = x - _centerX;
            double dy = y - _centerY;
            if (dx * dx + dy * dy > _radius * _radius) return;
            if (!_isZoneLoaded(_store.ToZone(x), _store.ToZone(y))) return;
            if (!TryGetYaw((float)x, (float)y, out float yaw)) return;

            for (int i = 0; i < BLUEPRINT_TRIES; i++)
            {
                if (i > 0) blueprint = PickBlueprint();
                float keepAway = KEEP_AWAY + blueprint.Radius;
                if (dx * dx + dy * dy < keepAway * keepAway) continue;
                if (!_placer.TryCreate(blueprint, x, y, yaw, out Building building, out _) || IsCrowded(building)) continue;

                building.IsGenerated = true;
                _store.AddBuilding(building);
                _placed.Add(building);
                return;
            }
        }

        /// <summary>집을 놓아 볼 자리를 고른다. 이미 놓은 집의 옆이거나 마을 안의 아무 곳이다.</summary>
        private void PickSpot(Blueprint blueprint, out double x, out double y)
        {
            double angle = _random.NextDouble() * Math.PI * 2.0;
            double distance;
            if (_placed.Count > 0 && _random.NextDouble() < NEIGHBOR_CHANCE)
            {
                Building neighbor = _placed[_random.Next(_placed.Count)];
                x = neighbor.ZoneX * (double)_store.ZoneSize + neighbor.LocalX;
                y = neighbor.ZoneY * (double)_store.ZoneSize + neighbor.LocalY;
                distance = (neighbor.Blueprint.Radius + blueprint.Radius) * 0.8 + GAP + _random.NextDouble() * MAX_YARD;
            }
            else
            {
                x = _centerX;
                y = _centerY;
                distance = Math.Sqrt(_random.NextDouble()) * _radius;   // 넓이마다 고르게
            }
            x += Math.Cos(angle) * distance;
            y += Math.Sin(angle) * distance;
        }

        /// <summary>정면이 내리막을 보는 방향을 구한다. 높이가 없거나 너무 가파르면 false.</summary>
        private bool TryGetYaw(float x, float y, out float yaw)
        {
            yaw = 0.0f;
            float? east = _height(x + SLOPE_REACH, y);
            float? west = _height(x - SLOPE_REACH, y);
            float? north = _height(x, y + SLOPE_REACH);
            float? south = _height(x, y - SLOPE_REACH);
            if (!east.HasValue || !west.HasValue || !north.HasValue || !south.HasValue) return false;

            // (downX, downY) = 내리막. 도면의 정면 (0, -1) 을 yaw 만큼 돌리면 (sin, -cos) 이다
            float downX = (west.Value - east.Value) / (2.0f * SLOPE_REACH);
            float downY = (south.Value - north.Value) / (2.0f * SLOPE_REACH);
            float slope = (float)Math.Sqrt(downX * downX + downY * downY);
            if (slope > MAX_SLOPE) return false;

            if (slope > FLAT_SLOPE) yaw = (float)Math.Atan2(downX, -downY);
            yaw += ((float)_random.NextDouble() * 2.0f - 1.0f) * YAW_JITTER;
            return true;
        }

        /// <summary>둘레의 건물과 `GAP` 보다 가까운가</summary>
        private bool IsCrowded(Building building)
        {
            Footprint area = Footprint.Of(building, _store.ZoneSize);
            area.GetExtent(out float extentX, out float extentY);
            _store.CollectBuildingsNear(area.X, area.Y, extentX + GAP, extentY + GAP, _near);
            for (int i = 0; i < _near.Count; i++)
                if (area.IsOverlapping(Footprint.Of(_near[i], _store.ZoneSize), -GAP)) return true;
            return false;
        }

        private Blueprint PickBlueprint()
        {
            double value = _random.NextDouble() * _weights[_weights.Count - 1];
            int index = 0;
            while (index < _weights.Count - 1 && _weights[index] <= value) index++;
            return _blueprints[index];
        }

        private static bool HasRoof(Blueprint blueprint)
        {
            for (int i = 0; i < blueprint.Pieces.Count; i++)
                if (blueprint.Pieces[i].Kind.Role == PieceRole.Roof) return true;
            return false;
        }
    }
}