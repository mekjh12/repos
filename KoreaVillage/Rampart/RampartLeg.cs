using System;

namespace KoreaVillage
{
    /// <summary>
    /// # 성벽의 한 구간 (RampartLeg)
    /// 점과 점 사이의 높이들. 같은 간격으로 잰 값이고, 자리는 두 점이 정한다 (`Rampart.GetEnds`)
    /// > 높이를 저장해 두므로 땅이 올라오지 않은 먼 곳의 성벽도 그린다
    /// </summary>
    public sealed class RampartLeg
    {
        private readonly float[] _tops;         // 윗길의 높이 (월드)
        private readonly float[] _grounds;      // 가운데의 땅 (월드)
        private readonly float[] _outerLows;    // 바깥쪽 밑의 가장 낮은 땅 (월드)
        private readonly float[] _innerLows;    // 안쪽 밑의 가장 낮은 땅 (월드)

        /// <summary>잰 자리의 수</summary>
        public int Count => _tops.Length;

        /// <summary>
        /// 생성자. 네 배열의 길이는 같고 둘 이상이다
        /// </summary>
        public RampartLeg(float[] tops, float[] grounds, float[] outerLows, float[] innerLows)
        {
            if (tops.Length < 2 || grounds.Length != tops.Length || outerLows.Length != tops.Length || innerLows.Length != tops.Length) throw new ArgumentException("잰 자리의 수가 맞지 않음");
            _tops = tops;
            _grounds = grounds;
            _outerLows = outerLows;
            _innerLows = innerLows;
        }

        /// <summary>윗길의 높이. rate = 구간에서의 자리 (0 ~ 1)</summary>
        public float GetTop(double rate) => Sample(_tops, rate);

        /// <summary>가운데의 땅. rate = 구간에서의 자리 (0 ~ 1)</summary>
        public float GetGround(double rate) => Sample(_grounds, rate);

        /// <summary>바깥쪽 밑의 가장 낮은 땅. rate = 구간에서의 자리 (0 ~ 1)</summary>
        public float GetOuterLow(double rate) => SampleLow(_outerLows, rate);

        /// <summary>안쪽 밑의 가장 낮은 땅. rate = 구간에서의 자리 (0 ~ 1)</summary>
        public float GetInnerLow(double rate) => SampleLow(_innerLows, rate);

        /// <summary>잰 값 넷 (윗길, 땅, 바깥 밑, 안쪽 밑). 저장할 때 쓴다</summary>
        public void Get(int index, out float top, out float ground, out float outerLow, out float innerLow)
        {
            top = _tops[index];
            ground = _grounds[index];
            outerLow = _outerLows[index];
            innerLow = _innerLows[index];
        }

        /// <summary>선을 거꾸로 셀 때의 같은 구간</summary>
        public RampartLeg Reversed()
        {
            return new RampartLeg(Reverse(_tops), Reverse(_grounds), Reverse(_outerLows), Reverse(_innerLows));
        }

        private static float Sample(float[] values, double rate)
        {
            double at = Math.Max(0.0, Math.Min(1.0, rate)) * (values.Length - 1);
            int index = Math.Min((int)at, values.Length - 2);
            return values[index] + (values[index + 1] - values[index]) * (float)(at - index);
        }

        private static float SampleLow(float[] values, double rate)
        {
            double at = Math.Max(0.0, Math.Min(1.0, rate)) * (values.Length - 1);
            int index = Math.Min((int)at, values.Length - 2);
            return Math.Min(values[index], values[index + 1]);
        }

        private static float[] Reverse(float[] values)
        {
            float[] reversed = (float[])values.Clone();
            Array.Reverse(reversed);
            return reversed;
        }
    }
}
