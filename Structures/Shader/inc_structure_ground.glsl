// ══════════════════════════════════════════════════════════════
//  inc_structure_ground.glsl — 구조물을 화면의 땅에 맞춰 옮기는 정도
//
//  지형은 존 창의 가장자리에서 정밀한 높이를 거친 높이로 섞는다. terrain_near.tes 의 hiWeight 와 같은 식이어야 한다
//  컴퓨트(거르기)와 버텍스(그리기)가 함께 쓴다
// ══════════════════════════════════════════════════════════════
#ifndef INC_STRUCTURE_GROUND_GLSL
#define INC_STRUCTURE_GROUND_GLSL

uniform vec4  uGroundWindow;            // 지금 존 창 (월드 min xy, max xy)
uniform vec4  uGroundPreviousWindow;    // 앞의 존 창
uniform vec4  uGroundBlend;             // x = 창이 옮겨 간 정도, y = 섞는 폭 (m), zw = 카메라 (월드 xy)

float GetWindowWeight(vec2 p, vec4 window)
{
    vec2 inside = min(p - window.xy, window.zw - p);
    return smoothstep(0.0, uGroundBlend.y, min(inside.x, inside.y));
}

// 정밀한 높이의 비율. local = 존 원점 기준 자리, zoneEye = 존 원점 기준 카메라 자리, zoneBlend = 존의 로딩 페이드
float GetHighWeight(vec2 local, vec2 zoneEye, float zoneBlend)
{
    vec2 world = uGroundBlend.zw - zoneEye + local;
    return zoneBlend * mix(GetWindowWeight(world, uGroundPreviousWindow), GetWindowWeight(world, uGroundWindow), uGroundBlend.x);
}

#endif