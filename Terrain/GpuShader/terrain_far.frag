#version 450 core
#extension GL_ARB_bindless_texture : require

#include "inc_sdf_feature.glsl"
#include "inc_terrain_blend.glsl"
#include "inc_water_normal.glsl"

// ── G-Buffer 출력 ─────────────────────────────────────────────
layout(location = 0) out vec4  gAlbedo;
layout(location = 1) out vec4  gPosition;
layout(location = 2) out vec4  gNormal;
layout(location = 3) out float gDepth;

in vec2  mapUV;
in vec4  fragPos;
in float viewDepth;

uniform uvec2 uHeightHandle;
uniform uvec2 uNormalHandle;

void main()
{
    float height   = textureLod(sampler2D(uHeightHandle), mapUV, 0.0).r;
    vec3  worldPos = vec3(fragPos.xy, height);
    float camDist  = length(cameraPos - worldPos);
    float pixelM   = max(0.5 * (fwidth(fragPos.x) + fwidth(fragPos.y)), 1e-3);

    // ── 법선 ─────────────────────────────────────────────────
    vec3 raw = texture(sampler2D(uNormalHandle), mapUV).rgb * 2.0 - 1.0;
    raw.xy  *= uFarNormalStrength;
    vec3 normal = normalize(raw);

    // ── 피처 마스크 ──────────────────────────────────────────
    float waterFade = 1.0 - smoothstep(0.1, 0.3, 1.0 - normal.z);
    FeatureMasks masks = SampleFeatureMasks(mapUV, pixelM, waterFade, camDist);

    // ── 수면 법선 애니메이션 ──────────────────────────────────
    normal = ApplyWaterNormal(sampler2D(uNormalHandle), mapUV,
                              normal, worldPos.xy,
                              masks.water, uFarNormalStrength);

    // ── 지형 블렌딩 ──────────────────────────────────────────
    vec4 finalColor = BlendTerrain(worldPos, normal, masks, waterFade);

    // ── G-Buffer 출력 ─────────────────────────────────────────
    gAlbedo   = vec4(finalColor.rgb, 1.0);
    gPosition = vec4(fragPos.xyz, 1.0);
    gNormal   = vec4(normal, 1.0);
    gDepth    = viewDepth / DEPTH_SCALE;
}