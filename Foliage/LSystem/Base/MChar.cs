using System;

namespace Foliage.LSystem
{
    /// <summary>
    /// 파라메트릭 L-System의 단일 모듈(문자 + 매개변수 배열).
    /// ex) F(1.5) → Alphabet="F", Parametric=[1.5f]
    /// </summary>
    public struct MChar
    {
        string _alphabet;
        float[] _parametric;

        public int Length => _parametric.Length;

        public float this[int i] => _parametric[i];

        public float[] Parametric
        {
            get => _parametric;
            set => _parametric = value;
        }

        public string Alphabet => _alphabet;

        // ----------------------------------------------------------------
        // 팩토리
        // ----------------------------------------------------------------

        public static MChar Char(string alphabet, params float[] values)
            => new MChar(alphabet, values);

        /// <summary>알파벳 "null"을 가진 빈 모듈. 컨텍스트 없음을 표현한다.</summary>
        public static MChar Null => new MChar("null");

        // ----------------------------------------------------------------
        // 생성자
        // ----------------------------------------------------------------

        public MChar(string alphabet, int varCount)
        {
            _alphabet = alphabet;
            _parametric = new float[varCount];
            for (int i = 0; i < varCount; i++) _parametric[i] = 0.0f;
        }

        public MChar(string alphabet, params float[] param)
        {
            _alphabet = alphabet;
            _parametric = param;
        }

        // ----------------------------------------------------------------
        // 비교
        // ----------------------------------------------------------------

        /// <summary>알파벳과 매개변수 개수가 모두 같아야 동일로 판별한다.</summary>
        public bool IsSameNumOfInParameter(MChar mchar)
            => _alphabet == mchar.Alphabet && Length == mchar.Length;

        public static bool operator ==(MChar a, MChar b) => a.Alphabet == b.Alphabet;
        public static bool operator !=(MChar a, MChar b) => a.Alphabet != b.Alphabet;

        public override bool Equals(object o)
        {
            if (o is MChar m) return _alphabet == m._alphabet;
            return false;
        }

        /// <summary>Equals 오버라이드에 대응하는 GetHashCode.</summary>
        public override int GetHashCode() => _alphabet?.GetHashCode() ?? 0;

        // ----------------------------------------------------------------
        // 변환
        // ----------------------------------------------------------------

        public MString ToMString() => new MString(this);

        public static MString operator +(MChar a, MChar b)
            => new MString(a, b);

        public override string ToString()
        {
            string txt = $"{_alphabet}(";
            for (int i = 0; i < _parametric.Length; i++)
                txt += _parametric[i] + (i < _parametric.Length - 1 ? "," : "");
            txt += ")";
            return txt;
        }
    }
}