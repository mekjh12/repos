//? #version 450 core
#extension GL_ARB_bindless_texture : require

#ifndef INC_TERRAIN_BLEND_GLSL
#define INC_TERRAIN_BLEND_GLSL

#include "inc_terrain_params.glsl"
#include "inc_terrain_handles.glsl"
#include "inc_triplanar.glsl"
#include "inc_fault.glsl"
#include "inc_camera.glsl"
#include "inc_feature_masks.glsl"

const vec3 WET_TONE = vec3(0.80, 0.83, 0.80);   // 물 밑의 모래. 강변의 색에 곱한다. 물에 잠긴 곳은 수면(River.frag, FarWater.frag)이 어둡게 하고, 드러난 곳은 모래톱이 된다

// ══════════════════════════════════════════════════════════════
//  구성
//    TerrainBaseColor        : 높이색 + 바위(지층·단층) + 경사 합성   ← near/mid/far 공통
//    ApplyFlatFeatureOverlay : SDF 마스크 단색 오버레이 (길, 강변 = 텍스처의 평균색)  ← mid/far
//    (near 는 inc_feature_near.glsl 의 텍스처 오버레이 사용)
//    ApplyDetailMap          : 디테일맵 곱                             ← 공통
//    BlendTerrain            : 위 3단계를 순서대로 호출 (기존 시그니처)
// ══════════════════════════════════════════════════════════════

// 색상 텍스처 월드 UV 스케일
float TerrainTexScale()
{
    return uColorTexcoordScaling * 0.00001;
}

// ── 바위 지층/단층 패턴 ─────────────────────────────────────
// rockColor : 트라이플래너로 샘플한 바위 색
// worldPos  : 월드 좌표
// dpdx, dpdy: worldPos 의 화면 미분 (분기 밖에서 구한 것)
// uStrataStrength 가 0 이면 줄무늬와 단층을 계산하지 않는다 (화강암). 바위 그림의 색 그대로이다
// 반환값    : 지층 줄무늬와 단층 구역 어둡게 처리가 적용된 바위 색
vec4 ApplyRockStrata(vec4 rockColor, vec3 worldPos, vec3 dpdx, vec3 dpdy)
{
    if (uStrataStrength <= 0.0) return rockColor;

    float camDist = length(cameraPos - worldPos);
    float faultZoneMask;
    vec3  displacedPos    = ApplyFaultSystem(terrainHandles[H_FAULT], worldPos, dpdx, dpdy, faultZoneMask);
    float distBlendFactor = 1.0 - smoothstep(200.0, 300.0, camDist);
    float strataInput     = (displacedPos.z + displacedPos.y * 0.2) * 10.0;
    float strataPattern   = 0.9 + (0.1 * sin(strataInput) * distBlendFactor
                          + sin(displacedPos.z * 2.0 + displacedPos.x * 0.5) * 0.05) * uStrataStrength;
    vec3  strataColor     = mix(vec3(0.9, 0.8, 0.7), vec3(1.0), strataPattern);
    strataColor           = mix(strataColor, vec3(0.45, 0.4, 0.35), faultZoneMask * uFaultZoneIntensity * uStrataStrength);
    rockColor.rgb        *= strataPattern * strataColor;
    return rockColor;
}

// 가파른 곳에 바위를 드러낸다. dpdx, dpdy = worldPos 의 화면 미분 (분기 밖에서 구한 것)
vec4 AddSlopeRock(vec4 heightColor, vec3 worldPos, vec3 normal, vec3 dpdx, vec3 dpdy)
{
    // 2. 경사도 기반 바위
    float slope      = 1.0 - clamp(normal.z, 0.0, 1.0);
    float slopeBlend = smoothstep(uSlopeBlendEdge0, uSlopeBlendEdge1, slope);
    if (slopeBlend <= 0.0) return heightColor;      // 바위가 드러나지 않는 완만한 땅. 바위 무늬 6번 읽기와 지층 계산을 건너뛴다

    // 전 티어 공통 — 고정 2스케일이라 카메라가 움직여도 무늬가 흐르지 않는다
    vec4 rockColor = GetTriplanarMicroMacro(terrainHandles[H_ROCK], worldPos, dpdx, dpdy, normal, TerrainTexScale());

    // 3. 단층/지층 패턴
    rockColor = ApplyRockStrata(rockColor, worldPos, dpdx, dpdy);

    // 4. 경사 합성
    return mix(heightColor, rockColor, slopeBlend);
}

// ── 1~4. 기본 지형 색 ───────────────────────────────────────
// worldPos      : 월드 좌표 (z = 높이)
// normal        : 월드 법선
// useMicroMacro : true  = 바위에 micro/macro 2단 트라이플래너 (near)
//                 false = 거리 스케일 lerp 트라이플래너 (mid/far, 기존 동작)
//                 ※ 호출부에서 리터럴로 넘기므로 컴파일 시 분기가 사라진다
vec4 TerrainBaseColor(vec3 worldPos, vec3 normal, bool useMicroMacro)
{
    vec2 topDownUV = worldPos.xy * TerrainTexScale();

    // 1. 높이 기반 기본 색상
    vec4 heightColor = GroundColor(GroundHandles(), worldPos.z, topDownUV, worldPos.xy);

    // 미분은 프래그먼트에서만 가능하므로 여기서 구해 넘긴다
    return AddSlopeRock(heightColor, worldPos, normal, dFdx(worldPos), dFdy(worldPos));
}

// 근거리 지형용. 미분(dpdx, dpdy)과 띠의 흔들림(jitter)을 받으므로 분기 안에서 부를 수 있다 (GroundColorAt)
vec4 TerrainBaseColorAt(vec3 worldPos, vec3 normal, vec3 dpdx, vec3 dpdy, vec4 jitter)
{
    float scale = TerrainTexScale();
    vec4  heightColor = GroundColorAt(GroundHandles(), worldPos.z, worldPos.xy * scale, dpdx.xy * scale, dpdy.xy * scale, jitter);
    return AddSlopeRock(heightColor, worldPos, normal, dpdx, dpdy);
}

// 길 텍스처의 평균색. 가장 작은 밉을 읽으므로 테마가 바뀌면 먼 길의 색도 따라 바뀐다
vec3 GetRoadAverage()
{
    if (!IsValid(terrainHandles[H_ROAD])) return MISSING_TEX.rgb;
    return textureLod(sampler2D(terrainHandles[H_ROAD]), vec2(0.5), 20.0).rgb;
}

// 강변 텍스처의 평균색
vec3 GetRiverAverage()
{
    if (!IsValid(terrainHandles[H_RIVER])) return MISSING_TEX.rgb;
    return textureLod(sampler2D(terrainHandles[H_RIVER]), vec2(0.5), 20.0).rgb;
}

// ── 5. 도로/수계 단색 오버레이 (mid/far) ─────────────────────
// 물에는 물 밑의 모래를 칠한다. 물의 색은 강을 그리는 패스가 입힌다 (inc_water_surface.glsl)
// color       : 기본 지형 색
// masks       : SDF 피처 마스크
// waterFade   : 강변의 모래가 남는 정도 (법선 기울기 기반). 가파른 곳에는 칠하지 않는다
// slopeFactor : 1=평지(폭 그대로), 0=수직(폭 최소)
vec4 ApplyFlatFeatureOverlay(vec4 color, FeatureMasks masks, float waterFade, float slopeFactor)
{
    // 5-pre. 경사 기반 피처 폭 압축
    float squeezePow = 1.0 + (1.0 - slopeFactor) * 4.0;
    masks.path      = pow(masks.path,      squeezePow);
    masks.road      = pow(masks.road,      squeezePow);
    masks.motorway  = pow(masks.motorway,  squeezePow);
    masks.water     = pow(masks.water,     squeezePow);
    masks.riverBank = pow(masks.riverBank, squeezePow);

    // 5. 오버레이
    if (max(max(masks.path, masks.road), masks.motorway) > 0.0)
    {
        vec3 roadColor = GetRoadAverage();
        color.rgb = mix(color.rgb, roadColor * ROAD_LOW_TONE,  masks.path);
        color.rgb = mix(color.rgb, roadColor * ROAD_MID_TONE,  masks.road);
        color.rgb = mix(color.rgb, roadColor * ROAD_HIGH_TONE, masks.motorway);
    }
    float sand = max(masks.water, masks.riverBank * waterFade);
    if (sand > 0.0) color.rgb = mix(color.rgb, GetRiverAverage() * mix(vec3(1.0), WET_TONE, masks.water), sand);
    return color;
}

// ── 6. 디테일맵 ─────────────────────────────────────────────
vec4 ApplyDetailMap(vec4 color, vec3 worldPos)
{
    if (uIsDetailMap != 0 && IsValid(terrainHandles[H_DETAIL]))
    {
        vec2 topDownUV = worldPos.xy * TerrainTexScale();
        color *= texture(sampler2D(terrainHandles[H_DETAIL]), topDownUV * 15.0);
    }
    return color;
}
 
#endif