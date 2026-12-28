//? #version 450 core
#extension GL_ARB_bindless_texture : require

// ══════════════════════════════════════════════════════════════
//  inc_shore_gravel.glsl — 정밀한 땅에 자갈을 입힌다 (terrain_near.frag)
//
//  같은 그림을 두 크기로 읽어 잔 자갈밭과 굵은 자갈밭을 섞는다. 물속의 바닥도 자갈이다
//  평균 밝기가 강변의 모래와 같아, 멀어지면 중거리 땅의 강변 색으로 이어진다
// ══════════════════════════════════════════════════════════════
#ifndef INC_SHORE_GRAVEL_GLSL
#define INC_SHORE_GRAVEL_GLSL

#include "inc_terrain_handles.glsl"
#include "inc_terrain_blend.glsl"       // GetRiverAverage(), WET_TONE
#include "inc_feature_masks.glsl"
#include "inc_shore.glsl"

const float GRAVEL_SLOPE = 1.5;                         // 그림에 담은 가장 가파른 기울기. GravelTexture.SLOPE_RANGE 와 같게
const vec2  GRAVEL_SIZE  = vec2(2.2, 5.4);              // 그림 한 장의 크기 (m). x = 잔 자갈, y = 굵은 자갈
const mat2  GRAVEL_TURN  = mat2(0.80, 0.60, -0.60, 0.80);       // 굵은 자갈의 그림을 돌린 각도. 두 무늬가 겹쳐 보이지 않게 한다

uniform vec3  uGravelTone  = vec3(0.86, 0.94, 1.08);    // 강변의 모래에 견준 자갈의 색. 화강암이라 모래보다 잿빛이다
uniform float uGravelBump  = 0.85;                      // 자갈의 요철이 음영에 드러나는 정도

/// 자갈을 입힌다. 덮은 정도 (0 ~ 1) 를 돌려준다
///   color = 땅의 색, slope = 법선에 더할 요철, dx, dy = worldXY 의 화면 미분 (분기 밖에서 구한 것), eyeDistance = 카메라까지 (m)
float ApplyShoreGravel(inout vec3 color, inout vec2 slope, FeatureMasks masks, vec3 normal, vec2 xy, vec2 dx, vec2 dy, float eyeDistance)
{
    float near = min(masks.water + masks.riverBank, 1.0);
    if (near <= 0.0 || !IsValid(terrainHandles[H_GRAVEL])) return 0.0;

    float cover = GetGravelCover((1.0 - near) * 10.0, xy);      // riverBank 는 10 m 에서 0 이다 (inc_feature_near.glsl)
    cover *= smoothstep(uNearBankSlopeStart, uNearBankSlopeEnd, normal.z) * (1.0 - max(max(masks.path, masks.road), masks.motorway));
    if (cover <= 0.0) return 0.0;

    float coarse = smoothstep(0.40, 0.62, GNoise(xy * 0.13 + 31.0));
    vec2  turned = GRAVEL_TURN * xy;
    vec4  small  = textureGrad(sampler2D(terrainHandles[H_GRAVEL]), xy / GRAVEL_SIZE.x, dx / GRAVEL_SIZE.x, dy / GRAVEL_SIZE.x);
    vec4  large  = textureGrad(sampler2D(terrainHandles[H_GRAVEL]), turned / GRAVEL_SIZE.y, GRAVEL_TURN * dx / GRAVEL_SIZE.y, GRAVEL_TURN * dy / GRAVEL_SIZE.y);
    large.xy = (large.xy * 2.0 - 1.0) * GRAVEL_TURN * 0.5 + 0.5;        // 뒤에서 곱하면 거꾸로 돈다
    float pick = smoothstep(-0.06, 0.06, large.a * coarse - small.a * (1.0 - coarse) * 0.8 - 0.02);     // 높은 돌이 이긴다. 그림이 비쳐 겹치지 않는다
    vec4  stone  = mix(small, large, pick);

    // 자갈이 성긴 곳에서는 높은 돌만 모래 위로 나온다. 멀면 그림이 뭉개지므로 양을 그대로 쓴다
    float height = stone.a;
    float shown  = mix(smoothstep(0.0, 0.22, cover - 0.75 * (1.0 - height)), cover, smoothstep(25.0, 90.0, eyeDistance));
    vec3  tone   = GetRiverAverage() * uGravelTone * mix(vec3(1.0), WET_TONE, masks.water) * (stone.b * 2.0);
    color = mix(color, tone, shown);
    slope += (stone.xy * 2.0 - 1.0) * GRAVEL_SLOPE * uGravelBump * shown;
    return cover;
}

#endif // INC_SHORE_GRAVEL_GLSL
