//? #version 450 core
#extension GL_ARB_bindless_texture : require

#ifndef INC_FEATURE_NEAR_GLSL
#define INC_FEATURE_NEAR_GLSL

#include "inc_terrain_params.glsl"
#include "inc_terrain_handles.glsl"
#include "inc_triplanar.glsl"
#include "inc_feature_masks.glsl"
#include "inc_terrain_blend.glsl"
#include "./../Grass/inc_grass_noise.glsl"      // GNoise()

// ══════════════════════════════════════════════════════════════
//  근거리(존) 피처 — 존 피처맵 비트플래그 직접 샘플링
//
//  피처맵 : R8ui (WATER_DIST[7:4] WATER[3] ROAD[2:1] ROAD[0])
//           픽셀 단위 이진 분류 → SDF 없이 마스크 직접 생성
//  길     : 테마의 길 텍스처를 worldPos.xy 로 탑다운 샘플 (존 경계 이음새 없음). 가장자리는 풀이 먹어 들어온 것처럼 흔든다
//  강     : 강변(bank) = 강변 텍스처, 수면(bed) = 같은 것을 물에 젖은 색으로
// ══════════════════════════════════════════════════════════════

// ── 파라미터 ──────────────────────────────────────────────────
uniform uvec2 uZoneFeatureHandle;               // 존 피처맵 R8ui

uniform float uNearRoadSlopeStart = 0.766;      // 도로 페이드 시작 normal.z (≈40°)
uniform float uNearRoadSlopeEnd = 0.966;        // 도로 완전 표시 normal.z (≈15°)
uniform float uNearBankSlopeStart = 0.40;       // 강변과 물을 칠하기 시작하는 normal.z (≈66°). 절벽에는 칠하지 않는다
uniform float uNearBankSlopeEnd = 0.65;         // 강변과 물을 다 칠하는 normal.z (≈49°)

// ── 파라미터 ──────────────────────────────────────────────────
uniform float uFeatStep; //=1.0          // 인접 피처 조회 간격 (월드 m)

const float FEAT_ZONE_SIZE = 256.0;      // Constants.TERRAIN_ZONE_SIZE
const vec3  WET_TONE = vec3(0.80, 0.83, 0.80);   // 물 밑의 모래. 강변의 색에 곱한다. 물에 잠긴 곳은 수면(River.frag)이 어둡게 하고, 드러난 곳은 모래톱이 된다

// ── 비트 → 피처별 강도 ───────────────────────────────────────
// wmrp : (water, motorway, road, path) 0/1
// rb   : riverBank 강도 (wdist 기반)
void DecodeFeatBits(uint b, out vec4 wmrp, out float rb)
{
    bool w = (b & 0x08u) != 0u;
    uint g = (b >> 1u) & 0x03u;
    uint d = (b >> 4u) & 0x0Fu;
    wmrp = vec4(w       ? 1.0 : 0.0,
                g == 3u ? 1.0 : 0.0,
                g == 2u ? 1.0 : 0.0,
                g == 1u ? 1.0 : 0.0);
    rb = (!w && d > 0u) ? (1.0 - clamp(float(d) / 10.0, 0.0, 1.0)) : 0.0;
}

// 존 로컬 셀 좌표(스텝 단위) → 피처맵 1샘플
uint FetchFeatAt(usampler2D feat, vec2 cell, float cells)
{
    // 셀 중심 → UV, 존 밖으로 나가지 않게 클램프
    vec2 uv = clamp((cell + 0.5) / cells, vec2(0.5 / cells), vec2(1.0 - 0.5 / cells));
    return textureLod(feat, uv, 0.0).r;
}

// ── 월드 1m 격자 bilinear 에지 AA ───────────────────────────
FeatureMasks NearBitFeatureMasks(vec2 zoneUV)
{
    FeatureMasks m;
    m.water = 0.0; m.motorway = 0.0; m.road = 0.0;
    m.path  = 0.0; m.riverBank = 0.0;

    if (!IsValid(uZoneFeatureHandle)) return m;

    usampler2D feat  = usampler2D(uZoneFeatureHandle);
    float      cells = FEAT_ZONE_SIZE / uFeatStep;     // 존 한 변의 셀 수 (1m → 256)

    // 존 로컬 미터 좌표 (스텝 단위)
    // 존 원점이 256m 배수라서 fract 값은 월드좌표 fract와 같다
    vec2 p  = zoneUV * cells - 0.5;                    // 셀 중심 기준
    vec2 c0 = floor(p);
    vec2 f  = p - c0;                                  // 월드 소수점 → 보간 비율

    vec4  v00, v10, v01, v11;
    float r00, r10, r01, r11;
    DecodeFeatBits(FetchFeatAt(feat, c0 + vec2(0.0, 0.0), cells), v00, r00);
    DecodeFeatBits(FetchFeatAt(feat, c0 + vec2(1.0, 0.0), cells), v10, r10);
    DecodeFeatBits(FetchFeatAt(feat, c0 + vec2(0.0, 1.0), cells), v01, r01);
    DecodeFeatBits(FetchFeatAt(feat, c0 + vec2(1.0, 1.0), cells), v11, r11);

    vec4  v = mix(mix(v00, v10, f.x), mix(v01, v11, f.x), f.y);
    float r = mix(mix(r00, r10, f.x), mix(r01, r11, f.x), f.y);

    m.water     = v.x;
    m.motorway  = v.y;
    m.road      = v.z;
    m.path      = v.w;
    m.riverBank = r;
    return m;
}

// ── 길의 가장자리 ────────────────────────────────────────────
// 1 m 격자로 잘린 가장자리를 노이즈로 흔든다. 길 안쪽(1)과 바깥(0)은 그대로이다
// ! 풀밭 색도 이 값을 읽으므로, 마스크를 쓰기 전에 한 번 부른다
void RoughenRoadEdge(inout FeatureMasks m, vec2 xy)
{
    vec3 road = vec3(m.path, m.road, m.motorway);
    float any = max(max(road.x, road.y), road.z);
    if (any <= 0.0 || any >= 1.0) return;
    float edge = GNoise(xy * 0.9 + 4.7) * 0.4 + GNoise(xy * 2.9 + 8.3) * 0.35 + GNoise(xy * 9.0 + 1.9) * 0.25 - 0.5;
    float rough = smoothstep(0.25, 0.75, any + edge * 1.6 * (1.0 - any * any));
    road *= rough / any;
    m.path = road.x; m.road = road.y; m.motorway = road.z;
}

// ── 흙길의 색 ────────────────────────────────────────────────
// 텍스처(6.25 m)의 되풀이를 숨기려고 넓은 얼룩을 곱한다. 평균은 1 이라 먼 땅의 길 색과 이어진다
vec3 GetRoadSoil(vec3 roadTex, vec2 xy)
{
    float patches = GNoise(xy * 0.11 + 6.1) * 0.55 + GNoise(xy.yx * 0.37 + 2.9) * 0.45 - 0.5;   // 밟힌 곳과 젖은 곳
    return roadTex * (1.0 + patches * vec3(0.30, 0.33, 0.38));
}

// ── 텍스처 오버레이 ──────────────────────────────────────────
// color    : TerrainBaseColor() 결과
// worldPos : 월드 좌표
// normal   : 월드 법선 (경사 판정용)
// m        : NearBitFeatureMasks() 결과
vec4 ApplyTexturedFeatureOverlay(vec4 color, vec3 worldPos, vec3 normal,
                                 FeatureMasks m)
{
    // 미분은 조기 반환·분기보다 먼저 구한다 (그 뒤는 비균일 흐름)
    vec3 dpdx = dFdx(worldPos);
    vec3 dpdy = dFdy(worldPos);

    // 피처가 하나도 없으면 조기 반환
    if (m.water <= 0.0 && m.motorway <= 0.0 && m.road <= 0.0
     && m.path  <= 0.0 && m.riverBank <= 0.0) return color;

    float uvScale = TerrainTexScale() * 20.0;

    // ── 도로 (경사가 급하면 숨김) ────────────────────────────
    float slopeFade = smoothstep(uNearRoadSlopeStart, uNearRoadSlopeEnd, normal.z);
    float roadAny   = max(max(m.path, m.road), m.motorway) * slopeFade;
    if (roadAny > 0.0)
    {
        vec3 roadTex = textureGrad(sampler2D(terrainHandles[H_ROAD]), worldPos.xy * uvScale, dpdx.xy * uvScale, dpdy.xy * uvScale).rgb;
        roadTex = GetRoadSoil(roadTex, worldPos.xy);
        color.rgb = mix(color.rgb, roadTex * ROAD_LOW_TONE,  m.path     * slopeFade);
        color.rgb = mix(color.rgb, roadTex * ROAD_MID_TONE,  m.road     * slopeFade);
        color.rgb = mix(color.rgb, roadTex * ROAD_HIGH_TONE, m.motorway * slopeFade);
    }

    // ── 강 : 수면(bed) / 강변(bank) ──────────────────────────
    if (m.water > 0.0 || m.riverBank > 0.0)
    {
        vec4 bankTex = GetTriplanarMicroMacro(terrainHandles[H_RIVER], worldPos, dpdx, dpdy, normal, uvScale);
        vec4 bedTex  = vec4(bankTex.rgb * WET_TONE, bankTex.a);

        // 수면 픽셀 → 강바닥, 강변 픽셀 → 강둑
        vec4  inner      = mix(bankTex, bedTex, m.water);
        float waterBlend = max(m.water, m.riverBank) * smoothstep(uNearBankSlopeStart, uNearBankSlopeEnd, normal.z);
        color = mix(color, inner, clamp(waterBlend, 0.0, 1.0));
    }

    return color;
}

#endif // INC_FEATURE_NEAR_GLSL