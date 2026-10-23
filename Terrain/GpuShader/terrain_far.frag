#version 450 core
#extension GL_ARB_bindless_texture : require

#include "inc_noise.glsl"
#include "inc_sdf_feature.glsl"
#include "inc_terrain_blend.glsl"

// ── G-Buffer 출력 ─────────────────────────────────────────────
layout(location = 0) out vec4  gAlbedo;
layout(location = 1) out vec4  gPosition;
layout(location = 2) out vec4  gNormal;
layout(location = 3) out float gDepth;

in vec2  mapUV;      // FAR_WORLD UV — 피처맵 샘플링용
in vec4  fragPos;    // 월드 공간 위치
in float viewDepth;  // 뷰 공간 Z
in vec3  viewPosOut; // 뷰 공간 위치

uniform uvec2 uHeightHandle;
uniform uvec2 uNormalHandle;
uniform float uFarNormalStrength; //= 2.0;

void main()
{
    // ── 높이 / 위치 ──────────────────────────────────────────
    float height   = textureLod(sampler2D(uHeightHandle), mapUV, 0.0).r;
    vec3  worldPos = vec3(fragPos.xy, height);

    float camDist = length(cameraPos - worldPos);
    vec2  fw      = fwidth(fragPos.xy);
    float pixelM  = max(0.5 * (fw.x + fw.y), 1e-3);

    // ── 법선 ─────────────────────────────────────────────────
    vec3 rawNormal = texture(sampler2D(uNormalHandle), mapUV).rgb * 2.0 - 1.0;
    rawNormal.xy  *= uFarNormalStrength;
    vec3 normal    = normalize(rawNormal);

    float waterSlopeFade = 1.0 - smoothstep(0.1, 0.3, 1.0 - normal.z);

    // ── 피처 마스크 ──────────────────────────────────────────
    FeatureMasks masks = SampleFeatureMasks(mapUV, pixelM, waterSlopeFade, camDist);

    // ── 수면 법선 스크롤 + 파형 ──────────────────────────────
    if (masks.water > 0.001)
    {
        vec2 normalUV = mix(mapUV,
                            mapUV + vec2(time * 0.0015, time * 0.0008) * masks.water,
                            masks.water);

        rawNormal     = texture(sampler2D(uNormalHandle), normalUV).rgb * 2.0 - 1.0;
        rawNormal.xy *= uFarNormalStrength;
        normal        = normalize(rawNormal);

        vec2  p    = worldPos.xy * 0.002 + time * 0.15;
        vec2  p2   = worldPos.xy * 0.005 - time * 0.22;
        float wave = (ValueNoise(p) - 0.5) * 0.7
                   + (ValueNoise(p2) - 0.5) * 0.3;
        wave *= uWaterNormalStrength;

        normal.x += wave * masks.water;
        normal.y += wave * 0.8 * masks.water;
        normal    = normalize(normal);
    }

    // ── 지형 블렌딩 ──────────────────────────────────────────
    vec4 finalColor = BlendTerrain(worldPos, normal, masks, waterSlopeFade);

    // ── G-Buffer 출력 ─────────────────────────────────────────
    gAlbedo   = vec4(finalColor.rgb, 1.0);
    gPosition = vec4(fragPos.xyz, 1.0);
    gNormal   = vec4(normal, 1.0);
    gDepth    = viewDepth / DEPTH_SCALE;
}