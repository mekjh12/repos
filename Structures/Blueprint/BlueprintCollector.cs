using System;
using System.Collections.Generic;

namespace Structures
{
    /// <summary>
    /// # 도면 모으기 (BlueprintCollector)
    /// 놓인 조각 하나에서 맞닿은 조각을 따라가며 집 한 채를 모아 도면으로 만든다
    ///
    /// ## 순서 (`TryCollect`)
    /// 1. 맞닿은 조각을 끝까지 따라간다. 자리와 높이가 모두 `TOUCH_GAP` 안이면 맞닿은 것이다
    /// 2. 담장과 대문(`PieceKind.IsFence`)은 넣지 않는다. 비탈에서 땅을 따라가야 하므로 집과 함께 수평으로 놓을 수 없다
    /// 3. 지붕(없으면 기단)의 방향을 도면의 가로로 삼고, 전체를 감싸는 사각형의 중심을 원점으로 삼는다
    /// 4. 똑같은 자리에 겹쳐 놓인 조각은 하나만 남긴다
    ///
    /// 모으기만 해서는 놓인 조각이 바뀌지 않는다. 도면을 저장한 뒤 `ReplaceWithBuilding` 을 부르면 그 자리에서 건물로 바뀐다
    ///
    /// > 같은 집은 어느 조각에서 시작해도 똑같은 도면이 된다
    /// </summary>
    public sealed class BlueprintCollector
    {
        private const float TOUCH_GAP = 0.05f;      // 이만큼 떨어져 있어도 맞닿은 것으로 본다 (m)
        private const float SAME_SPOT = 0.01f;      // 이 안에 겹친 같은 부재는 하나로 본다 (m, 라디안)

        private readonly StructureStore _store;                             // 구조물 저장소
        private readonly List<Piece> _near = new List<Piece>(32);           // 조각 둘레의 조각 (재사용)
        private readonly List<Piece> _found = new List<Piece>(128);         // 모은 조각. 앞에서부터 둘레를 살핀다 (재사용)
        private readonly HashSet<Piece> _visited = new HashSet<Piece>();    // 이미 모은 조각 (재사용)
        private double _centerX;            // 모은 집의 도면 원점 X (월드)
        private double _centerY;            // 모은 집의 도면 원점 Y (월드)
        private float _baseZ;               // 모은 집의 도면 높이 0 (월드)
        private float _yaw;                 // 모은 집의 방향 (라디안)

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="store">구조물 저장소</param>
        public BlueprintCollector(StructureStore store)
        {
            if (store == null) throw new ArgumentNullException(nameof(store));
            _store = store;
        }

        /// <summary>
        /// 조각이 속한 집 한 채를 도면으로 만든다. 번호는 아직 없다 (`BlueprintCatalog.Save` 가 정한다).
        /// </summary>
        /// <param name="start">집의 아무 조각</param>
        /// <param name="blueprint">만든 도면. 실패하면 null</param>
        /// <param name="problem">만들 수 없는 까닭. 성공이면 null</param>
        /// <returns>만들었으면 true</returns>
        public bool TryCollect(Piece start, out Blueprint blueprint, out string problem)
        {
            if (start == null) throw new ArgumentNullException(nameof(start));

            blueprint = null;
            problem = null;
            _found.Clear();
            if (start.Kind.IsFence || start.Kind.IsRock || start.Kind.Role == PieceRole.Bridge)
            {
                problem = "담장과 대문, 바위는 도면에 넣지 않음. 집을 겨눠야 한다";
                return false;
            }

            if (!CollectTouching(start))
            {
                problem = $"너무 큼. 한 변이 {Blueprint.MAX_SIZE:F0}m 까지만 된다";
                return false;
            }
            _found.Sort(CompareOrder);     // 시작한 조각과 상관없이 순서를 같게 한다

            _baseZ = float.MaxValue;
            for (int i = 0; i < _found.Count; i++)
                if (_found[i].IsGrounded) _baseZ = Math.Min(_baseZ, _found[i].TopZ - _found[i].Kind.Rise);
            if (_baseZ == float.MaxValue)
            {
                problem = "땅에 닿은 부재가 없음";
                return false;
            }

            List<Piece> pieces = MakeLocal(FindAnchor(), out float width, out float depth);
            if (width > Blueprint.MAX_SIZE || depth > Blueprint.MAX_SIZE)
            {
                problem = $"너무 큼 ({width:F1} x {depth:F1}m). 한 변이 {Blueprint.MAX_SIZE:F0}m 까지만 된다";
                return false;
            }
            blueprint = new Blueprint(0, "", pieces);
            return true;
        }

        /// <summary>
        /// 마지막으로 `TryCollect` 가 모은 조각을 지우고, 그 자리에 도면으로 만든 건물을 놓는다. 모양은 그대로이다.
        /// > 기초 바닥은 건물에 하나뿐이므로 가장 깊은 것에 맞춘다. 땅속이라 보이지 않는다
        /// </summary>
        /// <param name="blueprint">`TryCollect` 가 만든 도면, 또는 `BlueprintCatalog.Save` 가 돌려준 똑같은 도면</param>
        /// <returns>놓은 건물</returns>
        public Building ReplaceWithBuilding(Blueprint blueprint)
        {
            if (blueprint == null) throw new ArgumentNullException(nameof(blueprint));
            if (_found.Count == 0) throw new InvalidOperationException("모은 조각이 없습니다");

            float bottomZ = _baseZ;
            for (int i = 0; i < _found.Count; i++)
                if (_found[i].IsGrounded) bottomZ = Math.Min(bottomZ, _found[i].BottomZ);

            int zoneX = _store.ToZone(_centerX);
            int zoneY = _store.ToZone(_centerY);
            Building building = new Building(blueprint, zoneX, zoneY,
                (float)(_centerX - zoneX * (double)_store.ZoneSize), (float)(_centerY - zoneY * (double)_store.ZoneSize), _baseZ, bottomZ, _yaw);

            for (int i = 0; i < _found.Count; i++) _store.Remove(_found[i]);
            _found.Clear();
            _store.AddBuilding(building);
            return building;
        }

        /// <summary>맞닿은 조각을 따라가며 모은다. 도면이 될 수 없을 만큼 멀리 이어지면 그만두고 false.</summary>
        private bool CollectTouching(Piece start)
        {
            const float LIMIT = Blueprint.MAX_RADIUS * 2.0f;    // 도면 안의 두 조각은 이보다 멀 수 없다 (m)

            Footprint origin = Footprint.Of(start, _store.ZoneSize);
            _found.Clear();
            _visited.Clear();
            _found.Add(start);
            _visited.Add(start);

            for (int i = 0; i < _found.Count; i++)
            {
                Piece piece = _found[i];
                Footprint area = Footprint.Of(piece, _store.ZoneSize);
                if (Math.Abs(area.X - origin.X) > LIMIT || Math.Abs(area.Y - origin.Y) > LIMIT) return false;

                area.GetExtent(out float extentX, out float extentY);
                _store.CollectNear(area.X, area.Y, extentX + TOUCH_GAP, extentY + TOUCH_GAP, _near);
                for (int k = 0; k < _near.Count; k++)
                {
                    Piece other = _near[k];
                    if (other.Kind.IsFence || other.Kind.IsRock || other.Kind.Role == PieceRole.Bridge || _visited.Contains(other)) continue;
                    if (other.BottomZ > piece.TopZ + TOUCH_GAP || piece.BottomZ > other.TopZ + TOUCH_GAP) continue;
                    if (!area.IsOverlapping(Footprint.Of(other, _store.ZoneSize), -TOUCH_GAP)) continue;

                    _visited.Add(other);
                    _found.Add(other);
                }
            }
            return true;
        }

        /// <summary>도면의 방향을 정하는 조각. 지붕, 기단, 아무것 순으로 고른다.</summary>
        private Piece FindAnchor()
        {
            Piece floor = null;
            for (int i = 0; i < _found.Count; i++)
            {
                if (_found[i].Kind.RoofForm == RoofForm.Band && _found[i].Kind.TurnSymmetry == 1) continue;     // 네 방향을 보는 띠 말고 용마루를 따른다
                if (_found[i].Kind.Role == PieceRole.Roof) return _found[i];
                if (floor == null && _found[i].Kind.Role == PieceRole.Floor) floor = _found[i];
            }
            return floor ?? _found[0];
        }

        /// <summary>모은 조각을 도면 좌표로 옮기고, 도면 원점의 월드 자리를 적어 둔다.</summary>
        /// <param name="anchor">방향을 정하는 조각</param>
        /// <param name="width">전체를 감싸는 사각형의 가로 (m)</param>
        /// <param name="depth">전체를 감싸는 사각형의 세로 (m)</param>
        private List<Piece> MakeLocal(Piece anchor, out float width, out float depth)
        {
            Footprint[] areas = new Footprint[_found.Count];
            Footprint origin = Footprint.Of(anchor, _store.ZoneSize);
            double cos = Math.Cos(anchor.Yaw);
            double sin = Math.Sin(anchor.Yaw);
            double minX = double.MaxValue, minY = double.MaxValue;
            double maxX = double.MinValue, maxY = double.MinValue;

            for (int i = 0; i < _found.Count; i++)
            {
                Piece piece = _found[i];
                Footprint area = Footprint.Of(piece, _store.ZoneSize);
                double dx = area.X - origin.X;
                double dy = area.Y - origin.Y;
                float yaw = (float)Math.IEEERemainder(piece.Yaw - (double)anchor.Yaw, Math.PI * 2.0);

                areas[i] = new Footprint(dx * cos + dy * sin, -dx * sin + dy * cos, piece.Kind.Width, piece.Kind.Depth, yaw);
                areas[i].GetExtent(out float extentX, out float extentY);
                minX = Math.Min(minX, areas[i].X - extentX);
                maxX = Math.Max(maxX, areas[i].X + extentX);
                minY = Math.Min(minY, areas[i].Y - extentY);
                maxY = Math.Max(maxY, areas[i].Y + extentY);
            }
            width = (float)(maxX - minX);
            depth = (float)(maxY - minY);

            double middleX = (minX + maxX) * 0.5;
            double middleY = (minY + maxY) * 0.5;
            _centerX = origin.X + middleX * cos - middleY * sin;
            _centerY = origin.Y + middleX * sin + middleY * cos;
            _yaw = anchor.Yaw;

            List<Piece> pieces = new List<Piece>(_found.Count);
            for (int i = 0; i < _found.Count; i++)
            {
                Piece piece = _found[i];
                Piece local = new Piece(piece.Kind, 0, 0,
                    (float)(areas[i].X - middleX + Blueprint.ORIGIN), (float)(areas[i].Y - middleY + Blueprint.ORIGIN),
                    piece.TopZ - _baseZ, piece.IsGrounded ? Blueprint.OPEN_BOTTOM : piece.BottomZ - _baseZ, areas[i].Yaw, piece.IsGrounded);
                if (!pieces.Exists(other => Blueprint.IsSamePiece(local, other, SAME_SPOT))) pieces.Add(local);
            }
            return pieces;
        }

        private static int CompareOrder(Piece a, Piece b)
        {
            if (a.ZoneY != b.ZoneY) return a.ZoneY.CompareTo(b.ZoneY);
            if (a.ZoneX != b.ZoneX) return a.ZoneX.CompareTo(b.ZoneX);
            return a.Id.CompareTo(b.Id);
        }
    }
}