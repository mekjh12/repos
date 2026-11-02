//? #version 450 core
#extension GL_ARB_bindless_texture : require

#ifndef INC_ZONE_LOW_GLSL
#define INC_ZONE_LOW_GLSL

#include "inc_triplanar.glsl"   // IsValid()
#include "inc_heightmap.glsl"   // SampleElev()

// ══════════════════════════════════════════════════════════════
//  근거리(존) → 저해상도(mid 타일) 참조
//  존이 속한 mid 타일(1024m)의 고도/법선/범위. 드로우콜마다 C# 이 교체한다.
//  TCS(테셀 거리), TES(높이 블렌딩), FRAG(법선 블렌딩, SDF UV) 공용.
// ══════════════════════════════════════════════════════════════

uniform uvec2 uLowElevHandle;    // mid 타일 고도맵
uniform uvec2 uLowNormalHandle;  // mid 타일 법선맵
uniform vec2  uLowWorldMin;      // mid 타일 월드 좌하단 (m)
uniform vec2  uLowWorldSize;     // mid 타일 월드 크기 (m)

// 월드 XY → mid 타일 UV (0~1, 클램프 없음)
vec2 LowTileUV(vec2 worldXY)
{
    return (worldXY - uLowWorldMin) / uLowWorldSize;
}

bool HasLowTile()
{
    return uLowWorldSize.x > 0.0 && uLowWorldSize.y > 0.0;
}

// mid 타일 높이 (코너 정렬 샘플링)
// fallback : 핸들이 없을 때 반환할 값
float SampleLowHeight(vec2 worldXY, float fallback)
{
    if (!IsValid(uLowElevHandle) || !HasLowTile()) return fallback;
    vec2 uv = clamp(LowTileUV(worldXY), 0.0, 1.0);
    return SampleElev(sampler2D(uLowElevHandle), uv);
}

// mid 타일 법선 (코너 정렬 샘플링)
// strength : 법선 XY 강도 (uMidNormalStrength)
vec3 SampleLowNormal(vec2 worldXY, float strength)
{
    if (!IsValid(uLowNormalHandle) || !HasLowTile()) return vec3(0.0, 0.0, 1.0);

    sampler2D lo   = sampler2D(uLowNormalHandle);
    vec2      size = vec2(textureSize(lo, 0));
    vec2      uv   = clamp(LowTileUV(worldXY), 0.0, 1.0);
    vec2      st   = (uv * (size - 1.0) + 0.5) / size;

    vec3 n = texture(lo, st).rgb * 2.0 - 1.0;
    n.xy  *= strength;
    return normalize(n);
}

#endif // INC_ZONE_LOW_GLSL
