using OpenGL;
using System;
using ZetaExt;

namespace Foliage.LSystem
{
    /// <summary>
    /// Vertex3f 확장 메서드.
    /// Cross, Norm, Rotate, Concatenate 등 L-System 터틀 연산에 필요한 메서드를 제공한다.
    /// </summary>
    public static class Vertex3fExtensions
    {
        // ----------------------------------------------------------------
        // 벡터 연산
        // ----------------------------------------------------------------

        /// <summary>외적 (Cross Product)</summary>
        public static Vertex3f Cross(this Vertex3f a, Vertex3f b)
        {
            return new Vertex3f(
                a.y * b.z - a.z * b.y,
                a.z * b.x - a.x * b.z,
                a.x * b.y - a.y * b.x
            );
        }

        /// <summary>벡터 길이 (Magnitude)</summary>
        public static float Norm(this Vertex3f v)
        {
            return (float)Math.Sqrt(v.x * v.x + v.y * v.y + v.z * v.z);
        }

        /// <summary>정규화된 벡터 반환</summary>
        public static Vertex3f Normalize(this Vertex3f v)
        {
            float n = v.Norm();
            if (n < 1e-7f) return Vertex3f.UnitZ;
            return new Vertex3f(v.x / n, v.y / n, v.z / n);
        }

        // ----------------------------------------------------------------
        // 회전
        // ----------------------------------------------------------------

        /// <summary>
        /// 현재 벡터를 axis 축으로 angleDeg도 회전시킨 쿼터니온을 반환한다.
        /// pose.Quaternion = up.Rotate(angle).Concatenate(pose.Quaternion) 패턴에서 사용.
        /// </summary>
        public static Quaternion4 Rotate(this Vertex3f axis, float angleDeg)
        {
            float rad = angleDeg * (float)Math.PI / 180.0f;
            float half = rad * 0.5f;
            float s = (float)Math.Sin(half);
            Vertex3f n = axis.Normalized;
            return new Quaternion4(
                (double)(n.x * s),
                (double)(n.y * s),
                (double)(n.z * s),
                (double)Math.Cos(half)
            );
        }

        /// <summary>
        /// point를 현재 벡터(axis) 축 주위로 angleDeg도 회전시킨 새 벡터를 반환한다.
        /// point의 길이는 보존된다.
        /// 예) Vertex3f.UnitZ.Rotate(Vertex3f.UnitX * r, theta) → XY 평면의 반지름 r 원
        /// </summary>
        public static Vertex3f Rotate(this Vertex3f axis, Vertex3f point, float angleDeg)
        {
            float rad = angleDeg * (float)Math.PI / 180.0f;
            float c = (float)Math.Cos(rad);
            float s = (float)Math.Sin(rad);
            Vertex3f n = axis.Normalized;

            // Rodrigues' rotation formula
            float dot = n.x * point.x + n.y * point.y + n.z * point.z;
            Vertex3f cross = n.Cross(point);

            return new Vertex3f(
                point.x * c + cross.x * s + n.x * dot * (1 - c),
                point.y * c + cross.y * s + n.y * dot * (1 - c),
                point.z * c + cross.z * s + n.z * dot * (1 - c)
            );
        }

        // ----------------------------------------------------------------
        // 쿼터니온 합성
        // ----------------------------------------------------------------

        /// <summary>
        /// 쿼터니온을 합성한다 (q * other).
        /// pose.Quaternion = up.Rotate(angle).Concatenate(pose.Quaternion) 패턴에서 사용.
        /// </summary>
        public static Quaternion4 Concatenate(this Quaternion4 q, Quaternion4 other)
        {
            double x = q.W * other.X + q.X * other.W + q.Y * other.Z - q.Z * other.Y;
            double y = q.W * other.Y - q.X * other.Z + q.Y * other.W + q.Z * other.X;
            double z = q.W * other.Z + q.X * other.Y - q.Y * other.X + q.Z * other.W;
            double w = q.W * other.W - q.X * other.X - q.Y * other.Y - q.Z * other.Z;
            return new Quaternion4(x, y, z, w);
        }

        // ----------------------------------------------------------------
        // TNB → Quaternion4
        // ----------------------------------------------------------------

        /// <summary>
        /// Tangent/Normal/Binormal 벡터로부터 Quaternion4를 생성한다.
        /// Matrix3x3f.Identity.ToQuaternionFromTNB(L, U, H) 패턴에서 사용.
        /// </summary>
        public static Quaternion4 ToQuaternionFromTNB(this Matrix3x3f _, Vertex3f tangent, Vertex3f normal, Vertex3f binormal)
        {
            // 회전 행렬 → 쿼터니온 (Shepperd method)
            float m00 = tangent.x, m01 = tangent.y, m02 = tangent.z;
            float m10 = normal.x, m11 = normal.y, m12 = normal.z;
            float m20 = binormal.x, m21 = binormal.y, m22 = binormal.z;

            float trace = m00 + m11 + m22;
            double x, y, z, w;

            if (trace > 0)
            {
                float s = 0.5f / (float)Math.Sqrt(trace + 1.0f);
                w = 0.25 / s;
                x = (m21 - m12) * s;
                y = (m02 - m20) * s;
                z = (m10 - m01) * s;
            }
            else if (m00 > m11 && m00 > m22)
            {
                float s = 2.0f * (float)Math.Sqrt(1.0f + m00 - m11 - m22);
                w = (m21 - m12) / s;
                x = 0.25 * s;
                y = (m01 + m10) / s;
                z = (m02 + m20) / s;
            }
            else if (m11 > m22)
            {
                float s = 2.0f * (float)Math.Sqrt(1.0f + m11 - m00 - m22);
                w = (m02 - m20) / s;
                x = (m01 + m10) / s;
                y = 0.25 * s;
                z = (m12 + m21) / s;
            }
            else
            {
                float s = 2.0f * (float)Math.Sqrt(1.0f + m22 - m00 - m11);
                w = (m10 - m01) / s;
                x = (m02 + m20) / s;
                y = (m12 + m21) / s;
                z = 0.25 * s;
            }

            return new Quaternion4(x, y, z, w);
        }
    }
}