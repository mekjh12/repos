//? #version 450 core
#extension GL_ARB_bindless_texture : require

#ifndef INC_TERRAIN_DEBUG_GLSL
#define INC_TERRAIN_DEBUG_GLSL

#include "inc_terrain_params.glsl"
#include "inc_triplanar.glsl"       // IsValid()

// tileIndex → 타일별 고유 색상 (타일 경계 디버그용)
vec3 IndexColor(uint i)
{
    return fract(vec3(i) * vec3(0.6180339, 0.4142135, 0.7320508));
}

// uv           : 패치 UV
// tileIndex    : 타일 인덱스
// debugValue   : TES에서 넘어온 디버그 스칼라
// hasSdf       : SDF 핸들 유효 여부
// normalHandle : 타일 노멀맵 핸들 (디버그 모드 2·3에서 샘플링)
// mask*        : 각 피처 마스크 (디버그 모드 4)
vec3 DebugAlbedo(vec2 uv, uint tileIndex, float debugValue,
                 bool hasSdf, uvec2 normalHandle,
                 float maskWater, float maskMotorway,
                 float maskRoad,  float maskPath, float maskRiverBank)
{
    if (uDebugMode == 2)                            // 노멀맵 원본
    {
        if (!IsValid(normalHandle)) return MISSING_TEX.rgb;
        return texture(sampler2D(normalHandle), uv).rgb;
    }
    if (uDebugMode == 3)                            // 노멀 벡터 시각화
    {
        if (!IsValid(normalHandle)) return MISSING_TEX.rgb;
        return normalize(texture(sampler2D(normalHandle), uv).rgb * 2.0 - 1.0) * 0.5 + 0.5;
    }
    if (uDebugMode == 4)                            // SDF 피처 마스크
    {
        if (!hasSdf) return MISSING_TEX.rgb;
        vec3 c = vec3(0.15, 0.25, 0.15);
        c = mix(c, vec3(0.55, 0.50, 0.45), maskPath);
        c = mix(c, vec3(0.60, 0.48, 0.30), maskRoad);
        c = mix(c, vec3(0.25, 0.25, 0.30), maskMotorway);
        c = mix(c, vec3(0.20, 0.45, 0.75), maskWater);
        c = mix(c, vec3(0.90, 0.80, 0.40), maskRiverBank * 0.6);
        return c;
    }
    if (uDebugMode == 5) return IndexColor(tileIndex); // 타일 인덱스 색상
    if (uDebugMode == 1)                            // TES 디버그 스칼라
    {
        float v = debugValue;
        if (v < -2.5) return vec3(0.5);
        if (v < -1.5) return vec3(1.0, 0.0, 1.0);
        if (v < -0.5) return vec3(1.0, 0.0, 0.0);
        if (v >  1.5) return vec3(1.0, 1.0, 0.0);
        if (v >  0.5) return vec3(0.0, 1.0, 0.0);
        return vec3(0.0, v, 1.0 - v);
    }

    // 기본 체커보드
    float c = mod(floor(uv.x * 9.0) + floor(uv.y * 9.0), 2.0);
    return vec3(0.3 + c * 0.3);
}

#endif // INC_TERRAIN_DEBUG_GLSL