using OpenGL;
using System;
using System.Collections.Generic;

namespace Structures
{
    /// <summary>
    /// # 겨눈 조각 찾기 (PiecePicker)
    /// 광선이 처음 닿는 조각이나 건물을 찾는다. 지우기와 도면 저장에 쓴다
    ///
    /// - 조각을 윗면에서 기초 바닥까지의 상자로 본다. 문의 뚫린 곳과 처마 밑도 상자 안이다
    /// - 시작점을 감싼 조각은 건너뛴다 (문 안이나 처마 밑에 서 있을 때)
    /// - 닿은 곳이 땅속이면 건너뛴다. 땅을 겨눴을 때 그 뒤의 묻힌 기초가 잡히지 않게 하려는 것이다
    /// </summary>
    public sealed class PiecePicker
    {
        private const float GROUND_TOLERANCE = 0.05f;    // 닿은 곳이 땅보다 이만큼 낮아도 땅 위로 본다 (m)

        private readonly StructureStore _store;                         // 구조물 저장소
        private readonly Func<float, float, float?> _heightQuery;       // 월드 (x, y) 의 지형 높이 (없으면 null)
        private readonly List<Piece> _near = new List<Piece>(64);       // 광선 둘레의 조각 (재사용)
        private readonly List<Building> _nearBuildings = new List<Building>();  // 광선 둘레의 건물 (재사용)

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="store">구조물 저장소</param>
        /// <param name="heightQuery">월드 (x, y) 의 지형 높이. 없으면 null 을 돌려준다</param>
        public PiecePicker(StructureStore store, Func<float, float, float?> heightQuery)
        {
            if (store == null) throw new ArgumentNullException(nameof(store));
            if (heightQuery == null) throw new ArgumentNullException(nameof(heightQuery));

            _store = store;
            _heightQuery = heightQuery;
        }

        /// <summary>
        /// 광선이 처음 닿는 것을 찾는다. 건물이 더 가까우면 그 뒤의 조각은 잡히지 않는다.
        /// </summary>
        /// <param name="origin">시작점 (월드)</param>
        /// <param name="direction">방향 (길이 1)</param>
        /// <param name="maxDistance">살피는 거리 (m)</param>
        /// <param name="building">처음 닿은 것이 건물이면 그 건물. 아니면 null</param>
        /// <returns>처음 닿은 것이 조각이면 그 조각. 아니면 null</returns>
        public Piece Pick(Vertex3f origin, Vertex3f direction, float maxDistance, out Building building)
        {
            building = null;
            float bestDistance = maxDistance;
            Piece best = FindNearest(origin, direction, maxDistance, ref bestDistance);

            float halfX = direction.x * maxDistance * 0.5f;
            float halfY = direction.y * maxDistance * 0.5f;
            _store.CollectBuildingsNear(origin.x + halfX, origin.y + halfY, Math.Abs(halfX), Math.Abs(halfY), _nearBuildings);
            for (int i = 0; i < _nearBuildings.Count; i++)
            {
                // 광선을 도면 좌표로 옮겨 도면의 부재에서 찾는다
                Building candidate = _nearBuildings[i];
                candidate.ToBlueprintSpace(origin.x, origin.y, _store.ZoneSize, out float x, out float y);
                float dirX = direction.x;
                float dirY = direction.y;
                candidate.RotateToBlueprint(ref dirX, ref dirY);

                float distance = bestDistance;
                if (candidate.Blueprint.Picker.FindNearest(new Vertex3f(x, y, origin.z - candidate.BaseZ), new Vertex3f(dirX, dirY, direction.z),
                    maxDistance, ref distance) == null) continue;
                if (IsUnderground(origin, direction, distance)) continue;

                best = null;
                building = candidate;
                bestDistance = distance;
            }
            return best;
        }

        /// <summary>광선이 `bestDistance` 보다 가까이에서 닿는 조각 가운데 가장 가까운 것. 있으면 bestDistance 를 그 거리로 바꾼다. 없으면 null.</summary>
        private Piece FindNearest(Vertex3f origin, Vertex3f direction, float maxDistance, ref float bestDistance)
        {
            float halfX = direction.x * maxDistance * 0.5f;
            float halfY = direction.y * maxDistance * 0.5f;
            _store.CollectSolid(origin.x + halfX, origin.y + halfY, Math.Abs(halfX), Math.Abs(halfY), _near);

            Piece best = null;
            for (int i = 0; i < _near.Count; i++)
            {
                if (!TryHit(_near[i], origin, direction, out float distance) || distance >= bestDistance) continue;
                if (IsUnderground(origin, direction, distance)) continue;

                best = _near[i];
                bestDistance = distance;
            }
            return best;
        }

        /// <summary>광선이 distance 만큼 간 곳이 땅속인가</summary>
        private bool IsUnderground(Vertex3f origin, Vertex3f direction, float distance)
        {
            float? ground = _heightQuery(origin.x + direction.x * distance, origin.y + direction.y * distance);
            return ground.HasValue && origin.z + direction.z * distance < ground.Value - GROUND_TOLERANCE;
        }

        /// <summary>광선이 조각의 상자에 들어가는 거리를 구한다. 닿지 않거나 시작점이 상자 안이면 false.</summary>
        private bool TryHit(Piece piece, Vertex3f origin, Vertex3f direction, out float distance)
        {
            _store.ToPieceSpace(piece, origin.x, origin.y, out float x, out float y);
            float cos = (float)Math.Cos(piece.Yaw);
            float sin = (float)Math.Sin(piece.Yaw);
            float dirX = direction.x * cos + direction.y * sin;
            float dirY = -direction.x * sin + direction.y * cos;

            float enter = float.MinValue;
            float exit = float.MaxValue;
            distance = 0.0f;
            if (!ClipAxis(x, dirX, -piece.Width * 0.5f, piece.Width * 0.5f, ref enter, ref exit)) return false;
            if (!ClipAxis(y, dirY, -piece.Depth * 0.5f, piece.Depth * 0.5f, ref enter, ref exit)) return false;
            if (!ClipAxis(origin.z, direction.z, piece.BottomZ, piece.HighestZ, ref enter, ref exit)) return false;

            distance = enter;
            return piece.Kind.IsRock ? TryHitRock(piece, x, y, origin.z, dirX, dirY, direction.z, Math.Max(enter, 0.0f), exit, out distance) : enter > 0.0f;
        }

        /// <summary>상자 안을 조금씩 나아가며 바위의 겉면을 찾는다. 상자의 빈 모퉁이만 지나가면 false.</summary>
        private static bool TryHitRock(Piece rock, float x, float y, float z, float dirX, float dirY, float dirZ, float from, float to, out float distance)
        {
            const float STEP = 0.05f;      // 나아가는 거리 (m)
            RockShape shape = RockShape.Of(rock.Kind);
            for (distance = from; distance <= to; distance += STEP)
            {
                float px = x + dirX * distance, py = y + dirY * distance;
                float height = shape.GetHeight(px / rock.Scale, py / rock.Scale);
                if (height != RockShape.EMPTY && z + dirZ * distance <= rock.TopZ + height * rock.Scale + rock.GetTiltHeight(px, py)) return true;
            }
            return false;
        }

        /// <summary>한 축에서 광선이 [min, max] 안에 있는 구간으로 [enter, exit] 를 좁힌다. 남는 구간이 없으면 false.</summary>
        internal static bool ClipAxis(float start, float direction, float min, float max, ref float enter, ref float exit)
        {
            const float PARALLEL = 1.0e-6f;    // 이보다 작으면 축과 나란한 것으로 본다

            if (Math.Abs(direction) < PARALLEL) return start >= min && start <= max;

            float a = (min - start) / direction;
            float b = (max - start) / direction;
            enter = Math.Max(enter, Math.Min(a, b));
            exit = Math.Min(exit, Math.Max(a, b));
            return enter <= exit;
        }
    }
}