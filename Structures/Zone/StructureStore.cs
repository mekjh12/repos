using System;
using System.Collections.Generic;

namespace Structures
{
    /// <summary>
    /// # 구조물 저장소 (StructureStore)
    /// 놓은 조각을 존(256 m) -> 셀(4 m) -> 조각으로 보관하고 찾아 준다. 도면으로 놓은 건물도 존마다 보관한다
    ///
    /// | 하는 일 | 클래스 |
    /// |---|---|
    /// | 보관, 찾기 | `StructureStore` |
    /// | 놓을 높이 정하기 | `PiecePlacer` |
    /// | 옆 조각에 자리 맞추기 | `PieceSnapper` |
    /// | 도면으로 건물 놓기 | `BuildingPlacer` |
    /// | 겨눈 조각 찾기 | `PiecePicker` |
    /// | 캐릭터 충돌 | `StructureCollision` |
    /// | 저절로 난 바위 | `RockField` (`Wild` 에 넣는다) |
    /// | 파일에서 읽고 저장하기 | `StructureStreamer` |
    ///
    /// ---
    /// > 조각은 중심이 들어 있는 존 하나만 가진다. 존 경계에 걸친 조각은 찾을 때 이웃 존까지 살펴서 찾는다
    /// > 저장할 것이 없는 존은 두지 않는다
    /// ! 메인 스레드 전용이다
    /// </summary>
    public sealed class StructureStore
    {
        private readonly int _zoneSize;                         // 존 한 변 (m)
        private readonly Dictionary<(int, int), StructureZone> _zones
            = new Dictionary<(int, int), StructureZone>();      // 조각이 있는 존
        private readonly List<Building> _floorBuildings = new List<Building>();   // 기단을 찾는 건물 (재사용)
        private readonly List<Building> _near = new List<Building>();   // 집 안인지 볼 때 모으는 건물 (재사용)
        private readonly List<Piece> _wildNear = new List<Piece>();     // 둘레의 저절로 난 바위 (재사용)

        /// <summary>조각을 놓거나 지우거나 문을 여닫아 존이 바뀌었다 (존 X, 존 Y). 파일에서 읽어 올린 것은 알리지 않는다</summary>
        public event Action<int, int> ZoneChanged;

        /// <summary>올라와 있는 조각 수</summary>
        public int Count { get; private set; }

        /// <summary>올라와 있는 건물 수</summary>
        public int BuildingCount { get; private set; }

        /// <summary>저절로 난 바위를 담은 저장소 (`RockField`). 저장하지 않으며, 여기의 바위와 섞이지 않는다. 없으면 null</summary>
        public StructureStore Wild { get; internal set; }

        /// <summary>존 한 변의 길이 (m)</summary>
        public int ZoneSize => _zoneSize;

        /// <summary>조각이 있는 존</summary>
        public Dictionary<(int, int), StructureZone>.ValueCollection Zones => _zones.Values;

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="zoneSize">존 한 변의 길이 (m)</param>
        public StructureStore(int zoneSize)
        {
            if (zoneSize <= 0) throw new ArgumentOutOfRangeException(nameof(zoneSize));
            _zoneSize = zoneSize;
        }

        /// <summary>
        /// 조각을 저장한다. (`PiecePlacer` 나 `PieceSnapper` 가 만든 조각)
        /// </summary>
        /// <param name="piece">저장할 조각</param>
        public void Add(Piece piece)
        {
            if (piece == null) throw new ArgumentNullException(nameof(piece));

            GetOrAddZone(piece.ZoneX, piece.ZoneY).Add(piece);
            Count++;
            ZoneChanged?.Invoke(piece.ZoneX, piece.ZoneY);
        }

        /// <summary>
        /// 건물을 보관한다. (`BuildingPlacer` 가 만든 건물)
        /// </summary>
        /// <param name="building">보관할 건물</param>
        public void AddBuilding(Building building)
        {
            if (building == null) throw new ArgumentNullException(nameof(building));

            GetOrAddZone(building.ZoneX, building.ZoneY).AddBuilding(building);
            BuildingCount++;
            ZoneChanged?.Invoke(building.ZoneX, building.ZoneY);
        }

        /// <summary>
        /// 조각을 지운다. 위에 얹힌 조각은 그대로 남는다.
        /// </summary>
        /// <param name="piece">지울 조각</param>
        /// <returns>지웠으면 true, 저장되어 있지 않으면 false</returns>
        public bool Remove(Piece piece)
        {
            if (piece == null) throw new ArgumentNullException(nameof(piece));
            if (!_zones.TryGetValue((piece.ZoneX, piece.ZoneY), out StructureZone zone) || !zone.Remove(piece)) return false;

            if (zone.IsEmpty) _zones.Remove((piece.ZoneX, piece.ZoneY));
            Count--;
            ZoneChanged?.Invoke(piece.ZoneX, piece.ZoneY);
            return true;
        }

        /// <summary>
        /// 저절로 난 바위를 지우고 번호를 적어 둔다. 다시 와도 나지 않는다.
        /// </summary>
        /// <param name="rock">지울 바위 (`Piece.IsWild`)</param>
        /// <returns>지웠으면 true</returns>
        public bool RemoveWild(Piece rock)
        {
            if (rock == null) throw new ArgumentNullException(nameof(rock));
            if (Wild == null || !Wild.Remove(rock)) return false;

            StructureZone zone = GetOrAddZone(rock.ZoneX, rock.ZoneY);
            uint[] ids = new uint[zone.RemovedIds.Length + 1];
            Array.Copy(zone.RemovedIds, ids, zone.RemovedIds.Length);
            ids[ids.Length - 1] = rock.Id;
            zone.RemovedIds = ids;
            ZoneChanged?.Invoke(rock.ZoneX, rock.ZoneY);
            return true;
        }

        /// <summary>
        /// 건물을 통째로 지운다.
        /// </summary>
        /// <param name="building">지울 건물</param>
        /// <returns>지웠으면 true, 저장되어 있지 않으면 false</returns>
        public bool RemoveBuilding(Building building)
        {
            if (building == null) throw new ArgumentNullException(nameof(building));
            if (!_zones.TryGetValue((building.ZoneX, building.ZoneY), out StructureZone zone) || !zone.RemoveBuilding(building)) return false;

            if (zone.IsEmpty) _zones.Remove((building.ZoneX, building.ZoneY));
            BuildingCount--;
            ZoneChanged?.Invoke(building.ZoneX, building.ZoneY);
            return true;
        }

        /// <summary>
        /// 건물을 낱개 조각으로 푼다. 모양은 그대로이고, 조각은 저마다 중심이 들어 있는 존으로 간다.
        /// ! 건물이 걸친 존이 모두 읽혀 있어야 한다 (캐릭터 옆 존은 언제나 읽혀 있다)
        /// </summary>
        /// <param name="building">풀 건물</param>
        /// <returns>풀었으면 true, 저장되어 있지 않으면 false</returns>
        public bool SplitBuilding(Building building)
        {
            if (!RemoveBuilding(building)) return false;

            for (int i = 0; i < building.Blueprint.Pieces.Count; i++) Add(ToOwnZone(building.ToPiece(i)));
            return true;
        }

        /// <summary>
        /// 문을 연 것이나 닫은 것으로 바꾸고 저장하게 알린다. 조각의 자리는 그대로이므로 존의 버전은 바꾸지 않는다 (숲과 흙바닥을 다시 만들지 않는다).
        /// </summary>
        /// <param name="piece">낱개로 놓인 문</param>
        public void SetDoorOpen(Piece piece, bool isOpen)
        {
            piece.IsDoorFlipped = piece.Kind.IsOpenAtFirst != isOpen;
            ZoneChanged?.Invoke(piece.ZoneX, piece.ZoneY);
        }

        /// <summary>건물의 문을 연 것이나 닫은 것으로 바꾸고 저장하게 알린다.</summary>
        /// <param name="building">건물</param>
        /// <param name="door">문 번호 (`Blueprint.Doors` 의 순서)</param>
        public void SetDoorOpen(Building building, int door, bool isOpen)
        {
            building.SetDoorOpen(door, isOpen);
            ZoneChanged?.Invoke(building.ZoneX, building.ZoneY);
        }

        /// <summary>파일에서 읽은 존을 통째로 올린다. 같은 존이 이미 있으면 안 된다.</summary>
        internal void AddZone(StructureZone zone)
        {
            _zones.Add((zone.ZoneX, zone.ZoneY), zone);
            Count += zone.Pieces.Count;
            BuildingCount += zone.Buildings.Count;
        }

        /// <summary>존을 통째로 내린다. 없으면 아무것도 하지 않는다. (지우는 것이 아니므로 알리지 않는다)</summary>
        internal void RemoveZone(int zoneX, int zoneY)
        {
            if (!_zones.TryGetValue((zoneX, zoneY), out StructureZone zone)) return;

            _zones.Remove((zoneX, zoneY));
            Count -= zone.Pieces.Count;
            BuildingCount -= zone.Buildings.Count;
        }

        /// <summary>올라와 있는 존. 없으면 null.</summary>
        internal StructureZone FindZone(int zoneX, int zoneY)
        {
            return _zones.TryGetValue((zoneX, zoneY), out StructureZone zone) ? zone : null;
        }

        /// <summary>
        /// 월드 사각형에 닿을 수 있는 조각을 모은다. 이웃 존의 조각도 들어온다.
        /// - 조각을 감싸는 원으로 거르므로 사각형에 닿지 않는 조각도 조금 들어온다
        /// </summary>
        /// <param name="worldX">중심 X (월드)</param>
        /// <param name="worldY">중심 Y (월드)</param>
        /// <param name="extentX">가로 절반 크기 (m)</param>
        /// <param name="extentY">세로 절반 크기 (m)</param>
        /// <param name="output">채울 목록 (먼저 비운다)</param>
        public void CollectNear(double worldX, double worldY, float extentX, float extentY, List<Piece> output)
        {
            output.Clear();

            // 색인에는 중심만 있으므로 가장 큰 조각의 반지름만큼 넓게 살핀다
            double reachX = extentX + PieceKind.MaxRadius;
            double reachY = extentY + PieceKind.MaxRadius;
            int zoneMinX = ToZone(worldX - reachX), zoneMaxX = ToZone(worldX + reachX);
            int zoneMinY = ToZone(worldY - reachY), zoneMaxY = ToZone(worldY + reachY);

            for (int zy = zoneMinY; zy <= zoneMaxY; zy++)
            {
                for (int zx = zoneMinX; zx <= zoneMaxX; zx++)
                {
                    if (!_zones.TryGetValue((zx, zy), out StructureZone zone)) continue;

                    float localX = (float)(worldX - zx * (double)_zoneSize);
                    float localY = (float)(worldY - zy * (double)_zoneSize);
                    int first = output.Count;
                    zone.Collect(localX - (float)reachX, localY - (float)reachY, localX + (float)reachX, localY + (float)reachY, output);

                    // 셀 단위로 넉넉하게 모은 것에서 닿을 수 없는 조각을 뺀다
                    int kept = first;
                    for (int i = first; i < output.Count; i++)
                    {
                        Piece piece = output[i];
                        if (Math.Abs(piece.LocalX - localX) > extentX + piece.Radius) continue;
                        if (Math.Abs(piece.LocalY - localY) > extentY + piece.Radius) continue;
                        output[kept++] = piece;
                    }
                    output.RemoveRange(kept, output.Count - kept);
                }
            }
        }

        /// <summary>`CollectNear` 에 저절로 난 바위까지 더한다. 부딪히는 것과 겨눈 것을 찾을 때 쓴다.</summary>
        internal void CollectSolid(double worldX, double worldY, float extentX, float extentY, List<Piece> output)
        {
            CollectNear(worldX, worldY, extentX, extentY, output);
            if (Wild == null || Wild.Count == 0) return;

            Wild.CollectNear(worldX, worldY, extentX, extentY, _wildNear);
            output.AddRange(_wildNear);
        }

        /// <summary>
        /// 그 자리가 집의 바닥 네모 안인가. 다리와 낱개로 놓은 부재는 집이 아니다.
        /// </summary>
        /// <param name="worldX">X (월드)</param>
        /// <param name="worldY">Y (월드)</param>
        public bool IsInBuilding(double worldX, double worldY)
        {
            const float POINT_SIZE = 0.1f;      // 점으로 보는 네모의 크기 (m)
            Footprint point = new Footprint(worldX, worldY, POINT_SIZE, POINT_SIZE, 0.0f);
            CollectBuildingsNear(worldX, worldY, POINT_SIZE, POINT_SIZE, _near);
            for (int i = 0; i < _near.Count; i++)
                if (point.IsOverlapping(Footprint.Of(_near[i], _zoneSize), 0.0f)) return true;
            return false;
        }

        /// <summary>
        /// 월드 사각형에 닿을 수 있는 건물을 모은다. 이웃 존의 건물도 들어온다. 건물을 감싸는 원으로 거른다.
        /// </summary>
        /// <param name="worldX">중심 X (월드)</param>
        /// <param name="worldY">중심 Y (월드)</param>
        /// <param name="extentX">가로 절반 크기 (m)</param>
        /// <param name="extentY">세로 절반 크기 (m)</param>
        /// <param name="output">채울 목록 (먼저 비운다)</param>
        public void CollectBuildingsNear(double worldX, double worldY, float extentX, float extentY, List<Building> output)
        {
            output.Clear();
            if (BuildingCount == 0) return;

            double reachX = extentX + Blueprint.MAX_RADIUS;
            double reachY = extentY + Blueprint.MAX_RADIUS;
            int zoneMinX = ToZone(worldX - reachX), zoneMaxX = ToZone(worldX + reachX);
            int zoneMinY = ToZone(worldY - reachY), zoneMaxY = ToZone(worldY + reachY);

            for (int zy = zoneMinY; zy <= zoneMaxY; zy++)
            {
                for (int zx = zoneMinX; zx <= zoneMaxX; zx++)
                {
                    if (!_zones.TryGetValue((zx, zy), out StructureZone zone)) continue;

                    // 존 하나에 많아야 수십 채이므로 색인을 두지 않는다
                    float localX = (float)(worldX - zx * (double)_zoneSize);
                    float localY = (float)(worldY - zy * (double)_zoneSize);
                    for (int i = 0; i < zone.Buildings.Count; i++)
                    {
                        Building building = zone.Buildings[i];
                        if (Math.Abs(building.LocalX - localX) > extentX + building.Blueprint.Radius) continue;
                        if (Math.Abs(building.LocalY - localY) > extentY + building.Blueprint.Radius) continue;
                        output.Add(building);
                    }
                }
            }
        }

        /// <summary>
        /// 월드 사각형에 닿을 수 있는 건물의 기단을 조각으로 만들어 output 뒤에 덧붙인다. 건물에 붙는 돌계단을 놓을 때 쓴다.
        /// </summary>
        internal void AppendBuildingFloors(double worldX, double worldY, float extentX, float extentY, List<Piece> output)
        {
            CollectBuildingsNear(worldX, worldY, extentX, extentY, _floorBuildings);
            for (int i = 0; i < _floorBuildings.Count; i++)
            {
                Building building = _floorBuildings[i];
                for (int k = 0; k < building.Blueprint.Pieces.Count; k++)
                {
                    if (building.Blueprint.Pieces[k].Kind.Role != PieceRole.Floor) continue;

                    Piece floor = building.ToPiece(k);
                    if (Math.Abs(floor.ZoneX * (double)_zoneSize + floor.LocalX - worldX) > extentX + floor.Kind.Radius) continue;
                    if (Math.Abs(floor.ZoneY * (double)_zoneSize + floor.LocalY - worldY) > extentY + floor.Kind.Radius) continue;
                    output.Add(floor);
                }
            }
        }

        /// <summary>월드 위치를 조각의 중심과 방향 기준 좌표로 바꾼다.</summary>
        internal void ToPieceSpace(Piece piece, float worldX, float worldY, out float x, out float y)
        {
            float dx = worldX - piece.ZoneX * _zoneSize - piece.LocalX;
            float dy = worldY - piece.ZoneY * _zoneSize - piece.LocalY;
            float cos = (float)Math.Cos(piece.Yaw);
            float sin = (float)Math.Sin(piece.Yaw);

            x = dx * cos + dy * sin;
            y = -dx * sin + dy * cos;
        }

        /// <summary>월드 위치가 들어 있는 존 번호</summary>
        internal int ToZone(double world)
        {
            return (int)Math.Floor(world / _zoneSize);
        }

        /// <summary>자리가 주인 존을 벗어났으면, 중심이 들어 있는 존을 주인으로 다시 만든 조각</summary>
        private Piece ToOwnZone(Piece piece)
        {
            int stepX = ToZone(piece.LocalX);
            int stepY = ToZone(piece.LocalY);
            if (stepX == 0 && stepY == 0) return piece;

            return new Piece(piece.Kind, piece.ZoneX + stepX, piece.ZoneY + stepY, piece.LocalX - stepX * _zoneSize, piece.LocalY - stepY * _zoneSize,
                piece.TopZ, piece.BottomZ, piece.Yaw, piece.IsGrounded, piece.ScalePercent, piece.TiltX, piece.TiltY)
            { IsGenerated = piece.IsGenerated, IsDoorFlipped = piece.IsDoorFlipped };
        }

        private StructureZone GetOrAddZone(int zoneX, int zoneY)
        {
            if (!_zones.TryGetValue((zoneX, zoneY), out StructureZone zone))
            {
                zone = new StructureZone(zoneX, zoneY, _zoneSize);
                _zones.Add((zoneX, zoneY), zone);
            }
            return zone;
        }
    }
}