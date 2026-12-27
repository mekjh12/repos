//? #version 450 core
#extension GL_ARB_bindless_texture : require

#ifndef INC_TRIPLANAR_GLSL
#define INC_TRIPLANAR_GLSL

#include "inc_terrain_params.glsl"
#include "inc_camera.glsl"

bool IsValid(uvec2 h) { return (h.x | h.y) != 0u; }

// 절벽 면의 자리 (가로, 높이) → 그림의 자리. 그림의 첫 줄이 위로 가게 세운다
// 그래야 물때가 흐른 자국처럼 위아래가 있는 그림이 어느 쪽 절벽에서나 바로 선다
vec2 WallUV(vec2 sideAndHeight) { return vec2(sideAndHeight.x, -sideAndHeight.y); }

vec4 GetTriplanar(sampler2D tex, vec3 p, vec3 n, float scale, vec3 camPos, float fadeDistance)
{
    vec3 w = pow(abs(n), vec3(4.0));
    w /= (w.x + w.y + w.z);

    float camDist = length(camPos - p);
    float fade    = clamp(camDist / fadeDistance, 0.0, 1.0);
    float s       = mix(scale, scale * 0.1, fade);

    return texture(tex, WallUV(p.yz) * s) * w.x
         + texture(tex, WallUV(p.xz) * s) * w.y
         + texture(tex, p.xy * s) * w.z;
}

// bindless 오버로드
vec4 GetTriplanar(uvec2 handle, vec3 p, vec3 n, float scale)
{
    if (!IsValid(handle)) return MISSING_TEX;
    float camDist = length(cameraPos - p);
    float fade    = clamp(camDist / TRIPLANAR_FADE_DISTANCE, 0.0, 1.0);
    float s       = mix(scale, scale * 0.1, fade);

    vec3 w = pow(abs(n), vec3(4.0));
    w /= (w.x + w.y + w.z);

    sampler2D tex = sampler2D(handle);
    return texture(tex, WallUV(p.yz) * s) * w.x
         + texture(tex, WallUV(p.xz) * s) * w.y
         + texture(tex, p.xy * s) * w.z;
}

// ── micro/macro 2단 트라이플래너 (근거리용) ──────────────────────
//
// GetTriplanar 는 거리에 따라 UV 스케일 자체를 lerp 하므로
// 카메라가 움직이면 무늬가 늘어나며 흘러간다(swimming).
// 여기서는 두 고정 스케일(scale, scale×0.1)을 각각 샘플링한 뒤
// 결과 색을 거리로 섞는다 → 무늬는 고정, 디테일만 서서히 바뀐다.
// 비용: TRIPLANAR_FADE_DISTANCE 안 6회 (3면 × 2스케일), 밖 3회 (macro만)
//
// ※ 비균일 분기 안의 texture() 는 암시적 미분이 정의되지 않아 밉맵 선택이 깨진다.
//   그래서 호출부가 분기 전에 dFdx/dFdy 를 구해 넘기고, 여기서는 textureGrad 로 쓴다.
//   미분이 명시돼 있으므로 거리로 분기해 micro 를 건너뛰어도 안전하다.
// ※ dFdx 는 프래그먼트 전용이다. 이 파일은 IsValid() 때문에 TCS/TES 에도
//   include 되므로 여기서는 dFdx 를 호출하지 않는다.

// |n|^4 정규화 가중치
vec3 TriplanarWeights(vec3 n)
{
    vec3 w = pow(abs(n), vec3(4.0));
    return w / (w.x + w.y + w.z);
}

// 단일 스케일 3면 샘플
vec4 TriplanarSample(sampler2D tex, vec3 p, vec3 w, float s)
{
    return texture(tex, WallUV(p.yz) * s) * w.x
         + texture(tex, WallUV(p.xz) * s) * w.y
         + texture(tex, p.xy * s) * w.z;
}

// 단일 스케일 3면 샘플 — 미분 명시 버전
// dpdx, dpdy : 분기 밖에서 구한 dFdx(p), dFdy(p)
vec4 TriplanarSampleGrad(sampler2D tex, vec3 p, vec3 dpdx, vec3 dpdy, vec3 w, float s)
{
    return textureGrad(tex, WallUV(p.yz) * s, WallUV(dpdx.yz) * s, WallUV(dpdy.yz) * s) * w.x
         + textureGrad(tex, WallUV(p.xz) * s, WallUV(dpdx.xz) * s, WallUV(dpdy.xz) * s) * w.y
         + textureGrad(tex, p.xy * s, dpdx.xy * s, dpdy.xy * s) * w.z;
}

// handle     : bindless 텍스처 핸들 (0이면 MISSING_TEX)
// p          : 월드 좌표
// dpdx, dpdy : 호출부(프래그먼트, 균일 흐름)에서 구한 dFdx(p), dFdy(p)
// n          : 월드 법선
// scale      : micro UV 스케일 (macro = scale × 0.1)
vec4 GetTriplanarMicroMacro(uvec2 handle, vec3 p, vec3 dpdx, vec3 dpdy, vec3 n, float scale)
{
    if (!IsValid(handle)) return MISSING_TEX;

    vec3      w   = TriplanarWeights(n);
    sampler2D tex = sampler2D(handle);

    float fade  = clamp(length(cameraPos - p) / TRIPLANAR_FADE_DISTANCE, 0.0, 1.0);
    vec4  macro = TriplanarSampleGrad(tex, p, dpdx, dpdy, w, scale * 0.1);

    // fade = 1 이면 micro 비중이 0 → 샘플 생략 (mid/far 원거리 비용 유지)
    if (fade >= 1.0) return macro;

    vec4 micro = TriplanarSampleGrad(tex, p, dpdx, dpdy, w, scale);
    return mix(micro, macro, fade);
}

#endif
