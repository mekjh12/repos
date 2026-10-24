//? #version 450 core
#extension GL_ARB_bindless_texture : require

#ifndef INC_WATER_NORMAL_GLSL
#define INC_WATER_NORMAL_GLSL

#include "inc_noise.glsl"
#include "inc_terrain_params.glsl"
#include "inc_camera.glsl"

// far / mid / near 공통 수면 법선 애니메이션
//
// normalTex      : 샘플링할 노멀맵 (호출부에서 sampler2D로 변환해 전달)
// baseUV         : 기본 UV
// normalIn       : 입력 법선 (월드 공간)
// worldXY        : 월드 XY 좌표 (파형 주파수용)
// mask           : 수면 마스크 (0~1), 0.001 이하면 조기 반환
// normalStrength : 법선 XY 강도 승수 (uNear/Mid/FarNormalStrength 중 호출부에서 선택)
// 반환값         : 수면 애니메이션이 적용된 법선
vec3 ApplyWaterNormal(sampler2D normalTex, vec2 baseUV,
                      vec3 normalIn, vec2 worldXY,
                      float mask, float normalStrength)
{
    if (mask <= 0.001) return normalIn;

    // 스크롤 UV로 노멀맵 샘플링
    vec2 scrollUV = baseUV + vec2(time * 0.0015, time * 0.0008);
    vec3 raw      = texture(normalTex, scrollUV).rgb * 2.0 - 1.0;
    raw.xy       *= normalStrength;
    vec3 n        = normalize(raw);

    // 두 주파수 파형 합산
    vec2  p    = worldXY * 0.002 + time * 0.15;
    vec2  p2   = worldXY * 0.005 - time * 0.22;
    float wave = (ValueNoise(p)  - 0.5) * 0.7
               + (ValueNoise(p2) - 0.5) * 0.3;
    wave  *= uWaterNormalStrength * mask;
    n.x   += wave;
    n.y   += wave * 0.8;

    return normalize(mix(normalIn, n, mask));
}

#endif // INC_WATER_NORMAL_GLSL