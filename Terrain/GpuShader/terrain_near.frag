#version 450 core
#extension GL_ARB_bindless_texture : require

#include "inc_camera.glsl"
#include "inc_terrain_params.glsl"
#include "inc_terrain_handles.glsl"
#include "inc_terrain_blend.glsl"   // TerrainBaseColor(), ApplyDetailMap()
#include "inc_feature_near.glsl"    // NearBitFeatureMasks(), ApplyTexturedFeatureOverlay()
#include "inc_zone_low.glsl"        // LowTileUV(), SampleLowNormal()
#include "inc_water_surface.glsl"   // MarkWater() — 먼 물의 표시
#include "inc_terrain_debug.glsl"   // DebugAlbedo(), IndexColor()
#include "./../Grass/inc_grass_density.glsl"   // GrassGroundCover(), ApplyGrassGround() — 포기 심기와 같은 밀도
#include "./../Grass/inc_grass_place.glsl"     // GetFieldShare(), GetFieldTint() — 억새밭의 땅색
#include "./../Grass/inc_grass_turf.glsl"      // MakeTurf(), ApplyTurfNormal() — 가까운 땅의 풀 무늬
#include "inc_yard_ground.glsl"     // YardWeight(), YardSoilColor() — 마당과 고샅의 흙바닥
#include "inc_farm_ground.glsl"     // GetFarmPoint() — 논바닥, 둑, 밭이랑
#include "inc_land_use.glsl"        // ApplyLandUse() — 거친 땅으로 바뀌는 가장자리의 논밭과 흙바닥
#include "inc_shore_gravel.glsl"    // ApplyShoreGravel() — 물가와 강바닥의 자갈
#include "./../../Shader/DeferredShader/inc_gbuffer.glsl"   // G-버퍼 인코딩 (팔면체 법선, 셰이딩 모델, 깊이)

// ══════════════════════════════════════════════════════════════
//  근거리(존) 지형 — 프래그먼트 셰이더
//
//  법선 : 존 노멀(uNearNormalStrength) ↔ mid 타일 노멀(uMidNormalStrength), hiWeight 로 블렌딩
//  피처 : 존 피처맵 비트플래그 직접 샘플링 (uZoneFeatureHandle, R8ui)
//  색상 : TerrainBaseColor(micro/macro) → 텍스처 피처 오버레이 → 물가의 자갈 → 풀밭 지면색 → 마당 흙 → 논밭 → 편집한 흙 → 디테일맵
//  풀밭 : 포기를 심는 컴퓨트와 같은 밀도 함수(inc_grass_density.glsl)로 지면을 풀 색으로 칠한다.
//         포기 사이의 빈틈을 채우고, 포기가 가라앉는 먼 곳에서 풀밭 모양을 이어받는다.
//         60 m 안에서는 그 위에 잔풀의 무늬와 법선을 입힌다 (inc_grass_turf.glsl).
//  공통 파라미터는 TerrainParamBlock UBO(binding 3), 공통 텍스처는 binding 7
//
//  G-버퍼 (inc_gbuffer.glsl)
//    location 0 : RGBA8   알베도
//    location 1 : RGB10A2 팔면체 법선 + 셰이딩 모델(GM_OPAQUE)
//    location 2 : R32F    선형 깊이
//  ※ 월드 위치와 Structure 는 쓰지 않는다 (위치는 깊이로 복원).
// ══════════════════════════════════════════════════════════════

// ── G-Buffer 출력 ─────────────────────────────────────────────
layout(location = 0) out vec4  gAlbedo;
layout(location = 1) out vec4  gNormal;
layout(location = 2) out float gDepth;

// ── TES → FS ──────────────────────────────────────────────────
in TES_OUT {
    vec2  uv;
    vec4  fragPos;
    float viewDepth;
    vec3  viewPosOut;
    float hiWeight;
} frag_in;

// ── 존별 핸들 ─────────────────────────────────────────────────
uniform uvec2 uNormalHandle;    // 존 법선맵 (RGBA8 257×257, 없으면 0)
uniform uvec2 uEditMaskHandle;  // 존 편집 마스크 (R8 257×257, 파거나 올린 곳 > 0, 없으면 0)
uniform uvec2 uYardMaskHandle;  // 존 마당 마스크 (R8 257×257, 마당과 고샅 > 0, 없으면 0)

uniform uvec2 uSdfHandle;       // 존이 속한 mid 타일의 SDF (R = 물가까지의 거리, 없으면 0)

const float NEAR_ZONE_SIZE = 256.0;     // Constants.TERRAIN_ZONE_SIZE
const float LOW_SDF_RANGE = 160.0;      // mid 타일 SDF 가 나타내는 가장 먼 거리 (m). FeatureSdfStreamer.SDF_RANGE
const vec2  FAR_WATER_FADE = vec2(0.8, 1.0);    // 정밀한 땅의 비율이 이 사이일 때 먼 물이 사라진다. 그 안쪽은 수면 메시(River.frag)가 그린다
const vec3  EDIT_SOIL_COLOR = vec3(0.38, 0.28, 0.20);   // 파거나 올린 곳의 흙색 (단색)

// ── 법선 ─────────────────────────────────────────────────────
// 존 노멀 + mid 타일 노멀 블렌딩
// 존 노멀이 없으면 mid 타일 노멀만 사용한다
vec3 NearNormal(vec2 uv, vec3 worldPos, float hiWeight)
{
    bool  hasZoneN = IsValid(uNormalHandle);
    vec3  hiN      = vec3(0.0, 0.0, 1.0);
    float w        = 0.0;

    if (hasZoneN)
    {
        vec3 raw = texture(sampler2D(uNormalHandle), uv).rgb * 2.0 - 1.0;
        raw.xy  *= uNearNormalStrength;
        hiN      = normalize(raw);
        w        = hiWeight;
    }

    if (w >= 1.0) return hiN;

    vec3 loN = SampleLowNormal(worldPos.xy, uMidNormalStrength);
    return normalize(mix(loN, hiN, w));
}

// ── 가파른 면의 법선 ─────────────────────────────────────────
// 절벽 밑에서는 삼각형 하나가 평지에서 벽 위까지 걸친다. 법선맵(1 m)은 그 아래쪽을 평지로 보므로,
// 그대로 쓰면 풀과 모래의 색이 벽을 타고 톱니처럼 솟는다. 면은 가파른데 법선맵이 평평하다고 하면 면의 법선을 따른다
// ! 가까운 곳에서는 월드 좌표의 float 가 모자라 면의 법선이 떨리므로 쓰지 않는다
vec3 FixSteepNormal(vec3 normal, vec3 worldPos, float eyeDistance)
{
    vec3 face = cross(dFdx(worldPos), dFdy(worldPos));
    float size = length(face);
    if (size <= 0.0) return normal;
    face /= face.z < 0.0 ? -size : size;                                    // 위를 보게 한다

    float steep = smoothstep(0.35, 0.55, 1.0 - face.z);                     // 49 ~ 63 도부터
    float wrong = smoothstep(0.10, 0.30, normal.z - face.z);
    return normalize(mix(normal, face, steep * wrong * smoothstep(4.0, 9.0, eyeDistance)));
}

// ── G-Buffer 공통 기록 ────────────────────────────────────────
void WriteGBuffer(vec3 albedo, vec3 normal)
{
    gAlbedo = vec4(albedo, 1.0);
    gNormal = GBufPackNormal(normal, GM_OPAQUE, 0.0);
    gDepth  = GBufEncodeDepth(frag_in.viewDepth);
}

// ============================================================
void main()
{
    vec2 uv       = frag_in.uv;
    vec3 worldPos = frag_in.fragPos.xyz;

    // ── 피처 (비트플래그 직접 샘플링) ────────────────────────
    FeatureMasks masks = NearBitFeatureMasks(uv);
    RoughenRoadEdge(masks, worldPos.xy);

    // ── 법선 ─────────────────────────────────────────────────
    vec3 normal = FixSteepNormal(NearNormal(uv, worldPos, frag_in.hiWeight), worldPos, distance(worldPos, cameraPos));

    // ── 색상 ─────────────────────────────────────────────────
    vec4 color = TerrainBaseColor(worldPos, normal, true);

    color = ApplyTexturedFeatureOverlay(color, worldPos, normal, masks);

    vec2  turfPlace = uv * NEAR_ZONE_SIZE;                            // 존 안의 자리 (m)
    vec2  turfDx = dFdx(turfPlace), turfDy = dFdy(turfPlace);         // 미분은 분기 밖에서 구한다
    vec4  turfA = SampleTurfA(turfPlace);

    // ── 물가의 자갈 ──────────────────────────────────────────
    vec2  gravelSlope = vec2(0.0);
    float gravel = ApplyShoreGravel(color.rgb, gravelSlope, masks, normal, worldPos.xy, turfDx, turfDy, distance(worldPos, cameraPos));

    // ── 논밭이 덮는 정도 ─────────────────────────────────────
    // 땅을 닦은 것은 근거리 존뿐이라 mid 지형과 섞이는 바깥에서 함께 옅어진다.
    // 흙이 다 덮는 곳(1)에서는 아래의 풀밭과 마당을 계산하지 않는다.
    float farmCover = 0.0;
    float farmSoft  = max(length(turfDx), length(turfDy));            // 한 화소의 크기 (m)
    vec4  farmPic   = vec4(0.0);
    if (IsValid(uFarmHandle))
    {
        farmPic   = textureGrad(sampler2D(uFarmHandle), FarmUV(uv), turfDx / NEAR_ZONE_SIZE, turfDy / NEAR_ZONE_SIZE);
        farmCover = FarmSoil(farmPic, worldPos.xy, farmSoft) * frag_in.hiWeight;
    }
    bool isOpen = farmCover < 1.0;                                    // 흙 밖의 땅이 조금이라도 보이는가

    // ── 풀밭 지면색 ──────────────────────────────────────────
    // 도로·수면은 밀도 0 이라 오버레이 위에 칠해도 그대로 남는다.
    // mid 지형(terrain_mid.frag)도 같은 식으로 칠하므로 near 윈도우 경계에서 줄이지 않는다.
    float grassCover = isOpen ? GrassGroundCover(worldPos.xy, worldPos.z, normal, masks,
                                                 distance(worldPos.xy, cameraPos.xy), 1.0) * (1.0 - 0.85 * gravel) : 0.0;
    GrassTurf turf = FlatTurf();
    float turfDetail = GetTurfDetail(distance(worldPos, cameraPos));
    if (grassCover > 0.0 && turfDetail > 0.0)
    {
        turf       = MakeTurf(turfA, turfPlace, worldPos.xy, turfDx, turfDy, turfDetail);
        grassCover = BlendTurfCover(grassCover, turf.height);
    }
    if (grassCover > 0.0)
    {
        // 억새밭의 땅색. 포기가 사라지는 100 m 밖에서도 밭이 보인다
        float field = GetFieldShare(worldPos.xy, length(normal.xy) / max(normal.z, 0.05));
        turf.ratio *= GetFieldTint(field, worldPos.xy, distance(worldPos, cameraPos));
    }
    color.rgb = ApplyGrassGround(color.rgb, grassCover, turf.ratio);

    // ── 마당과 고샅 = 다져진 흙 ──────────────────────────────────
    // 길과 물은 덮지 않는다. 근거리 존에만 있으므로 mid 지형과 섞이는 바깥에서 함께 옅어진다.
    float yardCover = 0.0;
    vec2 maskUV = uv * (256.0 / 257.0) + vec2(0.5 / 257.0);     // 마스크 텍셀은 코너 정렬(0..256)이라 UV 를 텍셀 중심으로 맞춘다
    if (IsValid(uYardMaskHandle))
    {
        float mask = texture(sampler2D(uYardMaskHandle), maskUV).r;
        float yard = isOpen ? YardWeight(mask, worldPos.xy) : 0.0;
        yard *= (1.0 - masks.water) * (1.0 - masks.motorway) * (1.0 - masks.road) * frag_in.hiWeight;
        if (yard > 0.0) color.rgb = mix(color.rgb, YardSoilColor(worldPos.xy, distance(worldPos, cameraPos)), yard);
        grassCover *= 1.0 - yard;
        yardCover = yard;
    }

    // ── 논밭 ─────────────────────────────────────────────────
    // 둑에는 풀밭 색이 남는다.
    vec2 farmSlope = vec2(0.0);
    if (farmCover > 0.0)
    {
        FarmPoint farm = GetFarmPoint(farmCover, farmPic, uv, worldPos.xy, turfDx, turfDy, farmSoft, distance(worldPos, cameraPos));
        color.rgb   = mix(color.rgb, farm.color, farm.cover);
        farmSlope   = farm.slope * farm.cover;
        gravelSlope *= 1.0 - farm.cover;
        grassCover *= 1.0 - farm.cover;
    }

    // ── 거친 땅으로 바뀌는 가장자리 ──────────────────────────
    // 정밀한 그림이 옅어지는 만큼 성긴 그림이 이어받는다. 이미 덮인 만큼은 빼서, 섞이는 곳이 옅어지지 않게 한다.
    if (frag_in.hiWeight < 1.0)
    {
        float low  = 1.0 - frag_in.hiWeight;
        float open = (1.0 - masks.water) * (1.0 - masks.motorway) * (1.0 - masks.road);
        color.rgb  = ApplyLandUse(color.rgb, worldPos.xy, turfDx, turfDy,
                                  min(low / max(1.0 - yardCover, 0.001), 1.0) * open, min(low / max(1.0 - farmCover, 0.001), 1.0) * (1.0 - masks.water));
    }

    // ── 편집한 땅 = 흙색 ─────────────────────────────────────────
    // 도로·수면·풀밭 위에도 덮는다.
    if (IsValid(uEditMaskHandle))
    {
        float dug    = smoothstep(0.0, 0.6, texture(sampler2D(uEditMaskHandle), maskUV).r);
        color.rgb    = mix(color.rgb, EDIT_SOIL_COLOR, dug);
        grassCover  *= 1.0 - dug;
        farmSlope   *= 1.0 - dug;
        gravelSlope *= 1.0 - dug;
    }

    color = ApplyDetailMap(color, worldPos);

    vec3 albedo = color.rgb;
    if (any(isnan(albedo)) || any(isinf(albedo))) albedo = MISSING_TEX.rgb;

    // 풀 무늬의 요철은 풀이 드러난 곳에만
    if (turfDetail > 0.0) normal = ApplyTurfNormal(normal, turf.slope, grassCover);

    normal = normalize(normal + vec3(farmSlope + gravelSlope, 0.0));        // 밭이랑과 자갈

    // ── G-Buffer ─────────────────────────────────────────────
    WriteGBuffer(albedo, normal);

    // 정밀한 땅이 거친 땅으로 바뀌는 곳에서는 수면 메시가 사라진다. 먼 물이 이어받는다
    float farWater = masks.water * (1.0 - smoothstep(FAR_WATER_FADE.x, FAR_WATER_FADE.y, frag_in.hiWeight));
    if (farWater > 0.0 && IsValid(uSdfHandle))
    {
        float shore = (textureLod(sampler2D(uSdfHandle), LowTileUV(worldPos.xy), 0.0).r - 0.5) * 2.0 * LOW_SDF_RANGE;
        MarkWater(gAlbedo, gNormal, farWater, shore);
    }

    // 강제 바다색 (mid 와 동일, 추후 수정)
    if (worldPos.z < 1.0) gAlbedo = vec4(0.30, 0.65, 0.85, 1.0);

    // 격자선 (near = 초록, mid = 마젠타)
    if (uShowGridLines != 0 &&
        (uv.x < 0.001 || uv.x > 0.999 || uv.y < 0.001 || uv.y > 0.999))
        gAlbedo = vec4(0.0, 1.0, 0.0, 1.0);
}