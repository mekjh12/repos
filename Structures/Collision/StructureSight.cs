using OpenGL;
using System;
using System.Collections.Generic;

namespace Structures
{
    /// <summary>
    /// # 구조물에 막히는 시선 (StructureSight)
    /// 바라보는 점에서 카메라 쪽으로 가다가 구조물에 처음 막히는 거리를 알려 준다
    ///
    /// | 막는 것 | 보는 방법 |
    /// |---|---|
    /// | 벽, 담, 기단, 살림 | 상자. 열린 문은 뚫린 곳으로 지나간다 |
    /// | 지붕 | 처마까지 내려오는 지붕면의 높이. 처마 밑은 비어 있다 |
    /// | 바위 | 겉면의 높이 (`RockShape`) |
    /// | 기둥, 솟대, 장승 | 카메라가 그 속이나 바로 뒤에 있을 때만 막는다 |
    /// | 난간, 열린 문짝 | 막지 않는다 |
    ///
    /// - 건물은 광선을 도면 좌표로 옮겨 도면의 부재와 검사한다 (`Blueprint.Sight`)
    ///
    /// ---
    /// > 가는 것까지 막으면 걸을 때마다 카메라가 들락거린다
    /// ! 메인 스레드 전용이다
    /// </summary>
    public sealed class StructureSight
    {
        private const float THIN = 0.5f;                // 가로와 세로가 모두 이보다 작으면 가는 것으로 본다 (m)
        private const float EYE_GAP = 0.5f;             // 가는 것이 카메라 앞에서 이만큼 안에 있으면 막힌 것으로 본다 (m)
        private const float WALL_LINTEL = 0.35f;        // 벽에 난 문 위 인방의 높이 (m)
        private const float GATE_LINTEL = 0.9f;         // 대문 위 인방과 지붕의 높이 (m)
        private const float EAVE = 0.9f;                // 지붕이 벽 중심선 밖으로 나온 길이 (m)
        private const float EAVE_THICKNESS = 0.3f;      // 처마의 두께 (m)
        private const float RIDGE = 0.3f;               // 용마루 폭의 절반 (m)
        private const float GABLE_END = 0.35f;          // 팔작지붕의 합각이 서는 x (m). 여기까지는 박공지붕과 같다
        private const float THATCH_HIP_START = -0.3f;   // 초가 끝지붕의 용마루가 끝나는 x (m)
        private const float CORNER_REACH = 1.6f;        // 추녀가 들리기 시작하는, 처마 모퉁이까지의 거리 (m)
        private const float CORNER_LIFT = 0.3f;         // 추녀 끝이 들리는 높이 (m)
        private const float STEP = 0.1f;                // 지붕과 바위 속을 나아가는 거리 (m)
        private const int REFINE_COUNT = 5;             // 막힌 자리를 좁히는 횟수. 한 번에 절반이 된다

        private readonly StructureStore _store;                         // 구조물 저장소
        private readonly List<Piece> _near = new List<Piece>(128);      // 광선 둘레의 조각 (재사용)
        private readonly List<Building> _nearBuildings = new List<Building>();  // 광선 둘레의 건물 (재사용)

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="store">구조물 저장소</param>
        public StructureSight(StructureStore store)
        {
            if (store == null) throw new ArgumentNullException(nameof(store));
            _store = store;
        }

        /// <summary>
        /// origin 에서 direction 으로 막히지 않고 갈 수 있는 거리 (m). 막는 것이 없으면 distance 이다
        /// </summary>
        /// <param name="origin">시작점 (월드). 이 점을 감싼 것은 건너뛴다</param>
        /// <param name="direction">방향 (길이 1)</param>
        /// <param name="distance">가려는 거리 (m)</param>
        /// <param name="margin">구조물에서 떨어져 있을 거리 (m)</param>
        /// <param name="isEndOnly">true 이면 사이를 가리는 것은 두고, 끝점이 파묻힐 때만 막는다</param>
        public float GetClearDistance(Vertex3f origin, Vertex3f direction, float distance, float margin, bool isEndOnly)
        {
            // 끝점만 보는 것(가는 기둥)은 다른 것에 막혀 끝점이 옮겨지면 다시 보아야 한다
            const int PASSES = 2;
            float limit = distance;
            for (int pass = 0; pass < PASSES; pass++)
            {
                float before = limit;
                Shorten(origin, direction, margin, isEndOnly, null, ref limit);
                if (limit == before) break;
            }
            return limit;
        }

        /// <summary>둘레의 조각과 건물마다 막히는 거리를 구해 limit 를 줄인다.</summary>
        /// <param name="owner">이 저장소가 도면의 것이면, 지금 검사하는 건물. 월드의 저장소이면 null</param>
        private void Shorten(Vertex3f origin, Vertex3f direction, float margin, bool isEndOnly, Building owner, ref float limit)
        {
            float halfX = direction.x * limit * 0.5f, halfY = direction.y * limit * 0.5f;
            float extentX = Math.Abs(halfX) + EAVE + margin, extentY = Math.Abs(halfY) + EAVE + margin;

            _store.CollectSolid(origin.x + halfX, origin.y + halfY, extentX, extentY, _near);
            for (int i = 0; i < _near.Count; i++) ShortenByPiece(_near[i], owner, origin, direction, margin, isEndOnly, ref limit);

            _store.CollectBuildingsNear(origin.x + halfX, origin.y + halfY, extentX, extentY, _nearBuildings);
            for (int i = 0; i < _nearBuildings.Count; i++)
            {
                Building building = _nearBuildings[i];
                building.ToBlueprintSpace(origin.x, origin.y, _store.ZoneSize, out float x, out float y);
                float dirX = direction.x, dirY = direction.y;
                building.RotateToBlueprint(ref dirX, ref dirY);
                building.Blueprint.Sight.Shorten(new Vertex3f(x, y, origin.z - building.BaseZ), new Vertex3f(dirX, dirY, direction.z), margin, isEndOnly, building, ref limit);
            }
        }

        /// <summary>조각 하나에 막히는 거리로 limit 를 줄인다.</summary>
        private void ShortenByPiece(Piece piece, Building owner, Vertex3f origin, Vertex3f direction, float margin, bool isEndOnly, ref float limit)
        {
            PieceKind kind = piece.Kind;
            if (kind.Role == PieceRole.Rail || !IsNearRay(piece, origin, direction, limit, margin)) return;

            _store.ToPieceSpace(piece, origin.x, origin.y, out float x, out float y);
            float cos = (float)Math.Cos(piece.Yaw), sin = (float)Math.Sin(piece.Yaw);
            Vertex3f start = new Vertex3f(x, y, origin.z);
            Vertex3f forward = new Vertex3f(direction.x * cos + direction.y * sin, -direction.x * sin + direction.y * cos, direction.z);

            float halfX = piece.Width * 0.5f, halfY = piece.Depth * 0.5f;
            if (kind.Role == PieceRole.Roof)
            {
                if (TryClip(start, forward, -halfX - EAVE - margin, halfX + EAVE + margin, -halfY - EAVE - margin, halfY + EAVE + margin,
                    piece.BottomZ - EAVE_THICKNESS - margin, piece.TopZ + margin, out float enter, out float exit))
                    March(piece, start, forward, enter, exit, margin, isEndOnly, ref limit);
                return;
            }
            if (kind.IsRock)
            {
                if (TryClip(start, forward, -halfX - margin, halfX + margin, -halfY - margin, halfY + margin,
                    piece.BottomZ, piece.HighestZ + margin, out float enter, out float exit))
                    March(piece, start, forward, enter, exit, margin, isEndOnly, ref limit);
                return;
            }
            if (!StructureCollision.IsPassable(piece, owner))
            {
                ShortenByBox(start, forward, 0.0f, halfX, halfY, piece.BottomZ, piece.TopZ, margin, isEndOnly, ref limit);
                return;
            }

            // 뚫린 곳의 양옆과, 있으면 그 위의 인방
            float open = kind.OpeningWidth * 0.5f;
            float jambCenter = (halfX + open) * 0.5f, jambHalf = (halfX - open) * 0.5f;
            ShortenByBox(start, forward, -jambCenter, jambHalf, halfY, piece.BottomZ, piece.TopZ, margin, isEndOnly, ref limit);
            ShortenByBox(start, forward, jambCenter, jambHalf, halfY, piece.BottomZ, piece.TopZ, margin, isEndOnly, ref limit);
            float lintel = kind.IsCarrier ? WALL_LINTEL : kind == PieceKind.Gate ? GATE_LINTEL : 0.0f;
            if (lintel > 0.0f) ShortenByBox(start, forward, 0.0f, open, halfY, piece.TopZ - lintel, piece.TopZ, margin, isEndOnly, ref limit);
        }

        /// <summary>상자(가운데 centerX)에 막히는 거리로 limit 를 줄인다. 시작점을 감싼 상자는 건너뛴다.</summary>
        private static void ShortenByBox(Vertex3f start, Vertex3f forward, float centerX, float halfX, float halfY, float bottom, float top,
            float margin, bool isEndOnly, ref float limit)
        {
            if (!TryClip(start, forward, centerX - halfX - margin, centerX + halfX + margin, -halfY - margin, halfY + margin,
                bottom - margin, top + margin, out float enter, out float exit)) return;
            if (enter <= 0.0f || enter >= limit) return;

            bool isThin = Math.Max(halfX, halfY) * 2.0f < THIN;
            if ((isThin || isEndOnly) && exit + EYE_GAP < limit) return;
            limit = enter;
        }

        /// <summary>지붕이나 바위 속을 조금씩 나아가며 막히는 거리를 찾아 limit 를 줄인다. 시작점이 속에 있으면 빠져나온 뒤부터 본다.</summary>
        private static void March(Piece piece, Vertex3f start, Vertex3f forward, float enter, float exit, float margin, bool isEndOnly, ref float limit)
        {
            float from = Math.Max(enter, 0.0f), to = Math.Min(exit, limit);
            if (from >= to) return;

            float free, blocked;
            if (isEndOnly)
            {
                // 끝점이 속에 있을 때만, 끝에서 앞으로 나오며 빠져나오는 자리를 찾는다
                if (exit < limit || !IsInside(piece, start, forward, limit, margin)) return;
                blocked = limit;
                for (free = limit - STEP; free > from && IsInside(piece, start, forward, free, margin); free -= STEP) blocked = free;
                free = Math.Max(free, from);
            }
            else
            {
                free = from;
                blocked = from;
                if (enter <= 0.0f)
                    while (blocked < to && IsInside(piece, start, forward, blocked, margin)) blocked += STEP;
                for (free = blocked; blocked < to && !IsInside(piece, start, forward, blocked, margin); blocked += STEP) free = blocked;
                if (blocked >= to)
                {
                    if (!IsInside(piece, start, forward, to, margin)) return;
                    blocked = to;
                }
            }

            for (int i = 0; i < REFINE_COUNT; i++)
            {
                float middle = (free + blocked) * 0.5f;
                if (IsInside(piece, start, forward, middle, margin)) blocked = middle;
                else free = middle;
            }
            limit = Math.Min(limit, free);
        }

        /// <summary>distance 만큼 간 자리가 지붕이나 바위 속인가</summary>
        private static bool IsInside(Piece piece, Vertex3f start, Vertex3f forward, float distance, float margin)
        {
            float x = start.x + forward.x * distance, y = start.y + forward.y * distance, z = start.z + forward.z * distance;
            if (piece.Kind.IsRock)
            {
                float rock = StructureCollision.GetRockTop(piece, x, y);
                return rock != RockShape.EMPTY && z <= rock + margin;
            }

            float run = GetRoofRun(piece.Kind, x, y);
            if (run > PieceKind.KAN + EAVE) return false;

            float top = run < RIDGE ? piece.TopZ : piece.TopZ - piece.Rise + PieceMeshBuilder.GetRoofHeight(piece.Kind, run);
            float bottom = run <= PieceKind.KAN ? piece.BottomZ : top - EAVE_THICKNESS;      // 벽 안쪽은 천장까지 막힌 것으로 본다
            if (!piece.Kind.IsThatched && IsNearCorner(piece.Kind, x, y)) top += CORNER_LIFT;
            return z >= bottom - margin && z <= top + margin;
        }

        /// <summary>용마루에서 처마 쪽으로 흘러내린 수평 거리 (m). 지붕이 없는 자리이면 처마보다 먼 값을 준다</summary>
        private static float GetRoofRun(PieceKind kind, float x, float y)
        {
            const float NONE = float.MaxValue;
            float halfX = kind.Width * 0.5f;
            float acrossX = Math.Abs(x), acrossY = Math.Abs(y);

            if (kind == PieceKind.PavilionRoof) return Math.Max(acrossX, acrossY);
            if (x < -halfX) return NONE;
            if (kind == PieceKind.CornerRoof || kind == PieceKind.ThatchCorner)
            {
                // -x 쪽과 -y 쪽으로 뻗은 두 지붕 가운데 높은 것
                return y < -halfX ? NONE : Math.Min(Math.Max(acrossY, x), Math.Max(acrossX, y));
            }
            if (kind == PieceKind.HipRoof) return x < GABLE_END ? acrossY : Math.Max(acrossY, x + PieceKind.KAN - halfX);
            if (kind == PieceKind.ThatchEnd)
            {
                float length = PieceKind.KAN + EAVE;
                return Math.Max(acrossY, (x - THATCH_HIP_START) * length / (halfX + EAVE - THATCH_HIP_START));
            }
            return x > halfX ? NONE : acrossY;
        }

        /// <summary>추녀가 들리는, 처마의 모퉁이 둘레인가</summary>
        private static bool IsNearCorner(PieceKind kind, float x, float y)
        {
            if (kind == PieceKind.TileRoof) return false;
            float edgeX = kind.Width * 0.5f + EAVE - CORNER_REACH, edgeY = kind.Depth * 0.5f + EAVE - CORNER_REACH;
            if (kind == PieceKind.PavilionRoof) return Math.Abs(x) > edgeX && Math.Abs(y) > edgeY;
            return x > edgeX && (kind == PieceKind.CornerRoof ? y : Math.Abs(y)) > edgeY;
        }

        /// <summary>조각을 감싸는 원이 위에서 본 광선에 닿는가. 닿지 않는 것이 대부분이므로 회전을 구하기 전에 거른다</summary>
        private bool IsNearRay(Piece piece, Vertex3f origin, Vertex3f direction, float distance, float margin)
        {
            float dx = piece.ZoneX * _store.ZoneSize + piece.LocalX - origin.x;
            float dy = piece.ZoneY * _store.ZoneSize + piece.LocalY - origin.y;
            float flat = direction.x * direction.x + direction.y * direction.y;
            float t = flat < 1.0e-8f ? 0.0f : Math.Max(0.0f, Math.Min(distance, (dx * direction.x + dy * direction.y) / flat));
            dx -= direction.x * t;
            dy -= direction.y * t;

            float reach = piece.Radius + margin + (piece.Kind.Role == PieceRole.Roof ? EAVE * 1.5f : 0.0f);
            return dx * dx + dy * dy <= reach * reach;
        }

        /// <summary>광선이 상자 안에 있는 구간 [enter, exit]. 닿지 않으면 false.</summary>
        private static bool TryClip(Vertex3f start, Vertex3f forward, float minX, float maxX, float minY, float maxY, float minZ, float maxZ,
            out float enter, out float exit)
        {
            enter = float.MinValue;
            exit = float.MaxValue;
            return PiecePicker.ClipAxis(start.x, forward.x, minX, maxX, ref enter, ref exit)
                && PiecePicker.ClipAxis(start.y, forward.y, minY, maxY, ref enter, ref exit)
                && PiecePicker.ClipAxis(start.z, forward.z, minZ, maxZ, ref enter, ref exit)
                && exit > 0.0f;
        }
    }
}
