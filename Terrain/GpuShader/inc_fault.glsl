//? #version 450 core
#extension GL_ARB_bindless_texture : require

#ifndef INC_FAULT_GLSL
#define INC_FAULT_GLSL

#include "inc_terrain_params.glsl"

// p            : 입력 월드 좌표 (p.z = 높이)
// dpdx, dpdy   : p 의 화면 미분. 호출부가 분기 밖에서 구해 넘긴다
// faultZoneMask: 단층 영향 구역 가중치 출력 (0=외부, 1=단층 중심부)
// 반환값       : 단층 변위가 적용된 좌표
vec3 ApplyFaultSystem(uvec2 handle, vec3 p, vec3 dpdx, vec3 dpdy, out float faultZoneMask)
{
    faultZoneMask = 0.0;
    if ((handle.x | handle.y) == 0u) return p;

    vec3 fd = textureGrad(sampler2D(handle), p.xy * uFaultMapScale, dpdx.xy * uFaultMapScale, dpdy.xy * uFaultMapScale).rgb;
    faultZoneMask = 1.0 - smoothstep(0.0, uFaultZoneWidth, fd.g);
    p.z += (fd.r * 2.0 - 1.0) * uFaultDisplacementScale;
    return p;
}

#endif // INC_FAULT_GLSL