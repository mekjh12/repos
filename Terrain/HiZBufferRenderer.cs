using OpenGL;
using System;

namespace Terrain
{
    /// <summary>
    /// HiZ 깊이 피라미드 생성을 위해 지형을 Depth only로 렌더하는 클래스.
    /// 고해상도 타일(3×3)만 Tessellation 패치로 그려 HiZ용 깊이맵을 생성한다.
    /// </summary>
    public class HiZBufferRenderer
    {
        // ===================================================================
        // 상수 정의
        // ===================================================================
        protected const int POSITION_ATTRIB = 0;    // 위치 속성 위치
        protected const int TEXCOORD_ATTRIB = 1;    // 텍스처 좌표 속성 위치
        protected const int PATCH_VERTICES = 4;    // 패치 정점 수

        protected TerrainDepthShader _terrainDepthShader;

        public HiZBufferRenderer(string projectPath)
        {
            if (_terrainDepthShader == null) _terrainDepthShader = new TerrainDepthShader(projectPath);
        }

        // ===================================================================
        // 지형 렌더링
        // ===================================================================

        /// <summary>
        /// 지형을 Depth only로 렌더해 HiZ용 깊이맵을 생성한다.
        /// 고해상도 타일(3×3)만 Tessellation 패치로 렌더링한다.
        /// </summary>
        public void RenderTerrainDepth(TerrainDepthRenderData data)
        {
            TerrainDepthShader shader = _terrainDepthShader;
            shader.Bind();
            shader.SetInt("gHeightMap", 0);
            Gl.PatchParameter(PatchParameterName.PatchVertices, PATCH_VERTICES);

            try
            {
                Gl.BindVertexArray(data.VAO);
                Gl.EnableVertexAttribArray(POSITION_ATTRIB);
                Gl.EnableVertexAttribArray(TEXCOORD_ATTRIB);
                Gl.BindBuffer(BufferTarget.ElementArrayBuffer, data.IBO);

                // foreach 대신 for 사용 — 구조체 박싱 회피
                for (int i = 0; i < data.ActiveTileCount; i++)
                {
                    TileData tile = data[i];
                    shader.LoadBaseMaxTerrainHeight(tile.AABBHeight.x, tile.AABBHeight.y);
                    Gl.ActiveTexture(TextureUnit.Texture0);
                    Gl.BindTexture(TextureTarget.Texture2d, tile.HeightMapTextureId);
                    shader.LoadModelMatrix(tile.WorldMatrix);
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