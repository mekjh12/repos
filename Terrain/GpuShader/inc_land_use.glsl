//? #version 450 core
//? #extension GL_ARB_bindless_texture : require
// ══════════════════════════════════════════════════════════════
//  inc_land_use.glsl — 먼 땅의 논밭과 마을 흙바닥
//
//  정밀한 존이 없는 약 900 m 밖에서, 성긴 그림(LandUseMap, 4 m 간격)을 읽어 땅을 칠한다
//    R = 논,  G = 밭,  B = 마당과 고샅이 덮는 비율,  A = 배미의 땅빛 번호 × 32 + 16
//  색은 가까운 땅과 같은 식(inc_farm_ground.glsl, inc_yard_ground.glsl)에서 무늬만 평균으로 바꾼 것이다. 그래서 절기를 따라 함께 바뀐다
//
//  중거리 지형(terrain_mid.frag)이 쓰고, 근거리 지형(terrain_near.frag)도 거친 땅으로 바뀌는 가장자리에서 이어받는다
// ══════════════════════════════════════════════════════════════
#ifndef INC_LAND_USE_GLSL
#define INC_LAND_USE_GLSL

#include "inc_yard_ground.glsl"     // YARD_SOIL_LIGHT, YARD_SOIL_DARK
#include "inc_farm_ground.glsl"     // GetPaddyColor(), GetFieldColor()

uniform uvec2 uLandUseHandle;                   // 먼 땅의 쓰임새 (없으면 0). 끝과 끝이 이어진다

const float LAND_USE_TEXEL = 4.0;               // 텍셀의 크기 (m). LandUseMap.TEXEL 과 같게
const float LAND_USE_SIDE  = 2048.0;            // 그림 한 변의 텍셀 수. LandUseMap.SIDE 와 같게
const float LAND_USE_EDGE  = 3.0;               // 먼 배미의 색을 정할 때 둑까지의 거리로 보는 값 (m)

/// 땅의 색에 먼 논밭과 흙바닥을 덮는다
///   xy = 월드 위치, dx, dy = 그 화면 미분 (분기 밖에서 구한 것)
///   yardWeight, farmWeight = 흙바닥과 논밭을 얼마나 덮을 것인가 (0 ~ 1)
vec3 ApplyLandUse(vec3 color, vec2 xy, vec2 dx, vec2 dy, float yardWeight, float farmWeight)
{
    const float SIZE = LAND_USE_TEXEL * LAND_USE_SIDE;
    if (!IsValid(uLandUseHandle)) return color;
    vec4 use = textureGrad(sampler2D(uLandUseHandle), xy / SIZE, dx / SIZE, dy / SIZE);

    if (use.b > 0.004) color = mix(color, mix(YARD_SOIL_DARK, YARD_SOIL_LIGHT, 0.5), use.b * yardWeight);
    float farm = use.r + use.g;
    if (farm <= 0.004) return color;

    // 땅빛 번호는 섞을 수 없다. 화소의 크기에 맞는 밉에서 텍셀 하나를 읽는다
    int   level  = int(clamp(log2(max(max(length(dx), length(dy)) / LAND_USE_TEXEL, 1.0)) + 0.5, 0.0, 6.0));
    ivec2 texel  = ivec2(mod(floor(xy / LAND_USE_TEXEL), LAND_USE_SIDE)) >> level;
    int   number = int(texelFetch(sampler2D(uLandUseHandle), texel, level).a * 255.0 + 0.5) >> 5;
    vec4  soil   = textureLod(sampler2D(uFarmSoilHandle), vec2(0.5), 16.0);       // 무늬의 평균

    vec3 land = vec3(0.0);
    if (use.r > 0.002) land += GetPaddyColor(soil, number, LAND_USE_EDGE, 0.5, 1.0e4) * use.r;
    if (use.g > 0.002) land += GetFieldColor(soil, number, LAND_USE_EDGE, 0.5, 1.0e4) * use.g;
    return mix(color, land * GetCropTone(float(number)) / farm, min(farm, 1.0) * farmWeight);
}

#endif
