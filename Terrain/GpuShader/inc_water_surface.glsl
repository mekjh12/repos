//? #version 450 core
// ══════════════════════════════════════════════════════════════
//  inc_water_surface.glsl — 먼 물의 표시
//
//  정밀한 땅의 밖에는 수면 메시(River.vert)가 없다. 땅 셰이더가 물인 픽셀을 G-버퍼에 표시해 두면
//  강을 그리는 패스(FarWater.frag)가 가까운 강과 같은 색으로 칠한다
//
//    gNormal : 위를 보는 법선, 물의 깊이 / GBUF_WATER_DEPTH, GM_WATER
//    gAlbedo : RGB = 물 밑의 모래, A = 물이 덮는 정도
//
//  쓰는 곳 : terrain_near.frag (정밀한 땅이 거친 땅으로 바뀌는 곳), terrain_mid.frag, terrain_far.frag
// ══════════════════════════════════════════════════════════════
#ifndef INC_WATER_SURFACE_GLSL
#define INC_WATER_SURFACE_GLSL

#include "./../../Shader/DeferredShader/inc_gbuffer.glsl"

const float WATER_BANK = 10.0;          // 강변의 모래가 물가에서 이어지는 거리 (m). 존 피처맵의 WATER_DIST (inc_feature_near.glsl) 와 같게
const float WATER_FAR_WIDEN = 10.0;     // 원거리 지형이 물을 넓게 그리는 정도 (m). inc_sdf_feature.glsl 의 uWaterwayHalfWidthM 와 같게

/// 물이 덮는 정도 (0 ~ 1). shore = 물가까지의 거리 (m, 물 안쪽은 음수), pixel = 물가에 수직인 방향의 픽셀 하나의 크기 (m)
float GetWaterCover(float shore, float pixel)
{
    float soft = max(pixel, 0.5);
    return 1.0 - smoothstep(-soft, soft, shore);
}

/// 강변의 모래가 덮는 정도 (0 ~ 1). 물가에서 가장 짙다
float GetBankCover(float shore)
{
    return clamp(1.0 - shore / WATER_BANK, 0.0, 1.0);
}

/// 물의 깊이의 어림 (m). 먼 땅의 높이는 거칠어서 물가까지의 거리로 정한다
float GetWaterDepth(float shore)
{
    float inside = max(-shore, 0.0);
    return min(1.6 * (1.0 - exp(-inside * 0.25)) + inside * 0.1, 5.0);      // 앞의 식은 RiverBed.GetDepth 와 같다
}

/// 다 만든 G-버퍼 값에 물을 표시한다. cover 가 0 이면 그대로 둔다
void MarkWater(inout vec4 albedo, inout vec4 normal, float cover, float shore)
{
    if (cover <= 0.0) return;
    albedo.a = cover;
    normal   = GBufPackNormal(vec3(0.0, 0.0, 1.0), GM_WATER, GetWaterDepth(shore) / GBUF_WATER_DEPTH);
}

#endif // INC_WATER_SURFACE_GLSL
