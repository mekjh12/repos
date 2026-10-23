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

float ComputeFadeTBetweenFarMid(int state)
{
    if (state == TILE_STABLE) return 1.0;
    float t = clamp((time - uFadeStartTime) / max(uFadeDuration, 1e-4), 0.0, 1.0);
    return (state == TILE_FADE_IN) ? t : 1.0 - t;
}

#endif