using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;

namespace Foliage.LSystem
{
    /// <summary>
    /// MChar 배열로 구성된 파라메트릭 L-System 문자열.
    /// IEnumerable&lt;MChar&gt;를 구현하여 foreach 중첩이 안전하다.
    /// </summary>
    public class MString : IEnumerable<MChar>
    {
        MChar[] _chars;

        public static MString Null => new MString();

        public int Length => _chars.Length;

        public MChar this[int i] => _chars[i];

        // ----------------------------------------------------------------
        // 생성자
        // ----------------------------------------------------------------

        public MString(params MChar[] mchar)
        {
            _chars = mchar ?? Array.Empty<MChar>();
        }

        // ⑤ 수정용 내부 생성자: List<MChar>를 직접 받아 복사 없이 배열로 변환
        internal MString(List<MChar> chars)
        {
            _chars = chars.ToArray();
        }

        // ----------------------------------------------------------------
        // 문자열 파싱 (순환 의존 해결: GlobalParam을 외부에서 주입)
        // ----------------------------------------------------------------

        /// <summary>
        /// "F(1)&amp;(30)[+(45)F(0.5)]" 형태의 문자열을 MString으로 파싱한다.
        /// &lt;key&gt; 형태의 토큰은 g에서 값을 조회해 치환한다.
        /// </summary>
        public static MString Parse(string txt, GlobalParam g)
        {
            if (txt == null) return MString.Null;

            txt = txt.Replace(" ", "");

            // <key> → 값으로 치환
            int start = 0;
            while (start < txt.Length - 1)
            {
                if (txt[start] == '<')
                {
                    int b = txt.IndexOf('>', start);
                    if (start < b)
                    {
                        string key = txt.Substring(start + 1, b - start - 1);
                        float val = (g != null && g.ContainsKey(key)) ? g[key] : 1.0f;
                        if (g != null && !g.ContainsKey(key))
                            Console.WriteLine($"global parameter {key} doesn't exist.");
                        txt = txt.Substring(0, start) + val + txt.Substring(b + 1);
                        start = b + 1;
                        continue;
                    }
                }
                start++;
            }

            // 모듈 파싱
            // ⑤ 수정: MString.Null + 연산 반복 대신 List<MChar>로 누적 후 한 번에 생성
            var result = new List<MChar>();
            for (int i = 0; i < txt.Length; i++)
            {
                char chr = txt[i];
                if (i + 1 < txt.Length && txt[i + 1] == '(')
                {
                    int j = txt.IndexOf(')', i + 1);
                    if (i < j)
                    {
                        string[] cols = txt.Substring(i + 2, j - i - 2).Split(',');
                        float[] pars = new float[cols.Length];
                        for (int k = 0; k < pars.Length; k++)
                            // ⑥ 수정: float.Parse에 InvariantCulture 지정
                            //    소수점 구분자가 ','인 로케일(독일어, 프랑스어 등)에서 F(1.5)가
                            //    잘못 파싱되는 버그를 방지한다.
                            pars[k] = float.Parse(cols[k].Trim(), CultureInfo.InvariantCulture);
                        result.Add(MChar.Char(chr.ToString(), pars));
                        i = j;
                        continue;
                    }
                    else
                    {
                        throw new Exception("구문 오류[괄호()]입니다.");
                    }
                }
                else
                {
                    result.Add(MChar.Char(chr.ToString()));
                }
            }
            return new MString(result);
        }

        /// <summary>
        /// GlobalParam 없이 파싱. &lt;key&gt; 치환은 하지 않는다.
        /// TreePresets에서 axiom 초기화 등 단순 파싱에 사용한다.
        /// </summary>
        public static explicit operator MString(string txt)
            => Parse(txt, null);

        // ----------------------------------------------------------------
        // 연산자
        // ----------------------------------------------------------------

        public static MString operator +(MString a, MString b)
        {
            var list = new List<MChar>(a._chars.Length + b._chars.Length);
            list.AddRange(a._chars);
            list.AddRange(b._chars);
            return new MString(list);
        }

        public static MString operator +(MString a, MChar b)
        {
            var list = new List<MChar>(a._chars.Length + 1);
            list.AddRange(a._chars);
            list.Add(b);
            return new MString(list);
        }

        public static MString operator +(MChar b, MString a)
        {
            var list = new List<MChar>(a._chars.Length + 1);
            list.Add(b);
            list.AddRange(a._chars);
            return new MString(list);
        }

        // ----------------------------------------------------------------
        // ⑤ 수정: Generate() 내부의 O(n²) 이어붙이기를 위한 정적 헬퍼
        //    nstr[] 조각들을 한 번만 순회해 하나의 List<MChar>로 합친다.
        // ----------------------------------------------------------------

        /// <summary>
        /// MString 배열을 O(n) 으로 연결해 새 MString을 반환한다.
        /// Generate() 내부의 nstr[] 이어붙이기 전용.
        /// </summary>
        internal static MString Concat(MString[] parts)
        {
            int total = 0;
            foreach (MString p in parts) total += p._chars.Length;

            var list = new List<MChar>(total);
            foreach (MString p in parts) list.AddRange(p._chars);
            return new MString(list);
        }

        // ----------------------------------------------------------------
        // IEnumerable<MChar> — foreach 중첩 안전
        // ----------------------------------------------------------------

        public IEnumerator<MChar> GetEnumerator()
        {
            for (int i = 0; i < _chars.Length; i++)
                yield return _chars[i];
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        // ----------------------------------------------------------------
        // 출력
        // ----------------------------------------------------------------

        public override string ToString()
        {
            var sb = new System.Text.StringBuilder();
            foreach (MChar item in _chars)
            {
                int count = item.Parametric.Length;
                if (count == 0)
                {
                    sb.Append(item.Alphabet);
                }
                else
                {
                    sb.Append(item.Alphabet).Append('(');
                    for (int i = 0; i < count; i++)
                    {
                        sb.Append(item.Parametric[i]);
                        if (i < count - 1) sb.Append(',');
                    }
                    sb.Append(')');
                }
            }
            return sb.ToString();
        }
    }
}