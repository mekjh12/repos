using System;

namespace UiText2
{
    /// <summary>
    /// 숫자·문자열을 char[] 에 직접 기록하는 무할당 포맷 유틸.
    /// 모든 함수는 (버퍼, 기록 시작 위치, 값)을 받아 기록 후의 위치를 반환한다.
    /// 버퍼 끝을 넘는 부분은 기록하지 않고 잘라낸다. (예외 없음)
    /// </summary>
    public static class UiFormat
    {
        // ── 상수 ─────────────────────────────────────────────────────
        public const int MAX_INT_DIGITS = 11;   // "-2147483648" 의 길이
        public const int MAX_DECIMALS = 6;      // WriteFloat 소수 자릿수 상한

        private const double FLOAT_OVERFLOW = 1e15;   // 소수 자릿수만큼 곱한 값이 이 이상이면 "Ovf" 로 기록

        // ── 멤버변수 ─────────────────────────────────────────────────
        private static readonly long[] POW10 = { 1L, 10L, 100L, 1000L, 10000L, 100000L, 1000000L };   // 10^0 ~ 10^MAX_DECIMALS

        // ── 공개함수 ─────────────────────────────────────────────────

        /// <summary>정수를 기록한다. (int.ToString 할당 회피)</summary>
        public static int WriteInt(char[] buf, int pos, int value)
        {
            if (buf == null) return pos;

            long v = value;   // int.MinValue 의 부호 반전 오버플로를 피하려고 long 으로 처리
            if (v < 0)
            {
                pos = WriteChar(buf, pos, '-');
                v = -v;
            }
            return WriteLong(buf, pos, v);
        }

        /// <summary>
        /// 실수를 소수 decimals 자리까지 반올림해 기록한다. (0 ~ MAX_DECIMALS)
        /// NaN 은 "NaN", 무한대는 "Inf" / "-Inf", 너무 큰 값은 "Ovf" 로 기록한다.
        /// 반올림 결과가 0 이면 부호를 붙이지 않는다. ("-0.00" 방지)
        /// </summary>
        public static int WriteFloat(char[] buf, int pos, float value, int decimals)
        {
            if (buf == null) return pos;

            if (float.IsNaN(value)) return WriteString(buf, pos, "NaN");
            if (float.IsPositiveInfinity(value)) return WriteString(buf, pos, "Inf");
            if (float.IsNegativeInfinity(value)) return WriteString(buf, pos, "-Inf");

            if (decimals < 0) decimals = 0;
            else if (decimals > MAX_DECIMALS) decimals = MAX_DECIMALS;

            long scale = POW10[decimals];
            double scaled = Math.Abs((double)value) * scale;
            if (scaled >= FLOAT_OVERFLOW) return WriteString(buf, pos, "Ovf");

            long rounded = (long)(scaled + 0.5);

            if (value < 0f && rounded != 0) pos = WriteChar(buf, pos, '-');

            pos = WriteLong(buf, pos, rounded / scale);

            if (decimals > 0)
            {
                pos = WriteChar(buf, pos, '.');

                long frac = rounded % scale;
                for (long d = scale / 10; d > 0; d /= 10)
                    pos = WriteChar(buf, pos, (char)('0' + (int)((frac / d) % 10)));
            }
            return pos;
        }

        /// <summary>문자열을 복사해 기록한다. s 가 null 이면 아무것도 기록하지 않는다.</summary>
        public static int WriteString(char[] buf, int pos, string s)
        {
            if (buf == null || s == null) return pos;

            for (int i = 0; i < s.Length; i++)
            {
                if (pos >= buf.Length) break;
                buf[pos++] = s[i];
            }
            return pos;
        }

        /// <summary>문자 하나를 기록한다. 버퍼가 가득 찼으면 기록하지 않는다.</summary>
        public static int WriteChar(char[] buf, int pos, char c)
        {
            if (buf == null || pos < 0 || pos >= buf.Length) return pos;

            buf[pos] = c;
            return pos + 1;
        }

        // ── 비공개함수 ───────────────────────────────────────────────

        /// <summary>
        /// 0 이상의 정수를 기록한다. 가장 높은 자릿수부터 쓰므로
        /// 버퍼가 모자라면 낮은 자릿수가 잘린다.
        /// </summary>
        private static int WriteLong(char[] buf, int pos, long value)
        {
            long div = 1;
            for (long t = value; t >= 10; t /= 10) div *= 10;

            for (; div > 0; div /= 10)
                pos = WriteChar(buf, pos, (char)('0' + (int)((value / div) % 10)));

            return pos;
        }
    }
}