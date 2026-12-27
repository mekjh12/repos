#version 430 core
// ══════════════════════════════════════════════════════════════
//  FarWaterReflect.frag — 먼 물에 비친 것 (절반 해상도, RiverReflection)
//
//  FarWater.vert 로 지평선 아래를 덮는다. 땅 셰이더가 물이라고 표시한 픽셀만 구한다
// ══════════════════════════════════════════════════════════════
#include "inc_water_trace.glsl"

uniform sampler2D gNormal;                  // G-버퍼의 셰이딩 모델

out vec4 fragColor;

void main()
{
    ivec2 pixel = ivec2(gl_FragCoord.xy) * 2;
    if (int(texelFetch(gNormal, pixel, 0).a * 3.0 + 0.5) != GM_WATER) discard;

    float viewZ = GBufDecodeDepth(texelFetch(gDepth, pixel, 0).r);
    vec2  ndc   = (vec2(pixel) + 0.5) / uScreenSize * 2.0 - 1.0;
    vec3  from  = transpose(mat3(camera.view)) * (vec3(ndc.x / camera.proj[0][0], ndc.y / camera.proj[1][1], 1.0) * viewZ);
    fragColor = vec4(GetReflection(from, 0.02), 1.0);       // 먼 땅은 거칠어 울퉁불퉁하다. 여유를 크게 두어 제 바닥에 걸리지 않게 한다
}
