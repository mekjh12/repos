#version 450 core
#extension GL_ARB_bindless_texture : require

#include "inc_sdf_feature.glsl"
#include "inc_terrain_blend.glsl"
#include "inc_water_normal.glsl"
#include "./../../Shader/DeferredShader/inc_gbuffer.glsl"   // G-버퍼 인코딩 (팔면체 법선, 셰이딩 모델, 깊이)

// ── G-Buffer 출력 (inc_gbuffer.glsl) ─────────────────────────
// 월드 위치는 쓰지 않는다 (위치는 깊이로 복원).
layout(location = 0) out vec4  gAlbedo;
layout(location = 1) out vec4  gNormal;     // 팔면체 법선 + 셰이딩 모델(GM_OPAQUE)
layout(location = 2) out float gDepth;      // 선형 깊이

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

    // 등방성 픽셀 크기 (m) — 채널별 수직 픽셀 크기의 상한으로만 사용
    float pixelM   = max(0.5 * (fwidth(fragPos.x) + fwidth(fragPos.y)), 1e-3);

    // ── 법선 ─────────────────────────────────────────────────
    vec3 raw = texture(sampler2D(uNormalHandle), mapUV).rgb * 2.0 - 1.0;
    raw.xy  *= uFarNormalStrength;
    vec3 normal = normalize(raw);
    vec3 nor = normalize(vec3(normal.x * 2.0, normal.y * 2.0, normal.z));

    // ── 피처 마스크 ──────────────────────────────────────────
    // fwidth(sdfDist): 채널별 거리값의 화면 미분 = 선에 수직인 방향의 픽셀 크기 (m)
    // 수평 시점에서도 도로 방향에 맞게 계산되어 과잉 부풀림이 없다
    float waterFade = 1.0 - smoothstep(0.1, 0.3, 1.0 - normal.z);
    vec4  sdfDist   = SdfDistances(mapUV);
    vec4  sdfPP     = clamp(fwidth(sdfDist), vec4(1e-3), vec4(pixelM));
    FeatureMasks masks = SampleFeatureMasks(sdfDist, sdfPP, waterFade, camDist);

    // ── 수면 법선 애니메이션 ──────────────────────────────────
    normal = ApplyWaterNormal(sampler2D(uNormalHandle), mapUV,
                              normal, worldPos.xy,
                              masks.water, uFarNormalStrength);

    // ── 지형 블렌딩 ──────────────────────────────────────────
    vec4 finalColor = TerrainBaseColor(worldPos, normal, false);
    finalColor      = ApplyFlatFeatureOverlay(finalColor, masks, waterFade, nor.z);
    finalColor      = ApplyDetailMap(finalColor, worldPos);

    // 강제 바다색 (추후 수정)
    if (worldPos.z < 1) finalColor = vec4(0.30, 0.65, 0.85, 1.0);

    // ── G-Buffer 출력 ─────────────────────────────────────────
    gAlbedo = vec4(finalColor.rgb, 1.0);
    gNormal = GBufPackNormal(normal, GM_OPAQUE, 0.0);
    gDepth  = GBufEncodeDepth(viewDepth);

    // 현재 리전이 몇 번째인지: FAR_WORLD_ORIGIN 기준 리전 인덱스
    vec2 regionIdx = floor((fragPos.xy - FAR_WORLD_ORIGIN) / REGION_SIZE);

    // 리전 내 로컬 UV (0~1)
    //vec2 localUV = fract((fragPos.xy - FAR_WORLD_ORIGIN) / REGION_SIZE);

    //if (localUV.x < 0.001 || localUV.x > 0.999 || localUV.y < 0.001 || localUV.y > 0.999)
    {
        //gAlbedo = vec4(1.0, 0.0, 1.0, 1.0);
    }
}