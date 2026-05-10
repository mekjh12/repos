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

                // foreach 대신 for 루프 사용
                for (int i = 0; i < data.ActiveTileCount; i++)
                {
                    // 인덱서를 통해 TileData 구조체를 가져옴 (복사 발생, 하지만 힙 할당 없음)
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
