using System;
using System.Collections.Generic;

namespace Structures
{
    /// <summary>
    /// # 도면 모으기 (BlueprintCollector)
    /// 놓인 조각 하나에서 맞닿은 조각을 따라가며 집 한 채를 모아 도면으로 만든다. 놓인 조각은 그대로 둔다
    ///
    /// ## 순서 (`TryCollect`)
    /// 1. 맞닿은 조각을 끝까지 따라간다. 자리와 높이가 모두 `TOUCH_GAP` 안이면 맞닿은 것이다
    /// 2. 담장과 대문(`PieceKind.IsFence`)은 넣지 않는다. 비탈에서 땅을 따라가야 하므로 집과 함께 수평으로 놓을 수 없다
    /// 3. 지붕(없으면 기단)의 방향을 도면의 가로로 삼고, 전체를 감싸는 사각형의 중심을 원점으로 삼는다
    ///
    /// > 같은 집은 어느 조각에서 시작해도 똑같은 도면이 된다
    /// </summary>
    public sealed class BlueprintCollector
    {
        private const float TOUCH_GAP = 0.05f;      // 이만큼 떨어져 있어도 맞닿은 것으로 본다 (m)

        private readonly StructureStore _store;                             // 구조물 저장소
        private readonly List<Piece> _near = new List<Piece>(32);           // 조각 둘레의 조각 (재사용)
        private readonly List<Piece> _found = new List<Piece>(128);         // 모은 조각. 앞에서부터 둘레를 살핀다 (재사용)
        private readonly HashSet<Piece> _visited = new HashSet<Piece>();    // 이미 모은 조각 (재사용)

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
            if (start.Kind.IsFence)
            {
                problem = "담장과 대문은 도면에 넣지 않음. 집을 겨눠야 한다";
                return false;
            }

            if (!CollectTouching(start))
            {
                problem = $"너무 큼. 한 변이 {Blueprint.MAX_SIZE:F0}m 까지만 된다";
                return false;
            }
            _found.Sort(CompareOrder);     // 시작한 조각과 상관없이 순서를 같게 한다

            float baseZ = float.MaxValue;
            for (int i = 0; i < _found.Count; i++)
                if (_found[i].IsGrounded) baseZ = Math.Min(baseZ, _found[i].TopZ - _found[i].Kind.Rise);
            if (baseZ == float.MaxValue)
            {
                problem = "땅에 닿은 부재가 없음";
                return false;
            }

            List<Piece> pieces = MakeLocal(FindAnchor(), baseZ, out float width, out float depth);
            if (width > Blueprint.MAX_SIZE || depth > Blueprint.MAX_SIZE)
            {
                problem = $"너무 큼 ({width:F1} x {depth:F1}m). 한 변이 {Blueprint.MAX_SIZE:F0}m 까지만 된다";
                return false;
            }
            blueprint = new Blueprint(0, "", pieces);
            return true;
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
                    if (other.Kind.IsFence || _visited.Contains(other)) continue;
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
                if (_found[i].Kind.Role == PieceRole.Roof) return _found[i];
                if (floor == null && _found[i].Kind.Role == PieceRole.Floor) floor = _found[i];
            }
            return floor ?? _found[0];
        }

        /// <summary>모은 조각을 도면 좌표로 옮긴다.</summary>
        /// <param name="anchor">방향을 정하는 조각</param>
        /// <param name="baseZ">도면의 높이 0 이 될 높이 (월드)</param>
        /// <param name="width">전체를 감싸는 사각형의 가로 (m)</param>
        /// <param name="depth">전체를 감싸는 사각형의 세로 (m)</param>
        private List<Piece> MakeLocal(Piece anchor, float baseZ, out float width, out float depth)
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

            List<Piece> pieces = new List<Piece>(_found.Count);
            for (int i = 0; i < _found.Count; i++)
            {
                Piece piece = _found[i];
                pieces.Add(new Piece(piece.Kind, 0, 0,
                    (float)(areas[i].X - (minX + maxX) * 0.5 + Blueprint.ORIGIN), (float)(areas[i].Y - (minY + maxY) * 0.5 + Blueprint.ORIGIN),
                    piece.TopZ - baseZ, piece.IsGrounded ? Blueprint.OPEN_BOTTOM : piece.BottomZ - baseZ, areas[i].Yaw, piece.IsGrounded));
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