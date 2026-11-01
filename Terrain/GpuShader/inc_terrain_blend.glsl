//? #version 450 core
#extension GL_ARB_bindless_texture : require

#ifndef INC_TERRAIN_BLEND_GLSL
#define INC_TERRAIN_BLEND_GLSL

#include "inc_terrain_params.glsl"
#include "inc_terrain_handles.glsl"
#include "inc_fault.glsl"
#include "inc_camera.glsl"
#include "inc_feature_masks.glsl"

uniform float uWaterTerrainBlend = 0.1;
uniform float uRoadTerrainBlend = 0.0;

// maskPath     : 소로 마스크
// maskRoad     : 대로 마스크
// maskMotorway : 고속도로 마스크
// maskWater    : 수계 마스크
// waterFade    : 수계 색상 혼합 강도 (법선 기울기 기반)
vec4 BlendTerrain(vec3 worldPos, vec3 normal, FeatureMasks masks, float waterFade, float slopeFactor)
{
    float worldTexScale = uColorTexcoordScaling * 0.00001;
    vec2  topDownUV     = worldPos.xy * worldTexScale;

    // ── 1. 높이 기반 기본 색상 ──────────────────────────────
    vec4 heightColor = GroundColor(GroundHandles(), worldPos.z, topDownUV);

    // ── 2. 경사도 기반 바위 블렌딩 ──────────────────────────
    float slope      = 1.0 - clamp(normal.z, 0.0, 1.0);
    float slopeBlend = smoothstep(uSlopeBlendEdge0, uSlopeBlendEdge1, slope);
    vec4  rockColor  = GetTriplanar(sampler2D(terrainHandles[H_ROCK]),
                                    worldPos, normal, worldTexScale,
                                    cameraPos, TRIPLANAR_FADE_DISTANCE);

    // ── 3. 단층/지층 패턴 ───────────────────────────────────
    float camDist = length(cameraPos - worldPos);
    float faultZoneMask;
    vec3  displacedPos    = ApplyFaultSystem(terrainHandles[H_FAULT], worldPos, faultZoneMask);
    float distBlendFactor = 1.0 - smoothstep(200.0, 300.0, camDist);
    float strataInput     = (displacedPos.z + displacedPos.y * 0.2) * 10.0;
    float strataPattern   = 0.9 + 0.1 * sin(strataInput) * distBlendFactor
                          + sin(displacedPos.z * 2.0 + displacedPos.x * 0.5) * 0.05;
    vec3  strataColor     = mix(vec3(0.9, 0.8, 0.7), vec3(1.0), strataPattern);
    strataColor           = mix(strataColor, vec3(0.45, 0.4, 0.35), faultZoneMask * uFaultZoneIntensity);
    rockColor.rgb        *= strataPattern * strataColor;

    // ── 4. 경사 합성 ────────────────────────────────────────
    vec4  finalColor = mix(heightColor, rockColor, slopeBlend);

    // ── 5-pre. 경사 기반 피처 폭 압축 ──────────────────────────
    // slopeFactor=1(평지): 변화 없음, slopeFactor=0(수직): 폭 최소
    float squeezePow = 1.0 + (1.0 - slopeFactor) * 4.0;
    masks.path     = pow(masks.path,     squeezePow);
    masks.road     = pow(masks.road,     squeezePow);
    masks.motorway = pow(masks.motorway, squeezePow);
    masks.water    = pow(masks.water,    squeezePow);
    masks.riverBank= pow(masks.riverBank,squeezePow);

    // ── 5. 도로/수계 오버레이 ───────────────────────────────
    vec3 terrainColor = finalColor.rgb;
    finalColor.rgb = mix(finalColor.rgb, mix(ROAD_LOW_COLOR,  terrainColor, uRoadTerrainBlend),  masks.path);
    finalColor.rgb = mix(finalColor.rgb, mix(ROAD_MID_COLOR,  terrainColor, uRoadTerrainBlend),  masks.road);
    finalColor.rgb = mix(finalColor.rgb, mix(ROAD_HIGH_COLOR, terrainColor, uRoadTerrainBlend),  masks.motorway);
    finalColor.rgb = mix(finalColor.rgb, mix(WATERWAY_COLOR,  terrainColor, uWaterTerrainBlend), masks.water * waterFade);

    // ── 6. 디테일맵 ─────────────────────────────────────────
    if (uIsDetailMap != 0 && IsValid(terrainHandles[H_DETAIL])) 
    {
        finalColor *= texture(sampler2D(terrainHandles[H_DETAIL]), topDownUV * 15.0);
    }

    return finalColor;
}

#endif