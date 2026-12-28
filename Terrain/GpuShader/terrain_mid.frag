#version 450 core
#extension GL_ARB_bindless_texture : require

#include "inc_heightmap.glsl"
#include "inc_terrain_blend.glsl"
#include "inc_far_surface.glsl"
#include "inc_sdf_near.glsl"
#include "inc_water_surface.glsl"   // MarkWater() — 먼 물의 표시
#include "inc_lod_normal.glsl"
#include "inc_terrain_debug.glsl"
#include "./../Grass/inc_grass_density.glsl"   // GrassGroundCover(), ApplyGrassGround() — 포기 심기·near 지형과 같은 밀도
#include "./../Grass/inc_grass_place.glsl"     // GetFieldShare(), GetFieldTint() — 억새밭의 땅색
#include "inc_land_use.glsl"         // ApplyLandUse() — 먼 논밭과 마을의 흙바닥
#include "./../../Shader/DeferredShader/inc_gbuffer.glsl"   // G-버퍼 인코딩 (팔면체 법선, 셰이딩 모델, 깊이)

// ── G-Buffer 출력 (inc_gbuffer.glsl) ─────────────────────────
// 월드 위치와 Structure 는 쓰지 않는다 (위치는 깊이로 복원).
layout(location = 0) out vec4  gAlbedo;
layout(location = 1) out vec4  gNormal;     // 팔면체 법선 + 셰이딩 모델(GM_OPAQUE)
layout(location = 2) out float gDepth;      // 선형 깊이

// ── SSBO : 타일별 바인드리스 핸들 ────────────────────────────
layout(std430, binding = 5) readonly buffer NormalMapHandles { uvec2 normalHandles[]; };
layout(std430, binding = 6) readonly buffer SdfMapHandles    { uvec2 sdfHandles[];    };

// ── TES → FS 인터페이스 ───────────────────────────────────────
in TES_OUT {
    vec2      patchUV;
    vec4      fragPos;
    float     viewDepth;
    vec3      viewPosOut;
    flat uint tileIndex;
    float     debugValue;
    float     tessLevel;
    vec2      tileWorldSize;
    flat int  isNewTile;
    float     fadeT;
    float     outerBlendT;
    vec3      debugvalue;
} frag_in;

// 타일 노멀맵 샘플링 (hasMap: 핸들 유효 여부 출력)
vec3 SampleNormal(vec2 uv, out bool hasMap)
{
    uvec2 h = normalHandles[frag_in.tileIndex];
    hasMap  = IsValid(h);
    if (!hasMap) return vec3(0.0, 0.0, 1.0);

    sampler2D tex  = sampler2D(h);
    vec2      size = vec2(textureSize(tex, 0));
    vec2      st   = (uv * (size - 1.0) + 0.5) / size;   // SampleLowNormal 과 같은 코너 정렬

    vec3 n = texture(tex, st).rgb * 2.0 - 1.0;
    n.xy  *= uMidNormalStrength;                          // ← 빠져 있던 것
    return normalize(n);
}

// ── 디버그 출력 처리 ─────────────────────────────────────────
// 반환값: true = 디버그 모드로 출력 완료, main()은 바로 리턴
bool ApplyDebugMode(vec2 uv, vec3 worldPos, vec3 normal, uvec2 nh)
{
    if (uDebugMode == MODE_NORMAL) return false;

    if (uDebugMode == MODE_LIT)
    {
        gAlbedo = vec4(0.5);
        gNormal = GBufPackNormal(normal, GM_OPAQUE, 0.0);
        gDepth  = GBufEncodeDepth(frag_in.viewDepth);
        return true;
    }


    // 그 외 디버그 모드 (타일 색, 노멀맵, SDF 마스크 등)
    vec3 debugAlbedo = DebugAlbedo(uv, frag_in.tileIndex, frag_in.debugValue,
                                   gHasSdf, nh,
                                   gMaskWater, gMaskMotorway,
                                   gMaskRoad, gMaskPath, gMaskRiverBank);
    gAlbedo = vec4(debugAlbedo, 1.0);
    gNormal = GBufPackNormal(vec3(0.0, 0.0, 1.0), GM_OPAQUE, 0.0);
    gDepth  = GBufEncodeDepth(frag_in.viewDepth);
    return true;
}

void main()
{
    vec2  uv       = frag_in.patchUV;
    vec3  worldPos = frag_in.fragPos.xyz;
    uvec2 nh       = normalHandles[frag_in.tileIndex];

    // ── SDF 캐시 초기화 ──────────────────────────────────────
    InitSdfNear(sdfHandles[frag_in.tileIndex], uv, WATER_FAR_WIDEN * frag_in.outerBlendT);
    FeatureMasks masks = MakeFeatureMasks();

    // ── 법선 (타일 → Mid → Far 순 블렌딩) ───────────────────
    bool hasNormalMap;
    vec3 normal = SampleNormal(uv, hasNormalMap);
    normal = BlendMidNormal(normal, worldPos);
    normal = BlendFarNormal(normal, worldPos, frag_in.outerBlendT);

    // ── 디버그 조기 리턴 ─────────────────────────────────────
    if (ApplyDebugMode(uv, worldPos, normal, nh)) return;

    // ── 일반 렌더링 ──────────────────────────────────────────
    float waterFade = 1.0 - smoothstep(0.1, 0.3, 1.0 - normal.z);

    vec4 finalColor = TerrainBaseColor(worldPos, normal, false);
    finalColor      = ApplyFlatFeatureOverlay(finalColor, masks, waterFade, 1.0f);

    // ── 풀밭 지면색 ──────────────────────────────────────────
    // near 지형과 같은 밀도 함수. 도로·물만 존 피처맵 대신 이 타일의 SDF 마스크(masks)를 쓴다.
    // 도로·수면은 밀도 0 이라 위 오버레이 색이 그대로 남는다.
    float grassCover = GrassGroundCover(worldPos.xy, worldPos.z, normal, masks,
                                        distance(worldPos.xy, cameraPos.xy), 1.0);
    vec3  fieldTint = vec3(1.0);
    if (grassCover > 0.0)
        fieldTint = GetFieldTint(GetFieldShare(worldPos.xy, length(normal.xy) / max(normal.z, 0.05)), worldPos.xy, distance(worldPos, cameraPos));    // 억새밭의 땅색
    finalColor.rgb  = ApplyGrassGround(finalColor.rgb, grassCover, fieldTint);

    // ── 논밭과 마을의 흙바닥 ─────────────────────────────────
    // 창의 바깥 끝에서는 원거리 지형으로 바뀌는 만큼 옅어진다. 길과 물은 흙바닥이 덮지 않는다.
    float landWeight = 1.0 - frag_in.outerBlendT;
    float openGround = (1.0 - masks.water) * (1.0 - masks.motorway) * (1.0 - masks.road);
    finalColor.rgb   = ApplyLandUse(finalColor.rgb, worldPos.xy, dFdx(worldPos.xy), dFdy(worldPos.xy), landWeight * openGround, landWeight * (1.0 - masks.water));

    finalColor      = ApplyDetailMap(finalColor, worldPos);
    vec3 albedo = finalColor.rgb;

    if (any(isnan(albedo)) || any(isinf(albedo))) albedo = vec3(1.0, 0.0, 1.0);

    float waterCover = masks.water;

    // ── 신규 타일 페이드인 ───────────────────────────────────
    if (frag_in.isNewTile != 0 && frag_in.fadeT < 1.0
        && IsValid(uFarHeightHandle) && IsValid(uFarNormalHandle))
    {
        vec3 farAlbedo, farNormal;
        FarTerrainSurface(worldPos, farAlbedo, farNormal);
        float t = smoothstep(0.0, 1.0, frag_in.fadeT);
        albedo  = mix(farAlbedo, albedo, t);
        waterCover *= t;
        normal  = normalize(mix(farNormal, normal, t));
    }

    // ── G-Buffer 출력 ────────────────────────────────────────
    gAlbedo = vec4(albedo, 1.0);
    gNormal = GBufPackNormal(normal, GM_OPAQUE, 0.0);
    gDepth  = GBufEncodeDepth(frag_in.viewDepth);
    MarkWater(gAlbedo, gNormal, waterCover, gWaterShore);

    // 강제 바다색 (추후 수정)
    if (worldPos.z < 1) gAlbedo = vec4(0.30, 0.65, 0.85, 1.0);
    
    if (uShowGridLines != 0 &&
        (uv.x < 0.001 || uv.x > 0.999 || uv.y < 0.001 || uv.y > 0.999))
        gAlbedo = vec4(1.0, 0.0, 1.0, 1.0);
}