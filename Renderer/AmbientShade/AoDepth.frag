#version 430 core
// 구석의 그늘 1: 깊이(m)를 절반 해상도로 줄여 적는다. 풀과 나뭇잎은 음수로 적는다 (AmbientShade)
#include "./../../Shader/DeferredShader/inc_gbuffer.glsl"

uniform sampler2D gNormal;
uniform sampler2D gDepth;

out float fragDepth;

void main()
{
    ivec2 pixel = ivec2(gl_FragCoord.xy) * 2;
    float z     = GBufDecodeDepth(texelFetch(gDepth, pixel, 0).r);
    int   model = int(texelFetch(gNormal, pixel, 0).w * 3.0 + 0.5);
    fragDepth = model == GM_FOLIAGE ? -z : z;
}
