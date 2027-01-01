using Common;
using System;
using Structures;

namespace Landscape
{
    /// <summary>
    /// # 안개의 때 (FogWeather)
    /// 시각과 절기에서 안개의 양을 정한다
    ///
    /// | 안개 | 때 |
    /// |---|---|
    /// | 골짜기 | 새벽 1시부터 짙어져 4시에 다 끼고, 해가 오르면 걷힌다. 상강에는 아침 9시쯤 사라진다 |
    /// | 강 | 같은 때 끼고 조금 늦게 걷힌다 |
    /// | 온통 | 시각과 상관없다. 켜고 끈다 (`IsThick`) |
    ///
    /// - 가을에 가장 짙고 봄에 가장 옅다
    /// - 값이 바뀌면 몇 초에 걸쳐 따라간다
    /// </summary>
    public sealed class FogWeather
    {
        private const float RISE_BEGIN = 1.0f;          // 끼기 시작하는 시각
        private const float RISE_END = 4.0f;            // 다 끼는 시각
        private const float LAND_CLEAR_BEGIN = 5.0f;    // 골짜기의 안개가 걷히기 시작하는 해의 고도 (도)
        private const float LAND_CLEAR_END = 26.0f;     // 다 걷히는 해의 고도 (도)
        private const float WATER_CLEAR_BEGIN = 9.0f;   // 강의 안개가 걷히기 시작하는 해의 고도 (도)
        private const float WATER_CLEAR_END = 32.0f;    // 다 걷히는 해의 고도 (도)
        private const float NOON = 11.5f;               // 해가 낮은 겨울에도 이 시각에는 다 걷힌다
        private const float THICKEST_YEAR = 0.71f;      // 가장 짙은 때 (한로)
        private const float SEASON_RANGE = 0.35f;       // 가장 옅은 때에 줄어드는 몫
        private const float FOLLOW_TIME = 1.5f;         // 값을 따라가는 빠르기 (초)

        /// <summary>안개의 짙기 (0 = 끔, 1 = 보통, 2 = 가장 짙음). 온통 안개에도 곱한다</summary>
        public float Amount { get; set; } = 1.0f;

        /// <summary>온통 안개를 켰는가</summary>
        public bool IsThick { get; set; }

        /// <summary>골짜기에 깔린 안개의 양 (0 ~ 2)</summary>
        public float Land { get; private set; }

        /// <summary>강에 깔린 안개의 양 (0 ~ 2)</summary>
        public float Water { get; private set; }

        /// <summary>온통 안개의 양 (0 ~ 2)</summary>
        public float Thick { get; private set; }

        /// <summary>안개가 조금이라도 있는가</summary>
        public bool IsFoggy => Land + Water + Thick > 0.0f;

        /// <summary>
        /// 안개의 양을 옮긴다. 매 프레임 부른다
        /// </summary>
        /// <param name="clock">절기와 시각</param>
        /// <param name="duration">이번 프레임 시간 (초). 0 보다 작으면 바로 옮긴다</param>
        public void Update(WorldClock clock, float duration)
        {
            GetMorning(clock, out float land, out float water);
            float share = duration < 0.0f ? 1.0f : 1.0f - (float)Math.Exp(-duration / FOLLOW_TIME);
            Land = Follow(Land, land * Amount, share);
            Water = Follow(Water, water * Amount, share);
            Thick = Follow(Thick, IsThick ? Amount : 0.0f, share);
        }

        /// <summary>그때 아침 안개의 양 (0 ~ 1). `Amount` 를 곱하기 전의 값이다</summary>
        public static void GetMorning(WorldClock clock, out float land, out float water)
        {
            clock.GetSun(out _, out float elevation);
            float rise = clock.Hour >= NOON ? 0.0f : SmoothStep(RISE_BEGIN, RISE_END, clock.Hour) * (1.0f - SmoothStep(NOON - 1.5f, NOON, clock.Hour));
            float season = 1.0f - SEASON_RANGE * (0.5f - 0.5f * (float)Math.Cos((clock.Year - THICKEST_YEAR) * 2.0 * Math.PI));
            land = rise * season * (1.0f - SmoothStep(LAND_CLEAR_BEGIN, LAND_CLEAR_END, elevation));
            water = rise * season * (1.0f - SmoothStep(WATER_CLEAR_BEGIN, WATER_CLEAR_END, elevation));
        }

        /// <summary>목표로 다가간다. 아주 적게 남으면 목표와 같게 하여 안개가 없을 때 그리지 않게 한다</summary>
        private static float Follow(float value, float target, float share)
        {
            const float SMALL = 0.004f;
            value += (target - value) * share;
            return Math.Abs(target - value) < SMALL ? target : value;
        }

        private static float SmoothStep(float from, float to, float value)
        {
            float t = Math.Max(0.0f, Math.Min(1.0f, (value - from) / (to - from)));
            return t * t * (3.0f - 2.0f * t);
        }
    }
}
