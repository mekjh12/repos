#version 450 core
#extension GL_ARB_bindless_texture : require

#include "inc_camera.glsl"
#include "inc_terrain_params.glsl"
#include "inc_terrain_handles.glsl"
#include "inc_terrain_blend.glsl"   // TerrainBaseColor(), ApplyDetailMap()
#include "inc_feature_near.glsl"    // NearBitFeatureMasks(), ApplyTexturedFeatureOverlay()
#include "inc_zone_low.glsl"        // LowTileUV(), SampleLowNormal()
#include "inc_water_normal.glsl"    // ApplyWaterNormal()
#include "inc_terrain_debug.glsl"   // DebugAlbedo(), IndexColor()
#include "inc_structure.glsl"       // CalculateStructureOutput()
#include "./../Grass/inc_grass_density.glsl"   // GrassGroundCover(), ApplyGrassGround() — 풀잎 생성과 같은 밀도

// ══════════════════════════════════════════════════════════════
//  근거리(존) 지형 — 프래그먼트 셰이더
//
//  법선 : 존 노멀(uNearNormalStrength) ↔ mid 타일 노멀(uMidNormalStrength), hiWeight 로 블렌딩
//  피처 : 존 피처맵 비트플래그 직접 샘플링 (uZoneFeatureHandle, R8ui)
//  색상 : TerrainBaseColor(micro/macro) → 텍스처 피처 오버레이 → 풀밭 지면색 → 디테일맵
//  풀밭 : 풀잎 컴퓨트와 같은 밀도 함수(inc_grass_density.glsl)로 지면을 풀 색으로 칠한다.
//         풀잎 사이 빈틈을 채우고, 풀잎이 가라앉는 먼 곳에서 풀밭 모양을 이어받는다.
//  공통 파라미터는 TerrainParamBlock UBO(binding 3), 공통 텍스처는 binding 7
// ══════════════════════════════════════════════════════════════

// ── G-Buffer 출력 ─────────────────────────────────────────────
layout(location = 0) out vec4  gAlbedo;
layout(location = 1) out vec4  gPosition;
layout(location = 2) out vec4  gNormal;
layout(location = 3) out float gDepth;
layout(location = 4) out vec4  gStructure;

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

const float NEAR_ZONE_SIZE = 256.0;     // Constants.TERRAIN_ZONE_SIZE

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

// ── 존 인덱스 해시 (디버그 모드 5) ───────────────────────────
uint ZoneHash(vec2 uv, vec3 worldPos)
{
    ivec2 z = ivec2(round((worldPos.xy - uv * NEAR_ZONE_SIZE) / NEAR_ZONE_SIZE));
    return uint(z.x * 73856093) ^ uint(z.y * 19349663);
}

// ── G-Buffer 공통 기록 ────────────────────────────────────────
void WriteGBuffer(vec3 albedo, vec3 worldPos, vec3 normal)
{
    gAlbedo    = vec4(albedo, 1.0);
    gPosition  = vec4(worldPos, 1.0);
    gNormal    = vec4(normal, 1.0);
    gDepth     = frag_in.viewDepth / DEPTH_SCALE;
    gStructure = CalculateStructureOutput(frag_in.viewPosOut.z);
}

// ── 디버그 출력 ───────────────────────────────────────────────
// 반환값: true = 디버그 출력 완료, main() 은 바로 리턴
//   모드 1 : hiWeight (파랑=mid 높이, 초록=존 높이)
//   모드 5 : 존 경계 색
bool ApplyDebugMode(vec2 uv, vec3 worldPos, vec3 normal, FeatureMasks m)
{
    if (uDebugMode == MODE_NORMAL) return false;

    if (uDebugMode == MODE_LIT)
    {
        WriteGBuffer(vec3(0.5), worldPos, normal);
        return true;
    }

    bool hasFeat = IsValid(uZoneFeatureHandle);
    vec3 dbg = DebugAlbedo(uv, ZoneHash(uv, worldPos), frag_in.hiWeight,
                           hasFeat, uNormalHandle,
                           m.water, m.motorway, m.road, m.path, m.riverBank);

    WriteGBuffer(dbg, worldPos, vec3(0.0, 0.0, 1.0));
    return true;
}

// ============================================================
void main()
{
    vec2 uv       = frag_in.uv;
    vec3 worldPos = frag_in.fragPos.xyz;

    // ── 피처 (비트플래그 직접 샘플링) ────────────────────────
    FeatureMasks masks = NearBitFeatureMasks(uv);

    // ── 법선 ─────────────────────────────────────────────────
    vec3 normal = NearNormal(uv, worldPos, frag_in.hiWeight);

    // ── 디버그 조기 리턴 ─────────────────────────────────────
    if (ApplyDebugMode(uv, worldPos, normal, masks)) return;

    // ── 색상 ─────────────────────────────────────────────────
    vec4 color = TerrainBaseColor(worldPos, normal, true);

    color = ApplyTexturedFeatureOverlay(color, worldPos, normal, masks);

    // ── 풀밭 지면색 ──────────────────────────────────────────
    // 도로·수면은 밀도 0 이라 오버레이 위에 칠해도 그대로 남는다.
    // mid 지형(terrain_mid.frag)도 같은 식으로 칠하므로 near 윈도우 경계에서 줄이지 않는다.
    float grassCover = GrassGroundCover(worldPos.xy, worldPos.z, normal, masks,
                                        distance(worldPos.xy, cameraPos.xy), 1.0);
    color.rgb = ApplyGrassGround(color.rgb, grassCover);

    color = ApplyDetailMap(color, worldPos);

    vec3 albedo = color.rgb;
    if (any(isnan(albedo)) || any(isinf(albedo))) albedo = MISSING_TEX.rgb;

    // ── G-Buffer ─────────────────────────────────────────────
    WriteGBuffer(albedo, worldPos, normal);

    // 강제 바다색 (mid 와 동일, 추후 수정)
    if (worldPos.z < 1.0) gAlbedo = vec4(0.30, 0.65, 0.85, 1.0);

    // 격자선 (near = 초록, mid = 마젠타)
    if (uShowGridLines != 0 &&
        (uv.x < 0.001 || uv.x > 0.999 || uv.y < 0.001 || uv.y > 0.999))
        gAlbedo = vec4(0.0, 1.0, 0.0, 1.0);
}
