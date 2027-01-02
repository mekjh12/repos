using OpenGL;
using System;
using static Animate.SwayMath;

namespace Animate
{
    /// <summary>
    /// 몸이 나아가는 빠르기와 가속도. 흔들리는 옷이 느끼는 맞바람과 쏠림이 여기에서 나온다
    /// > 순간 이동해도 옷이 뒤집히지 않게 한계를 둔다
    /// </summary>
    internal sealed class BodyDrift
    {
        public const float MAX_AIR_SPEED = 4.5f;            // 옷이 느끼는 맞바람의 한계 (m/s)
        private const float MAX_INERTIA = 10.0f;            // 옷이 느끼는 몸의 가속도의 한계 (m/s^2)
        private const float SPEED_SMOOTH = 0.10f;           // 몸의 빠르기를 고르게 하는 시간 (초)

        private Vertex3f _place;                            // 지난 프레임의 캐릭터 자리 (월드)

        /// <summary>고르게 한 몸의 빠르기 (m/s)</summary>
        public Vertex3f Speed { get; private set; }

        /// <summary>옷이 느끼는 관성 (몸의 가속도의 반대, m/s^2)</summary>
        public Vertex3f Inertia { get; private set; }

        /// <summary>그 자리에 멈춰 선 것으로 다시 시작한다</summary>
        public void Reset(Vertex3f place)
        {
            _place = place;
            Speed = Vertex3f.Zero;
            Inertia = Vertex3f.Zero;
        }

        /// <summary>이번 프레임의 자리로 빠르기를 고친다</summary>
        /// <param name="duration">지난 시간 (초). 0 보다 커야 한다</param>
        /// <param name="place">캐릭터의 자리 (월드)</param>
        public void Update(float duration, Vertex3f place)
        {
            Vertex3f speed = Limit((place - _place) * (1.0f / duration), MAX_AIR_SPEED);
            _place = place;

            Vertex3f change = (speed - Speed) * Decay(1.0f / SPEED_SMOOTH, duration);
            Speed += change;
            Inertia = Limit(change * (-1.0f / duration), MAX_INERTIA);
        }
    }
}
