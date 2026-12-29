//? #version 430 core
// ══════════════════════════════════════════════════════════════
//  inc_crown_light.glsl — 나무가 자기 잎에 가려지고 남는 햇빛의 비율
//
//  섀도맵에는 가까운 나무만 메시로 그린다. 먼 나무는 판이라 자기 잎의 그늘이 없어 해를 정면으로 받은 것처럼 밝다.
//  잎(TreeWindInstanced.frag)과 임포스터(TreeImpostor.frag)가 이 값을 G-버퍼 알베도의 A 에 적고,
//  디퍼드 셰이더가 나무를 판으로 그리는 거리에서만 곱한다.
//
//  값은 섀도맵으로 그린 가까운 나무에서 잰 평균이다 (수종 8개, 태양 고도 15 ~ 50도, 여덟 방향).
//  수관이 해를 보는 쪽은 약 65%, 옆은 35%, 해를 등진 쪽은 거의 0 이다.
// ══════════════════════════════════════════════════════════════
#ifndef INC_CROWN_LIGHT_GLSL
#define INC_CROWN_LIGHT_GLSL

const float CROWN_LIGHT_SIDE  = 0.345;      // 해와 직각인 쪽 (N·L = 0) 이 받는 햇빛의 비율
const float CROWN_LIGHT_SLOPE = 0.335;      // N·L 이 1 늘 때마다 더 받는 비율

// N = 투과를 넣기 전의 법선 (ApplyLeafTransmission 앞), L = 해를 향하는 방향
float GetCrownLight(vec3 N, vec3 L)
{
    return clamp(CROWN_LIGHT_SIDE + CROWN_LIGHT_SLOPE * dot(N, L), 0.0, 1.0);
}

#endif