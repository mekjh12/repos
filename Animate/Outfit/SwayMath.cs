using OpenGL;
using System;
using ZetaExt;

namespace Animate
{
    /// <summary>
    /// 흔들리는 옷(`HemSway`, `TrailSway`)이 함께 쓰는 셈
    /// </summary>
    internal static class SwayMath
    {
        public const float TINY = 1.0e-5f;      // 이보다 짧으면 방향이 없다고 본다

        /// <summary>1초에 `rate` 로 다가갈 때 `time` 동안 다가가는 비율 (0 ~ 1)</summary>
        public static float Decay(float rate, float time) => 1.0f - (float)Math.Exp(-rate * time);

        /// <summary>두 점의 사이. `weight` 가 0 이면 `from`, 1 이면 `to` 이다</summary>
        public static Vertex3f Mix(Vertex3f from, Vertex3f to, float weight) => from + (to - from) * weight;

        /// <summary>점을 변환한다</summary>
        public static Vertex3f Transform(Matrix4x4f m, Vertex3f p) => Rotate(m, p) + m.Position;

        /// <summary>방향을 변환한다 (자리는 더하지 않는다)</summary>
        public static Vertex3f Rotate(Matrix4x4f m, Vertex3f v)
        {
            return new Vertex3f(
                m[0, 0] * v.x + m[1, 0] * v.y + m[2, 0] * v.z,
                m[0, 1] * v.x + m[1, 1] * v.y + m[2, 1] * v.z,
                m[0, 2] * v.x + m[1, 2] * v.y + m[2, 2] * v.z);
        }

        /// <summary>단위 길이로 만든다. 너무 짧으면 그대로 돌려준다</summary>
        public static Vertex3f Unit(Vertex3f v)
        {
            float length = v.Length();
            return length > TINY ? v * (1.0f / length) : v;
        }

        /// <summary>길이를 `max` 까지로 줄인다</summary>
        public static Vertex3f Limit(Vertex3f v, float max)
        {
            float length = v.Length();
            return length > max ? v * (max / length) : v;
        }
    }
}
