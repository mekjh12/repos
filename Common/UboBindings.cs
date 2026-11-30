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
    }
}