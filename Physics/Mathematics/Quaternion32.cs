using OpenGL;
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ZetaExt;

namespace Physics.Mathematics
{
    /// <summary>
    /// # 사원수 (Quaternion32)
    /// 물리 엔진 전용 32비트 사원수(쿼터니언) 구조체
    ///
    /// ## 특징
    /// - 값 형식이므로 연산할 때 힙 할당이 없다
    /// - 메모리 배치는 (x, y, z, w) 16바이트로 GLSL `vec4` 와 같아 GPU 인스턴스 데이터로 그대로 올릴 수 있다
    /// - 회전행렬 규약은 `ZetaExt.Quaternion4.ToMatrixt4x4f` 와 같다
    ///
    /// ## 속성 한눈에 보기
    /// | 이름 | 설명 |
    /// |---|---|
    /// | `x` / `y` / `z` | 벡터부 i, j, k 성분 |
    /// | `w` | 실수부 |
    /// | `Identity` | 항등 사원수 (회전 없음) |
    /// | `LengthSquared` / `Length` | 크기의 제곱 / 크기 |
    /// | `Conjugated` | 켤레 사원수 (단위 사원수에서는 역회전) |
    /// | `Normalized` | 정규화한 복사본 |
    ///
    /// ---
    /// ! 값 형식이므로 속성으로 읽으면 복사본이다
    ///   - 고칠 때는 복사 -> 수정 -> 다시 대입
    /// </summary>
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct Quaternion32 : IEquatable<Quaternion32>
    {
        const float NORMALIZE_EPSILON = 1e-12f;   // 이보다 크기의 제곱이 작으면 정규화 대신 항등으로 되돌린다

        public float x;   // 벡터부 i 성분
        public float y;   // 벡터부 j 성분
        public float z;   // 벡터부 k 성분
        public float w;   // 실수부

        /// <summary>항등 사원수(회전 없음). 매번 새 값을 반환하므로 공유 객체가 오염될 일이 없다.</summary>
        public static Quaternion32 Identity => new Quaternion32(0.0f, 0.0f, 0.0f, 1.0f);

        /// <summary>크기의 제곱</summary>
        public float LengthSquared => x * x + y * y + z * z + w * w;

        /// <summary>크기</summary>
        public float Length => (float)Math.Sqrt(LengthSquared);

        /// <summary>켤레 사원수. 단위 사원수에서는 역회전과 같다.</summary>
        public Quaternion32 Conjugated => new Quaternion32(-x, -y, -z, w);

        /// <summary>정규화한 복사본</summary>
        public Quaternion32 Normalized
        {
            get
            {
                Quaternion32 q = this;
                q.Normalize();
                return q;
            }
        }

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="x">벡터부 i 성분</param>
        /// <param name="y">벡터부 j 성분</param>
        /// <param name="z">벡터부 k 성분</param>
        /// <param name="w">실수부</param>
        public Quaternion32(float x, float y, float z, float w)
        {
            this.x = x;
            this.y = y;
            this.z = z;
            this.w = w;
        }

        /// <summary>
        /// 단위 사원수로 정규화한다. 크기가 0에 가까우면 예외 대신 항등으로 되돌린다.
        /// </summary>
        public void Normalize()
        {
            float lengthSquared = LengthSquared;
            if (lengthSquared < NORMALIZE_EPSILON)
            {
                x = 0.0f;
                y = 0.0f;
                z = 0.0f;
                w = 1.0f;
                return;
            }

            float inverse = 1.0f / (float)Math.Sqrt(lengthSquared);
            x *= inverse;
            y *= inverse;
            z *= inverse;
            w *= inverse;
        }

        /// <summary>
        /// 각속도로 자세를 제자리에서 적분한다. q = q + scale/2 · (vector, 0) · q
        /// - 강체 적분에서는 vector = 각속도, scale = 시간 간격으로 호출한다
        /// ! 호출 후 `Normalize` 가 필요하다
        /// </summary>
        /// <param name="vector">월드 공간 각속도 벡터</param>
        /// <param name="scale">곱할 값(보통 시간 간격)</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void AddScaledVector(Vertex3f vector, float scale)
        {
            float half = scale * 0.5f;
            float vx = vector.x * half;
            float vy = vector.y * half;
            float vz = vector.z * half;

            // (v, 0) · (q.xyz, q.w) 해밀턴 곱을 원래 값으로 계산한 뒤 더한다.
            float qx = x, qy = y, qz = z, qw = w;
            x += vx * qw + (vy * qz - vz * qy);
            y += vy * qw + (vz * qx - vx * qz);
            z += vz * qw + (vx * qy - vy * qx);
            w -= vx * qx + vy * qy + vz * qz;
        }

        /// <summary>
        /// 벡터를 이 사원수로 회전한다. (단위 사원수 가정)
        /// </summary>
        /// <param name="v">회전할 벡터</param>
        /// <returns>회전된 벡터</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Vertex3f Rotate(Vertex3f v)
        {
            // t = 2(u × v), v' = v + w·t + u × t
            float tx = 2.0f * (y * v.z - z * v.y);
            float ty = 2.0f * (z * v.x - x * v.z);
            float tz = 2.0f * (x * v.y - y * v.x);

            return new Vertex3f(
                v.x + w * tx + (y * tz - z * ty),
                v.y + w * ty + (z * tx - x * tz),
                v.z + w * tz + (x * ty - y * tx));
        }

        /// <summary>
        /// 3x3 회전행렬로 변환한다. 인덱스는 [열, 행]이며 `ToMatrix4x4f` 의 회전부와 같다.
        /// </summary>
        public Matrix3x3f ToMatrix3x3f()
        {
            Matrix3x3f m = default(Matrix3x3f);

            m[0, 0] = 1.0f - 2.0f * (y * y + z * z);
            m[1, 0] = 2.0f * (x * y - w * z);
            m[2, 0] = 2.0f * (x * z + w * y);

            m[0, 1] = 2.0f * (x * y + w * z);
            m[1, 1] = 1.0f - 2.0f * (x * x + z * z);
            m[2, 1] = 2.0f * (y * z - w * x);

            m[0, 2] = 2.0f * (x * z - w * y);
            m[1, 2] = 2.0f * (y * z + w * x);
            m[2, 2] = 1.0f - 2.0f * (x * x + y * y);

            return m;
        }

        /// <summary>
        /// 회전과 위치로 월드 변환행렬을 만든다.
        /// - `ZetaExt.Quaternion4.ToMatrixt4x4f(position)` 와 같은 식이다
        /// </summary>
        /// <param name="position">월드 위치</param>
        public Matrix4x4f ToMatrix4x4f(Vertex3f position)
        {
            Matrix4x4f m = Matrix4x4f.Identity;

            m[0, 0] = 1.0f - 2.0f * (y * y + z * z);
            m[1, 0] = 2.0f * (x * y - w * z);
            m[2, 0] = 2.0f * (x * z + w * y);
            m[3, 0] = position.x;

            m[0, 1] = 2.0f * (x * y + w * z);
            m[1, 1] = 1.0f - 2.0f * (x * x + z * z);
            m[2, 1] = 2.0f * (y * z - w * x);
            m[3, 1] = position.y;

            m[0, 2] = 2.0f * (x * z - w * y);
            m[1, 2] = 2.0f * (y * z + w * x);
            m[2, 2] = 1.0f - 2.0f * (x * x + y * y);
            m[3, 2] = position.z;

            return m;
        }

        /// <summary>
        /// `ZetaExt.Quaternion4` 로 변환한다.
        /// ! 클래스이므로 힙 할당이 생긴다. 외부 코드와의 경계에서만 쓴다
        /// </summary>
        public Quaternion4 ToQuaternion4()
        {
            return new Quaternion4(x, y, z, w);
        }

        /// <summary>
        /// 성분이 모두 같은지 비교한다.
        /// </summary>
        public bool Equals(Quaternion32 other)
        {
            return x == other.x && y == other.y && z == other.z && w == other.w;
        }

        /// <summary>
        /// 성분이 모두 같은지 비교한다.
        /// ! `object` 인자이므로 박싱이 생긴다
        /// </summary>
        public override bool Equals(object obj)
        {
            return obj is Quaternion32 other && Equals(other);
        }

        /// <summary>
        /// 해시 코드
        /// </summary>
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = x.GetHashCode();
                hash = (hash * 397) ^ y.GetHashCode();
                hash = (hash * 397) ^ z.GetHashCode();
                hash = (hash * 397) ^ w.GetHashCode();
                return hash;
            }
        }

        /// <summary>
        /// 텍스트로 출력한다.
        /// </summary>
        public override string ToString()
        {
            return $"({x:F4}, {y:F4}, {z:F4}, {w:F4})";
        }

        /// <summary>
        /// 회전축과 각도로 사원수를 만든다.
        /// </summary>
        /// <param name="axis">회전축(정규화하지 않아도 된다)</param>
        /// <param name="radians">회전각(라디안)</param>
        public static Quaternion32 FromAxisAngle(Vertex3f axis, float radians)
        {
            float lengthSquared = axis.x * axis.x + axis.y * axis.y + axis.z * axis.z;
            if (lengthSquared < NORMALIZE_EPSILON) return Identity;

            float half = radians * 0.5f;
            float s = (float)Math.Sin(half) / (float)Math.Sqrt(lengthSquared);
            return new Quaternion32(axis.x * s, axis.y * s, axis.z * s, (float)Math.Cos(half));
        }

        /// <summary>
        /// 3x3 회전행렬(인덱스 [열, 행])에서 사원수를 만든다.
        /// - 대각합의 부호와 가장 큰 대각 성분으로 분기하여 어떤 회전에서도 0으로 나누지 않는다
        /// </summary>
        /// <param name="m">회전행렬</param>
        public static Quaternion32 FromMatrix3x3f(Matrix3x3f m)
        {
            // mRC = m[C, R] (행 R, 열 C)
            float m00 = m[0, 0], m01 = m[1, 0], m02 = m[2, 0];
            float m10 = m[0, 1], m11 = m[1, 1], m12 = m[2, 1];
            float m20 = m[0, 2], m21 = m[1, 2], m22 = m[2, 2];

            float trace = m00 + m11 + m22;
            Quaternion32 q;

            if (trace > 0.0f)
            {
                float s = (float)Math.Sqrt(trace + 1.0f) * 2.0f;
                q = new Quaternion32((m21 - m12) / s, (m02 - m20) / s, (m10 - m01) / s, 0.25f * s);
            }
            else if (m00 > m11 && m00 > m22)
            {
                float s = (float)Math.Sqrt(1.0f + m00 - m11 - m22) * 2.0f;
                q = new Quaternion32(0.25f * s, (m01 + m10) / s, (m02 + m20) / s, (m21 - m12) / s);
            }
            else if (m11 > m22)
            {
                float s = (float)Math.Sqrt(1.0f + m11 - m00 - m22) * 2.0f;
                q = new Quaternion32((m01 + m10) / s, 0.25f * s, (m12 + m21) / s, (m02 - m20) / s);
            }
            else
            {
                float s = (float)Math.Sqrt(1.0f + m22 - m00 - m11) * 2.0f;
                q = new Quaternion32((m02 + m20) / s, (m12 + m21) / s, 0.25f * s, (m10 - m01) / s);
            }

            q.Normalize();
            return q;
        }

        /// <summary>
        /// `ZetaExt.Quaternion4` 에서 만든다. 외부 코드와의 경계에서만 쓴다.
        /// </summary>
        public static Quaternion32 FromQuaternion4(Quaternion4 q)
        {
            return new Quaternion32(q.X, q.Y, q.Z, q.W);
        }

        /// <summary>
        /// 해밀턴 곱. `a * b` 는 b를 먼저 적용한 뒤 a를 적용하는 회전이다.
        /// - `ZetaExt.Quaternion4` 의 `*` 연산자와 같은 식
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Quaternion32 operator *(Quaternion32 a, Quaternion32 b)
        {
            return new Quaternion32(
                a.w * b.x + a.x * b.w + (a.y * b.z - a.z * b.y),
                a.w * b.y + a.y * b.w + (a.z * b.x - a.x * b.z),
                a.w * b.z + a.z * b.w + (a.x * b.y - a.y * b.x),
                a.w * b.w - (a.x * b.x + a.y * b.y + a.z * b.z));
        }
    }
}