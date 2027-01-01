using System;
using System.Collections.Generic;
using Structures;

namespace KoreaVillage
{
    /// <summary>
    /// # 가축을 매어 둘 자리 (LivestockFinder)
    /// 마을 만들기가 놓은 살림집 가운데 몇 채를 골라, 집 곁의 빈 땅에 말뚝 자리를 정한다
    ///
    /// ## 저장하지 않는다
    /// 어느 집에 둘지와 어디부터 살필지를 집의 자리로 정하므로 언제나 같은 자리가 나온다
    /// - 이미 있는 마을에도 바로 생기고, 집을 지우면 함께 사라진다
    /// - 존 파일의 형식을 바꾸지 않는다
    ///
    /// ## 자리를 고르는 법
    /// 집의 바로 바깥부터 멀어지며 빙 둘러 살핀다. 줄이 닿는 둥근 땅에 다닐 수 없는 곳이 없으면 거기로 한다
    /// - 한 프레임에 `TRIES_PER_FRAME` 곳만 살핀다
    /// - 집이 바뀐 존은 먼저 있던 자리가 아직 좋은지부터 본다
    ///
    /// ---
    /// > 땅은 델리게이트로 묻는다. 물, 논밭, 비탈, 나무, 길은 호스트가 가려 준다
    /// ! 메인 스레드 전용이다
    /// </summary>
    public sealed class LivestockFinder
    {
        private const float HOUSE_SHARE = 0.12f;            // 살림집 가운데 가축을 두는 비율
        private const float BARN_SHARE = 0.22f;             // 헛간 가운데 가축을 두는 비율
        private const float ROW_SHARE = 0.05f;              // 행랑채 가운데 가축을 두는 비율. 안채와 한 집일 때가 많다
        private const int DIRECTIONS = 12;                  // 한 바퀴에 살피는 방향의 수
        private const float FIRST_GAP = 5.0f;               // 처음 살피는 곳이 집의 둘레에서 떨어진 거리 (m)
        private const float RING_STEP = 2.5f;               // 한 바퀴마다 멀어지는 거리 (m)
        private const int RINGS = 6;                        // 살피는 바퀴의 수
        private const float SPOT_GAP = 9.0f;                // 다른 자리와 떨어지는 거리 (m)
        private const int TRIES_PER_FRAME = 10;             // 한 프레임에 살피는 자리의 수

        /// <summary>
        /// 가축이 다닐 수 있는 땅인가
        /// </summary>
        /// <param name="x">월드 X</param>
        /// <param name="y">월드 Y</param>
        public delegate bool GroundTest(float x, float y);

        /// <summary>매어 둘 자리 하나</summary>
        public struct Place
        {
            /// <summary>자리의 번호. 같은 집이면 언제나 같다</summary>
            public long Key;

            /// <summary>말뚝 X (월드)</summary>
            public float X;

            /// <summary>말뚝 Y (월드)</summary>
            public float Y;
        }

        // 가축을 둘 집 하나
        private sealed class House
        {
            public long Key;            // 번호 (존과 건물의 자리로 정한다)
            public float X;             // 집의 가운데 (월드)
            public float Y;             // 집의 가운데 (월드)
            public float Radius;        // 집의 반지름 (m)
            public int Next;            // 다음에 살필 곳. -1 이면 먼저 있던 자리부터 본다
            public bool HasPlace;       // 자리가 있는가
            public Place Place;         // 자리
        }

        // 존 하나의 집
        private sealed class ZoneHouses
        {
            public int Version;                                 // 고를 때의 존 버전
            public readonly List<House> Houses = new List<House>();      // 가축을 둘 집
        }

        private readonly StructureStore _store;                 // 구조물 저장소
        private readonly GroundTest _isGood;                    // 땅을 묻는 곳
        private readonly float _reach;                          // 자리 둘레에 비어 있어야 하는 반지름 (m)
        private readonly Dictionary<Blueprint, float> _shares = new Dictionary<Blueprint, float>();          // 도면마다 가축을 두는 비율
        private readonly Dictionary<(int, int), ZoneHouses> _zones = new Dictionary<(int, int), ZoneHouses>();     // 존마다의 집
        private readonly List<(int, int)> _gone = new List<(int, int)>();       // 내려간 존 (재사용)
        private readonly List<Place> _places = new List<Place>();               // 찾은 자리

        /// <summary>지금까지 찾은 자리</summary>
        public IReadOnlyList<Place> Places => _places;

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="store">구조물 저장소</param>
        /// <param name="isGood">가축이 다닐 수 있는 땅인지 알려 주는 함수</param>
        /// <param name="reach">자리 둘레에 비어 있어야 하는 반지름 (m). 줄 길이에 몸 길이를 더한 것</param>
        public LivestockFinder(StructureStore store, GroundTest isGood, float reach)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _isGood = isGood ?? throw new ArgumentNullException(nameof(isGood));
            _reach = reach;
        }

        /// <summary>
        /// 둘레의 집을 살펴 자리를 찾는다. 매 프레임 부른다. 땅을 아직 모르는 먼 곳은 부르지 않도록 거리를 준다.
        /// </summary>
        /// <param name="worldX">가운데 X (월드)</param>
        /// <param name="worldY">가운데 Y (월드)</param>
        /// <param name="distance">이 거리(m) 안의 집만 살핀다</param>
        public void Update(float worldX, float worldY, float distance)
        {
            RefreshZones();

            int tries = TRIES_PER_FRAME;
            foreach (ZoneHouses zone in _zones.Values)
            {
                for (int i = 0; i < zone.Houses.Count; i++)
                {
                    House house = zone.Houses[i];
                    if (house.Next >= DIRECTIONS * RINGS) continue;     // 다 살폈다
                    if (Math.Abs(house.X - worldX) > distance || Math.Abs(house.Y - worldY) > distance) continue;

                    while (tries > 0 && house.Next < DIRECTIONS * RINGS)
                    {
                        tries--;
                        Try(house);
                    }
                    if (tries == 0) return;
                }
            }
        }

        /// <summary>한 곳을 살핀다. 좋으면 자리로 정하고 그 집은 끝낸다.</summary>
        private void Try(House house)
        {
            Place place = house.Place;
            if (house.Next < 0)
            {
                if (IsClear(place, house.Key))
                {
                    house.Next = DIRECTIONS * RINGS;
                    return;
                }
                house.Next = 0;
                house.HasPlace = false;
                RebuildPlaces();
                return;
            }

            int ring = house.Next / DIRECTIONS;
            float first = (house.Key & 0xFFFF) / 65536.0f;      // 집마다 다른 쪽부터 살핀다
            double angle = (first + (house.Next % DIRECTIONS) / (double)DIRECTIONS) * Math.PI * 2.0;
            float gap = house.Radius + FIRST_GAP + ring * RING_STEP;
            place = new Place { Key = house.Key, X = house.X + (float)Math.Cos(angle) * gap, Y = house.Y + (float)Math.Sin(angle) * gap };
            house.Next++;
            if (!IsClear(place, house.Key)) return;

            house.Place = place;
            house.HasPlace = true;
            house.Next = DIRECTIONS * RINGS;
            _places.Add(place);
        }

        /// <summary>자리의 둥근 땅이 모두 비어 있고 다른 자리와 떨어져 있는가</summary>
        private bool IsClear(Place place, long key)
        {
            const int EDGE = 10;            // 가장자리에서 살피는 점의 수
            for (int i = 0; i < _places.Count; i++)
            {
                float dx = _places[i].X - place.X, dy = _places[i].Y - place.Y;
                if (_places[i].Key != key && dx * dx + dy * dy < SPOT_GAP * SPOT_GAP) return false;
            }

            if (!_isGood(place.X, place.Y)) return false;
            for (int ring = 2; ring >= 1; ring--)       // 막히기 쉬운 바깥부터
            {
                float radius = _reach * ring * 0.5f;
                for (int i = 0; i < EDGE; i++)
                {
                    double angle = i * Math.PI * 2.0 / EDGE;
                    if (!_isGood(place.X + (float)Math.Cos(angle) * radius, place.Y + (float)Math.Sin(angle) * radius)) return false;
                }
            }
            return true;
        }

        /// <summary>올라오고 내려간 존과 바뀐 존을 살핀다.</summary>
        private void RefreshZones()
        {
            bool isChanged = false;
            _gone.Clear();
            foreach ((int, int) key in _zones.Keys)
                if (_store.FindZone(key.Item1, key.Item2) == null) _gone.Add(key);
            for (int i = 0; i < _gone.Count; i++) isChanged |= _zones.Remove(_gone[i]);

            foreach (StructureZone zone in _store.Zones)
            {
                if (_zones.TryGetValue((zone.ZoneX, zone.ZoneY), out ZoneHouses known) && known.Version == zone.Version) continue;

                _zones[(zone.ZoneX, zone.ZoneY)] = Collect(zone, known);
                isChanged = true;
            }
            if (isChanged) RebuildPlaces();
        }

        /// <summary>존에서 가축을 둘 집을 고른다. 먼저 있던 집의 자리는 물려받아 다시 확인한다.</summary>
        private ZoneHouses Collect(StructureZone zone, ZoneHouses known)
        {
            ZoneHouses result = new ZoneHouses { Version = zone.Version };
            for (int i = 0; i < zone.Buildings.Count; i++)
            {
                Building building = zone.Buildings[i];
                if (!building.IsGenerated) continue;

                float share = GetShare(building.Blueprint);
                if (share <= 0.0f) continue;

                long key = MakeKey(building);
                if (((key >> 16) & 0xFFFF) / 65536.0f >= share) continue;

                House house = new House
                {
                    Key = key,
                    X = zone.ZoneX * (float)_store.ZoneSize + building.LocalX,
                    Y = zone.ZoneY * (float)_store.ZoneSize + building.LocalY,
                    Radius = building.Blueprint.Radius
                };
                House before = known?.Houses.Find(h => h.Key == key);
                if (before != null && before.HasPlace)
                {
                    house.Place = before.Place;
                    house.HasPlace = true;
                    house.Next = -1;
                }
                result.Houses.Add(house);
            }
            return result;
        }

        private float GetShare(Blueprint blueprint)
        {
            if (_shares.TryGetValue(blueprint, out float share)) return share;

            switch (VillageBlueprints.Classify(blueprint))
            {
                case HouseRole.Cottage:
                case HouseRole.Inn:
                case HouseRole.Manor:
                    share = HOUSE_SHARE;
                    break;
                case HouseRole.RowHouse:
                    share = ROW_SHARE;
                    break;
                case HouseRole.Barn:
                    share = BARN_SHARE;
                    break;
                default:
                    share = 0.0f;
                    break;
            }
            _shares.Add(blueprint, share);
            return share;
        }

        private void RebuildPlaces()
        {
            _places.Clear();
            foreach (ZoneHouses zone in _zones.Values)
                for (int i = 0; i < zone.Houses.Count; i++)
                    if (zone.Houses[i].HasPlace) _places.Add(zone.Houses[i].Place);
        }

        /// <summary>집의 자리로 정하는 번호. 10 cm 단위의 자리를 섞는다.</summary>
        private static long MakeKey(Building building)
        {
            unchecked
            {
                ulong hash = (ulong)(uint)building.ZoneX * 0x9E3779B97F4A7C15UL ^ (ulong)(uint)building.ZoneY * 0xC2B2AE3D27D4EB4FUL
                    ^ (ulong)(uint)(int)(building.LocalX * 10.0f) * 0x165667B19E3779F9UL ^ (ulong)(uint)(int)(building.LocalY * 10.0f) * 0x27D4EB2F165667C5UL;
                hash = (hash ^ (hash >> 30)) * 0xBF58476D1CE4E5B9UL;
                hash = (hash ^ (hash >> 27)) * 0x94D049BB133111EBUL;
                return (long)(hash ^ (hash >> 31));
            }
        }
    }
}
