using Common;
using Common.Abstractions;
using Landscape;
using OpenGL;
using System;
using Structures;
using ZetaExt;

namespace csgl3d
{
    // ── 안개 ─────────────────────────────────────────────────────
    // 새벽과 아침에 골짜기와 강에 저절로 끼고, 해가 오르면 걷힌다 (FogWeather). 메뉴의 "안개" = 짙기 (0 = 끔), "온통 안개" = 흐린 날
    // 디퍼드와 강을 그린 화면 위에 덮고, 연기는 그 뒤에 그린다 (FogRenderer)
    public partial class FormTerrain2
    {
        private const float FOG_AMOUNT_MAX = 200f;      // 안개 슬라이더의 최대값 (%)
        private const float FOG_AMOUNT_STEP = 10f;      // 안개 슬라이더 한 칸 (%)
        private const float OVERCAST_STEP = 0.01f;      // 흐린 정도가 이만큼 바뀔 때마다 조명을 다시 계산한다

        private FogRenderer _fog;                       // 안개

        /// <summary>안개를 만들고 저장한 설정을 읽는다. 강과 연기를 만든 뒤에 부른다.</summary>
        private void InitFog()
        {
            _fog = new FogRenderer(StrRes.PROJECT_PATH, _terrainStreamer.MidElevationPack) { Wind = _wind };
            _fog.Weather.Amount = IniFile.GetPrivateProfileFloat("fog", "Amount", 1f);
            _fog.Weather.IsThick = IniFile.GetPrivateProfileString("fog", "Thick", "False") == "True";
            _fog.Weather.Update(_clock, -1f);       // 켜자마자 그 시각의 안개가 끼어 있게 한다
            _chimneySmoke.Fog = _fog;
        }

        /// <summary>안개의 양을 시각에 맞추고, 온통 안개이면 햇빛을 줄인다. 카메라의 자리가 정해진 뒤에 매 프레임 부른다.</summary>
        private void UpdateFog(float duration, Camera camera)
        {
            if (_fog == null) return;

            Vertex3f pivot = camera.PivotPosition;
            _fog.Update(duration, _clock, pivot.x, pivot.y, _river?.Map);

            if (_lightingManager == null) return;
            float overcast = _fog.Overcast, shown = _lightingManager.Lighting.Overcast;
            bool isEnd = overcast == 0f || overcast == 1f;
            if (overcast == shown || (!isEnd && Math.Abs(overcast - shown) < OVERCAST_STEP)) return;
            _lightingManager.Lighting.Overcast = overcast;
            _lightingManager.SetDirty();
        }

        /// <summary>안개를 덮는다. 강 뒤, 연기 앞에 부른다. 안개가 없으면 아무것도 그리지 않는다.</summary>
        /// <param name="width">화면 너비 (픽셀)</param>
        /// <param name="height">화면 높이 (픽셀)</param>
        private void RenderFog(int width, int height)
        {
            _fog?.Render(_antiAliasing.Target, _gbuffer.DepthTextureId, _skyLutShader.AirTexture, width, height);
        }

        /// <summary>안개의 설정을 저장한다. 창을 닫을 때 부른다.</summary>
        private void SaveFogSettings()
        {
            if (_fog == null) return;
            IniFile.WritePrivateProfileString("fog", "Amount", _fog.Weather.Amount);
            IniFile.WritePrivateProfileString("fog", "Thick", _fog.Weather.IsThick.ToString());
        }

        private void DisposeFog()
        {
            if (_chimneySmoke != null) _chimneySmoke.Fog = null;
            _fog?.Dispose();
            _fog = null;
        }

        /// <summary>안개의 짙기를 percent(%)로 맞춘다. 0 = 끔, 100 = 보통</summary>
        private void SetFogAmount(float percent)
        {
            if (_fog == null) return;

            _fog.Weather.Amount = percent / 100f;
            FogWeather.GetMorning(_clock, out float land, out float water);
            string hint = percent > 0f && !_fog.Weather.IsThick && land + water <= 0f ? " (지금은 걷힌 시각입니다. 새벽 2시 ~ 아침 8시에 낍니다)" : "";
            _hudGroup.SetText("culled", $"안개 {percent:F0}%{hint}");
        }

        /// <summary>온통 안개를 켜고 끈다.</summary>
        private void ToggleThickFog()
        {
            if (_fog == null) return;

            _fog.Weather.IsThick = !_fog.Weather.IsThick;
            _hudGroup.SetText("culled", $"온통 안개 {(_fog.Weather.IsThick ? "ON" : "OFF")}");
        }
    }
}
