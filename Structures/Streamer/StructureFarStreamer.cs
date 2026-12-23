using Common;
using System;
using System.Collections.Generic;

namespace Structures
{
    /// <summary>
    /// # 먼 구조물 스트리머 (StructureFarStreamer)
    /// 중거리 지형 타일(1024 m) 7x7 안의 구조물을 읽어, 저장소에 올라오지 않은 존을 멀리서 보이게 한다
    ///
    /// - 타일마다 존 16개의 파일을 백그라운드에서 읽어 `StructureFarZone` 으로 줄인다
    /// - 존이 저장소에 올라오면 그쪽을 그리고, 내려가면 다시 이쪽을 그린다. 내려갈 때의 내용을 넘겨받으므로 방금 지은 집도 보인다
    /// - 가장 바깥 존은 그리지 않는다. 지형이 거기에서 더 거친 높이로 바뀐다
    ///
    /// > `StructureStreamer` 가 만들고 부른다. 메인 스레드 전용이다
    /// </summary>
    public sealed class StructureFarStreamer
    {
        internal const int ZONES_PER_TILE = Constants.TERRAIN_TILE_SIZE_LOW / Constants.TERRAIN_ZONE_SIZE;     // 타일 한 변의 존 수

        private const int TILE_RADIUS = 3;          // 읽는 거리 (타일). 중거리 지형의 타일 범위와 같다
        private const int UNLOAD_RADIUS = 5;        // 버리는 거리 (타일)

        private readonly StructureFileWorker _worker;                   // 파일 스레드
        private readonly Dictionary<(int, int), StructureFarZone> _zones
            = new Dictionary<(int, int), StructureFarZone>();           // 줄인 존. 그릴 것이 없는 존은 넣지 않는다
        private readonly HashSet<(int, int)> _handed = new HashSet<(int, int)>();       // 저장소에서 넘겨받은 존. 늦게 온 파일의 내용으로 덮지 않는다
        private readonly HashSet<(int, int)> _tiles = new HashSet<(int, int)>();        // 읽었거나 읽는 중인 타일
        private readonly List<(int, int)> _keys = new List<(int, int)>();               // 돌면서 지울 것 (재사용)
        private int _tileX = int.MinValue;          // 캐릭터가 있는 타일 X
        private int _tileY = int.MinValue;          // 캐릭터가 있는 타일 Y

        /// <summary>읽어 둔 존의 수. 저장소에 올라와 있어 그리지 않는 것도 센다</summary>
        public int ZoneCount => _zones.Count;

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="worker">파일 스레드</param>
        internal StructureFarStreamer(StructureFileWorker worker)
        {
            _worker = worker;
        }

        /// <summary>캐릭터가 있는 존을 알린다. 타일이 바뀌면 새 타일을 읽고 먼 타일을 버린다. 매 프레임 부른다.</summary>
        internal void Update(int zoneX, int zoneY)
        {
            while (_worker.TryTakeTile(out StructureFileWorker.TileResult result))
            {
                if (!_tiles.Contains((result.TileX, result.TileY))) continue;    // 그사이 버린 타일
                for (int i = 0; i < result.Zones.Count; i++)
                {
                    StructureFarZone zone = result.Zones[i];
                    if (!_handed.Contains((zone.ZoneX, zone.ZoneY))) _zones[(zone.ZoneX, zone.ZoneY)] = zone;
                }
            }

            int tileX = ToTile(zoneX);
            int tileY = ToTile(zoneY);
            if (tileX == _tileX && tileY == _tileY) return;

            _tileX = tileX;
            _tileY = tileY;
            DropFarTiles();
            for (int radius = 0; radius <= TILE_RADIUS; radius++)
                for (int dy = -radius; dy <= radius; dy++)
                    for (int dx = -radius; dx <= radius; dx++)
                        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) == radius && _tiles.Add((tileX + dx, tileY + dy)))
                            _worker.RequestTile(tileX + dx, tileY + dy);
        }

        /// <summary>저장소에서 내리는 존을 넘겨받는다. zone 이 null 이면 그 존에는 아무것도 없다.</summary>
        internal void HandOver(int zoneX, int zoneY, StructureZone zone)
        {
            if (!_tiles.Contains((ToTile(zoneX), ToTile(zoneY)))) return;

            _handed.Add((zoneX, zoneY));
            StructureFarZone farZone = zone == null ? null : StructureFarZone.Create(zone);
            if (farZone != null) _zones[(zoneX, zoneY)] = farZone;
            else _zones.Remove((zoneX, zoneY));
        }

        /// <summary>지금 그릴 존을 모은다.</summary>
        /// <param name="isLoaded">그 존이 저장소에 올라와 있는가. 올라와 있으면 저장소가 그린다</param>
        /// <param name="output">채울 목록 (먼저 비운다)</param>
        internal void CollectVisible(Func<int, int, bool> isLoaded, List<StructureFarZone> output)
        {
            output.Clear();
            int minX = (_tileX - TILE_RADIUS) * ZONES_PER_TILE;
            int minY = (_tileY - TILE_RADIUS) * ZONES_PER_TILE;
            int size = (TILE_RADIUS * 2 + 1) * ZONES_PER_TILE;

            foreach (StructureFarZone zone in _zones.Values)
            {
                int x = zone.ZoneX - minX;
                int y = zone.ZoneY - minY;
                if (x < 1 || y < 1 || x >= size - 1 || y >= size - 1) continue;    // 가장 바깥 존과 그 밖
                if (!isLoaded(zone.ZoneX, zone.ZoneY)) output.Add(zone);
            }
        }

        private void DropFarTiles()
        {
            _keys.Clear();
            foreach ((int x, int y) tile in _tiles) if (IsFar(tile.x, tile.y)) _keys.Add(tile);
            foreach ((int, int) tile in _keys) _tiles.Remove(tile);

            _keys.Clear();
            foreach ((int x, int y) zone in _zones.Keys) if (IsFar(ToTile(zone.x), ToTile(zone.y))) _keys.Add(zone);
            foreach ((int, int) zone in _keys) _zones.Remove(zone);

            _handed.RemoveWhere(zone => IsFar(ToTile(zone.Item1), ToTile(zone.Item2)));
        }

        private bool IsFar(int tileX, int tileY)
        {
            return Math.Max(Math.Abs(tileX - _tileX), Math.Abs(tileY - _tileY)) >= UNLOAD_RADIUS;
        }

        private static int ToTile(int zone)
        {
            return (int)Math.Floor(zone / (double)ZONES_PER_TILE);
        }
    }
}