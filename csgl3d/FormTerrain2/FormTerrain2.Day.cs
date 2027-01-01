using Common;
using Common.Abstractions;
using Lights;
using OpenGL;
using System;
using UiText2;
using ZetaExt;

namespace csgl3d
{
    // ── 하루의 흐름 ──────────────────────────────────────────────
    // 시간이 저절로 흐르고 해가 그것을 따라 움직인다 (WorldClock.Advance). 안개와 동물의 잠은 시계를 읽어 저절로 따라온다
    // 화면 위 가운데에 방위띠(CompassBar)가 있고, 그 밑에 절기와 시각을 적는다
    // 메뉴의 "시간 흐름" 으로 멈추고, 옆의 단추로 하루의 길이를 바꾼다. 방향키나 슬라이더로 해를 직접 옮기면 시간이 멈춘다
    public partial class FormTerrain2
    {
        private const float SUN_STEP = 0.06f;           // 해가 이만큼(도) 움직일 때마다 빛을 옮긴다. 섀도맵을 다시 그리는 각도(ShadowSettings.SunHoldDegrees)보다 커야 빛과 그림자가 함께 움직인다
        private const float LIGHT_STEP = 0.01f;         // 해의 고도가 이만큼(도) 바뀔 때마다 빛의 세기를 다시 구한다. 해가 질 때 세기가 빠르게 바뀌므로 SUN_STEP 으로는 벽이 계단처럼 어두워진다. SceneLighting 이 건너뛰는 폭과 같다
        private const float DAY_MAX_FRAME = 0.25f;      // 한 프레임에 흘리는 가장 긴 시간 (초). 불러오느라 멈춘 동안에는 시간이 흐르지 않는다
        private const int DEFAULT_DAY_LENGTH = 1;       // 처음의 하루 길이 (DAY_LENGTHS 의 번호)
        private const float COMPASS_X = 0.35f;          // 방위띠의 왼쪽 (화면 비율)
        private const float COMPASS_Y = 0.012f;         // 방위띠의 위 (화면 비율)
        private const float COMPASS_W = 0.30f;          // 방위띠의 너비 (화면 비율)
        private const float COMPASS_H = 0.036f;         // 방위띠의 높이 (화면 비율)
        private const float TIME_Y = 0.058f;            // 시각을 적는 줄의 위 (화면 비율)
        private const float TIME_FONT = 0.85f;          // 시각을 적는 글자의 크기
        private const float LEVEL_LOOK = 0.01f;         // 시선의 수평 길이가 이보다 짧으면 (똑바로 위나 아래) 방위를 바꾸지 않는다
        private static readonly int[] DAY_LENGTHS = { 12, 24, 48, 96 };     // 고를 수 있는 하루의 길이 (실제 시간의 분)

        private bool _isTimeFlowing = true;             // 시간이 저절로 흐르는가
        private int _dayLength = DEFAULT_DAY_LENGTH;    // 하루의 길이 (DAY_LENGTHS 의 번호)
        private readonly SunLight _clockSun = new SunLight(0f, 0f);     // 시계가 가리키는 해. 빛을 옮길 때가 되었는지 견주는 데만 쓴다
        private float _lightElevation = float.MaxValue; // 빛의 세기를 구한 해의 고도 (도)
        private CompassBar _compass;                    // 방위띠
        private TextControl _timeText;                  // 절기와 시각
        private int _shownMinute = -1;                  // 화면에 적은 분 (-1 = 아직 적지 않음)
        private int _shownMinuteTerm = -1;              // 화면에 적은 절기

        /// <summary>하루의 길이를 바꾸는 단추의 글자</summary>
        private string DayLengthName => $"하루 {DAY_LENGTHS[_dayLength]}분";

        /// <summary>저장한 설정을 읽는다. 시간이 흐르면 해를 시계의 자리에 놓는다. 해와 시계를 만든 뒤, 조명을 만들기 전에 부른다.</summary>
        private void InitDay()
        {
            _isTimeFlowing = IniFile.GetPrivateProfileString("time", "Flow", "True") == "True";
            int saved = Array.IndexOf(DAY_LENGTHS, (int)IniFile.GetPrivateProfileFloat("time", "DayMinutes", DAY_LENGTHS[DEFAULT_DAY_LENGTH]));
            _dayLength = saved < 0 ? DEFAULT_DAY_LENGTH : saved;
            if (_isTimeFlowing) _sunLight.SetSolarAngles(GetClockSun());
        }

        /// <summary>방위띠와 시각을 적을 줄을 만든다. Init2d 에서 부른다.</summary>
        private void InitDayHud()
        {
            _compass = _hudGroup.Add("compass", new CompassBar("compass") { Bounds = new Rect(COMPASS_X, COMPASS_Y, COMPASS_W, COMPASS_H) });
            _timeText = _hudGroup.AddText("time", x: 0f, y: TIME_Y, fontSize: TIME_FONT, maxChars: 40, initialText: " ");
            _timeText.HAlign = UiHAlign.Center;
            _timeText.Color = new Vertex4f(1f, 1f, 1f, 1f);
        }

        /// <summary>
        /// 시간을 흘리고 해를 옮긴다. 조명과 그림자를 갱신하기 전에 매 프레임 부른다
        /// - 방향은 `SUN_STEP` 마다 옮긴다. 그때마다 섀도맵, 하늘, 산그늘을 다시 만들기 때문이다
        /// - 세기는 `LIGHT_STEP` 마다 바꾼다. CPU 로만 구하므로 싸다
        /// </summary>
        private void UpdateDay(float duration)
        {
            if (!_isTimeFlowing || (_uiHourSlider != null && _uiHourSlider.IsDragging)) return;

            _clock.Advance(Math.Min(duration, DAY_MAX_FRAME), DAY_LENGTHS[_dayLength]);

            SunLight.SolarAngles sun = GetClockSun();
            if (sun.elevation <= SUN_ELEVATION_NIGHT && _sunLight.Elevation <= SUN_ELEVATION_NIGHT) return;     // 한밤에는 해가 어디 있어도 같다

            _clockSun.SetSolarAngles(sun);
            bool isMoved = (_clockSun.Direction - _sunLight.Direction).Length() >= SUN_STEP.ToRadian();
            if (isMoved)
            {
                _sunLight.SetSolarAngles(sun);
                ApplySunToLighting();
            }

            // 세기는 방향보다 한 걸음 낮은 고도로 구한다. 해가 뜰 때 그림자가 켜지기 전에 햇빛이 먼저 들지 않는다
            float elevation = sun.elevation - SUN_STEP;
            if (!isMoved && Math.Abs(elevation - _lightElevation) < LIGHT_STEP) return;
            _lightElevation = elevation;
            _lightingManager.Lighting.UpdateByElevation(elevation);
            _lightingManager.SetDirty();
        }

        /// <summary>방위띠와 시각을 맞춘다. 카메라가 정해진 뒤에 매 프레임 부른다. 시각의 글자는 게임의 1분마다만 새로 만든다.</summary>
        private void UpdateDayHud(Camera camera)
        {
            Vertex3f look = camera.Forward;
            if (look.x * look.x + look.y * look.y > LEVEL_LOOK * LEVEL_LOOK) _compass.Heading = ToCompass(Math.Atan2(look.y, look.x) * 180.0 / Math.PI);
            _compass.Sun = _sunLight.Elevation > 0f ? ToCompass(_sunLight.Azimuth) : (float?)null;

            if (_shownMinute == _clock.Minute && _shownMinuteTerm == _clock.Term) return;
            _shownMinute = _clock.Minute;
            _shownMinuteTerm = _clock.Term;
            _timeText.SetText($"{_clock.TermName}  {_clock.HourName} ({_clock.OldHourName})");
        }

        /// <summary>시간의 흐름을 켜고 끈다. 켜면 해가 시계의 자리로 간다.</summary>
        private void ToggleTimeFlow()
        {
            _isTimeFlowing = !_isTimeFlowing;
            _hudGroup.SetText("culled", _isTimeFlowing ? $"시간이 흐릅니다 ({DayLengthName})" : "시간이 멈췄습니다");
        }

        /// <summary>하루의 길이를 다음 것으로 바꾼다.</summary>
        private void CycleDayLength()
        {
            _dayLength = (_dayLength + 1) % DAY_LENGTHS.Length;
            _uiBtnDayLength.Text = DayLengthName;
            _hudGroup.SetText("culled", $"게임의 하루 = {DAY_LENGTHS[_dayLength]}분{(_isTimeFlowing ? "" : " (시간이 멈춰 있습니다)")}");
        }

        /// <summary>시간의 흐름의 설정을 저장한다. 창을 닫을 때 부른다.</summary>
        private void SaveDaySettings()
        {
            IniFile.WritePrivateProfileString("time", "Flow", _isTimeFlowing.ToString());
            IniFile.WritePrivateProfileString("time", "DayMinutes", DAY_LENGTHS[_dayLength]);
        }

        /// <summary>시계가 가리키는 해의 자리. 한밤보다 낮아지지 않는다</summary>
        private SunLight.SolarAngles GetClockSun()
        {
            _clock.GetSun(out float azimuth, out float elevation);
            return new SunLight.SolarAngles(azimuth, Math.Max(elevation, SUN_ELEVATION_NIGHT));
        }

        /// <summary>동쪽(+X)에서 반시계로 잰 각도를 나침반의 각도(북에서 시계 방향, 0 ~ 360)로 바꾼다</summary>
        private static float ToCompass(double angle)
        {
            double compass = (90.0 - angle) % 360.0;
            return (float)(compass < 0.0 ? compass + 360.0 : compass);
        }
    }
}
