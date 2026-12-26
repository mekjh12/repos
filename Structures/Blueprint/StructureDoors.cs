using System;
using System.Collections.Generic;

namespace Structures
{
    /// <summary>
    /// # 문 하나 (StructureDoor)
    /// 낱개로 놓인 문(`Piece`)이거나, 건물의 문(`Building` 과 문 번호)이다
    /// </summary>
    public readonly struct StructureDoor : IEquatable<StructureDoor>
    {
        public readonly Piece Piece;            // 낱개로 놓인 문. 건물의 문이면 null
        public readonly Building Building;      // 건물. 낱개이면 null
        public readonly int Index;              // 건물의 문 번호 (`Blueprint.Doors` 의 순서)

        /// <summary>문이 있는가. 찾지 못했으면 false</summary>
        public bool IsFound => Piece != null || Building != null;

        /// <summary>문의 종류</summary>
        public PieceKind Kind => Building != null ? Building.Blueprint.Pieces[Building.Blueprint.Doors[Index]].Kind : Piece?.Kind;

        /// <summary>열려 있는가. 여는 중이면 true, 닫는 중이면 false</summary>
        public bool IsOpen => Building != null ? Building.IsDoorOpen(Index) : Piece != null && Piece.IsDoorOpen;

        /// <summary>
        /// 생성자. 낱개로 놓인 문
        /// </summary>
        public StructureDoor(Piece piece)
        {
            Piece = piece;
            Building = null;
            Index = 0;
        }

        /// <summary>
        /// 생성자. 건물의 문
        /// </summary>
        public StructureDoor(Building building, int index)
        {
            Piece = null;
            Building = building;
            Index = index;
        }

        /// <summary>같은 문인가</summary>
        public bool Equals(StructureDoor other)
        {
            return Piece == other.Piece && Building == other.Building && Index == other.Index;
        }
    }

    /// <summary>
    /// # 여닫는 문 (StructureDoors)
    /// 가까운 문을 찾고, 여닫고, 문짝이 도는 동안 그리는 쪽에 열린 정도를 알린다
    ///
    /// ## 상태
    /// - 문마다 **처음과 반대인가** 하나만 기억한다 (`Piece.IsDoorFlipped`, `Building.Flags`). 존 파일에 저장된다
    /// - 처음에는 방문이 닫혀 있고, 대문과 사립문은 열려 있다 (`PieceKind.IsOpenAtFirst`)
    /// - 충돌은 누르는 순간 바뀐다. 문짝이 도는 것은 보이는 것만이다
    ///
    /// > 900 m 밖의 먼 존에서는 처음 모습으로 그린다
    /// ! 메인 스레드 전용이다
    /// </summary>
    public sealed class StructureDoors
    {
        private const float REACH = 1.9f;               // 이 거리 안의 문을 찾는다 (캐릭터에서 문이 있는 자리까지, m)
        private const float CLOSE_REACH = 0.7f;         // 이보다 가까우면 보는 쪽이 아니어도 찾는다 (m)
        private const float MIN_FACING = 0.35f;         // 보는 쪽과 문 쪽 사이 각의 코사인이 이보다 커야 한다
        private const float MAX_STEP = 1.0f;            // 문의 바닥이 발에서 위아래로 이만큼 안에 있어야 한다 (m)
        private const float SWING_TIME = 0.45f;         // 여닫는 데 걸리는 시간 (초)

        /// <summary>돌고 있는 문짝</summary>
        private struct Swing
        {
            public StructureDoor Door;      // 문
            public float Open;              // 지금 열린 정도 (0 ~ 1, 일정하게 는다)
        }

        private readonly StructureStore _store;                                 // 구조물 저장소
        private readonly List<Swing> _swings = new List<Swing>();               // 돌고 있는 문
        private readonly List<Piece> _near = new List<Piece>(32);               // 둘레의 조각 (재사용)
        private readonly List<Building> _nearBuildings = new List<Building>();  // 둘레의 건물 (재사용)

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="store">구조물 저장소</param>
        public StructureDoors(StructureStore store)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
        }

        /// <summary>
        /// 앞에 있는 가장 가까운 문을 찾는다. 없으면 `IsFound` 가 false 이다.
        /// </summary>
        /// <param name="worldX">캐릭터 X (월드)</param>
        /// <param name="worldY">캐릭터 Y (월드)</param>
        /// <param name="footZ">발 높이 (월드)</param>
        /// <param name="dirX">보는 쪽 X (수평, 길이 1)</param>
        /// <param name="dirY">보는 쪽 Y</param>
        public StructureDoor FindNear(float worldX, float worldY, float footZ, float dirX, float dirY)
        {
            StructureDoor found = new StructureDoor();
            float best = float.MaxValue;

            _store.CollectNear(worldX, worldY, REACH, REACH, _near);
            for (int i = 0; i < _near.Count; i++)
            {
                Piece piece = _near[i];
                if (!piece.Kind.IsDoor || !IsAtFoot(piece, footZ)) continue;

                _store.ToPieceSpace(piece, worldX, worldY, out float x, out float y);
                RotateToPiece(piece, dirX, dirY, out float faceX, out float faceY);
                if (IsCloser(piece.Kind, x, y, faceX, faceY, ref best)) found = new StructureDoor(piece);
            }

            _store.CollectBuildingsNear(worldX, worldY, REACH, REACH, _nearBuildings);
            for (int i = 0; i < _nearBuildings.Count; i++)
            {
                Building building = _nearBuildings[i];
                building.ToBlueprintSpace(worldX, worldY, _store.ZoneSize, out float localX, out float localY);
                float localDirX = dirX, localDirY = dirY;
                building.RotateToBlueprint(ref localDirX, ref localDirY);

                for (int k = 0; k < building.Blueprint.Doors.Count; k++)
                {
                    Piece piece = building.Blueprint.Pieces[building.Blueprint.Doors[k]];
                    if (!Building.CanMoveDoor(k) || !IsAtFoot(piece, footZ - building.BaseZ)) continue;

                    ToPieceSpace(piece, localX, localY, out float x, out float y);
                    RotateToPiece(piece, localDirX, localDirY, out float faceX, out float faceY);
                    if (IsCloser(piece.Kind, x, y, faceX, faceY, ref best)) found = new StructureDoor(building, k);
                }
            }
            return found;
        }

        /// <summary>문을 여닫는다. 닫으려는데 (worldX, worldY) 의 캐릭터가 문 사이에 서 있으면 그대로 두고 false.</summary>
        /// <param name="door">문 (`FindNear`)</param>
        /// <param name="worldX">캐릭터 X (월드)</param>
        /// <param name="worldY">캐릭터 Y (월드)</param>
        /// <param name="radius">캐릭터의 반지름 (m)</param>
        public bool Toggle(StructureDoor door, float worldX, float worldY, float radius)
        {
            bool isOpen = door.IsOpen;
            if (isOpen && IsInDoorway(door, worldX, worldY, radius)) return false;

            if (door.Building != null) _store.SetDoorOpen(door.Building, door.Index, !isOpen);
            else _store.SetDoorOpen(door.Piece, !isOpen);

            for (int i = 0; i < _swings.Count; i++)
                if (_swings[i].Door.Equals(door)) return true;     // 도는 중에 다시 누르면 그 자리에서 되돌아간다
            _swings.Add(new Swing { Door = door, Open = isOpen ? 1.0f : 0.0f });
            return true;
        }

        /// <summary>돌고 있는 문짝을 움직이고, 문마다 열린 정도를 알린다. 매 프레임 부른다.</summary>
        /// <param name="seconds">지난 시간 (초)</param>
        /// <param name="draw">열린 정도를 받을 곳 (`StructureRenderer.SetDoorOpen`)</param>
        public void Update(float seconds, Action<StructureDoor, float> draw)
        {
            for (int i = _swings.Count - 1; i >= 0; i--)
            {
                Swing swing = _swings[i];
                float target = swing.Door.IsOpen ? 1.0f : 0.0f;
                float step = seconds / SWING_TIME;
                swing.Open = target > swing.Open ? Math.Min(target, swing.Open + step) : Math.Max(target, swing.Open - step);

                draw(swing.Door, swing.Open * swing.Open * (3.0f - 2.0f * swing.Open));     // 처음과 끝에서 느리게
                if (swing.Open == target) _swings.RemoveAt(i);
                else _swings[i] = swing;
            }
        }

        /// <summary>캐릭터가 문 사이에 걸쳐 있는가</summary>
        private bool IsInDoorway(StructureDoor door, float worldX, float worldY, float radius)
        {
            float x, y;
            if (door.Building != null)
            {
                door.Building.ToBlueprintSpace(worldX, worldY, _store.ZoneSize, out x, out y);
                ToPieceSpace(door.Building.Blueprint.Pieces[door.Building.Blueprint.Doors[door.Index]], x, y, out x, out y);
            }
            else _store.ToPieceSpace(door.Piece, worldX, worldY, out x, out y);
            return Math.Abs(x) < door.Kind.OpeningWidth * 0.5f && Math.Abs(y) < door.Kind.Depth * 0.5f + radius;
        }

        /// <summary>문의 바닥이 발 높이 근처인가. 위층과 아래층의 문을 거른다</summary>
        private static bool IsAtFoot(Piece piece, float footZ)
        {
            return Math.Abs(piece.TopZ - piece.Kind.Thickness - footZ) < MAX_STEP;
        }

        /// <summary>손이 닿고 보는 쪽에 있으며, 지금까지 찾은 것보다 가까운가. 그러면 best 를 그 거리로 바꾼다. 자리와 방향은 문의 좌표이다</summary>
        private static bool IsCloser(PieceKind kind, float x, float y, float faceX, float faceY, ref float best)
        {
            // 문이 있는 자리(뚫린 곳)에서 가장 가까운 점까지
            float half = kind.OpeningWidth * 0.5f;
            float dx = Math.Max(-half, Math.Min(half, x)) - x;
            float dy = -y;
            float distance = (float)Math.Sqrt(dx * dx + dy * dy);
            if (distance > REACH || distance >= best) return false;
            if (distance > CLOSE_REACH && dx * faceX + dy * faceY < distance * MIN_FACING) return false;

            best = distance;
            return true;
        }

        /// <summary>도면 좌표를 부재의 중심과 방향 기준 좌표로 바꾼다.</summary>
        private static void ToPieceSpace(Piece piece, float blueprintX, float blueprintY, out float x, out float y)
        {
            RotateToPiece(piece, blueprintX - piece.LocalX, blueprintY - piece.LocalY, out x, out y);
        }

        /// <summary>방향을 부재의 방향 기준으로 돌린다.</summary>
        private static void RotateToPiece(Piece piece, float dirX, float dirY, out float x, out float y)
        {
            float cos = (float)Math.Cos(piece.Yaw), sin = (float)Math.Sin(piece.Yaw);
            x = dirX * cos + dirY * sin;
            y = -dirX * sin + dirY * cos;
        }
    }
}