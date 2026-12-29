using Common;
using Common.Abstractions;
using OpenGL;
using Renderer;
using System;
using ZetaExt;

namespace csgl3d
{
    // ── 산과 구름의 그림자 ───────────────────────────────────────
    // 해가 낮으면 산이 골짜기에 그늘을 드리우고, 구름의 그림자가 들판을 흘러간다 (SunShadeRenderer). 메뉴의 "산과 구름 그림자" 로 끈다
    // 가까운 집과 나무의 그림자는 섀도맵이 맡는다 (ShadowManager)
    public partial class FormTerrain2
    {
        private SunShadeRenderer _sunShade;             // 산과 구름의 그림자

        /// <summary>산과 구름의 그림자를 만들고 저장한 설정을 읽는다. 지형 스트리머를 만든 뒤에 부른다.</summary>
        private void InitSunShade()
        {
            _sunShade = new SunShadeRenderer(StrRes.PROJECT_PATH, _terrainStreamer.MidElevationPack)
            { IsEnabled = IniFile.GetPrivateProfileString("sunlight", "FarShade", "True") == "True" };
        }

        /// <summary>해와 구름에 맞춰 그림자의 지도를 준비한다. 구름 지도를 구운 뒤, 디퍼드 앞에 부른다.</summary>
        private void UpdateSunShade(Camera camera)
        {
            Vertex3f pivot = camera.PivotPosition;
            _sunShade?.Update(pivot.x, pivot.y, _lightingManager.Lighting.SunDirection, _cloudRenderer);
        }

        /// <summary>산과 구름의 그림자를 켜고 끈다.</summary>
        private void ToggleSunShade()
        {
            if (_sunShade == null) return;

            _sunShade.IsEnabled = !_sunShade.IsEnabled;
            _hudGroup.SetText("culled", $"산과 구름 그림자 {(_sunShade.IsEnabled ? "ON" : "OFF")}");
        }

        /// <summary>설정을 저장하고 해제한다. 창을 닫을 때 부른다.</summary>
        private void DisposeSunShade()
        {
            if (_sunShade == null) return;

            IniFile.WritePrivateProfileString("sunlight", "FarShade", _sunShade.IsEnabled.ToString());
            _sunShade.Dispose();
            _sunShade = null;
        }
    }
}
