using OpenGL;
using System;
using System.Collections.Generic;
using Characters;

namespace KoreaVillage
{
    /// <summary>
    /// # 끌고 가는 사람의 발자취 (LeadTrail)
    /// 고삐에 끌려가는 동물이 따라갈 길. 사람이 지나온 자리를 잇는다
    ///
    /// - 곧장 갈 수 있으면 쓰지 않는다 (`Clear`). 대문이나 담 모퉁이, 다리처럼 곧장 갈 수 없을 때 지나온 길을 그대로 밟는다
    /// - 가까이 지나온 자리는 건너뛴다. 사람이 빙 돌았으면 그 고리도 함께 건너뛴다
    /// </summary>
    internal sealed class LeadTrail
    {
        private const float STEP = 0.5f;            // 자리를 남기는 간격 (m)
        private const float REACHED = 1.0f;         // 이만큼 가까우면 지나온 자리로 본다 (m)
        private const int MAX_COUNT = 64;           // 남기는 자리의 최대 수. 넘으면 오래된 것부터 버린다

        private readonly List<Vertex3f> _points = new List<Vertex3f>(MAX_COUNT + 1);     // 지나온 자리 (오래된 것부터)

        /// <summary>자취를 모두 지운다.</summary>
        public void Clear()
        {
            _points.Clear();
        }

        /// <summary>
        /// 사람의 자리를 남기고, 동물이 이미 지난 자리를 뺀다.
        /// </summary>
        /// <param name="leader">사람의 자리 (월드)</param>
        /// <param name="foot">동물의 자리 (월드)</param>
        public void Update(Vertex3f leader, Vertex3f foot)
        {
            if (_points.Count == 0 || GetDistance(_points[_points.Count - 1], leader) > STEP) _points.Add(leader);
            if (_points.Count > MAX_COUNT) _points.RemoveAt(0);

            for (int i = _points.Count - 1; i >= 0; i--)
            {
                if (GetDistance(_points[i], foot) > REACHED) continue;

                _points.RemoveRange(0, i + 1);
                break;
            }
        }

        /// <summary>다음에 갈 자리. 자취가 없으면 사람의 자리이다.</summary>
        public Vertex3f GetNext(Vertex3f leader)
        {
            return _points.Count > 0 ? _points[0] : leader;
        }

        /// <summary>자취를 따라 사람까지 가는 거리 (m)</summary>
        public float GetLength(Vertex3f foot, Vertex3f leader)
        {
            float length = 0.0f;
            Vertex3f from = foot;
            for (int i = 0; i < _points.Count; i++)
            {
                length += GetDistance(from, _points[i]);
                from = _points[i];
            }
            return length + GetDistance(from, leader);
        }

        /// <summary>자취를 따라 그만큼 나아간 자리. 사람보다 더 나아가지는 않는다.</summary>
        public Vertex3f GetAhead(Vertex3f foot, Vertex3f leader, float distance)
        {
            Vertex3f from = foot;
            for (int i = 0; i <= _points.Count; i++)
            {
                Vertex3f to = i < _points.Count ? _points[i] : leader;
                float length = GetDistance(from, to);
                if (length >= distance && length > 0.0f) return from + (to - from) * (distance / length);

                distance -= length;
                from = to;
            }
            return leader;
        }

        private static float GetDistance(Vertex3f a, Vertex3f b)
        {
            float dx = a.x - b.x;
            float dy = a.y - b.y;
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }
    }
}
