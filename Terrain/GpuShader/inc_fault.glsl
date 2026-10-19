#ifndef INC_FAULT_GLSL
#define INC_FAULT_GLSL

#include "inc_terrain_params.glsl"

// 단층(Fault) 변위 및 영향 구역 마스크 적용
// 텍스처 채널 : R = 수직 변위량, G = 단층 영향 구역 거리

uniform sampler2D uFaultTexture;
uniform bool      uHasFaultMap;   // 단층 맵 사용 여부 (없으면 무변환)

// p            : 입력 월드 좌표 (p.z = 높이)
// faultZoneMask: 단층 영향 구역 가중치 출력 (0=외부, 1=단층 중심부)
// 반환값       : 단층 변위가 적용된 좌표
vec3 ApplyFaultSystem(vec3 p, out float faultZoneMask)
{
    faultZoneMask = 0.0;
    if (!uHasFaultMap) return p;

    vec3 fd = texture(uFaultTexture, p.xy * uFaultMapScale).rgb;

    // G채널 : 단층선까지의 거리 → uFaultZoneWidth 이내일수록 1에 가까운 마스크
    faultZoneMask = 1.0 - smoothstep(0.0, uFaultZoneWidth, fd.g);

    // R채널 : [0,1] → [-1,+1] 변환 후 스케일 적용하여 수직 변위
    p.z += (fd.r * 2.0 - 1.0) * uFaultDisplacementScale;

    return p;
}

#endif // INC_FAULT_GLSL