using OpenGL;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace ZetaExt
{
    /// <summary>
    /// float 전용 수학 유틸리티.
    /// .NET Framework / C# 7.3 환경에는 System.MathF 가 없으므로 이 클래스가 그 역할을 대신한다.
    /// </summary>
    public static class MathF
    {
        // ════════════════════════════════════════════════════════════
        //  상수
        // ════════════════════════════════════════════════════════════
        public const float Pi = 3.14159265358979f;
        public const float PI = 3.14159265358979f;
        public const float TwoPi = 6.28318530717959f;
        public const float PiOver2 = 1.57079632679490f;
        public const float PiOver4 = 0.785398163397448f;
        public const float Epsilon = 1e-6f;

        private const float DEG_TO_RAD = Pi / 180.0f;
        private const float RAD_TO_DEG = 180.0f / Pi;

        // ════════════════════════════════════════════════════════════
        //  FMA (Fused Multiply-Add)
        // ════════════════════════════════════════════════════════════

        /// <summary>
        /// x * y + z 를 중간 반올림 1회로 계산한다.
        /// float 입력의 곱(24+24=48bit)은 double(53bit)에 정확히 표현되고,
        /// +z 이후 float 로 내릴 때 2*24+2 = 50 &lt;= 53 조건을 만족하므로
        /// 하드웨어 FMA 와 비트 단위로 동일한 결과를 낸다.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float FusedMultiplyAdd(float x, float y, float z)
        {
            return (float)((double)x * y + z);
        }

        /// <summary>FusedMultiplyAdd 축약형.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Fma(float x, float y, float z)
        {
            return (float)((double)x * y + z);
        }

        // ════════════════════════════════════════════════════════════
        //  보간
        // ════════════════════════════════════════════════════════════

        /// <summary>
        /// value 가 0~1 일 때 start~end 를 선형 보간. (기존 시그니처 유지)
        /// 빠르지만 value=1 에서 end 와 정확히 일치하지 않을 수 있다.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Lerp(float start, float end, float value)
        {
            return FusedMultiplyAdd(end - start, value, start);
        }

        /// <summary>value=0/1 에서 start/end 와 정확히 일치하는 단조 보간.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float LerpPrecise(float start, float end, float value)
        {
            return (1.0f - value) * start + value * end;
        }

        /// <summary>value 를 0~1 로 clamp 한 뒤 보간.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float LerpClamped(float start, float end, float value)
        {
            return Lerp(start, end, Saturate(value));
        }

        /// <summary>a~b 사이에서 value 의 정규화 위치 [0,1] 을 구한다. (Lerp 의 역함수)</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float InverseLerp(float a, float b, float value)
        {
            return Saturate((value - a) / (b - a + Epsilon));
        }

        /// <summary>셰이더 Remap 과 동일. oMin~oMax 범위를 nMin~nMax 로 재사상.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Remap(float value, float oMin, float oMax, float nMin, float nMax)
        {
            float t = Saturate((value - oMin) / (oMax - oMin + Epsilon));
            return FusedMultiplyAdd(nMax - nMin, t, nMin);
        }

        /// <summary>Hermite 보간 (GLSL smoothstep).</summary>
        public static float SmoothStep(float edge0, float edge1, float x)
        {
            float t = Saturate((x - edge0) / (edge1 - edge0 + Epsilon));
            return t * t * (3.0f - 2.0f * t);
        }

        /// <summary>5차 Hermite (Perlin fade 커브). 1·2차 미분 연속.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float SmootherStep(float t)
        {
            return t * t * t * (t * (t * 6.0f - 15.0f) + 10.0f);
        }

        /// <summary>GLSL step. x &lt; edge 면 0, 아니면 1.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Step(float edge, float x)
        {
            return x < edge ? 0.0f : 1.0f;
        }

        // ════════════════════════════════════════════════════════════
        //  범위
        // ════════════════════════════════════════════════════════════

        /// <summary>min &lt;= value &lt;= max</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Clamp(float value, float min, float max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;   // NaN 은 그대로 통과한다
        }

        /// <summary>min &lt;= value &lt;= max</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Clamp(this int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        /// <summary>[0,1] clamp. 셰이더 saturate 와 동일.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Saturate(float value)
        {
            if (value < 0.0f) return 0.0f;
            if (value > 1.0f) return 1.0f;
            return value;
        }

        /// <summary>음수에서도 항상 [0, m) 을 반환하는 나머지. (C# % 는 음수를 반환)</summary>
        public static float Mod(float x, float m)
        {
            float r = x % m;
            return r < 0.0f ? r + m : r;
        }

        /// <summary>length 주기로 반복. [0, length)</summary>
        public static float Repeat(float t, float length)
        {
            return Clamp(t - Floor(t / length) * length, 0.0f, length);
        }

        /// <summary>0 ↔ length 사이를 왕복.</summary>
        public static float PingPong(float t, float length)
        {
            t = Repeat(t, length * 2.0f);
            return length - Math.Abs(t - length);
        }

        /// <summary>상대 오차 기준 근사 비교.</summary>
        public static bool Approximately(float a, float b, float tolerance = 1e-5f)
        {
            float diff = Math.Abs(a - b);
            if (diff <= tolerance) return true;
            return diff <= tolerance * Math.Max(Math.Abs(a), Math.Abs(b));
        }

        // ════════════════════════════════════════════════════════════
        //  기본 함수 래퍼
        // ════════════════════════════════════════════════════════════

        public static float Max(float x, float y) => x > y ? x : y;
        public static float Min(float x, float y) => x < y ? x : y;
        public static float Max(float x, float y, float z) => Math.Max(Math.Max(x, y), z);
        public static float Min(float x, float y, float z) => Math.Min(Math.Min(x, y), z);

        public static float Sqrt(float value) => (float)Math.Sqrt(value);
        public static float Pow(float x, float y) => (float)Math.Pow(x, y);
        public static float Exp(float value) => (float)Math.Exp(value);
        public static float Log(float value) => (float)Math.Log(value);
        public static float Log2(float value) => (float)(Math.Log(value) / 0.693147180559945);
        public static float Log10(float value) => (float)Math.Log10(value);

        public static float Cos(float radian) => (float)Math.Cos(radian);
        public static float Sin(float radian) => (float)Math.Sin(radian);
        public static float Tan(float radian) => (float)Math.Tan(radian);
        public static float Acos(float value) => (float)Math.Acos(Clamp(value, -1.0f, 1.0f));
        public static float Asin(float value) => (float)Math.Asin(Clamp(value, -1.0f, 1.0f));
        public static float Atan(float value) => (float)Math.Atan(value);
        public static float Atan2(float y, float x) => (float)Math.Atan2(y, x);

        public static float Floor(float value) => (float)Math.Floor(value);
        public static float Ceiling(float value) => (float)Math.Ceiling(value);
        public static float Truncate(float value) => (float)Math.Truncate(value);
        public static float Sign(float value) => value > 0.0f ? 1.0f : (value < 0.0f ? -1.0f : 0.0f);

        /// <summary>floor 가 아닌 "0 쪽으로" 가는 정수 캐스팅용. 노이즈 좌표에는 Floor 를 써야 한다.</summary>
        public static int FloorToInt(float value) => (int)Math.Floor(value);

        public static float Abs(this float value) => Math.Abs(value);

        /// <summary>소숫점 num 자리 아래를 절삭한다. (반올림 아님)</summary>
        public static float Round(this float value, int num)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return value;

            float step = 1.0f;
            for (int i = 0; i < num; i++) step *= 10.0f;

            // 기존 (int) 캐스팅은 |value*step| > int.MaxValue 에서 터진다 → Truncate 로 교체
            return (float)(Math.Truncate((double)value * step) / step);
        }

        /// <summary>
        /// 제곱근. 이름이 "제곱"처럼 보이므로 신규 코드에서는 Sqrt 를 쓸 것.
        /// </summary>
        [Obsolete("Sqrt(value) 를 사용하세요. 이름이 제곱(square)으로 오인됩니다.", false)]
        public static float Sqr(this float value) => (float)Math.Sqrt(value);

        /// <summary>제곱 (value * value).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Square(this float value) => value * value;

        // ════════════════════════════════════════════════════════════
        //  각도 변환
        // ════════════════════════════════════════════════════════════

        public static float ToRadian(this int degree) => degree * DEG_TO_RAD;
        public static float ToRadian(this float degree) => degree * DEG_TO_RAD;
        public static float ToDegree(this int radian) => radian * RAD_TO_DEG;
        public static float ToDegree(this float radian) => radian * RAD_TO_DEG;

        // ════════════════════════════════════════════════════════════
        //  Vertex 보간 / 벡터 연산
        // ════════════════════════════════════════════════════════════

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vertex2f Lerp(Vertex2f a, Vertex2f b, float t)
            => new Vertex2f(
                FusedMultiplyAdd(b.x - a.x, t, a.x),
                FusedMultiplyAdd(b.y - a.y, t, a.y));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vertex3f Lerp(Vertex3f a, Vertex3f b, float t)
            => new Vertex3f(
                FusedMultiplyAdd(b.x - a.x, t, a.x),
                FusedMultiplyAdd(b.y - a.y, t, a.y),
                FusedMultiplyAdd(b.z - a.z, t, a.z));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vertex4f Lerp(Vertex4f a, Vertex4f b, float t)
            => new Vertex4f(
                FusedMultiplyAdd(b.x - a.x, t, a.x),
                FusedMultiplyAdd(b.y - a.y, t, a.y),
                FusedMultiplyAdd(b.z - a.z, t, a.z),
                FusedMultiplyAdd(b.w - a.w, t, a.w));

        /// <summary>t 를 [0,1] 로 clamp 한 뒤 보간.</summary>
        public static Vertex3f LerpClamped(Vertex3f a, Vertex3f b, float t)
            => Lerp(a, b, Saturate(t));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Dot(Vertex3f a, Vertex3f b)
            => FusedMultiplyAdd(a.x, b.x, FusedMultiplyAdd(a.y, b.y, a.z * b.z));

        public static Vertex3f Cross(Vertex3f a, Vertex3f b)
            => new Vertex3f(
                a.y * b.z - a.z * b.y,
                a.z * b.x - a.x * b.z,
                a.x * b.y - a.y * b.x);


        public static float Distance(Vertex3f a, Vertex3f b)
            => Length(new Vertex3f(a.x - b.x, a.y - b.y, a.z - b.z));

        private static float LengthSquared(this Vertex3f v) => Dot(v, v);
        private static float Length(this Vertex3f v) => (float)Math.Sqrt(Dot(v, v));

        /// <summary>길이 0 에서도 안전한 정규화. (OpenGL.Net 의 Normalize() 는 in-place 라 이름 충돌 없음)</summary>
        public static Vertex3f SafeNormalized(this Vertex3f v, Vertex3f fallback = default(Vertex3f))
        {
            float lenSq = Dot(v, v);
            if (lenSq < 1e-20f) return fallback;
            float inv = 1.0f / (float)Math.Sqrt(lenSq);
            return new Vertex3f(v.x * inv, v.y * inv, v.z * inv);
        }

        /// <summary>각 성분을 [0,1] 로 clamp.</summary>
        public static Vertex3f Saturate(this Vertex3f v)
            => new Vertex3f(Saturate(v.x), Saturate(v.y), Saturate(v.z));

        public static List<float> ToList(this Vertex3f vector)
            => new List<float> { vector.x, vector.y, vector.z };

        // ════════════════════════════════════════════════════════════
        //  색상
        // ════════════════════════════════════════════════════════════

        /// <summary>0xRRGGBB → 정규화 Vertex3f [0,1]</summary>
        public static Vertex3f Color3f(this uint color)
        {
            byte red = (byte)(color >> 16 & 0xFF);
            byte green = (byte)(color >> 8 & 0xFF);
            byte blue = (byte)(color & 0xFF);
            return new Vertex3f(red / 255.0f, green / 255.0f, blue / 255.0f);
        }

        /// <summary>0xRRGGBB → "R,G,B" 문자열</summary>
        public static string Color3fString(this uint color)
        {
            byte red = (byte)(color >> 16 & 0xFF);
            byte green = (byte)(color >> 8 & 0xFF);
            byte blue = (byte)(color & 0xFF);
            return red + "," + green + "," + blue;
        }

        /// <summary>byte[3] (0~255) → 0xRRGGBB</summary>
        public static uint ColorUInt(this byte[] color)
        {
            if (color == null || color.Length < 3) return 0u;
            return (uint)((color[0] << 16) | (color[1] << 8) | color[2]);
        }

        /// <summary>정규화 Vertex3f [0,1] → 0xRRGGBB (Color3f 의 역변환)</summary>
        public static uint ColorUInt(this Vertex3f color)
        {
            uint r = (uint)Clamp(color.x * 255.0f + 0.5f, 0.0f, 255.0f);
            uint g = (uint)Clamp(color.y * 255.0f + 0.5f, 0.0f, 255.0f);
            uint b = (uint)Clamp(color.z * 255.0f + 0.5f, 0.0f, 255.0f);
            return (r << 16) | (g << 8) | b;
        }

        // ════════════════════════════════════════════════════════════
        //  변환
        // ════════════════════════════════════════════════════════════

        /// <summary>
        /// 주의: true → 0x00, false → 0x01 로 반전되어 있다. (기존 동작 유지)
        /// 통상적인 변환이 필요하면 ToFlag() 를 쓸 것.
        /// </summary>
        public static byte ToByte(this bool boolean) => boolean ? (byte)0x00 : (byte)0x01;

        /// <summary>true → 1, false → 0</summary>
        public static byte ToFlag(this bool boolean) => boolean ? (byte)0x01 : (byte)0x00;

        public static byte ToByte(this ushort value) => Convert.ToByte(value);

        /// <summary>[0,1] float → byte [0,255] (반올림)</summary>
        public static byte ToByteNormalized(this float value)
            => (byte)(Saturate(value) * 255.0f + 0.5f);
    }
}