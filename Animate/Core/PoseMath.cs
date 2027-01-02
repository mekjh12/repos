using OpenGL;

namespace Animate
{
    /// <summary>
    /// 뼈의 자세를 빠르게 계산하는 함수들
    /// - 행렬은 모두 이동, 회전, 크기만 든 것(마지막 행이 0 0 0 1)으로 본다
    /// - 행렬을 복사하지 않고 메모리를 바로 읽는다
    /// > `Matrix4x4f` 는 열을 차례로 담은 float 16개이다. 번호 = 열 * 4 + 행
    /// </summary>
    internal static class PoseMath
    {
        /// <summary>result = a * b</summary>
        public static unsafe void Multiply(in Matrix4x4f a, in Matrix4x4f b, out Matrix4x4f result)
        {
            fixed (Matrix4x4f* pa = &a, pb = &b, pr = &result)
            {
                float* m = (float*)pa;
                float* n = (float*)pb;
                float* r = (float*)pr;
                float m0 = m[0], m1 = m[1], m2 = m[2], m4 = m[4], m5 = m[5], m6 = m[6], m8 = m[8], m9 = m[9], m10 = m[10];
                float m12 = m[12], m13 = m[13], m14 = m[14];

                float x = n[0], y = n[1], z = n[2];
                float r0 = m0 * x + m4 * y + m8 * z, r1 = m1 * x + m5 * y + m9 * z, r2 = m2 * x + m6 * y + m10 * z;
                x = n[4]; y = n[5]; z = n[6];
                float r4 = m0 * x + m4 * y + m8 * z, r5 = m1 * x + m5 * y + m9 * z, r6 = m2 * x + m6 * y + m10 * z;
                x = n[8]; y = n[9]; z = n[10];
                float r8 = m0 * x + m4 * y + m8 * z, r9 = m1 * x + m5 * y + m9 * z, r10 = m2 * x + m6 * y + m10 * z;
                x = n[12]; y = n[13]; z = n[14];
                r[12] = m0 * x + m4 * y + m8 * z + m12;
                r[13] = m1 * x + m5 * y + m9 * z + m13;
                r[14] = m2 * x + m6 * y + m10 * z + m14;
                r[0] = r0; r[1] = r1; r[2] = r2; r[3] = 0.0f;
                r[4] = r4; r[5] = r5; r[6] = r6; r[7] = 0.0f;
                r[8] = r8; r[9] = r9; r[10] = r10; r[11] = 0.0f;
                r[15] = 1.0f;
            }
        }

        /// <summary>두 키프레임의 자리, 회전, 크기 사이를 행렬로 만든다.</summary>
        /// <param name="from">앞 키프레임의 값 (`PoseTracks.STRIDE` 개)</param>
        /// <param name="to">뒤 키프레임의 값</param>
        /// <param name="weight">뒤 키프레임의 비율 (0 ~ 1)</param>
        /// <param name="result">로컬 변환</param>
        public static unsafe void Interpolate(float* from, float* to, float weight, out Matrix4x4f result)
        {
            const float LINEAR_DOT = 0.9995f;   // 이보다 가까운 회전은 곧은 비율로 섞는다

            float keep = 1.0f - weight, turn = weight;
            float dot = from[3] * to[3] + from[4] * to[4] + from[5] * to[5] + from[6] * to[6];
            float sign = dot < 0.0f ? -1.0f : 1.0f;
            dot *= sign;
            if (dot < LINEAR_DOT)
            {
                double angle = System.Math.Acos(dot);
                double scale = 1.0 / System.Math.Sin(angle);
                keep = (float)(System.Math.Sin(angle * (1.0f - weight)) * scale);
                turn = (float)(System.Math.Sin(angle * weight) * scale);
            }
            turn *= sign;

            float x = from[3] * keep + to[3] * turn;
            float y = from[4] * keep + to[4] * turn;
            float z = from[5] * keep + to[5] * turn;
            float w = from[6] * keep + to[6] * turn;
            float two = 2.0f / (x * x + y * y + z * z + w * w);     // 길이가 1 이 아니어도 바른 회전이 된다

            float sx = from[7] + (to[7] - from[7]) * weight;
            float sy = from[8] + (to[8] - from[8]) * weight;
            float sz = from[9] + (to[9] - from[9]) * weight;
            fixed (Matrix4x4f* pr = &result)
            {
                float* r = (float*)pr;
                r[0] = (1.0f - two * (y * y + z * z)) * sx;
                r[1] = two * (x * y + z * w) * sx;
                r[2] = two * (x * z - y * w) * sx;
                r[3] = 0.0f;
                r[4] = two * (x * y - z * w) * sy;
                r[5] = (1.0f - two * (x * x + z * z)) * sy;
                r[6] = two * (y * z + x * w) * sy;
                r[7] = 0.0f;
                r[8] = two * (x * z + y * w) * sz;
                r[9] = two * (y * z - x * w) * sz;
                r[10] = (1.0f - two * (x * x + y * y)) * sz;
                r[11] = 0.0f;
                r[12] = from[0] + (to[0] - from[0]) * weight;
                r[13] = from[1] + (to[1] - from[1]) * weight;
                r[14] = from[2] + (to[2] - from[2]) * weight;
                r[15] = 1.0f;
            }
        }
    }
}
