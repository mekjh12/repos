using System;

namespace Common
{
    /// <summary>
    /// # 때 (WorldClock)
    /// 지금이 한 해의 어디쯤이고 몇 시인가. 땅, 풀, 나무, 논밭, 하늘이 이것 하나를 함께 읽는다
    ///
    /// | 값 | 범위 | 뜻 |
    /// |---|---|---|
    /// | `Year` | 0 ~ 1 | 0 = 입춘, 0.25 = 입하, 0.5 = 입추, 0.75 = 입동 |
    /// | `Hour` | 0 ~ 24 | 12 = 해가 정남에 오는 때 |
    ///
    /// - 한 해를 절기 24개로 나눈다. 계절 하나가 절기 여섯 개이다
    /// - 절기는 해의 높이로 정한 것이라, 계절과 시각만으로 해의 자리를 바로 구한다 (`GetSun`)
    /// - 시간은 `Advance` 를 부를 때만 흐른다. 자정을 넘겨도 절기는 그대로이다
    /// </summary>
    public sealed class WorldClock
    {
        public const int TERM_COUNT = 24;           // 한 해의 절기 수
        public const int DEFAULT_TERM = 17;         // 처음의 절기 (상강). 은행나무가 노랗고 억새가 은빛인 지금의 풍경에 맞춘다
        public const float DEFAULT_HOUR = 15.0f;    // 처음의 시각
        public const int DAY_MINUTES = 24 * 60;     // 하루의 분
        private const int TERMS_PER_SEASON = 6;     // 계절 하나의 절기 수
        private const int EQUINOX_TERM = 3;         // 춘분의 번호. 해가 적도 위에 있다
        private const double AXIAL_TILT = 23.44;    // 지구 자전축의 기울기 (도)
        private const double TO_RADIAN = Math.PI / 180.0;   // 도 -> 라디안
        private static readonly string[] SEASON_NAMES = { "봄", "여름", "가을", "겨울" };     // 계절의 이름
        private static readonly string[] OLD_HOUR_NAMES = { "자시", "축시", "인시", "묘시", "진시", "사시", "오시", "미시", "신시", "유시", "술시", "해시" };     // 옛 시각의 이름. 자시는 밤 11시부터 두 시간이다
        private static readonly string[] TERM_NAMES =       // 절기의 이름 (입춘부터)
        {
            "입춘", "우수", "경칩", "춘분", "청명", "곡우",
            "입하", "소만", "망종", "하지", "소서", "대서",
            "입추", "처서", "백로", "추분", "한로", "상강",
            "입동", "소설", "대설", "동지", "소한", "대한",
        };

        private float _year = (float)DEFAULT_TERM / TERM_COUNT;     // 한 해의 어디쯤인가 (0 ~ 1)
        private double _hour = DEFAULT_HOUR;                        // 시각 (0 ~ 24). 한 프레임에 흐르는 시간이 아주 짧아 double 로 둔다

        /// <summary>한 해의 어디쯤인가 (0 이상 1 미만, 0 = 입춘). 넘치면 다음 해로 돌아간다.</summary>
        public float Year
        {
            get => _year;
            set => _year = Wrap(value, 1.0f);
        }

        /// <summary>시각 (0 이상 24 미만). 넘치면 다음 날로 돌아간다. 절기는 바뀌지 않는다.</summary>
        public float Hour
        {
            get => Wrap((float)_hour, 24.0f);
            set => _hour = Wrap(value, 24.0f);
        }

        /// <summary>절기의 번호 (0 = 입춘 ~ 23 = 대한). 대입하면 그 절기가 드는 날로 간다.</summary>
        public int Term
        {
            get => (int)(_year * TERM_COUNT + 0.001f) % TERM_COUNT;
            set => Year = (float)value / TERM_COUNT;
        }

        /// <summary>절기로 센 때 (0 이상 24 미만, 17.5 = 상강과 입동의 가운데). 작물이 이 값으로 자란다</summary>
        public float TermTime => _year * TERM_COUNT;

        /// <summary>관측하는 곳의 위도 (도). 기본값은 한국의 가운데이다. 지형은 구이린이지만 마을과 절기가 한국의 것이라 해도 그것을 따른다.</summary>
        public float Latitude { get; set; } = 37.0f;

        /// <summary>절기의 이름</summary>
        public string TermName => TERM_NAMES[Term];

        /// <summary>계절의 이름</summary>
        public string SeasonName => SEASON_NAMES[Term / TERMS_PER_SEASON];

        /// <summary>자정부터 센 분 (0 이상 1440 미만). 시각을 적은 글자를 바꿀 때인지 이것으로 안다</summary>
        public int Minute => (int)Math.Round(_hour * 60.0) % DAY_MINUTES;

        /// <summary>옛 시각의 이름 ("신시" = 오후 3시 ~ 5시)</summary>
        public string OldHourName => OLD_HOUR_NAMES[(Minute + 60) / 120 % OLD_HOUR_NAMES.Length];

        /// <summary>시각의 이름 ("오후 3:30")</summary>
        public string HourName
        {
            get
            {
                int minutes = Minute;
                int hour = minutes / 60;
                int shown = hour % 12 == 0 ? 12 : hour % 12;
                return $"{(hour < 12 ? "오전" : "오후")} {shown}:{minutes % 60:00}";
            }
        }

        /// <summary>시간을 흘린다. 자정을 넘으면 0시로 돌아간다.</summary>
        /// <param name="seconds">실제로 지난 시간 (초)</param>
        /// <param name="dayMinutes">게임의 하루가 실제로 몇 분인가</param>
        public void Advance(double seconds, double dayMinutes)
        {
            _hour = (_hour + seconds * 24.0 / (dayMinutes * 60.0)) % 24.0;
        }

        /// <summary>
        /// 이 절기, 이 시각에 해가 있는 자리.
        /// </summary>
        /// <param name="azimuth">방위각 (도, 동쪽(+X)에서 반시계, 0 ~ 360). `SunLight` 와 같다</param>
        /// <param name="elevation">고도각 (도). 0 보다 낮으면 밤이다</param>
        public void GetSun(out float azimuth, out float elevation)
        {
            // 해가 적도에서 얼마나 북쪽으로 올라와 있는가. 하지에 가장 북쪽, 동지에 가장 남쪽이다
            double season = (_year - (double)EQUINOX_TERM / TERM_COUNT) * 2.0 * Math.PI;
            double declination = Math.Asin(Math.Sin(AXIAL_TILT * TO_RADIAN) * Math.Sin(season));

            // 정오에서 지난 만큼 하늘이 돈 각도 (한 시간에 15도)
            double turn = (_hour - 12.0) * 15.0 * TO_RADIAN;
            double latitude = Latitude * TO_RADIAN;

            double east = -Math.Cos(declination) * Math.Sin(turn);
            double north = Math.Cos(latitude) * Math.Sin(declination) - Math.Sin(latitude) * Math.Cos(declination) * Math.Cos(turn);
            double up = Math.Sin(latitude) * Math.Sin(declination) + Math.Cos(latitude) * Math.Cos(declination) * Math.Cos(turn);

            azimuth = Wrap((float)(Math.Atan2(north, east) / TO_RADIAN), 360.0f);
            elevation = (float)(Math.Asin(Math.Max(-1.0, Math.Min(1.0, up))) / TO_RADIAN);
        }

        /// <summary>value 를 0 이상 range 미만으로 돌린다.</summary>
        private static float Wrap(float value, float range)
        {
            value %= range;
            if (value < 0.0f) value += range;
            return value < range ? value : 0.0f;    // 아주 작은 음수에 range 를 더하면 range 가 된다
        }
    }
}