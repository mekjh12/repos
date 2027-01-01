using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Common
{
    /// <summary>
    /// UBO 바인딩 포인트 모음. GLSL 의 layout(std140, binding = N) 과 같은 값이어야 한다.
    /// </summary>
    public static class UboBindings
    {
        public const int Camera = 0;
        public const int Lighting = 1;
        public const int Atmosphere = 2;   // DeferredShadingShader.BINDING_ATMOSPHERE 와 같은 값
        public const int Terrain = 3;
        public const int Shadow = 4;       // 디퍼드 셰이더의 ShadowBlock
        public const int Grass = 5;        // 풀밭의 밀도와 색 (GrassGround, inc_grass_density.glsl 의 GrassGroundBlock)
        public const int Cloud = 6;        // 구름 파라미터 (inc_cloud.glsl 의 CloudBlock)
        public const int TerrainTextures = 7;   // BindlessTerrainTextures.UBO_BINDING 과 같은 값
        public const int Fog = 8;          // 안개 (FogRenderer, inc_fog.glsl 의 FogBlock)
        public const int SunShade = 9;     // 산과 구름의 그림자 (SunShadeRenderer, inc_sun_shade.glsl 의 SunShadeBlock)
        public const int Bone = 10;        // Animate 의 BoneMatrixUBO 와 같은 값
        public const int LocalLight = 11;  // 점광원과 스폿광 (LocalLightRenderer, inc_local_light.glsl 의 LocalLightBlock)
    }
}