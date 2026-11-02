//? #version 450 core
#extension GL_ARB_bindless_texture : require

#ifndef INC_FEATURE_NEAR_GLSL
#define INC_FEATURE_NEAR_GLSL

#include "inc_terrain_params.glsl"
#include "inc_terrain_handles.glsl"
#include "inc_triplanar.glsl"
#include "inc_feature_masks.glsl"
#include "inc_sdf_feature.glsl"     // SdfDecode(), LineMask(..., texelM)
#include "inc_terrain_blend.glsl"   // TerrainTexScale()

// ══════════════════════════════════════════════════════════════
//  근거리(존) 피처 — mid 타일 SDF를 그대로 샘플링
//
//  SDF : 존이 속한 mid 타일 (1024m, 1024², RGBA8, ±160m)
//        R = 수계 signed / G = 고속도로 / B = 주요도로 / A = 소로
//  폭  : mid 의 iso × range 와 동일하게 맞춰 near↔mid 경계에서 폭이 이어진다
//        (고속도로 0.091×160 ≈ 14.6m, 주요도로 0.093×160 ≈ 14.9m, 소로 0.025×160 = 4.0m)
//  AA  : fwidth 기반 → 근거리에서 경계가 픽셀 단위로 선명
//
//  frag 사용 예:
//    vec2 tileUV  = (worldPos.xy - uLowWorldMin) / uLowWorldSize;
//    vec4 sdfDist = NearSdfDistances(tileUV);
//    vec4 sdfPP   = NearSdfPixelSize(sdfDist);
//    FeatureMasks masks = NearFeatureMasks(sdfDist, sdfPP);
//    ...
//    color = ApplyTexturedFeatureOverlay(color, worldPos, normal, masks, sdfDist, sdfPP);
// ══════════════════════════════════════════════════════════════

// ── 파라미터 ──────────────────────────────────────────────────
uniform float uNearSdfRangeM;        //= 160.0   // mid 타일 SDF 인코딩 범위(m)
uniform float uNearSdfTexelM;        //= 1.0     // mid 타일 SDF 텍셀 크기(m) = 1024m / 1024

uniform float uNearMotorwayHalfWM;   //= 14.6    // 고속도로 반폭(m)
uniform float uNearPrimaryHalfWM;    //= 14.9    // 주요도로 반폭(m)
uniform float uNearLowroadHalfWM;    //= 4.0     // 소로 반폭(m)

uniform float uNearWaterOffsetM;     //= 3.0     // 수면 경계를 안쪽으로 당기는 거리(m) — mid 와 동일
uniform float uNearRiverBankWidthM;  //= 14.0    // 수면 경계 → 강바닥까지 강둑 텍스처 폭(m)

uniform float uNearRoadSlopeStart;   //= 0.766   // 도로 페이드 시작 normal.z (≈40°)
uniform float uNearRoadSlopeEnd;     //= 0.966   // 도로 완전 표시 normal.z (≈15°)
uniform float uNearRoadTint;         //= 1.0     // 도로 텍스처 → 등급색 틴트 강도 (0=텍스처, 1=mid 단색)

// ── SDF 디코딩 ───────────────────────────────────────────────
// tileUV : 존이 속한 mid 타일 기준 UV (0~1)
//          mid frag 와 동일하게 하프텍셀 보정 없이 샘플링 → 경계에서 위치 일치
vec4 NearSdfDistances(vec2 tileUV)
{
    return SdfDecode(uSdfHandle, tileUV, uNearSdfRangeM);
}

// 채널별 "선에 수직인 방향의 픽셀 1개 크기(m)" — 프래그먼트 셰이더 전용
// SDF 가 포화(±range)된 영역은 미분이 0 이 되므로 하한을 둔다
vec4 NearSdfPixelSize(vec4 sdfDist)
{
    return max(fwidth(sdfDist), vec4(1e-3));
}

// ── 마스크 ───────────────────────────────────────────────────
// 수면 내부 거리 (음수 = 물 안쪽), 오프셋 적용
float NearWaterDist(vec4 dist)
{
    return dist.r + uNearWaterOffsetM;
}

// 강바닥 가중치 : 강둑 폭보다 안쪽이면 1
float NearRiverBedWeight(float dW, float aaW)
{
    float bw = max(aaW, uNearSdfTexelM);   // 전이 폭: 최소 1텍셀
    return 1.0 - smoothstep(-uNearRiverBankWidthM - bw,
                            -uNearRiverBankWidthM + bw, dW);
}

// dist : NearSdfDistances() 결과 (m)
// pp   : NearSdfPixelSize() 결과 (m)
FeatureMasks NearFeatureMasks(vec4 dist, vec4 pp)
{
    FeatureMasks m;

    // 수계 : signed 경계 + 픽셀 AA
    float dW  = NearWaterDist(dist);
    float aaW = 0.5 * pp.r;
    m.water     = 1.0 - smoothstep(-aaW, aaW, dW);
    m.riverBank = m.water * (1.0 - NearRiverBedWeight(dW, aaW));

    // 도로 : 미터 반폭 + fwidth AA
    // inkMin = 0 → 반폭이 0 이면 아예 그리지 않는다 (uniform 미설정 안전장치)
    m.motorway = LineMask(dist.g, uNearMotorwayHalfWM, pp.g, 0.0, uNearSdfTexelM);
    m.road     = LineMask(dist.b, uNearPrimaryHalfWM,  pp.b, 0.0, uNearSdfTexelM);
    m.path     = LineMask(dist.a, uNearLowroadHalfWM,  pp.a, 0.0, uNearSdfTexelM);

    return m;
}

// ── 텍스처 오버레이 ──────────────────────────────────────────
//
// 피처 근처에서만 트라이플래너(6샘플 × 최대 3장)를 수행한다.
// 분기 조건은 "마스크 > 0"이 아니라 "반폭 + 여유(픽셀 4개 + 1텍셀) 이내"로 잡는다.
// → 분기 경계(쿼드가 갈라지는 곳)에서는 마스크가 이미 0 이므로
//   비균일 분기에서 미분이 부정확해도 화면에 영향이 없다.
bool NearFeatureInReach(vec4 dist, vec4 pp)
{
    float margin = 4.0 * max(max(pp.r, pp.g), max(pp.b, pp.a)) + uNearSdfTexelM;

    float reach = NearWaterDist(dist);
    reach = min(reach, dist.g - uNearMotorwayHalfWM);
    reach = min(reach, dist.b - uNearPrimaryHalfWM);
    reach = min(reach, dist.a - uNearLowroadHalfWM);
    return reach < margin;
}

// 도로 텍스처를 등급색 쪽으로 틴트
vec3 TintRoad(vec3 roadTex, vec3 classColor)
{
    return mix(roadTex, classColor, uNearRoadTint);
}

// color    : TerrainBaseColor() 결과
// worldPos : 월드 좌표
// normal   : 월드 법선
// m        : NearFeatureMasks() 결과
// dist, pp : 디코딩 거리 / 픽셀 크기 (분기 판정 · 강바닥 가중치용)
vec4 ApplyTexturedFeatureOverlay(vec4 color, vec3 worldPos, vec3 normal,
                                 FeatureMasks m, vec4 dist, vec4 pp)
{
    if (!NearFeatureInReach(dist, pp)) return color;

    float uvScale = TerrainTexScale() * 20.0;   // 기존 near: gColorTexcoordScaling × 0.0002

    // ── 도로 (경사가 급하면 숨김) ───────────────────────────
    float slopeFade = smoothstep(uNearRoadSlopeStart, uNearRoadSlopeEnd, normal.z);
    float roadAny   = max(max(m.path, m.road), m.motorway) * slopeFade;
    if (roadAny > 0.0)
    {
        vec3 roadTex = GetTriplanarMicroMacro(terrainHandles[H_ROAD], worldPos, normal, uvScale).rgb;
        color.rgb = mix(color.rgb, TintRoad(roadTex, ROAD_LOW_COLOR),  m.path     * slopeFade);
        color.rgb = mix(color.rgb, TintRoad(roadTex, ROAD_MID_COLOR),  m.road     * slopeFade);
        color.rgb = mix(color.rgb, TintRoad(roadTex, ROAD_HIGH_COLOR), m.motorway * slopeFade);
    }

    // ── 강 : 경계 → 강둑(H_RIVER) → 강바닥(H_GROUND1) ──────
    if (m.water > 0.0)
    {
        float dW  = NearWaterDist(dist);
        float bed = NearRiverBedWeight(dW, 0.5 * pp.r);

        vec4 bankTex = GetTriplanarMicroMacro(terrainHandles[H_RIVER],   worldPos, normal, uvScale);
        vec4 bedTex  = GetTriplanarMicroMacro(terrainHandles[H_GROUND1], worldPos, normal, uvScale);

        vec4 inner = mix(bankTex, bedTex, bed);
        color = mix(color, inner, m.water);
    }

    return color;
}

#endif // INC_FEATURE_NEAR_GLSL
