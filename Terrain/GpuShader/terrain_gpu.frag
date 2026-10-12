#version 450 core
#extension GL_ARB_bindless_texture : require

// ============================================================
// terrain_gpu.frag — 지형 G-Buffer 프래그먼트 셰이더
//
// [G-Buffer 레이아웃]
//   location 0 : gAlbedo    RGBA8
//   location 1 : gPosition  RGBA32F  (월드 좌표)
//   location 2 : gNormal    RGBA16F  (월드 법선)
//   location 3 : gDepth     R32F     (뷰 깊이 / 100000)
//   location 4 : gStructure RGBA32F  (뷰 Z 미분 + 압축 깊이)
//
// [텍스처 블렌딩 순서]
//   1. 높이 기반 기본 색상 (ground0~4)
//   2. 경사도 기반 바위 블렌딩 (rock)
//   3. 단층 시스템 (fault)
//   4. Feature map 소로·대로 텍스처 (ROAD_LOW_BIT, ROAD_MID_BIT)
//   5. 강변·강내부 블렌딩 (WATER_BIT | WATERWAY_BIT)
//   6. 강 안쪽 물 색 덮어씌움
//   7. 고속도로 텍스처 (ROAD_HIGH_BIT)
//   8. 디테일 맵 곱셈
// ============================================================

// ── G-Buffer 출력 ─────────────────────────────────────────────
layout(location = 0) out vec4  gAlbedo;
layout(location = 1) out vec4  gPosition;
layout(location = 2) out vec4  gNormal;
layout(location = 3) out float gDepth;
layout(location = 4) out vec4  gStructure;

// ── UBO : 카메라 (binding 0) ──────────────────────────────────
layout(std140, binding = 0) uniform CameraBlock
{
    mat4 view; mat4 proj; mat4 vp; mat4 invVp; vec4 cameraPos;
} camera;

// ── UBO : 타일 공통 지형 텍스처 핸들 (binding 7) ─────────────
// std140 배열 원소는 16바이트 정렬 → C# 쪽도 16바이트 간격
layout(std140, binding = 7) uniform TerrainTexHandles { uvec2 terrainHandles[12]; };

// 핸들 인덱스 상수
#define H_GROUND0      0
#define H_GROUND1      1
#define H_GROUND2      2
#define H_GROUND3      3
#define H_GROUND4      4
#define H_ROCK         5
#define H_MOSS_ROCK    6   // 슬롯 예약 (미사용)
#define H_ROAD         7
#define H_RIVER        8
#define H_FAULT        9
#define H_DETAIL       10
#define H_WATER_NORMAL 11  // 슬롯 예약 (미사용)

// ── SSBO : 타일별 바인드리스 핸들 ────────────────────────────
layout(std430, binding = 5) readonly buffer NormalMapHandles  { uvec2 normalHandles[];  };
layout(std430, binding = 6) readonly buffer FeatureMapHandles { uvec2 featureHandles[]; };

// ── TES → FS 인터페이스 ───────────────────────────────────────
in TES_OUT {
    vec2      uv;
    vec4      fragPos;
    float     viewDepth;
    vec3      viewPosOut;
    flat uint tileIdx;
    float     debugValue;
    float     tessLevel;
    vec2      tileWorldSize;
    flat int  isNewTile;
    float     fadeT;
    float     outerBlendT;
    vec3      debugvalue;
} frag_in;

// ── Uniform ───────────────────────────────────────────────────
uniform float gColorTexcoordScaling     = 800.0;
uniform float gSlopeBlendEdge0          = 0.35;
uniform float gSlopeBlendEdge1          = 0.60;
uniform float gFaultMapScale            = 0.0001;
uniform float gFaultDisplacementScale   = 80.0;
uniform float gFaultZoneWidth           = 0.05;
uniform float gFaultZoneIntensity       = 0.7;
uniform int   gRiverEdgeDist            = 14;
uniform bool  gIsDetailMap              = true;

uniform float gTime               = 0.0;   // 애니메이션 시간 (초)
uniform float gWaterNormalStrength = 0.04; // 물결 진폭

// 높이 구간 임계값 (m)
uniform float gHeight0 = 100.0;
uniform float gHeight1 = 300.0;
uniform float gHeight2 = 500.0;
uniform float gHeight3 = 800.0;
uniform float gHeight4 = 1200.0;

// 원거리 지형 재현
uniform uvec2 uFarHeightHandle;
uniform uvec2 uFarNormalHandle;
uniform vec2  uFarWorldOrigin;
uniform vec2  uFarWorldSize;
uniform float uFarNormalStrength = 2.0;
uniform uvec2 uMidNormalHandle;
uniform vec2  uMidWorldOrigin;
uniform vec2  uMidWorldSize;
uniform float gWaterTerrainBlend    = 0.1;
uniform float gWaterwayTerrainBlend = 0.2;

// 도로·수계 기본 색상
const vec3 WATERWAY_COLOR  = vec3(0.15, 0.35, 0.65);
const vec3 WATER_COLOR     = vec3(0.20, 0.45, 0.75);
const vec3 ROAD_HIGH_COLOR = vec3(0.60);
const vec3 ROAD_MID_COLOR  = vec3(0.80);
const vec3 MOTORWAY_COLOR  = vec3(0.30, 0.30, 0.35);  // 짙은 아스팔트

// ── Feature map 비트 레이아웃 ─────────────────────────────────
//   bit0  0x01  도로 여부 (bit1|bit2|bit3 의 OR)
//   bit1  0x02  고속도로  (motorway / trunk)
//   bit2  0x04  대로      (primary / secondary)
//   bit3  0x08  소로      (tertiary / residential / service …)
//   bit4  0x10  수면      (water polygon)
//   bit5  0x20  강줄기    (waterway line)
//   bit6~7      예비
const uint ROAD_BIT      = 0x01u;
const uint ROAD_HIGH_BIT = 0x02u;
const uint ROAD_MID_BIT  = 0x04u;
const uint ROAD_LOW_BIT  = 0x08u;
const uint WATER_BIT     = 0x10u;
const uint WATERWAY_BIT  = 0x20u;

// ── 렌더링 디버그 모드 ────────────────────────────────────────
//   0 = 체커보드       : 테셀레이션 UV 확인
//   1 = 패치 거칠기    : TCS subPatchCurvature
//   2 = 법선맵 원본    : 마젠타=핸들 미장착
//   3 = 법선맵 디코딩  : 평지가 푸르면(+Z) 정상
//   4 = 피처맵 디코딩  : 강=파랑, 도로=종류별 색
//   5 = 타일 인덱스    : 타일 경계 확인
//   6 = Lit           : 실제 법선 + 중간 회색 → 디퍼드 라이팅 검증
//   7 = Normal        : 실제 지형 렌더링 (기본값)
uniform int uDebugMode = 7;

const int MODE_LIT    = 6;
const int MODE_NORMAL = 7;

// 기타 상수
const float DEPTH_SCALE             = 100000.0;
const float TRIPLANAR_FADE_DISTANCE = 2500.0;

const vec4 MISSING_TEX = vec4(1.0, 0.0, 1.0, 1.0);  // 핸들 미장착 표시 (마젠타)

// ═════════════════════════════════════════════════════════════
// §1. 유틸리티
// ═════════════════════════════════════════════════════════════

bool IsValid(uvec2 h) { return (h.x | h.y) != 0u; }

vec4 SafeTexture(uvec2 h, vec2 uv)
{
    if (!IsValid(h)) return MISSING_TEX;
    return texture(sampler2D(h), uv);
}

vec3 IndexColor(uint i)
{
    return fract(vec3(i) * vec3(0.6180339, 0.4142135, 0.7320508));
}

vec4 CalculateStructureOutput(float z)
{
    uint  zBits = floatBitsToUint(z);
    uint  hBits = zBits & 0xFFFFE000u;
    float h     = uintBitsToFloat(hBits);
    float dzdx  = dFdxFine(z) * 64.0;
    float dzdy  = dFdyFine(z) * 64.0;
    return vec4(dzdx, dzdy, h, z - h);
}

// ═════════════════════════════════════════════════════════════
// §2. 텍스처 샘플링 헬퍼
// ═════════════════════════════════════════════════════════════

vec3 SampleNormal(vec2 uv, out bool hasMap)
{
    uvec2 h = normalHandles[frag_in.tileIdx];
    hasMap  = IsValid(h);
    if (!hasMap) return vec3(0.0, 0.0, 1.0);
    return normalize(texture(sampler2D(h), uv).rgb * 2.0 - 1.0);
}

uint SampleFeature(vec2 uv)
{
    uvec2 h = featureHandles[frag_in.tileIdx];
    if (!IsValid(h)) return 0u;
    return texture(usampler2D(h), vec2(uv.x, uv.y)).r;
}

uint SampleFeatureDbg(vec2 uv, out bool hasMap)
{
    uvec2 h = featureHandles[frag_in.tileIdx];
    hasMap  = IsValid(h);
    if (!hasMap) return 0u;
    return texture(usampler2D(h), vec2(uv.x, uv.y)).r;
}

bool HasMotorway(vec2 uv)
{
    return (SampleFeature(uv) & ROAD_HIGH_BIT) != 0u;
}

bool HasFeature(vec2 uv, uint bit)
{
    return (SampleFeature(uv) & bit) != 0u;
}

bool IsWater(uint feat)
{
    return (feat & (WATER_BIT | WATERWAY_BIT)) != 0u;
}

// ═════════════════════════════════════════════════════════════
// §3. 노이즈
// ═════════════════════════════════════════════════════════════

float hash21(vec2 p)
{
    return fract(sin(dot(p, vec2(12.9898, 78.233))) * 43758.5453123);
}

float noise2d(vec2 p)
{
    vec2 i = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(mix(hash21(i),                    hash21(i + vec2(1.0, 0.0)), f.x),
               mix(hash21(i + vec2(0.0, 1.0)), hash21(i + vec2(1.0, 1.0)), f.x), f.y);
}

// ═════════════════════════════════════════════════════════════
// §4. 트라이플래너 매핑
//     거리에 따라 마이크로(×1) ↔ 매크로(×0.1) 스케일 블렌딩
// ═════════════════════════════════════════════════════════════

vec4 GetTriplanarTextureAdvanced(uvec2 handle, vec3 worldPos, vec3 normal, float scale)
{
    if (!IsValid(handle)) return MISSING_TEX;

    float microScale = scale;
    float macroScale = scale * 0.1;

    vec3 blendWeights = pow(abs(normal), vec3(4.0));
    blendWeights /= (blendWeights.x + blendWeights.y + blendWeights.z);

    sampler2D tex = sampler2D(handle);

    vec4 microColor = texture(tex, worldPos.zy * microScale) * blendWeights.x
                    + texture(tex, worldPos.xz * microScale) * blendWeights.y
                    + texture(tex, worldPos.xy * microScale) * blendWeights.z;

    vec4 macroColor = texture(tex, worldPos.zy * macroScale) * blendWeights.x
                    + texture(tex, worldPos.xz * macroScale) * blendWeights.y
                    + texture(tex, worldPos.xy * macroScale) * blendWeights.z;

    float camDist = length(camera.cameraPos.xyz - worldPos);
    float fade    = clamp(camDist / TRIPLANAR_FADE_DISTANCE, 0.0, 1.0);
    return mix(microColor, macroColor, fade);
}

// ═════════════════════════════════════════════════════════════
// §6. Feature map 경계 블렌딩 헬퍼
// ═════════════════════════════════════════════════════════════

// 인접 4방향 중 지정 비트가 세팅된 방향 마스크·개수 반환
uint SampleAdjacentFeature(uint bit, vec2 texelSize, out int count)
{
    const vec2 dirs4[4] = vec2[](vec2(1,0), vec2(-1,0), vec2(0,1), vec2(0,-1));
    uint mask = 0u;
    count = 0;
    for (int i = 0; i < 4; i++) {
        if (HasFeature(frag_in.uv + dirs4[i] * texelSize, bit)) {
            mask |= (1u << i);
            count++;
        }
    }
    return mask;
}

// 4방향에 feature가 없을 때 대각선 방향으로 블렌드 가중치 계산
float CalcDiagonalBlendFeature(uint bit, vec2 texelSize, float fx, float fy)
{
    const vec2 diagDirs[4] = vec2[](vec2(1,1), vec2(-1,1), vec2(-1,-1), vec2(1,-1));
    for (int i = 0; i < 4; i++) {
        if (HasFeature(frag_in.uv + diagDirs[i] * texelSize, bit)) {
            if      (i == 0) return  fx + fy - 1.0;
            else if (i == 1) return -fx + fy;
            else if (i == 2) return -fx - fy + 1.0;
            else             return  fx - fy;
        }
    }
    return 0.0;
}

// 인접 feature 개수·방향에 따른 블렌드 가중치 계산
float CalcFeatureBlendWeight(uint mask, int count, float fx, float fy)
{
    if (count >= 3) return 1.0;

    if (count == 1) {
        if      ((mask & 1u) != 0u) return fx;
        else if ((mask & 2u) != 0u) return 1.0 - fx;
        else if ((mask & 4u) != 0u) return fy;
        else                        return 1.0 - fy;
    }

    if (count == 2) {
        float ex   = (mask & 1u) != 0u ? fx       : (1.0 - fx);
        float ey   = (mask & 4u) != 0u ? fy       : (1.0 - fy);
        bool  hasX = (mask & 3u)  != 0u;
        bool  hasY = (mask & 12u) != 0u;
        if (hasX && hasY) return min(ex + ey, 1.0);
    }

    return 0.0;
}

// ═════════════════════════════════════════════════════════════
// §7. 단층 시스템
// ═════════════════════════════════════════════════════════════

vec3 ApplyFaultSystem(vec3 worldPos, out float faultZoneMask)
{
    faultZoneMask = 0.0;

    uvec2 h = terrainHandles[H_FAULT];
    if (!IsValid(h)) return worldPos;

    vec2  faultUV      = worldPos.xy * gFaultMapScale;
    vec3  faultData    = texture(sampler2D(h), faultUV).rgb;
    float displacement = (faultData.r * 2.0 - 1.0) * gFaultDisplacementScale;
    float edgeDistance = faultData.g;

    faultZoneMask = 1.0 - smoothstep(0.0, gFaultZoneWidth, edgeDistance);

    vec3 displaced  = worldPos;
    displaced.z    += displacement;
    return displaced;
}

// ═════════════════════════════════════════════════════════════
// §8. Feature map 도로 텍스처 블렌딩
//     현재 픽셀이 featureBit 이면 featureColor, 아니면 인접 탐색으로 경계 블렌딩
// ═════════════════════════════════════════════════════════════

vec4 ApplyFeatureTexturing(vec3 pos, vec3 normal, uint featureBit,
                           uvec2 texHandle, float uvScale, vec4 baseColor,
                           float slopeFade)
{
    uvec2 fh = featureHandles[frag_in.tileIdx];
    if (!IsValid(fh)) return baseColor;

    vec4 featureColor = GetTriplanarTextureAdvanced(texHandle, pos, normal, uvScale);

    if (HasFeature(frag_in.uv, featureBit))
        return featureColor;

    vec2  texelSize   = 1.0 / vec2(textureSize(usampler2D(fh), 0));
    int   count;
    uint  mask        = SampleAdjacentFeature(featureBit, texelSize, count);

    vec2  texelIndexF    = frag_in.uv / texelSize;
    vec2  texelCenter    = (floor(texelIndexF) + 0.5) * texelSize;
    vec2  worldOffset    = (frag_in.uv - texelCenter) * frag_in.tileWorldSize;
    vec2  texelWorldSize = frag_in.tileWorldSize * texelSize;
    float fx = worldOffset.x / texelWorldSize.x + 0.5;
    float fy = worldOffset.y / texelWorldSize.y + 0.5;

    float blendWeight = (mask == 0u)
        ? CalcDiagonalBlendFeature(featureBit, texelSize, fx, fy)
        : CalcFeatureBlendWeight(mask, count, fx, fy);

    float smoothWeight = smoothstep(0.0, 1.0, blendWeight) * slopeFade;
    return mix(baseColor, featureColor, smoothWeight);
}

// ═══════════════════════════════════════════════════════════
// §8b. Feature map 고속도로 텍스처 블렌딩
//      ROAD_HIGH_BIT 픽셀만 별도 처리
//      도로 텍스처를 더 어둡게 + 선명하게 스케일 달리 적용
// ═══════════════════════════════════════════════════════════

vec4 ApplyMotorwayTexturing(vec3 pos, vec3 normal, vec4 baseColor, float slopeFade)
{
    uvec2 fh = featureHandles[frag_in.tileIdx];
    if (!IsValid(fh)) return baseColor;

    // 고속도로 전용 UV 스케일 — 일반 도로보다 넓게
    float uvScale     = gColorTexcoordScaling * 0.000008;
    vec4  motorwayTex = GetTriplanarTextureAdvanced(terrainHandles[H_ROAD], pos, normal, uvScale);

    // 아스팔트 색조 적용
    motorwayTex.rgb = mix(motorwayTex.rgb, MOTORWAY_COLOR, 0.55);

    // 현재 픽셀이 고속도로이면 바로 반환
    if (HasMotorway(frag_in.uv))
        return mix(baseColor, motorwayTex, slopeFade);

    // 아니면 인접 픽셀 탐색으로 경계 블렌딩
    vec2  texelSize = 1.0 / vec2(textureSize(usampler2D(fh), 0));
    int   count     = 0;
    uint  mask      = 0u;

    const vec2 dirs4[4] = vec2[](vec2(1,0), vec2(-1,0), vec2(0,1), vec2(0,-1));
    for (int i = 0; i < 4; i++) {
        if (HasMotorway(frag_in.uv + dirs4[i] * texelSize)) {
            mask |= (1u << i);
            count++;
        }
    }
    if (mask == 0u) return baseColor;

    vec2  texelIndexF    = frag_in.uv / texelSize;
    vec2  texelCenter    = (floor(texelIndexF) + 0.5) * texelSize;
    vec2  worldOffset    = (frag_in.uv - texelCenter) * frag_in.tileWorldSize;
    vec2  texelWorldSize = frag_in.tileWorldSize * texelSize;
    float fx = worldOffset.x / texelWorldSize.x + 0.5;
    float fy = worldOffset.y / texelWorldSize.y + 0.5;

    float blendWeight = CalcFeatureBlendWeight(mask, count, fx, fy);
    float smoothW     = smoothstep(0.0, 1.0, blendWeight) * slopeFade;
    return mix(baseColor, motorwayTex, smoothW);
}

// ═════════════════════════════════════════════════════════════
// §9. 강변·강내부 텍스처 블렌딩
//
//  §9a. 원거리 단순버전 (distBlendFactor 낮을 때)
//  §9b. 근거리 세밀버전 (distBlendFactor 높을 때)
//  main 에서 두 버전을 distBlendFactor 로 lerp
//
//  ※ WATER_DIST_MASK 제거 — WATER_BIT | WATERWAY_BIT 로 수면 판별
//     강변(edge) / 강안쪽(river) 구분은 인접 픽셀 탐색으로 대체
// ═════════════════════════════════════════════════════════════

// §9a. 원거리 단순버전
vec4 ApplySimpleRiverEdgeTexturing(vec3 pos, vec3 normal, vec4 baseColor)
{
    uvec2 fh = featureHandles[frag_in.tileIdx];
    if (!IsValid(fh)) return baseColor;

    uint feat = SampleFeature(frag_in.uv);
    if (!IsWater(feat)) return baseColor;

    float uvScale    = gColorTexcoordScaling * 0.0002;
    vec4  riverColor = GetTriplanarTextureAdvanced(terrainHandles[H_GROUND1], pos, normal, uvScale);
    vec4  edgeColor  = GetTriplanarTextureAdvanced(terrainHandles[H_RIVER],   pos, normal, uvScale);

    // 인접 4방향 중 비-수면 픽셀 존재 여부로 경계/내부 구분
    vec2 texelSize = 1.0 / vec2(textureSize(usampler2D(fh), 0));
    const vec2 dirs4[4] = vec2[](vec2(1,0), vec2(-1,0), vec2(0,1), vec2(0,-1));

    bool isEdge = false;
    for (int i = 0; i < 4; i++) {
        if (!IsWater(SampleFeature(frag_in.uv + dirs4[i] * texelSize))) {
            isEdge = true;
            break;
        }
    }

    return isEdge ? edgeColor : riverColor;
}

// §9b. 근거리 세밀버전
vec4 ApplyRiverEdgeTexturing(vec3 pos, vec3 normal, vec4 baseColor, float slopeFade)
{
    uvec2 fh = featureHandles[frag_in.tileIdx];
    if (!IsValid(fh)) return baseColor;

    uint feat = SampleFeature(frag_in.uv);
    if (!IsWater(feat))        return baseColor;
    if (slopeFade < 0.01)      return baseColor;  // 급경사 억제

    float uvScale    = gColorTexcoordScaling * 0.0002;
    vec4  riverColor = GetTriplanarTextureAdvanced(terrainHandles[H_GROUND1], pos, normal, uvScale);
    vec4  edgeColor  = GetTriplanarTextureAdvanced(terrainHandles[H_RIVER],   pos, normal, uvScale);

    vec2  texelSize      = 1.0 / vec2(textureSize(usampler2D(fh), 0));
    vec2  texelIndexF    = frag_in.uv / texelSize;
    vec2  texelCenter    = (floor(texelIndexF) + 0.5) * texelSize;
    vec2  worldOffset    = (frag_in.uv - texelCenter) * frag_in.tileWorldSize;
    vec2  texelWorldSize = frag_in.tileWorldSize * texelSize;
    float fx = worldOffset.x / texelWorldSize.x + 0.5;
    float fy = worldOffset.y / texelWorldSize.y + 0.5;

    const vec2 dirs4[4] = vec2[](vec2(1,0), vec2(-1,0), vec2(0,1), vec2(0,-1));
    const vec2 diag4[4] = vec2[](vec2(1,1), vec2(-1,1), vec2(-1,-1), vec2(1,-1));

    // 인접 4방향 중 비-수면 픽셀 탐색 → 강 경계(edge) 판별
    int  count = 0;
    uint mask  = 0u;
    for (int i = 0; i < 4; i++) {
        if (!IsWater(SampleFeature(frag_in.uv + dirs4[i] * texelSize))) {
            mask |= (1u << i);
            count++;
        }
    }

    if (count == 0)
    {
        // 강 내부 : 인접 4방향이 모두 수면 → 대각선 탐색
        bool innerEdge = false;
        for (int i = 0; i < 4; i++) {
            if (!IsWater(SampleFeature(frag_in.uv + diag4[i] * texelSize))) {
                innerEdge = true;
                break;
            }
        }
        // 대각선에도 비-수면 없으면 완전 내부
        return innerEdge ? edgeColor : riverColor;
    }
    else
    {
        // 강 경계 : edgeColor ↔ baseColor 블렌딩
        float blendWeight = CalcFeatureBlendWeight(mask, count, fx, fy);

        if (blendWeight < 0.01) {
            for (int i = 0; i < 4; i++) {
                if (!IsWater(SampleFeature(frag_in.uv + diag4[i] * texelSize))) {
                    if      (i == 0) blendWeight = max(blendWeight,  fx + fy - 1.0);
                    else if (i == 1) blendWeight = max(blendWeight, -fx + fy);
                    else if (i == 2) blendWeight = max(blendWeight, -fx - fy + 1.0);
                    else             blendWeight = max(blendWeight,  fx - fy);
                }
            }
        }

        return mix(edgeColor, baseColor, smoothstep(0.0, 1.0, clamp(blendWeight, 0.0, 1.0)));
    }
}

// ═════════════════════════════════════════════════════════════
// §10. 디버그 알베도
// ═════════════════════════════════════════════════════════════

vec3 DebugAlbedo(vec2 uv)
{
    if (uDebugMode == 2)
    {
        uvec2 h = normalHandles[frag_in.tileIdx];
        if (!IsValid(h)) return MISSING_TEX.rgb;
        return texture(sampler2D(h), uv).rgb;
    }
    else if (uDebugMode == 3)
    {
        bool hasMap;
        vec3 n = SampleNormal(uv, hasMap);
        if (!hasMap) return MISSING_TEX.rgb;
        return n * 0.5 + 0.5;
    }
    else if (uDebugMode == 4)
    {
        bool hasMap;
        uint feat = SampleFeatureDbg(uv, hasMap);
        if (!hasMap) return MISSING_TEX.rgb;

        // 수면 / 강줄기
        if ((feat & WATERWAY_BIT) != 0u) return vec3(0.0,  0.50, 1.0);   // 강줄기 — 밝은 파랑
        if ((feat & WATER_BIT)    != 0u) return vec3(0.2,  0.45, 0.75);  // 수면   — 중간 파랑

        // 도로 종류
        if ((feat & ROAD_HIGH_BIT) != 0u) return vec3(0.25, 0.25, 0.30); // 고속도로
        if ((feat & ROAD_MID_BIT)  != 0u) return vec3(0.50, 0.50, 0.55); // 대로
        if ((feat & ROAD_LOW_BIT)  != 0u) return vec3(0.60, 0.45, 0.25); // 소로

        return vec3(0.15, 0.25, 0.15);  // 일반 지형
    }
    else if (uDebugMode == 5)
    {
        return IndexColor(frag_in.tileIdx);
    }
    else if (uDebugMode == 1)
    {
        float v = frag_in.debugValue;
        if (v < -2.5) return vec3(0.5);              // 회색   : 셀 컬링 OFF
        if (v < -1.5) return vec3(1.0, 0.0, 1.0);    // 마젠타 : HiZ 미바인딩
        if (v < -0.5) return vec3(1.0, 0.0, 0.0);    // 빨강   : invalid
        if (v >  1.5) return vec3(1.0, 1.0, 0.0);    // 노랑   : HiZ 플래그 OFF
        if (v >  0.5) return vec3(0.0, 1.0, 0.0);    // 초록   : HiZ 통과
        return vec3(0.0, v, 1.0 - v);                // 그 외  : 곡률 표시
    }

    // 0 = 체커보드
    vec2  checker = floor(uv * 9.0);
    float c       = mod(checker.x + checker.y, 2.0);
    return vec3(0.3 + c * 0.3);
}

// ═════════════════════════════════════════════════════════════
// §11. 지형 텍스처 블렌딩 메인
//     TES가 이미 변위시킨 fragPos.z = 높이  (FS 재샘플링 불필요)
// ═════════════════════════════════════════════════════════════

vec4 BlendTerrainTexturesAdvanced(vec3 worldPos, vec3 normalWorld, float pixelM, float waterFade)
{
    float height        = worldPos.z;
    float worldTexScale = gColorTexcoordScaling * 0.00001;
    vec2  topDownUV     = worldPos.xy * worldTexScale;

    // 1. 높이 기반 기본 색상
    vec4 heightColor;
    if (height < gHeight0) {
        heightColor = SafeTexture(terrainHandles[H_GROUND0], topDownUV);
    } else if (height < gHeight1) {
        float f = (height - gHeight0) / (gHeight1 - gHeight0);
        heightColor = mix(SafeTexture(terrainHandles[H_GROUND0], topDownUV),
                          SafeTexture(terrainHandles[H_GROUND1], topDownUV), f);
    } else if (height < gHeight2) {
        float f = (height - gHeight1) / (gHeight2 - gHeight1);
        heightColor = mix(SafeTexture(terrainHandles[H_GROUND1], topDownUV),
                          SafeTexture(terrainHandles[H_GROUND2], topDownUV), f);
    } else if (height < gHeight3) {
        float f = (height - gHeight2) / (gHeight3 - gHeight2);
        heightColor = mix(SafeTexture(terrainHandles[H_GROUND2], topDownUV),
                          SafeTexture(terrainHandles[H_GROUND3], topDownUV), f);
    } else {
        float f = clamp((height - gHeight3) / (gHeight4 - gHeight3), 0.0, 1.0);
        heightColor = mix(SafeTexture(terrainHandles[H_GROUND3], topDownUV),
                          SafeTexture(terrainHandles[H_GROUND4], topDownUV), f);
    }

    // 2. 경사도
    float slope = 1.0 - clamp(normalWorld.z, 0.0, 1.0);

    // 3. 경사도 기반 바위 블렌딩
    float slopeBlend = smoothstep(gSlopeBlendEdge0, gSlopeBlendEdge1, slope);
    vec4  rockColor  = GetTriplanarTextureAdvanced(terrainHandles[H_ROCK], worldPos, normalWorld, worldTexScale);

    // 4. 단층 시스템
    float camDist         = length(camera.cameraPos.xyz - worldPos);
    float faultZoneMask;
    vec3  displacedPos    = ApplyFaultSystem(worldPos, faultZoneMask);
    float distBlendFactor = 1.0 - smoothstep(200.0, 300.0, camDist);
    float strataInput     = (displacedPos.z + displacedPos.y * 0.2) * 10.0;
    float strataPattern   = 0.9 + 0.1 * sin(strataInput) * distBlendFactor
                          + sin(displacedPos.z * 2.0 + displacedPos.x * 0.5) * 0.05;
    vec3  strataColor     = mix(vec3(0.9, 0.8, 0.7), vec3(1.0), strataPattern);
    strataColor = mix(strataColor, vec3(0.45, 0.4, 0.35), faultZoneMask * gFaultZoneIntensity);
    rockColor.rgb *= strataPattern * strataColor;

    // 5. 높이 + 바위 합성
    vec4  finalColor = mix(heightColor, rockColor, slopeBlend);
    float slopeFade  = smoothstep(0.766, 0.966, normalWorld.z);

    // 6. Feature map 소로·대로 텍스처 블렌딩
    finalColor = ApplyFeatureTexturing(worldPos, normalWorld, ROAD_LOW_BIT,
                                       terrainHandles[H_ROAD], worldTexScale,
                                       finalColor, slopeFade);
    finalColor = ApplyFeatureTexturing(worldPos, normalWorld, ROAD_MID_BIT,
                                       terrainHandles[H_ROAD], worldTexScale,
                                       finalColor, slopeFade);

                                       
    // 9. 고속도로 블렌딩 (ROAD_HIGH_BIT → 위에 덮어씌움)
    finalColor = ApplyMotorwayTexturing(worldPos, normalWorld, finalColor, slopeFade);

    // 10. 디테일 맵 곱셈
    uvec2 detailHandle = terrainHandles[H_DETAIL];
    if (gIsDetailMap && IsValid(detailHandle))
        finalColor *= texture(sampler2D(detailHandle), topDownUV * 15.0);

    // 7. 강 블렌딩 — 근거리(세밀) ↔ 원거리(단순) distBlendFactor 로 lerp
    if (slopeFade > 0.0)
    {
        vec4 riverFine   = ApplyRiverEdgeTexturing(worldPos, normalWorld, finalColor, waterFade);
        vec4 riverCoarse = ApplySimpleRiverEdgeTexturing(worldPos, normalWorld, finalColor);
        finalColor = riverCoarse * (1.0 - distBlendFactor) + riverFine * distBlendFactor;
    }

    // 8. 강줄기 먼저
    {
        uint feat = SampleFeature(frag_in.uv);
        if ((feat & WATERWAY_BIT) != 0u)
        {
            vec3 blended = mix(WATERWAY_COLOR, finalColor.rgb, gWaterwayTerrainBlend);
            finalColor   = vec4(mix(finalColor.rgb, blended, waterFade), 1.0);
        }
    }

    // 9. 수면 덮어씌움 (강줄기 위에)
    {
        uint feat = SampleFeature(frag_in.uv);
        if ((feat & WATER_BIT) != 0u)
        {
            vec3 blended = mix(WATER_COLOR, finalColor.rgb, gWaterTerrainBlend);
            finalColor   = vec4(mix(finalColor.rgb, blended, waterFade), 1.0);
        }
    }

    return finalColor;
}

// ═════════════════════════════════════════════════════════════
// §12. 원거리 지형 표면 재현 (far_terrain.frag 값·순서 보존)
// ═════════════════════════════════════════════════════════════

void FarTerrainSurface(vec3 worldPos, out vec3 farAlbedo, out vec3 farNormal)
{
    vec2  farUV  = (worldPos.xy - uFarWorldOrigin) / uFarWorldSize;
    float height = texture(sampler2D(uFarHeightHandle), farUV).r;

    vec3 n = texture(sampler2D(uFarNormalHandle), farUV).rgb * 2.0 - 1.0;
    n.xy  *= uFarNormalStrength;
    farNormal = normalize(n);

    float slope = 1.0 - clamp(farNormal.z, 0.0, 1.0);
    float h     = height;

    vec2 uv = worldPos.xy * (gColorTexcoordScaling * 0.00001);
    vec4 albedo;
    if (h < gHeight0)
        albedo = SafeTexture(terrainHandles[H_GROUND0], uv);
    else if (h < gHeight1)
        albedo = mix(SafeTexture(terrainHandles[H_GROUND0], uv),
                     SafeTexture(terrainHandles[H_GROUND1], uv),
                     (h - gHeight0) / (gHeight1 - gHeight0));
    else if (h < gHeight2)
        albedo = mix(SafeTexture(terrainHandles[H_GROUND1], uv),
                     SafeTexture(terrainHandles[H_GROUND2], uv),
                     (h - gHeight1) / (gHeight2 - gHeight1));
    else if (h < gHeight3)
        albedo = mix(SafeTexture(terrainHandles[H_GROUND2], uv),
                     SafeTexture(terrainHandles[H_GROUND3], uv),
                     (h - gHeight2) / (gHeight3 - gHeight2));
    else
        albedo = mix(SafeTexture(terrainHandles[H_GROUND3], uv),
                     SafeTexture(terrainHandles[H_GROUND4], uv),
                     clamp((h - gHeight3) / (gHeight4 - gHeight3), 0.0, 1.0));

    vec4 rock = SafeTexture(terrainHandles[H_ROCK], worldPos.xy * (gColorTexcoordScaling * 0.00001));
    albedo = mix(albedo, rock, smoothstep(gSlopeBlendEdge0, gSlopeBlendEdge1, slope));

    if (IsValid(terrainHandles[H_DETAIL]))
        albedo.rgb *= texture(sampler2D(terrainHandles[H_DETAIL]), uv * 15.0).rgb;

    farAlbedo = albedo.rgb;
}

// ═════════════════════════════════════════════════════════════
// §13. main
// ═════════════════════════════════════════════════════════════

void main()
{
    vec2 uv       = frag_in.uv;
    vec3 worldPos = frag_in.fragPos.xyz;

    bool hasNormalMap;
    vec3 normalWorld = SampleNormal(uv, hasNormalMap);

    // ── 근거리 법선맵 없을 때 Mid 법선으로 보완 ──────────────────
    if (!hasNormalMap && IsValid(uMidNormalHandle))
    {
        vec2 midUV = (worldPos.xy - uMidWorldOrigin) / uMidWorldSize;
        if (midUV.x >= 0.0 && midUV.x <= 1.0 &&
            midUV.y >= 0.0 && midUV.y <= 1.0)
        {
            normalWorld = normalize(
                texture(sampler2D(uMidNormalHandle), midUV).rgb * 2.0 - 1.0);
            hasNormalMap = true;
        }
    }

    // 외곽 링 법선 블렌딩 (높이는 TES에서 처리됨)
    if (frag_in.outerBlendT > 0.0 && IsValid(uFarNormalHandle))
    {
        vec2 farUV   = (worldPos.xy - uFarWorldOrigin) / uFarWorldSize;
        vec3 farNorm = normalize(
            texture(sampler2D(uFarNormalHandle), farUV).rgb * 2.0 - 1.0);
        normalWorld  = normalize(mix(normalWorld, farNorm, frag_in.outerBlendT));
    }

    vec3 albedo;
    vec3 outNormal;

    if (uDebugMode == MODE_NORMAL)
    {
        vec2  fw        = fwidth(worldPos.xy);
        float pixelM    = max(0.5 * (fw.x + fw.y), 1e-3);
        float waterFade = 1.0 - smoothstep(0.1, 0.3, 1.0 - normalWorld.z);

        albedo    = BlendTerrainTexturesAdvanced(worldPos, normalWorld, pixelM, waterFade).rgb;
                
        // ── 수면 법선 애니메이션 ──────────────────────────────────
        uint waterFeat = SampleFeature(frag_in.uv);
        if (IsWater(waterFeat))
        {
            float combinedWaterMask = ((waterFeat & WATERWAY_BIT) != 0u) ? 0.7 : 1.0;

            // UV 스크롤
            vec2 waterScrollUV = frag_in.uv
                + vec2(gTime * 0.0015, gTime * 0.0008) * combinedWaterMask;
            vec2 normalUV = mix(frag_in.uv, waterScrollUV, combinedWaterMask);

            // 법선 재샘플
            bool hasMap;
            normalWorld = SampleNormal(normalUV, hasMap);

            // 해시 기반 물결 노이즈
            vec2 p  = frag_in.fragPos.xy * 0.002 + gTime * 0.15;   // 주 방향
            vec2 p2 = frag_in.fragPos.xy * 0.005 - gTime * 0.22;   // 반대 방향 잔물결

            float wave = (noise2d(p)  - 0.5) * 0.7
                       + (noise2d(p2) - 0.5) * 0.3;
            wave *= gWaterNormalStrength;

            normalWorld.x += wave * combinedWaterMask;
            normalWorld.y += wave * 0.8 * combinedWaterMask;
            normalWorld    = normalize(normalWorld);
        }

        outNormal = normalWorld;

        // 신규 타일 페이드 (원거리 ↔ 근거리 크로스페이드)
        if (frag_in.isNewTile != 0 && frag_in.fadeT < 1.0
            && IsValid(uFarHeightHandle) && IsValid(uFarNormalHandle))
        {
            vec3 farAlbedo, farNormal;
            FarTerrainSurface(worldPos, farAlbedo, farNormal);

            float t   = smoothstep(0.0, 1.0, frag_in.fadeT);
            albedo    = mix(farAlbedo, albedo, t);
            outNormal = normalize(mix(farNormal, outNormal, t));
        }
    }
    else if (uDebugMode == MODE_LIT)
    {
        // 라이팅 검증 — 무채색 알베도 + 실제 법선
        albedo    = vec3(0.5);
        outNormal = normalWorld;
    }
    else
    {
        // 배선 검증 — 디버그 색 + 평탄 법선
        albedo    = DebugAlbedo(uv);
        outNormal = vec3(0.0, 0.0, 1.0);
    }


    gAlbedo    = vec4(albedo, 1.0);
    gPosition  = vec4(worldPos, 1.0);
    gNormal    = vec4(outNormal, 1.0);
    gDepth     = frag_in.viewDepth / DEPTH_SCALE;
    gStructure = CalculateStructureOutput(frag_in.viewPosOut.z);

    //if (uv.x<0.001f || uv.x>0.999f || uv.y<0.001f || uv.y>0.999f ) gAlbedo = vec4(1,0,1,1);
    //gAlbedo = vec4(frag_in.debugvalue, 1.0f);
}