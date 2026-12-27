//? #version 450 core
#extension GL_ARB_bindless_texture : require

// ══════════════════════════════════════════════════════════════
//  inc_grass_ground.glsl — 풀이 날 땅을 읽는 함수. 포기 심기(plant_place.comp)가 쓴다
//
//  존 그림(고도, 편집 마스크, 마당 마스크)은 257 텍셀의 코너 정렬이고, 피처맵은 1 m 격자이다
// ══════════════════════════════════════════════════════════════
#ifndef INC_GRASS_GROUND_GLSL
#define INC_GRASS_GROUND_GLSL

#include "./../Grass/inc_grass_density.glsl"    // gGrassMaskB, GHash22()

// ── 구조물 자리 ──────────────────────────────────────────────
// 기단처럼 땅을 덮은 회전 사각형. C# : PlantField
struct GrassClearRect
{
    vec4 place;     // xy = 중심 (월드), zw = cos, sin (수직축 회전)
    vec4 size;      // xy = 가로, 세로 절반 (m), z = 바위인가 (0, 1)
};
layout(std430, binding = 14) readonly buffer GrassClearRects { GrassClearRect clearRects[]; };
uniform int uGrassClearCount = 0;                 // 사각형 수, 0 = 없음

bool IsInClearRect(GrassClearRect r, vec2 worldXY)
{
    vec2 rel = worldXY - r.place.xy;
    vec2 p   = vec2(rel.x * r.place.z + rel.y * r.place.w, -rel.x * r.place.w + rel.y * r.place.z);
    return abs(p.x) <= r.size.x && abs(p.y) <= r.size.y;
}

// 사각형까지의 거리 (m). 안이면 0 이하이다
// 바위는 덮은 자리(타원)의 안팎만 가른다. 바위 옆에는 집 둘레와 달리 키 큰 풀도 난다
float GetClearRectDistance(GrassClearRect r, vec2 worldXY)
{
    vec2 rel  = worldXY - r.place.xy;
    vec2 p    = vec2(rel.x * r.place.z + rel.y * r.place.w, -rel.x * r.place.w + rel.y * r.place.z);
    if (r.size.z > 0.5) return length(p / r.size.xy) < 1.0 ? -1.0 : 1.0e9;
    vec2 away = abs(p) - r.size.xy;
    return length(max(away, vec2(0.0))) + min(max(away.x, away.y), 0.0);
}

// ── 존 그림 ──────────────────────────────────────────────────
// 코너 정렬 그림을 읽는다. texSize 는 분기 밖에서 한 번만 구한 크기
float SampleElevFast(sampler2D hm, vec2 uv, vec2 texSize)
{
    vec2 sampleUV = (uv * (texSize - 1.0) + 0.5) / texSize;
    return textureLod(hm, sampleUV, 0.0).r;
}

// 피처맵 비트 한 번. 샘플 위치를 gGrassMaskB.w m 만큼 흔들어, 경계가 1 m 격자 계단이 아니라 들쭉날쭉한 띠가 되게 한다
// 디코드와 밀도 식은 GrassFeatureDensityBits() 를 쓴다
uint FetchFeatureBits(usampler2D feat, ivec2 featSize, vec2 zoneUV, vec2 zoneSize, vec2 worldXY)
{
    vec2  jit = (GHash22(worldXY * 2.17 + 3.3) * 2.0 - 1.0) * gGrassMaskB.w;
    vec2  uv  = zoneUV + jit / zoneSize;
    ivec2 t   = clamp(ivec2(floor(uv * vec2(featSize))), ivec2(0), featSize - 1);
    return texelFetch(feat, t, 0).r;
}

#endif