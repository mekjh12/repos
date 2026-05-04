using Occlusion;
using OpenGL;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Terrain
{
    public class HiZBufferRenderer
    {
        // ===================================================================
        // 상수 정의
        // ===================================================================

        protected const int POSITION_ATTRIB = 0;    // 위치 속성 위치
        protected const int TEXCOORD_ATTRIB = 1;    // 텍스처 좌표 속성 위치
        protected const int PATCH_VERTICES = 4;     // 패치 정점 수

        protected TerrainDepthShader _terrainDepthShader;   // 간단지형 쉐이더

        public HiZBufferRenderer(string projectPath)
        {
            //  쉐이더 초기화
            if (_terrainDepthShader == null) _terrainDepthShader = new TerrainDepthShader(projectPath);
        }


        // ===================================================================
        // 지형 렌더링
        // ===================================================================
        /// <summary>
        /// 지형을 간단하게 그려 지평선 깊이맵을 생성합니다.
        /// HiZ 목적상 고해상도 타일(3×3)만 렌더링합니다.
        /// </summary>
        public void RenderTerrainDepth(TerrainDepthRenderData data, float baseHeight, float maxHeight)
        {
            TerrainDepthShader shader = _terrainDepthShader;
            shader.Bind();
            shader.LoadBaseMaxTerrainHeight(baseHeight, maxHeight);
            shader.SetInt("gHeightMap", 0);

            Gl.PatchParameter(PatchParameterName.PatchVertices, PATCH_VERTICES);

            try
            {
                Gl.BindVertexArray(data.VAO);
                Gl.EnableVertexAttribArray(POSITION_ATTRIB);
                Gl.EnableVertexAttribArray(TEXCOORD_ATTRIB);
                Gl.BindBuffer(BufferTarget.ElementArrayBuffer, data.IBO);

                foreach (var (heightMapTextureId, worldMatrix) in data.Tiles)
                {
                    Gl.ActiveTexture(TextureUnit.Texture0);
                    Gl.BindTexture(TextureTarget.Texture2d, heightMapTextureId);
                    shader.LoadModelMatrix(worldMatrix);
                    Gl.DrawElements(PrimitiveType.Patches, data.Count, DrawElementsType.UnsignedInt, IntPtr.Zero);
                }
            }
            finally
            {
                Gl.DisableVertexAttribArray(TEXCOORD_ATTRIB);
                Gl.DisableVertexAttribArray(POSITION_ATTRIB);
                Gl.BindVertexArray(0);
                shader.Unbind();
            }
        }

    }
}
