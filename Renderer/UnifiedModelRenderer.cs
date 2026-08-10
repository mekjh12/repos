using Model3d;
using OpenGL;
using Shader;
using System;
using System.Reflection;

namespace Renderer
{
    public class UnifiedModelRenderer
    {
        private UnifiedTexturedModel _model;
        private UnlitShader _shader;
        private const int MAX_TEXTURES = 32;

        public UnifiedModelRenderer(UnifiedTexturedModel model, UnlitShader shader)
        {
            _model = model;
            _shader = shader;
        }

        public void SetModel(UnifiedTexturedModel model)
        {
            _model = model;
        }

        /// <summary>
        /// 렌더링
        /// </summary>
        public void Render(Matrix4x4f mvp, Matrix4x4f mv, bool isLighting = false)
        {
            if (_model.EnableCullFace)
            {
                Gl.Enable(EnableCap.CullFace);
                Gl.CullFace(_model.CullFaceMode);
            }
            else
            {
                Gl.Disable(EnableCap.CullFace);
            }

            _shader.Bind();
            {
                _shader.LoadTextureArray(_model.TextureIDArray);
                _shader.LoadTransforms(mvp, mv, Matrix4x4f.Identity);
                _shader.LoadEnableLighting(isLighting);

                Gl.BindVertexArray(_model.VaoID);
                Gl.DrawElements(
                    PrimitiveType.Triangles,
                    _model.IndexCount,
                    DrawElementsType.UnsignedInt,
                    IntPtr.Zero);
                Gl.BindVertexArray(0);
            }
            _shader.Unbind();

            Gl.Disable(EnableCap.CullFace);
        }

        public void Dispose()
        {
            foreach (uint texID in _model.TextureIDs)
            {
                Gl.DeleteTextures(texID);
            }

            if (_model.VaoID != 0)
                Gl.DeleteVertexArrays(_model.VaoID);
        }
    }
}