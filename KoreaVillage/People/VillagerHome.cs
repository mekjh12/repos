using System;
using System.Collections.Generic;
using Structures;

namespace KoreaVillage
{
    /// <summary>
    /// 집에 사는 사람 하나. 집의 자리에서 정해지므로 같은 집이면 언제나 같다
    /// </summary>
    public struct VillagerHome
    {
        /// <summary>사람의 번호. 같은 집이면 언제나 같다</summary>
        public long Key;

        /// <summary>종류</summary>
        public VillagerKind Kind;

        /// <summary>집의 가운데 X (월드)</summary>
        public float X;

        /// <summary>집의 가운데 Y (월드)</summary>
        public float Y;

        /// <summary>집의 반지름 (m)</summary>
        public float Radius;

        /// <summary>키의 배율 (1 이 보통)</summary>
        public float Scale;

        /// <summary>걷는 빠르기 (m/s)</summary>
        public float WalkSpeed;

        /// <summary>밤에도 밖에 있는가</summary>
        public bool IsNightOwl;
    }

    /// <summary>
    /// # 마을 사람의 집 (VillagerHomeList)
    /// 마을 만들기가 놓은 살림집 가운데 세 채에 한 채쯤에 사람이 산다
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
        private const float HOUSE_SHARE = 0.34f;            // 살림집 가운데 사람이 사는 비율
        private const float ROW_SHARE = 0.08f;              // 행랑채 가운데 사람이 사는 비율. 안채와 한 집일 때가 많다
        private const float SCALE_RANGE = 0.04f;            // 키가 보통과 다른 정도 (±)
        private const float MIN_SPEED = 0.8f;               // 가장 느리게 걷는 빠르기 (m/s)
        private const float MAX_SPEED = 1.3f;               // 가장 빠르게 걷는 빠르기 (m/s)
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

                ulong hash = MakeHash(building);
                float share = role == HouseRole.RowHouse ? ROW_SHARE : HOUSE_SHARE;
                if (GetPart(hash, 0) >= share) continue;

                VillagerKind kind = VillagerKind.Pick(role, GetPart(hash, 16));
                if (kind == null) continue;

                result.Homes.Add(new VillagerHome
                {
                    Key = (long)hash,
                    Kind = kind,
                    X = zone.ZoneX * (float)_store.ZoneSize + building.LocalX,
                    Y = zone.ZoneY * (float)_store.ZoneSize + building.LocalY,
                    Radius = building.Blueprint.Radius,
                    Scale = 1.0f + (GetPart(hash, 32) * 2.0f - 1.0f) * SCALE_RANGE,
                    WalkSpeed = MIN_SPEED + GetPart(hash, 48) * (MAX_SPEED - MIN_SPEED),
                    IsNightOwl = hash % 3UL == 0UL
                });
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
                hash = (hash ^ (hash >> 30)) * 0xBF58476D1CE4E5B9UL;
                hash = (hash ^ (hash >> 27)) * 0x94D049BB133111EBUL;
                return hash ^ (hash >> 31);
            }
        }
    }
}
