using OpenGL;
using System;
using System.Collections.Generic;

namespace Structures
{
    /// <summary>
    /// # 겨눈 조각 찾기 (PiecePicker)
    /// 광선이 처음 닿는 조각을 찾는다. 지우기에 쓴다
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
        /// 광선이 처음 닿는 조각을 찾는다.
        /// </summary>
        /// <param name="origin">시작점 (월드)</param>
        /// <param name="direction">방향 (길이 1)</param>
        /// <param name="maxDistance">살피는 거리 (m)</param>
        /// <returns>닿은 조각. 없으면 null</returns>
        public Piece Pick(Vertex3f origin, Vertex3f direction, float maxDistance)
        {
            float halfX = direction.x * maxDistance * 0.5f;
            float halfY = direction.y * maxDistance * 0.5f;
            _store.CollectNear(origin.x + halfX, origin.y + halfY, Math.Abs(halfX), Math.Abs(halfY), _near);

            Piece best = null;
            float bestDistance = maxDistance;
            for (int i = 0; i < _near.Count; i++)
            {
                if (!TryHit(_near[i], origin, direction, out float distance) || distance >= bestDistance) continue;

                float? ground = _heightQuery(origin.x + direction.x * distance, origin.y + direction.y * distance);
                if (ground.HasValue && origin.z + direction.z * distance < ground.Value - GROUND_TOLERANCE) continue;

                best = _near[i];
                bestDistance = distance;
            }
            return best;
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
            if (!ClipAxis(x, dirX, -piece.Kind.Width * 0.5f, piece.Kind.Width * 0.5f, ref enter, ref exit)) return false;
            if (!ClipAxis(y, dirY, -piece.Kind.Depth * 0.5f, piece.Kind.Depth * 0.5f, ref enter, ref exit)) return false;
            if (!ClipAxis(origin.z, direction.z, piece.BottomZ, piece.TopZ, ref enter, ref exit)) return false;

            distance = enter;
            return enter > 0.0f;
        }

        /// <summary>한 축에서 광선이 [min, max] 안에 있는 구간으로 [enter, exit] 를 좁힌다. 남는 구간이 없으면 false.</summary>
        private static bool ClipAxis(float start, float direction, float min, float max, ref float enter, ref float exit)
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