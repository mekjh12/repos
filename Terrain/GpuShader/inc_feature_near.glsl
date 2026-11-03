//? #version 450 core
#extension GL_ARB_bindless_texture : require

#ifndef INC_FEATURE_NEAR_GLSL
#define INC_FEATURE_NEAR_GLSL

#include "inc_terrain_params.glsl"
#include "inc_terrain_handles.glsl"
#include "inc_triplanar.glsl"
#include "inc_feature_masks.glsl"
#include "inc_terrain_blend.glsl"   // TerrainTexScale()

uniform float uNearFeatureOffsetM;   //= 0.0     // 피처맵 샘플 오프셋(m = 텍셀), 양수면 -방향으로 당김

// ══════════════════════════════════════════════════════════════
//  근거리(존) 피처 — 존 피처맵 비트플래그 직접 샘플링
//
//  피처맵 : R8ui (WATER_DIST[7:4] WATER[3] ROAD[2:1] ROAD[0])
//           픽셀 단위 이진 분류 → SDF 없이 마스크 직접 생성
//  도로   : worldPos.xy UV 탑다운 샘플 (존 경계 이음새 없음)
//  강     : 수면(bed) / 강변(bank) 비트플래그로 구분
// ══════════════════════════════════════════════════════════════

// ── 파라미터 ──────────────────────────────────────────────────
uniform uvec2 uZoneFeatureHandle;    // 존 피처맵 R8ui

uniform float uNearRoadSlopeStart;   //= 0.766   // 도로 페이드 시작 normal.z (≈40°)
uniform float uNearRoadSlopeEnd;     //= 0.966   // 도로 완전 표시 normal.z (≈15°)
uniform float uNearRoadTint;         //= 1.0     // 도로 텍스처 → 등급색 틴트 강도 (0=텍스처, 1=단색)

// ── 비트플래그 → FeatureMasks ────────────────────────────────
// zoneUV : 존 UV (0~1)
// bits   : R8ui 픽셀
//   [7:4] WATER_DIST — 수면까지 거리 (0=수면, 10이상=일반지형)
//   [3]   WATER      — 수면 여부
//   [2:1] ROAD       — 도로 등급 (0=없음, 1=소로, 2=주요, 3=고속)
//   [0]   (예약)
FeatureMasks NearBitFeatureMasks(vec2 zoneUV)
{
    FeatureMasks m;
    m.water = 0.0; m.motorway = 0.0; m.road = 0.0;
    m.path  = 0.0; m.riverBank = 0.0;

    if (!IsValid(uZoneFeatureHandle)) return m;

    uint bits      = texture(usampler2D(uZoneFeatureHandle), zoneUV).r;
    bool isWater   = (bits & 0x08u) != 0u;
    uint roadGrade = (bits >> 1u) & 0x03u;
    uint wdist     = (bits >> 4u) & 0x0Fu;

    m.water    = isWater ? 1.0 : 0.0;
    m.path     = (!isWater && roadGrade == 1u) ? 1.0 : 0.0;
    m.road     = (!isWater && roadGrade == 2u) ? 1.0 : 0.0;
    m.motorway = (!isWater && roadGrade == 3u) ? 1.0 : 0.0;

    // 강변 : 수면 아닌 픽셀 중 수면과 인접한 곳 (wdist 가 작을수록 강하게)
    if (!isWater && wdist > 0u)
        m.riverBank = 1.0 - clamp(float(wdist) / 10.0, 0.0, 1.0);

    return m;
}

// ── 도로 텍스처 틴트 ─────────────────────────────────────────
vec3 TintRoad(vec3 roadTex, vec3 classColor)
{
    return mix(roadTex, classColor, uNearRoadTint);
}

// ── 텍스처 오버레이 ──────────────────────────────────────────
// color    : TerrainBaseColor() 결과
// worldPos : 월드 좌표
// normal   : 월드 법선 (경사 판정용)
// m        : NearBitFeatureMasks() 결과
vec4 ApplyTexturedFeatureOverlay(vec4 color, vec3 worldPos, vec3 normal,
                                 FeatureMasks m)
{
    // 피처가 하나도 없으면 조기 반환
    if (m.water <= 0.0 && m.motorway <= 0.0 && m.road <= 0.0
     && m.path  <= 0.0 && m.riverBank <= 0.0) return color;

    float uvScale = TerrainTexScale() * 20.0;

    // ── 도로 (경사가 급하면 숨김) ────────────────────────────
    float slopeFade = smoothstep(uNearRoadSlopeStart, uNearRoadSlopeEnd, normal.z);
    float roadAny   = max(max(m.path, m.road), m.motorway) * slopeFade;
    if (roadAny > 0.0)
    {
        vec3 roadTex = texture(sampler2D(terrainHandles[H_ROAD]), worldPos.xy * uvScale).rgb;
        color.rgb = mix(color.rgb, TintRoad(roadTex, ROAD_LOW_COLOR),  m.path     * slopeFade);
        color.rgb = mix(color.rgb, TintRoad(roadTex, ROAD_MID_COLOR),  m.road     * slopeFade);
        color.rgb = mix(color.rgb, TintRoad(roadTex, ROAD_HIGH_COLOR), m.motorway * slopeFade);
    }

    // ── 강 : 수면(bed) / 강변(bank) ──────────────────────────
    if (m.water > 0.0 || m.riverBank > 0.0)
    {
        vec4 bankTex = GetTriplanarMicroMacro(terrainHandles[H_RIVER],   worldPos, normal, uvScale);
        vec4 bedTex  = GetTriplanarMicroMacro(terrainHandles[H_GROUND1], worldPos, normal, uvScale);

        // 수면 픽셀 → 강바닥, 강변 픽셀 → 강둑
        vec4  inner      = mix(bankTex, bedTex, m.water);
        float waterBlend = max(m.water, m.riverBank);
        color = mix(color, inner, clamp(waterBlend, 0.0, 1.0));
    }

    return color;
}

#endif // INC_FEATURE_NEAR_GLSL