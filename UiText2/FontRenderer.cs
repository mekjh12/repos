using Common;
using OpenGL;
using System;

namespace UiText2
{
    /// <summary>
    /// OpenGL 셰이더로 Text 를 화면에 그린다.
    ///
    /// ── 좌표 규약 (중요) ────────────────────────────────────────────────
    ///  1) TextMeshCreator.FillText 가 버텍스를 이미 NDC 로 구워 넣는다.
    ///         px = ( 2 * localX) - 1
    ///         py = (-2 * localY) + 1      (localX/Y 는 0~1, Y 는 top-down)
    ///
    ///  2) font.vert 가 translation 에 vec2(2, -2) 를 곱해서 더한다.
    ///         gl_Position = in_position + translation * vec2(2.0, -2.0)
    ///
    ///  3) 따라서 여기서는 0~1 스크린 좌표를 "변환 없이 그대로" 넘기면 된다.
    ///         최종 X = ( 2*localX - 1) + 2*worldX = 2*(localX + worldX) - 1
    ///         최종 Y = (-2*localY + 1) - 2*worldY = 1 - 2*(localY + worldY)
    ///
    ///  ※ 여기에 직접 *2 나 부호 반전을 넣으면 이중 변환이 되어 글자가
    ///     두 배로 움직이고 상하가 뒤집힌다. 건드리지 말 것.
    /// ────────────────────────────────────────────────────────────────────
    /// </summary>
    public sealed class FontRenderer : IDisposable
    {
        private readonly FontShader _shader;

        public FontRenderer()
        {
            // RectRenderer 와 동일하게 셰이더 자가 등록을 보장한다.
            // (등록 전에 GetShader 를 호출하면 null 이 돌아와 조용히 아무것도 안 그려진다)
            if (!ShaderManager.Instance.HasShader(nameof(FontShader)))
                ShaderManager.Instance.AddShader(new FontShader(TextGLConfig.ProjectPath));

            _shader = ShaderManager.Instance.GetShader<FontShader>();
        }

        /// <summary>
        /// text 를 bounds(0~1 스크린 좌표) 안에 렌더링한다.
        /// </summary>
        public void Render(Text text, Rect bounds)
        {
            if (text == null || !text.IsVisible || text.ActiveVertexCount == 0) return;

            FontFamily family = text.FontFamily;
            if (family == null || family.TextureAtlas == 0) return;

            // Text.Position (부모 bounds 내 0~1 오프셋) → 0~1 스크린 좌표.
            // 셰이더가 NDC 변환을 담당하므로 추가 변환 없음.
            float screenX = bounds.X + text.Position.x * bounds.W;
            float screenY = bounds.Y + text.Position.y * bounds.H;

            // UI 는 화면 정렬 2D 쿼드. 3D 패스가 켜 둔 컬링/깊이 상태를 끄고
            // 끝나면 원래대로 되돌린다. (RectRenderer 와 동일한 규약)
            bool cullWasOn = Gl.IsEnabled(EnableCap.CullFace);
            bool depthWasOn = Gl.IsEnabled(EnableCap.DepthTest);
            bool blendWasOn = Gl.IsEnabled(EnableCap.Blend);

            if (cullWasOn) Gl.Disable(EnableCap.CullFace);
            if (depthWasOn) Gl.Disable(EnableCap.DepthTest);
            if (!blendWasOn) Gl.Enable(EnableCap.Blend);

            Gl.BlendEquation(BlendEquationMode.FuncAdd);
            Gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);

            _shader.Bind();
            Gl.ActiveTexture(TextureUnit.Texture0);
            Gl.BindTexture(TextureTarget.Texture2d, family.TextureAtlas);

            Gl.BindVertexArray(text.VAO);
            Gl.EnableVertexAttribArray(0);
            Gl.EnableVertexAttribArray(1);

            // Alpha 를 색상 알파에 곱해 반영 (구조체 복사 — 힙 할당 없음)
            Vertex4f colour = text.Color;
            colour.w *= text.Alpha;

            _shader.LoadColour(colour);
            _shader.LoadTranslation(new Vertex2f(screenX, screenY));

            Gl.DrawArrays(PrimitiveType.Triangles, 0, text.ActiveVertexCount);

            Gl.DisableVertexAttribArray(0);
            Gl.DisableVertexAttribArray(1);
            Gl.BindVertexArray(0);

            _shader.Unbind();

            if (cullWasOn) Gl.Enable(EnableCap.CullFace);
            if (depthWasOn) Gl.Enable(EnableCap.DepthTest);
            if (!blendWasOn) Gl.Disable(EnableCap.Blend);
        }

        /// <summary>
        /// 셰이더는 ShaderManager 가 소유한다. 여기서 CleanUp 하면
        /// 같은 셰이더를 공유하는 다른 모든 텍스트가 함께 죽는다.
        /// 해제는 ShaderManager 쪽에서 일괄 처리할 것.
        /// </summary>
        public void Dispose()
        {
            // 의도적으로 비어 있음.
        }
    }
}