using System;
using System.Collections.Generic;
using Structures;

namespace KoreaVillage
{
    /// <summary>
    /// 집에 사는 사람 하나. 집의 자리와 그 집의 몇째인지로 정해지므로 언제나 같다
    /// </summary>
    public struct VillagerHome
    {
        private const float AGE_STANDING = 0.45f;       // 나이 한 단계가 높이는 정도 (신분 한 단계가 1)

        /// <summary>사람의 번호. 사람마다 다르고, 같은 집의 같은 차례면 언제나 같다</summary>
        public long Key;

        /// <summary>종류</summary>
        public VillagerKind Kind;

        /// <summary>나이. 얼굴, 옷 색, 걷는 빠르기가 달라진다</summary>
        public VillagerAge Age;

        /// <summary>집의 가운데 X (월드)</summary>
        public float X;

        /// <summary>집의 가운데 Y (월드)</summary>
        public float Y;

        /// <summary>집(머무는 곳)에서 벗어나지 않는 거리 (m)</summary>
        public float Range;

        /// <summary>집의 반지름 (m)</summary>
        public float Radius;

        /// <summary>키의 배율 (1 이 보통)</summary>
        public float Scale;

        /// <summary>걷는 빠르기 (m/s)</summary>
        public float WalkSpeed;

        /// <summary>집에 들어가는 시각 (0 ~ 24). 사람마다 다르다</summary>
        public float BedHour;

        /// <summary>집에서 나오는 시각 (0 ~ 24)</summary>
        public float WakeHour;

        /// <summary>인사할 때의 높낮이. 신분이 먼저이고, 신분이 같으면 나이가 많은 쪽이 높다</summary>
        public float Standing => Kind.Rank + (int)Age * AGE_STANDING;

        /// <summary>그 시각에 집에 있어야 하는가</summary>
        public bool IsHomeTime(float hour) => hour >= BedHour || hour < WakeHour;
    }

    /// <summary>
    /// # 마을 사람의 집 (VillagerHomeList)
    /// 마을 만들기가 놓은 살림집 대부분에 사람이 산다. 기와집은 셋, 초가와 주막은 둘, 행랑채는 하나다
    ///
    /// ## 저장하지 않는다
    /// 누가 사는지를 집의 자리로 정한다
    /// - 이미 있는 마을에도 바로 나오고, 집을 지우면 함께 사라진다
    /// - 존 파일의 형식을 바꾸지 않는다
    ///
    /// ---
    /// ! 메인 스레드 전용이다
    /// </summary>
    public sealed class VillagerHomeList
    {
        private const float HOUSE_SHARE = 0.85f;            // 살림집 가운데 사람이 사는 비율
        private const float ROW_SHARE = 0.30f;              // 행랑채 가운데 사람이 사는 비율. 안채와 한 집일 때가 많다
        private const int MANOR_PEOPLE = 3;                 // 기와집 한 채에 사는 사람 수
        private const int HOUSE_PEOPLE = 2;                 // 초가와 주막 한 채에 사는 사람 수
        private const ulong PERSON_STEP = 0x9E3779B97F4A7C15UL;     // 한 집의 사람마다 번호를 벌리는 값
        private const float HOME_RANGE = 40.0f;             // 집에서 벗어나지 않는 거리 (m)
        private const float SCALE_RANGE = 0.04f;            // 키가 보통과 다른 정도 (±)
        private const float MIN_SPEED = 0.8f;               // 가장 느리게 걷는 빠르기 (m/s)
        private const float MAX_SPEED = 1.3f;               // 가장 빠르게 걷는 빠르기 (m/s)
        private const float MIDDLE_SPEED = 0.92f;           // 장년이 걷는 빠르기의 배율
        private const float OLD_SPEED = 0.70f;              // 노인이 걷는 빠르기의 배율
        private const float OLD_SCALE = 0.97f;              // 노인의 키의 배율
        private const float BED_HOUR = 18.8f;               // 가장 먼저 집에 들어가는 시각
        private const float LATE_BED_HOUR = 20.6f;          // 늦게까지 밖에 있는 사람이 들어가기 시작하는 시각. 노인을 뺀 셋에 하나다
        private const float WAKE_HOUR = 4.8f;               // 가장 먼저 집에서 나오는 시각
        private const float HOUR_RANGE = 1.4f;              // 들어가고 나오는 시각이 사람마다 다른 폭 (시간)
        private const ulong SALT = 0x5851F42D4C957F2DUL;    // 가축을 고르는 값과 겹치지 않게 섞는 값

        // 존 하나에 사는 사람
        private sealed class Zone
        {
            public int Version;                                             // 고를 때의 존 버전
            public readonly List<VillagerHome> Homes = new List<VillagerHome>();   // 사는 사람
        }

        private readonly StructureStore _store;                 // 구조물 저장소
        private readonly Dictionary<Blueprint, HouseRole> _roles = new Dictionary<Blueprint, HouseRole>();     // 도면마다 맡은 일
        private readonly Dictionary<(int, int), Zone> _zones = new Dictionary<(int, int), Zone>();             // 존마다의 사람
        private readonly List<(int, int)> _gone = new List<(int, int)>();       // 내려간 존 (재사용)
        private readonly List<VillagerHome> _homes = new List<VillagerHome>();  // 모든 사람

        /// <summary>지금 올라온 존에 사는 모든 사람</summary>
        public IReadOnlyList<VillagerHome> Homes => _homes;

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="store">구조물 저장소</param>
        public VillagerHomeList(StructureStore store)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
        }

        /// <summary>
        /// 올라오고 내려간 존과 바뀐 존을 살핀다.
        /// </summary>
        /// <returns>사람의 목록이 바뀌었으면 true</returns>
        public bool Refresh()
        {
            bool isChanged = false;
            _gone.Clear();
            foreach ((int, int) key in _zones.Keys)
                if (_store.FindZone(key.Item1, key.Item2) == null) _gone.Add(key);
            for (int i = 0; i < _gone.Count; i++) isChanged |= _zones.Remove(_gone[i]);

            foreach (StructureZone zone in _store.Zones)
            {
                if (_zones.TryGetValue((zone.ZoneX, zone.ZoneY), out Zone known) && known.Version == zone.Version) continue;

                _zones[(zone.ZoneX, zone.ZoneY)] = Collect(zone);
                isChanged = true;
            }
            if (!isChanged) return false;

            _homes.Clear();
            foreach (Zone zone in _zones.Values) _homes.AddRange(zone.Homes);
            return true;
        }

        private Zone Collect(StructureZone zone)
        {
            Zone result = new Zone { Version = zone.Version };
            for (int i = 0; i < zone.Buildings.Count; i++)
            {
                Building building = zone.Buildings[i];
                if (!building.IsGenerated) continue;

                if (!_roles.TryGetValue(building.Blueprint, out HouseRole role))
                {
                    role = VillageBlueprints.Classify(building.Blueprint);
                    _roles.Add(building.Blueprint, role);
                }

                ulong house = MakeHash(building);
                float share = role == HouseRole.RowHouse ? ROW_SHARE : HOUSE_SHARE;
                if (GetPart(house, 0) >= share) continue;

                int people = role == HouseRole.Manor ? MANOR_PEOPLE : role == HouseRole.RowHouse ? 1 : HOUSE_PEOPLE;
                for (int person = 0; person < people; person++)
                {
                    ulong hash = person == 0 ? house : Mix(house + (ulong)person * PERSON_STEP);
                    VillagerKind kind = VillagerKind.Pick(role, GetPart(hash, 16));
                    if (kind == null) break;

                    VillagerAge age = kind.PickAge(GetPart(hash, 40));
                    bool isOld = age == VillagerAge.Old;
                    result.Homes.Add(new VillagerHome
                    {
                        Key = (long)hash,
                        Kind = kind,
                        Age = age,
                        X = zone.ZoneX * (float)_store.ZoneSize + building.LocalX,
                        Y = zone.ZoneY * (float)_store.ZoneSize + building.LocalY,
                        Range = HOME_RANGE,
                        Radius = building.Blueprint.Radius,
                        Scale = (1.0f + (GetPart(hash, 32) * 2.0f - 1.0f) * SCALE_RANGE) * (isOld ? OLD_SCALE : 1.0f),
                        WalkSpeed = (MIN_SPEED + GetPart(hash, 48) * (MAX_SPEED - MIN_SPEED)) * (isOld ? OLD_SPEED : age == VillagerAge.Middle ? MIDDLE_SPEED : 1.0f),
                        BedHour = (hash % 3UL == 0UL && !isOld ? LATE_BED_HOUR : BED_HOUR) + GetPart(hash, 8) * HOUR_RANGE,
                        WakeHour = WAKE_HOUR + GetPart(hash, 24) * HOUR_RANGE
                    });
                }
            }
            return result;
        }

        private static float GetPart(ulong hash, int shift)
        {
            return ((hash >> shift) & 0xFFFFUL) / 65536.0f;
        }

        /// <summary>집의 자리로 정하는 번호. 10 cm 단위의 자리를 섞는다.</summary>
        private static ulong MakeHash(Building building)
        {
            unchecked
            {
                ulong hash = SALT ^ (ulong)(uint)building.ZoneX * 0x9E3779B97F4A7C15UL ^ (ulong)(uint)building.ZoneY * 0xC2B2AE3D27D4EB4FUL
                    ^ (ulong)(uint)(int)(building.LocalX * 10.0f) * 0x165667B19E3779F9UL ^ (ulong)(uint)(int)(building.LocalY * 10.0f) * 0x27D4EB2F165667C5UL;
                return Mix(hash);
            }
        }

        /// <summary>비트를 고루 섞는다.</summary>
        private static ulong Mix(ulong hash)
        {
            unchecked
            {
                hash = (hash ^ (hash >> 30)) * 0xBF58476D1CE4E5B9UL;
                hash = (hash ^ (hash >> 27)) * 0x94D049BB133111EBUL;
                return hash ^ (hash >> 31);
            }
        }
    }
}
