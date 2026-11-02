//? #version 450 core
#extension GL_ARB_bindless_texture : require

#ifndef INC_TRIPLANAR_GLSL
#define INC_TRIPLANAR_GLSL

#include "inc_terrain_params.glsl"
#include "inc_camera.glsl"

bool IsValid(uvec2 h) { return (h.x | h.y) != 0u; }

vec4 GetTriplanar(sampler2D tex, vec3 p, vec3 n, float scale, vec3 camPos, float fadeDistance)
{
    vec3 w = pow(abs(n), vec3(4.0));
    w /= (w.x + w.y + w.z);

    float camDist = length(camPos - p);
    float fade    = clamp(camDist / fadeDistance, 0.0, 1.0);
    float s       = mix(scale, scale * 0.1, fade);

    return texture(tex, p.zy * s) * w.x
         + texture(tex, p.xz * s) * w.y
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
    return texture(tex, p.zy * s) * w.x
         + texture(tex, p.xz * s) * w.y
         + texture(tex, p.xy * s) * w.z;
}

// ── micro/macro 2단 트라이플래너 (근거리용) ──────────────────────
//
// GetTriplanar 는 거리에 따라 UV 스케일 자체를 lerp 하므로
// 카메라가 움직이면 무늬가 늘어나며 흘러간다(swimming).
// 여기서는 두 고정 스케일(scale, scale×0.1)을 각각 샘플링한 뒤
// 결과 색을 거리로 섞는다 → 무늬는 고정, 디테일만 서서히 바뀐다.
// 비용: 6회 샘플 (3면 × 2스케일)
//
// ※ 거리로 분기해서 한쪽만 샘플링하지 않는다.
//   비균일 분기 안의 texture() 는 암시적 미분이 정의되지 않아
//   밉맵 선택이 깨질 수 있다.

// |n|^4 정규화 가중치
vec3 TriplanarWeights(vec3 n)
{
    vec3 w = pow(abs(n), vec3(4.0));
    return w / (w.x + w.y + w.z);
}

// 단일 스케일 3면 샘플
vec4 TriplanarSample(sampler2D tex, vec3 p, vec3 w, float s)
{
    return texture(tex, p.zy * s) * w.x
         + texture(tex, p.xz * s) * w.y
         + texture(tex, p.xy * s) * w.z;
}

// handle : bindless 텍스처 핸들 (0이면 MISSING_TEX)
// p      : 월드 좌표
// n      : 월드 법선
// scale  : micro UV 스케일 (macro = scale × 0.1)
vec4 GetTriplanarMicroMacro(uvec2 handle, vec3 p, vec3 n, float scale)
{
    if (!IsValid(handle)) return MISSING_TEX;

    vec3      w   = TriplanarWeights(n);
    sampler2D tex = sampler2D(handle);

    vec4 micro = TriplanarSample(tex, p, w, scale);
    vec4 macro = TriplanarSample(tex, p, w, scale * 0.1);

    float fade = clamp(length(cameraPos - p) / TRIPLANAR_FADE_DISTANCE, 0.0, 1.0);
    return mix(micro, macro, fade);
}

#endif
