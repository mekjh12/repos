//? #version 450 core

#ifndef INC_TILE_FADE_GLSL
#define INC_TILE_FADE_GLSL

#include "inc_camera.glsl"

uniform float uFadeStartTime;   //= 0.0
uniform float uFadeDuration;    //= 1.0
uniform float uFadeEdgeWidth;   //= 0.01  // (UV 기준, 높이맵 1~2텍셀 권장)

const int TILE_STABLE   = 0;
const int TILE_FADE_IN  = 1;
const int TILE_FADE_OUT = 2;

// UV 경계 근접도: 경계=1, 내부=0
float EdgeWeight(vec2 uv, float w)
{
    vec2  d = min(uv, 1.0 - uv);
    float m = min(d.x, d.y);
    return 1.0 - smoothstep(0.0, max(w, 1e-5), m);
}

// 일반, 페이드인, 페이드아웃 상태인지 여부에 따라 0부터 1사이 값으로 페이드 값을 반환한다. 변하기 시작하면 0이고 변하기가 끝나면 1이다.
float ComputeFadeTBetweenFarMid(int state)
{
    if (state == TILE_STABLE) return 1.0;
    float t = clamp((time - uFadeStartTime) / max(uFadeDuration, 1e-4), 0.0, 1.0);
    return (state == TILE_FADE_IN) ? t : 1.0 - t;
}

#endif