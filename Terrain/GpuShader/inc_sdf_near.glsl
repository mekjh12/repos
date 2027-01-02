//? #version 450 core
#extension GL_ARB_bindless_texture : require

#ifndef INC_SDF_NEAR_GLSL
#define INC_SDF_NEAR_GLSL

#include "inc_feature_masks.glsl"
#include "inc_triplanar.glsl"    // IsValid()
#include "inc_water_surface.glsl"   // GetWaterCover(), GetBankCover()

// ── 파라미터 ──────────────────────────────────────────────────
uniform float uSdfRange       = 160.0; // SDF 텍스처 최대 표현 거리(m)
uniform float uFeatureEdge    = 0.06;  // 피처 경계 소프트닝 폭 (SDF 비율)
uniform float uIsoMotorway    = 0.93;  // 고속도로 iso 임계값
uniform float uIsoRoad        = 0.92;  // 주요도로 iso 임계값
uniform float uIsoPath        = 0.91;  // 소로 iso 임계값

// ── 전역 SDF 캐시 (InitSdfNear() 호출 후 유효) ────────────────
float gMaskWater;
float gMaskMotorway;
float gMaskRoad;
float gMaskPath;
float gMaskRiverBank;
float gWaterShore;      // 물가까지의 거리 (m, 물 안쪽은 음수)
bool  gHasSdf;

// iso 기반 소프트 경계 마스크
// d    : unsigned SDF 값
// iso  : 경계 임계값
// soft : 소프트닝 폭
float SdfMask(float d, float iso, float soft)
{
    return 1.0 - smoothstep(iso - soft, iso + soft, d);
}

// sh      : 타일 SDF 핸들 (SSBO에서 인덱싱)
// patchUV : 패치 UV
// widen   : 물을 넓히는 정도 (m). 원거리 지형과 만나는 바깥에서 폭을 맞춘다
// ※ 미분을 쓰므로 프래그먼트 셰이더에서만 부른다
void InitSdfNear(uvec2 sh, vec2 patchUV, float widen)
{
    gHasSdf = IsValid(sh);
    vec4  sv   = gHasSdf ? texture(sampler2D(sh), patchUV) : vec4(0.0);

    // R채널: signed SDF → 미터 (수계). 물가는 픽셀 하나의 폭으로 또렷하게 그린다
    gWaterShore    = (sv.r - 0.5) * 2.0 * uSdfRange - widen;
    gMaskWater     = gHasSdf ? GetWaterCover(gWaterShore, 0.7 * fwidth(gWaterShore)) : 0.0;
    gMaskRiverBank = gHasSdf ? GetBankCover(gWaterShore) * (1.0 - gMaskWater) : 0.0;

    // 길. 좁은 길이 멀리서 끊기거나 반짝이지 않게, 가장자리를 픽셀 하나의 폭으로 흐린다
    vec3 soft = max(vec3(uFeatureEdge), 0.7 * fwidth(sv.gba));
    gMaskMotorway = gHasSdf ? SdfMask(sv.g, uIsoMotorway, soft.x) : 0.0;
    gMaskRoad     = gHasSdf ? SdfMask(sv.b, uIsoRoad,     soft.y) : 0.0;
    gMaskPath     = gHasSdf ? SdfMask(sv.a, uIsoPath,     soft.z) : 0.0;
}

// 전역 캐시 → FeatureMasks 구조체로 변환
FeatureMasks MakeFeatureMasks()
{
    FeatureMasks m;
    m.water     = gMaskWater;
    m.motorway  = gMaskMotorway;
    m.road      = gMaskRoad;
    m.path      = gMaskPath;
    m.riverBank = gMaskRiverBank;
    return m;
}

#endif // INC_SDF_NEAR_GLSL