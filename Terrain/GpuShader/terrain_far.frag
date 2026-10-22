#version 450 core
#extension GL_ARB_bindless_texture : require

layout(std140, binding = 7) uniform TerrainTexHandles { uvec2 terrainHandles[12]; };

#include "inc_terrain_params.glsl"
#include "inc_noise.glsl"
#include "inc_triplanar.glsl"
#include "inc_sdf_feature.glsl"
#include "inc_camera.glsl"
#include "inc_fault.glsl"
#include "inc_ground_color.glsl"
#include "inc_terrain_slots.glsl"

layout(location = 0) out vec4  gAlbedo;
layout(location = 1) out vec4  gPosition;
layout(location = 2) out vec4  gNormal;
layout(location = 3) out float gDepth;

in vec2  mapUV;        // 전체 맵 기준 UV (FAR_WORLD 좌표계) — 피처맵 샘플링용
in vec4  fragPos;      // 월드 공간 위치 (model 적용 후)
in float viewDepth;    // 뷰 공간 Z값 — 깊이/안개 계산용
in vec3  viewPosOut;   // 뷰 공간 위치 (xyz)

// ── 텍스처 샘플러 ────────────────────
uniform uvec2 uHeightHandle;
uniform uvec2 uNormalHandle;

// ── uniform ──────────────────────────
uniform float uFarNormalStrength;    //= 2.0;
uniform float uRoadTerrainBlend;     //= 0.3;
uniform float uWaterwayTerrainBlend; //= 0.2;

void main()
{
    // ── 위치 / 픽셀 크기 ─────────────────────────────────────────
    float height = textureLod(sampler2D(uHeightHandle), mapUV, 0.0).r;

    vec3  worldPos = vec3(fragPos.xy, height);

    vec2  fw     = fwidth(fragPos.xy);
    float pixelM = max(0.5 * (fw.x + fw.y), 1e-3);

    float camDist = length(cameraPos - worldPos);
     
    // ── 노멀 ─────────────────────────────────────────────────────
    vec3 rawNormal = texture(sampler2D(uNormalHandle), mapUV).rgb * 2.0 - 1.0;
    rawNormal.xy  *= uFarNormalStrength;
    vec3 normal    = normalize(rawNormal);

    float waterSlopeFade = 1.0 - smoothstep(0.1, 0.3, 1.0 - normal.z);

    // ── 피처 마스크 (수면 판단 + 도로·수계 오버레이 공용) ──────────
    float maskWaterway, maskMotorway, maskPrimary, maskLowroad;
    SampleFeatureMasks(mapUV, pixelM, waterSlopeFade, camDist,
                       maskWaterway, maskMotorway, maskPrimary, maskLowroad);

    // ── 수면 노멀 스크롤 + 파형 ──────────────────────────────────
    if (maskWaterway > 0.001)
    {
        vec2 waterScrollUV = mapUV + vec2(time * 0.0015, time * 0.0008) * maskWaterway;
        vec2 normalUV      = mix(mapUV, waterScrollUV, maskWaterway);

        rawNormal = texture(sampler2D(uNormalHandle), normalUV).rgb * 2.0 - 1.0;
        rawNormal.xy *= uFarNormalStrength;
        normal       = normalize(rawNormal);

        vec2  p  = worldPos.xy * 0.002 + time * 0.15;
        vec2  p2 = worldPos.xy * 0.005 - time * 0.22;

        float wave = (ValueNoise(p)  - 0.5) * 0.7
                   + (ValueNoise(p2) - 0.5) * 0.3;
        wave *= uWaterNormalStrength;

        normal.x += wave * maskWaterway;
        normal.y += wave * 0.8 * maskWaterway;
        normal    = normalize(normal);
    }

    // ── 텍스처 좌표 ──────────────────────────────────────────────
    float worldTexScale = uColorTexcoordScaling * 0.00001;
    vec2  topDownUV     = worldPos.xy * worldTexScale;

    // ── 기본 지형색 (고도 기반) ───────────────────────────────────
    uvec2 groundHandles[5] = uvec2[5](
        terrainHandles[H_GROUND0],
        terrainHandles[H_GROUND1],
        terrainHandles[H_GROUND2],
        terrainHandles[H_GROUND3],
        terrainHandles[H_GROUND4]
    );
    vec4 heightColor = GroundColor(groundHandles, worldPos.z, topDownUV);

    // ── 경사도 → 암석 블렌딩 ─────────────────────────────────────
    float slope      = 1.0 - clamp(normal.z, 0.0, 1.0);
    float slopeBlend = smoothstep(uSlopeBlendEdge0, uSlopeBlendEdge1, slope);
    vec4 rockColor = GetTriplanar(sampler2D(terrainHandles[H_ROCK]), worldPos, normal, worldTexScale, cameraPos, TRIPLANAR_FADE_DISTANCE);

    // ── 단층대 / 지층 패턴 ───────────────────────────────────────
    float faultZoneMask;
    vec3  displacedPos    = ApplyFaultSystem(worldPos, faultZoneMask);
    float distBlendFactor = 1.0 - smoothstep(200.0, 300.0, camDist);
    float strataInput     = (displacedPos.z + displacedPos.y * 0.2) * 10.0;
    float strataPattern   = 0.9 + 0.1 * sin(strataInput) * distBlendFactor
                          + sin(displacedPos.z * 2.0 + displacedPos.x * 0.5) * 0.05;
    vec3  strataColor     = mix(vec3(0.9, 0.8, 0.7), vec3(1.0), strataPattern);
    strataColor           = mix(strataColor, vec3(0.45, 0.4, 0.35), faultZoneMask * uFaultZoneIntensity);
    rockColor.rgb        *= strataPattern * strataColor;

    // ── 경사 합성 ────────────────────────────────────────────────
    vec4 finalColor = mix(heightColor, rockColor, slopeBlend);

    // ── 디테일맵 ─────────────────────────────────────────────────
    if (uIsDetailMap != 0)
        finalColor *= texture(sampler2D(terrainHandles[H_DETAIL]), topDownUV * 15.0);

    // ── 도로·수계 오버레이 ───────────────────────────────────────
    vec3 terrainColor = finalColor.rgb;
    finalColor.rgb = mix(finalColor.rgb, mix(ROAD_LOW_COLOR,  terrainColor, uRoadTerrainBlend),     maskLowroad);
    finalColor.rgb = mix(finalColor.rgb, mix(ROAD_MID_COLOR,  terrainColor, uRoadTerrainBlend),     maskPrimary);
    finalColor.rgb = mix(finalColor.rgb, mix(ROAD_HIGH_COLOR, terrainColor, uRoadTerrainBlend),     maskMotorway);
    finalColor.rgb = mix(finalColor.rgb, mix(WATERWAY_COLOR,  terrainColor, uWaterwayTerrainBlend), maskWaterway);

    // ── G버퍼 출력 ───────────────────────────────────────────────
    gAlbedo   = vec4(finalColor.rgb, 1.0);
    gPosition = vec4(fragPos.xyz, 1.0);
    gNormal   = vec4(normal, 1.0);
    gDepth    = viewDepth / DEPTH_SCALE;
}