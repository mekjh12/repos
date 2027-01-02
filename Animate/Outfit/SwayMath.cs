using OpenGL;
using System;
using System.Runtime.CompilerServices;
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
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vertex3f Mix(Vertex3f from, Vertex3f to, float weight) => from + (to - from) * weight;

        /// <summary>점을 변환한다</summary>
        public static unsafe Vertex3f Transform(in Matrix4x4f matrix, Vertex3f p)
        {
            fixed (Matrix4x4f* pointer = &matrix)
            {
                float* m = (float*)pointer;
                return new Vertex3f(
                    m[0] * p.x + m[4] * p.y + m[8] * p.z + m[12],
                    m[1] * p.x + m[5] * p.y + m[9] * p.z + m[13],
                    m[2] * p.x + m[6] * p.y + m[10] * p.z + m[14]);
            }
        }

        /// <summary>방향을 변환한다 (자리는 더하지 않는다)</summary>
        public static unsafe Vertex3f Rotate(in Matrix4x4f matrix, Vertex3f v)
        {
            fixed (Matrix4x4f* pointer = &matrix)
            {
                float* m = (float*)pointer;
                return new Vertex3f(
                    m[0] * v.x + m[4] * v.y + m[8] * v.z,
                    m[1] * v.x + m[5] * v.y + m[9] * v.z,
                    m[2] * v.x + m[6] * v.y + m[10] * v.z);
            }
        }

        /// <summary>단위 길이로 만든다. 너무 짧으면 그대로 돌려준다</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vertex3f Unit(Vertex3f v)
        {
            float length = v.Length();
            return length > TINY ? v * (1.0f / length) : v;
        }

        /// <summary>길이를 `max` 까지로 줄인다</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vertex3f Limit(Vertex3f v, float max)
        {
            float length = v.Length();
            return length > max ? v * (max / length) : v;
        }
    }
}
