using System;

namespace Structures
{
    /// <summary>
    /// # 놓인 건물 (Building)
    /// 도면을 어느 자리에 놓은 것. 부재를 따로 갖지 않고 도면과 자리만 가진다. 항상 수평이다
    ///
    /// ---
    /// > 놓은 뒤에는 값이 바뀌지 않는다. 일부만 고치려면 낱개 조각으로 푼다 (`StructureStore.SplitBuilding`)
    /// </summary>
    public sealed class Building
    {
        private const uint FLAG_GENERATED = 1;     // `Flags` 의 비트: 자동으로 놓은 집

        private readonly float _cos;    // cos(Yaw)
        private readonly float _sin;    // sin(Yaw)

        /// <summary>존 안에서 하나뿐인 번호. 저장소에 넣을 때 정해진다. 넣기 전(미리보기)에는 0</summary>
        public uint Id { get; internal set; }

        /// <summary>모양</summary>
        public Blueprint Blueprint { get; }

        /// <summary>주인 존 X (중심이 들어 있는 존)</summary>
        public int ZoneX { get; }

        /// <summary>주인 존 Y (중심이 들어 있는 존)</summary>
        public int ZoneY { get; }

        /// <summary>중심 X (주인 존 원점 기준, m)</summary>
        public float LocalX { get; }

        /// <summary>중심 Y (주인 존 원점 기준, m)</summary>
        public float LocalY { get; }

        /// <summary>도면의 높이 0 이 놓이는 높이 (월드, m)</summary>
        public float BaseZ { get; }

        /// <summary>기초 바닥 높이 (월드, m). 땅에 닿는 부재가 모두 여기까지 내려간다</summary>
        public float BottomZ { get; }

        /// <summary>수직축 회전 (라디안, 위에서 볼 때 반시계 방향)</summary>
        public float Yaw { get; }

        /// <summary>자동으로 놓은 집인가 (`VillageMaker`). 사용자가 놓은 것은 false</summary>
        public bool IsGenerated
        {
            get { return (Flags & FLAG_GENERATED) != 0; }
            internal set { Flags = value ? Flags | FLAG_GENERATED : Flags & ~FLAG_GENERATED; }
        }

        /// <summary>파일에 함께 적는 표시. 모르는 비트도 그대로 다시 저장한다</summary>
        internal uint Flags { get; set; }

        /// <summary>
        /// 생성자. 놓을 때(`BuildingPlacer`, `BlueprintCollector`)와 읽을 때(`StructureZoneFile`)만 만든다.
        /// </summary>
        internal Building(Blueprint blueprint, int zoneX, int zoneY, float localX, float localY, float baseZ, float bottomZ, float yaw)
        {
            Blueprint = blueprint;
            ZoneX = zoneX;
            ZoneY = zoneY;
            LocalX = localX;
            LocalY = localY;
            BaseZ = baseZ;
            BottomZ = bottomZ;
            Yaw = yaw;
            _cos = (float)Math.Cos(yaw);
            _sin = (float)Math.Sin(yaw);
        }

        /// <summary>
        /// 도면의 부재 하나를 이 건물의 자리로 옮긴 조각. 부를 때마다 새로 만든다.
        /// > 주인 존은 건물의 존이다. 존 경계에 걸친 건물이면 자리가 존을 벗어날 수 있다
        /// </summary>
        /// <param name="index">`Blueprint.Pieces` 의 번호</param>
        public Piece ToPiece(int index)
        {
            Piece source = Blueprint.Pieces[index];
            float x = source.LocalX - Blueprint.ORIGIN;
            float y = source.LocalY - Blueprint.ORIGIN;
            RotateToWorld(ref x, ref y);

            float topZ = BaseZ + source.TopZ;
            float bottomZ = source.IsGrounded ? Math.Min(topZ - source.Kind.Thickness, BottomZ) : BaseZ + source.BottomZ;
            return new Piece(source.Kind, ZoneX, ZoneY, LocalX + x, LocalY + y, topZ, bottomZ, Yaw + source.Yaw, source.IsGrounded);
        }

        /// <summary>월드 위치를 도면 좌표로 바꾼다. (높이는 `BaseZ` 를 빼면 된다)</summary>
        internal void ToBlueprintSpace(float worldX, float worldY, int zoneSize, out float x, out float y)
        {
            x = worldX - ZoneX * zoneSize - LocalX;
            y = worldY - ZoneY * zoneSize - LocalY;
            RotateToBlueprint(ref x, ref y);
            x += Blueprint.ORIGIN;
            y += Blueprint.ORIGIN;
        }

        /// <summary>월드 방향을 도면의 방향으로 돌린다.</summary>
        internal void RotateToBlueprint(ref float x, ref float y)
        {
            float worldX = x;
            x = worldX * _cos + y * _sin;
            y = -worldX * _sin + y * _cos;
        }

        /// <summary>도면의 방향을 월드 방향으로 돌린다.</summary>
        internal void RotateToWorld(ref float x, ref float y)
        {
            float localX = x;
            x = localX * _cos - y * _sin;
            y = localX * _sin + y * _cos;
        }
    }
}