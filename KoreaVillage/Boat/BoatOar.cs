using OpenGL;
using System;

namespace KoreaVillage
{
    /// <summary>
    /// # 나룻배의 노 (BoatOar)
    /// 고물의 멍에에 걸린 노 하나. 손잡이를 밀고 당기면 날이 물속에서 좌우로 오간다
    ///
    /// - 사공은 손잡이의 오른쪽에 서서 배의 왼쪽을 본다. 손잡이를 밀 때 몸이 앞으로 기운다
    /// - 젓는 빠르기와 폭은 힘(`Effort`)을 서서히 따라간다
    /// </summary>
    public sealed class BoatOar
    {
        private const float SWING = 8.0f;           // 손잡이가 한쪽으로 가는 각 (도)
        private const float LEAN = 5.0f;            // 그때 몸이 기우는 각 (도)
        private const float STROKE_RATE = 0.75f;    // 1초에 젓는 횟수
        private const float EFFORT_TIME = 0.35f;    // 힘이 바뀌는 데 걸리는 시간 (초)

        internal static readonly Vertex3f PIVOT = new Vertex3f(-3.9f, 0.16f, 0.76f);        // 노가 걸린 자리 (배의 좌표)
        internal static readonly Vertex3f GRIP = new Vertex3f(1.38f, -0.16f, 0.52f);        // 손잡이의 끝 (걸린 자리에서)

        private float _phase;           // 젓는 박자 (라디안)

        /// <summary>젓는 힘 (0 ~ 1)</summary>
        public float Effort { get; private set; }

        /// <summary>손잡이가 왼쪽으로 간 각 (도)</summary>
        public float Angle => SWING * Sway;

        /// <summary>사공의 몸이 앞(손잡이 쪽)으로 기운 각 (도)</summary>
        public float Lean => LEAN * Sway;

        /// <summary>젓는 박자에서의 자리 (-1 = 끝까지 당김, 1 = 끝까지 밂). 힘이 없으면 0</summary>
        public float Sway => Effort * (float)Math.Sin(_phase);

        /// <summary>노를 젓는다. 매 프레임 부른다</summary>
        /// <param name="duration">지난 시간 (초)</param>
        /// <param name="effort">원하는 힘 (0 ~ 1)</param>
        internal void Update(float duration, float effort)
        {
            Effort += (effort - Effort) * (1.0f - (float)Math.Exp(-duration / EFFORT_TIME));
            if (Effort < 0.002f && effort <= 0.0f)
            {
                Effort = 0.0f;
                _phase = 0.0f;
                return;
            }
            _phase = (_phase + duration * STROKE_RATE * 2.0f * (float)Math.PI) % (2.0f * (float)Math.PI);
        }

        /// <summary>손잡이 위의 한 점 (배의 좌표)</summary>
        /// <param name="t">걸린 자리(0)에서 손잡이의 끝(1)까지</param>
        public Vertex3f GetHandle(float t)
        {
            double angle = Angle * Math.PI / 180.0;
            float cos = (float)Math.Cos(angle), sin = (float)Math.Sin(angle);
            float x = GRIP.x * t, y = GRIP.y * t;
            return PIVOT + new Vertex3f(x * cos - y * sin, x * sin + y * cos, GRIP.z * t);
        }

        /// <summary>노의 좌표를 배의 좌표로 옮기는 행렬</summary>
        internal Matrix4x4f GetModel() => Matrix4x4f.Translated(PIVOT.x, PIVOT.y, PIVOT.z) * Matrix4x4f.RotatedZ(Angle);
    }
}
