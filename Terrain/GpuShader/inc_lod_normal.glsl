//? #version 450 core
#extension GL_ARB_bindless_texture : require

#ifndef INC_LOD_NORMAL_GLSL
#define INC_LOD_NORMAL_GLSL

#include "inc_terrain_params.glsl"
#include "inc_triplanar.glsl"        // IsValid()
#include "inc_far_surface.glsl"      // uFarNormalHandle, uFarWorldOrigin, uFarWorldSize
#include "inc_heightmap.glsl"

uniform uvec2 uMidNormalHandle;

// Mid 노멀맵 블렌딩
// normalIn : 입력 법선 (타일 노멀 or 기본값)
// worldPos : 월드 공간 위치
// 반환값   : Mid 범위 안이면 블렌딩된 법선, 밖이면 normalIn 그대로
vec3 BlendMidNormal(vec3 normalIn, vec3 worldPos)
{
    if (!IsValid(uMidNormalHandle) || uMidWorldSize.x <= 0.0) return normalIn;

    vec2 midUV = (worldPos.xy - uMidWorldOrigin) / uMidWorldSize;
    if (any(lessThan(midUV, vec2(0.0))) || any(greaterThan(midUV, vec2(1.0))))
        return normalIn;

    // 경계부 페이드 (UV 엣지 4% 구간에서 0→1)
    vec2  dEdge = min(midUV, 1.0 - midUV);
    float midW  = smoothstep(0.0, 0.04, min(dEdge.x, dEdge.y));
    if (midW <= 0.0) return normalIn;

    vec3 raw = texture(sampler2D(uMidNormalHandle), midUV).rgb * 2.0 - 1.0;
    raw.xy  *= uMidNormalStrength;
    vec3 midN = normalize(raw);

    return normalize(mix(normalIn, midN, midW));
}

// Far 노멀맵 외곽 링 블렌딩
// outerBlendT : 외곽 링 블렌딩 강도 (TES에서 전달, 0=내부 1=외곽)
vec3 BlendFarNormal(vec3 normalIn, vec3 worldPos, float outerBlendT)
{
    if (outerBlendT <= 0.0 || !IsValid(uFarNormalHandle)) return normalIn;

    vec2 farUV = (worldPos.xy - uFarWorldOrigin) / uFarWorldSize;
    vec3 raw   = texture(sampler2D(uFarNormalHandle),
                         clamp(farUV, 0.0, 1.0)).rgb * 2.0 - 1.0;
    raw.xy    *= uFarNormalStrength;
    vec3 farN  = normalize(raw);

    return normalize(mix(normalIn, farN, outerBlendT));
}

#endif // INC_LOD_NORMAL_GLSL