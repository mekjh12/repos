using Common;
using OpenGL;
using System;

namespace UiText2
{
    /// <summary>
    /// OpenGL 셰이더로 Text 를 화면에 그린다.
    ///
    /// ── 좌표 규약 ───────────────────────────────────────────────────────
    ///  메시는 em 단위(줄 높이 = 1.0)이고, 셰이더가 다음을 계산한다.
    ///      화면 좌표(0~1, Y top-down) = translation + 메시좌표 * scale
    ///  scale.y = FontSize * LINE_HEIGHT * 기준높이
    ///  scale.x = scale.y / UiScreen.Aspect   (글자가 찌그러지지 않게 화면 비율 보정)
    ///
    /// ── GL 상태 ─────────────────────────────────────────────────────────
    ///  UiRenderState 가 활성이면 건드리지 않고, 아니면 이 호출 안에서만 Begin/End 한다.
    /// </summary>
    public sealed class FontRenderer : IDisposable
    {
        // ── 멤버변수 ─────────────────────────────────────────────────
        private readonly FontShader _shader;   // ShaderManager 가 소유 (여기서 해제하지 않는다)

        // ── 생성자 ───────────────────────────────────────────────────

        public FontRenderer()
        {
            // RectRenderer 와 동일하게 셰이더 자가 등록을 보장한다.
            // (등록 전에 GetShader 를 호출하면 null 이 돌아와 조용히 아무것도 안 그려진다)
            if (!ShaderManager.Instance.HasShader(nameof(FontShader)))
                ShaderManager.Instance.AddShader(new FontShader(TextGLConfig.ProjectPath));

            _shader = ShaderManager.Instance.GetShader<FontShader>();
            if (_shader == null)
                Console.WriteLine("[TextGL] FontShader 를 가져오지 못했습니다. 글자가 그려지지 않습니다.");
        }

        // ── 공개함수 ─────────────────────────────────────────────────

        /// <summary>
        /// 핵심 그리기. 원점(0~1 화면 좌표)과 em 당 화면 크기를 직접 받는다.
        /// 위치·크기 계산은 호출자(컨트롤)가 한다. 정렬도 호출자가 원점에 반영한다.
        /// </summary>
        public void Render(Text text, float originX, float originY, float scaleX, float scaleY)
        {
            if (_shader == null || text == null || !text.IsVisible) return;
            if (!text.EnsureMesh()) return;

            FontFamily family = text.BuiltFamily;
            if (family == null || family.TextureAtlas == 0) return;

            bool ownState = !UiRenderState.IsActive;
            if (ownState) UiRenderState.Begin();

            _shader.Bind();
            Gl.ActiveTexture(TextureUnit.Texture0);
            Gl.BindTexture(TextureTarget.Texture2d, family.TextureAtlas);

            // VAO 가 어트리뷰트 활성 상태를 기억하므로 Enable/Disable 을 부르지 않는다.
            Gl.BindVertexArray(text.VAO);

            // Alpha 를 색상 알파에 곱해 반영 (구조체 복사 — 힙 할당 없음)
            Vertex4f colour = text.Color;
            colour.w *= text.Alpha;

            _shader.LoadColour(colour);
            _shader.LoadTranslation(new Vertex2f(originX, originY));
            _shader.LoadScale(new Vertex2f(scaleX, scaleY));

            UiDebugStats.CountDrawCall();
            Gl.DrawArrays(PrimitiveType.Triangles, 0, text.ActiveVertexCount);

            Gl.BindVertexArray(0);
            _shader.Unbind();

            if (ownState) UiRenderState.End();
        }

        /// <summary>
        /// [호환] 기존 호출부용. 원점 = bounds.X/Y + Position * bounds.W/H,
        /// 크기 = FontSize * LINE_HEIGHT * bounds.H.
        /// </summary>
        public void Render(Text text, Rect bounds)
        {
            if (text == null) return;

            CalcScale(text.FontSize, bounds.H, out float scaleX, out float scaleY);

            float originX = bounds.X + text.Position.x * bounds.W;
            float originY = bounds.Y + text.Position.y * bounds.H;

            Render(text, originX, originY, scaleX, scaleY);
        }

        // ── 정적함수 ─────────────────────────────────────────────────

        /// <summary>FontSize 와 기준 높이로 em 당 화면 크기를 계산한다. (scaleX 는 화면 비율 보정)</summary>
        public static void CalcScale(float fontSize, float baseHeight, out float scaleX, out float scaleY)
        {
            scaleY = fontSize * (float)TextMeshCreator.LINE_HEIGHT * baseHeight;
            scaleX = scaleY / UiScreen.Aspect;
        }

        /// <summary>
        /// 셰이더는 ShaderManager 가 소유한다. 여기서 CleanUp 하면
        /// 같은 셰이더를 공유하는 다른 모든 텍스트가 함께 죽는다.
        /// 해제는 ShaderManager.CleanupAll 에서 일괄 처리할 것.
        /// </summary>
        public void Dispose()
        {
            // 의도적으로 비어 있음.
        }
    }
}