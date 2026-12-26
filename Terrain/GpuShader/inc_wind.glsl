//? #version 430 core
// ══════════════════════════════════════════════════════════════
//  inc_wind.glsl — 풀과 나무가 함께 읽는 바람
//
//  돌풍의 무늬가 바람 방향으로 흘러간다. 무늬는 바람 방향으로 짧고 옆으로 길어, 들판에 물결의 줄이 생긴다
//  C# : Common.Wind
// ══════════════════════════════════════════════════════════════
#ifndef INC_WIND_GLSL
#define INC_WIND_GLSL

#include "./../Grass/inc_grass_noise.glsl"  // GNoise()

uniform vec4 uWindFlow = vec4(1.0, 0.0, 0.0, 0.0);     // xy = 바람이 불어 가는 방향, z = 돌풍이 흘러간 거리 (m), w = 시계 (초)

// 그 자리의 돌풍 (0 = 잔잔함, 1 = 가장 셈). xy = 월드
float GetGust(vec2 xy)
{
    float along  = dot(xy, uWindFlow.xy) - uWindFlow.z;
    float across = dot(xy, vec2(-uWindFlow.y, uWindFlow.x));
    float wave   = GNoise(vec2(along / 15.0, across / 38.0));                           // 물결 하나
    float squall = GNoise(vec2(along / 70.0 + 13.7, across / 90.0 + 5.3));              // 물결이 센 곳과 약한 곳
    return smoothstep(0.20, 0.90, wave) * mix(0.35, 1.0, squall);
}

#endif