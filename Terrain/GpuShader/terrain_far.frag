#version 450 core

#include "inc_terrain_params.glsl"
#include "inc_noise.glsl"
#include "inc_triplanar.glsl"
#include "inc_sdf_feature.glsl"
#include "inc_camera.glsl"
#include "inc_fault.glsl"
#include "inc_ground_color.glsl"

layout(location = 0) out vec4  gAlbedo;
layout(location = 1) out vec4  gPosition;
layout(location = 2) out vec4  gNormal;
layout(location = 3) out float gDepth;

in vec2  vUv;
in vec4  fragPos;
in float viewDepth;
in vec3  viewPosOut;
in float vHRatio;

// ── 텍스처 샘플러 ────────────────────
uniform sampler2D uHeightMap;
uniform sampler2D uNormalMap;
uniform sampler2D uDetailMap;
uniform sampler2D uRockTexture;

// ── uniform ──────────────────────────
uniform float uFarNormalStrength    = 2.0;
uniform float uTime                 = 0.0;
uniform float uRoadTerrainBlend     = 0.3;
uniform float uWaterwayTerrainBlend = 0.2;

vec4 BlendTerrainTextures(vec3 worldPos, vec3 normalWorld, vec2 mapUV, float pixelM, float waterFade)
{
    float worldTexScale = uColorTexcoordScaling * 0.00001;
    vec2  topDownUV     = worldPos.xy * worldTexScale;

    vec4  heightColor = GroundColor(worldPos.z, topDownUV);
    float slope       = 1.0 - clamp(normalWorld.z, 0.0, 1.0);
    float slopeBlend  = smoothstep(uSlopeBlendEdge0, uSlopeBlendEdge1, slope);
    vec4 rockColor = GetTriplanar(uRockTexture, worldPos, normalWorld, worldTexScale, camera.cameraPos.xyz, TRIPLANAR_FADE_DISTANCE);

    float camDist = length(camera.cameraPos.xyz - worldPos);
    float faultZoneMask;
    vec3  displacedPos    = ApplyFaultSystem(worldPos, faultZoneMask);
    float distBlendFactor = 1.0 - smoothstep(200.0, 300.0, camDist);
    float strataInput     = (displacedPos.z + displacedPos.y * 0.2) * 10.0;
    float strataPattern   = 0.9 + 0.1 * sin(strataInput) * distBlendFactor
                          + sin(displacedPos.z * 2.0 + displacedPos.x * 0.5) * 0.05;
    vec3  strataColor     = mix(vec3(0.9, 0.8, 0.7), vec3(1.0), strataPattern);
    strataColor   = mix(strataColor, vec3(0.45, 0.4, 0.35), faultZoneMask * uFaultZoneIntensity);
    rockColor.rgb *= strataPattern * strataColor;

    vec4 finalColor = mix(heightColor, rockColor, slopeBlend);

    if (uIsDetailMap != 0)
        finalColor *= texture(uDetailMap, topDownUV * 15.0);

    float maskWaterway, maskMotorway, maskPrimary, maskLowroad;
    SampleFeatureMasks(mapUV, pixelM, waterFade, camDist,
                       maskWaterway, maskMotorway, maskPrimary, maskLowroad);

    vec3 terrainColor  = finalColor.rgb;
    finalColor.rgb = mix(finalColor.rgb,
                         mix(ROAD_LOW_COLOR,  terrainColor, uRoadTerrainBlend),  maskLowroad);
    finalColor.rgb = mix(finalColor.rgb,
                         mix(ROAD_MID_COLOR,  terrainColor, uRoadTerrainBlend),  maskPrimary);
    finalColor.rgb = mix(finalColor.rgb,
                         mix(ROAD_HIGH_COLOR, terrainColor, uRoadTerrainBlend),  maskMotorway);
    finalColor.rgb = mix(finalColor.rgb,
                         mix(WATERWAY_COLOR,  terrainColor, uWaterwayTerrainBlend), maskWaterway);

    return finalColor;
}

void main()
{
    float height   = texture(uHeightMap, vUv).r;
    vec3  worldPos = vec3(fragPos.xy, height);

    vec2  fw     = fwidth(fragPos.xy);
    float pixelM = max(0.5 * (fw.x + fw.y), 1e-3);

    float camDist = length(camera.cameraPos.xyz - worldPos);

    vec3 rawNormal = texture(uNormalMap, vUv).rgb * 2.0 - 1.0;
    rawNormal.xy  *= uFarNormalStrength;
    vec3 normal    = normalize(rawNormal);

    float waterSlopeFade = 1.0 - smoothstep(0.1, 0.3, 1.0 - normal.z);

    float _mWW, _mMW, _mPW, _mLR;
    SampleFeatureMasks(vUv, pixelM, waterSlopeFade, camDist,
                       _mWW, _mMW, _mPW, _mLR);
    float combinedWaterMask = _mWW;

    if (combinedWaterMask > 0.001)
    {
        vec2 waterScrollUV = vUv + vec2(uTime * 0.0015, uTime * 0.0008) * combinedWaterMask;
        vec2 normalUV      = mix(vUv, waterScrollUV, combinedWaterMask);

        rawNormal    = texture(uNormalMap, normalUV).rgb * 2.0 - 1.0;
        rawNormal.xy *= uFarNormalStrength;
        normal       = normalize(rawNormal);

        vec2  p  = worldPos.xy * 0.002 + uTime * 0.15;
        vec2  p2 = worldPos.xy * 0.005 - uTime * 0.22;

        float wave = (ValueNoise(p)  - 0.5) * 0.7
                   + (ValueNoise(p2) - 0.5) * 0.3;
        wave *= uWaterNormalStrength;

        normal.x += wave * combinedWaterMask;
        normal.y += wave * 0.8 * combinedWaterMask;
        normal    = normalize(normal);
    }

    vec3 albedo = BlendTerrainTextures(worldPos, normal, vUv, pixelM, waterSlopeFade).rgb;

    gAlbedo   = vec4(albedo, 1.0);
    gPosition = vec4(fragPos.xyz, 1.0);
    gNormal   = vec4(normal, 1.0);
    gDepth    = viewDepth / DEPTH_SCALE;
}