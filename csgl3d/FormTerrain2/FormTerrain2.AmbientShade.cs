using Common;
using OpenGL;
using Renderer;
using ZetaExt;

namespace csgl3d
{
    // ── 구석의 그늘 ──────────────────────────────────────────────
    // 처마 밑과 담 밑처럼 하늘이 가려진 곳의 하늘빛을 줄인다 (AmbientShade). 메뉴의 "구석의 그늘" 로 끈다
    public partial class FormTerrain2
    {
        private AmbientShade _ambientShade;             // 구석의 그늘

        /// <summary>구석의 그늘을 만들고 저장한 설정을 읽는다. 설정의 값은 세기 x 100 이고 0 은 끔이다.</summary>
        private void InitAmbientShade()
        {
            _ambientShade = new AmbientShade(StrRes.PROJECT_PATH);

            float saved = IniFile.GetPrivateProfileFloat("sunlight", "CornerShade", _ambientShade.Strength * 100f);
            _ambientShade.IsEnabled = saved > 0f;
            if (saved > 0f) _ambientShade.Strength = saved / 100f;
        }

        /// <summary>G-버퍼에서 구석의 그늘을 구해 디퍼드 셰이더에 올린다. 디퍼드 앞에 부른다.</summary>
        private void RenderAmbientShade(int width, int height)
        {
            _ambientShade.Render(_gbuffer.NormalTextureId, _gbuffer.DepthTextureId, width, height);

            _deferredShadingShader.Bind();
            _deferredShadingShader.LoadAmbientShade(_ambientShade.Texture, _ambientShade.Strength);
            _deferredShadingShader.Unbind();
        }

        /// <summary>구석의 그늘을 켜고 끈다.</summary>
        private void ToggleAmbientShade()
        {
            if (_ambientShade == null) return;

            _ambientShade.IsEnabled = !_ambientShade.IsEnabled;
            _hudGroup.SetText("culled", $"구석의 그늘 {(_ambientShade.IsEnabled ? "ON" : "OFF")}");
        }

        /// <summary>설정을 저장하고 해제한다. 창을 닫을 때 부른다.</summary>
        private void DisposeAmbientShade()
        {
            if (_ambientShade == null) return;

            IniFile.WritePrivateProfileString("sunlight", "CornerShade", _ambientShade.IsEnabled ? _ambientShade.Strength * 100f : 0f);
            _ambientShade.Dispose();
            _ambientShade = null;
        }
    }
}
