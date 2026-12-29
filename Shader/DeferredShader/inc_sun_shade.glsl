//? #version 430 core
// ══════════════════════════════════════════════════════════════
//  inc_sun_shade.glsl — 산과 구름의 그림자 : 그 자리에 해가 얼마나 닿는가
//
//  햇빛을 쓰는 셰이더가 함께 읽는다 (디퍼드, 물, 안개, 연기). GetSunReach() 를 햇빛에 곱한다
//    산   : 지도의 칸마다 "이 높이보다 낮으면 해가 산에 가린다" 는 높이가 있다. 그래서 산그늘 속에서도 나무 꼭대기와 지붕은 해를 받는다
//    구름 : 구름층의 밑면을 뚫고 나온 햇빛의 비율이다. 하늘에 보이는 구름과 같은 무늬를 구운 것이라 해가 구름에 가릴 때 땅도 어두워진다
//
//  두 지도와 SunShadeBlock 은 Renderer.SunShadeRenderer 가 만들어 정해진 자리에 붙여 둔다. 쓰는 쪽은 아무것도 올리지 않는다
//  그림자를 끄면 세기가 0 이라 언제나 1 이다
//
//  ※ include 경로 : Structures/Shader 에서는 "./../../Shader/DeferredShader/inc_sun_shade.glsl"
// ══════════════════════════════════════════════════════════════
#ifndef INC_SUN_SHADE_GLSL
#define INC_SUN_SHADE_GLSL

layout(std140, binding = 9) uniform SunShadeBlock {
    vec4 ground;        // 산. xy = 지도의 왼쪽 아래 (월드 m), z = 1 / 지도 한 변 (1/m), w = 세기 (0 ~ 1)
    vec4 slant;         // xy = 1 m 올라갈 때 햇빛이 옆으로 가는 거리, z = 구름 밑면의 높이 (월드 z, m), w = 구름의 세기 (0 ~ 1)
    vec4 cloud;         // xy = 구름이 바람에 흘러간 거리 (무늬 한 변의 비율), z = 1 / 무늬 한 변 (1/m)
} sunShade;

// SunShadeRenderer 의 GROUND_UNIT, CLOUD_UNIT 과 같아야 한다
layout(binding = 10) uniform sampler2D uMountainShade;      // R = 해가 가리는 높이 (m), G = 가리는 산까지의 거리 (m)
layout(binding = 11) uniform sampler2D uCloudShade;         // R = 구름을 뚫고 나온 햇빛의 비율. 되풀이된다

const float MOUNTAIN_MARGIN = 3.0;          // 지도가 32 m 간격이라 실제 땅과 어긋나는 만큼 봐준다 (m)
const float MOUNTAIN_EDGE   = 3.0;          // 그림자 가장자리의 가장 좁은 폭의 절반 (높이로, m)
const float MOUNTAIN_BLUR   = 0.010;        // 산에서 멀수록 가장자리가 흐려지는 비율. 해의 크기 때문이다
const float CLOUD_MEAN_LOD  = 8.0;          // 구름 지도(256 x 256)의 한 칸짜리 밉맵. 지도 전체의 평균이다
const float CLOUD_FULL      = 1.15;         // 평균의 이만큼을 뚫고 나온 곳은 해가 다 닿는다고 본다. 구름이 많은 날에도 볕 드는 곳이 있다
const float CLOUD_FULL_MIN  = 0.25;         // 그 값의 하한. 온통 짙은 구름이면 어디나 어둡다

/// 산에 가리지 않는 정도 (0 = 산그늘, 1 = 해가 닿는다). p = 월드 자리 (m)
float GetMountainLight(vec3 p)
{
    vec2  shade = textureLod(uMountainShade, (p.xy - sunShade.ground.xy) * sunShade.ground.z, 0.0).rg;
    float edge  = MOUNTAIN_EDGE + shade.g * MOUNTAIN_BLUR;
    return 1.0 - sunShade.ground.w * (1.0 - smoothstep(-edge, edge, p.z - shade.r + MOUNTAIN_MARGIN));
}

/// 구름을 뚫고 나온 햇빛의 비율 (0 ~ 1). p = 월드 자리 (m)
float GetCloudLight(vec3 p)
{
    vec2 entry = p.xy + sunShade.slant.xy * (sunShade.slant.z - p.z);       // 이 자리로 오는 햇빛이 구름을 벗어난 곳
    float left = textureLod(uCloudShade, entry * sunShade.cloud.z + sunShade.cloud.xy, 0.0).r;
    float full = clamp(textureLod(uCloudShade, vec2(0.5), CLOUD_MEAN_LOD).r * CLOUD_FULL, CLOUD_FULL_MIN, 1.0);
    float share = min(left / full, 1.0);
    return 1.0 - sunShade.slant.w * (1.0 - share * share);      // 제곱하여 짙은 구름 밑과 볕 드는 곳의 차이를 키운다
}

/// 그 자리에 닿는 햇빛의 비율 (0 ~ 1). p = 월드 자리 (m)
float GetSunReach(vec3 p)
{
    return GetMountainLight(p) * GetCloudLight(p);
}

#endif
