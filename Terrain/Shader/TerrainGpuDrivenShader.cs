using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Terrain
{
    using Common;
    using OpenGL;

    namespace Terrain
    {
        /// <summary>
        /// GPU Driven 지형 렌더링 셰이더 (Bindless Texture 기반)
        /// - SSBO binding=1 : 가시 인덱스
        /// - SSBO binding=0 : AABB (tileX, tileY, heightMapIndex 포함)
        /// - SSBO binding=4 : Bindless 하이트맵 핸들 배열
        /// 텍스처 유닛:
        /// - 높이맵은 Bindless로 접근 (유닛 없음)
        /// </summary>
        public class TerrainGpuDrivenShader : ShaderProgramBase
        {
            const string VERT = @"\Terrain\Shader\gpu_terrain.vert";
            const string TCS = @"\Terrain\Shader\gpu_terrain.tcs";
            const string TES = @"\Terrain\Shader\gpu_terrain.tes";
            const string FRAG = @"\Terrain\Shader\gpu_terrain.frag";

            private int loc_tileSize;
            private int loc_tileHeightScale;

            public TerrainGpuDrivenShader(string projectPath) : base()
            {
                _name = nameof(TerrainGpuDrivenShader);
                VertFileName = projectPath + VERT;
                TcsFileName = projectPath + TCS;
                TesFileName = projectPath + TES;
                FragFileName = projectPath + FRAG;
                InitCompileShader();
            }

            protected override void BindAttributes()
            {
                base.BindAttribute(0, "position");  // vec2 (0~1 로컬 UV)
            }

            protected override void GetAllUniformLocations()
            {
                loc_tileSize = GetUniformLocation("uTileSize");
                loc_tileHeightScale = GetUniformLocation("uHeightScale");
            }

            public void LoadTileSize(float tileSize)
                => Gl.Uniform1(loc_tileSize, tileSize);

            public void LoadHeightScale(float scale)
                => Gl.Uniform1(loc_tileHeightScale, scale);
        }
    }
}
