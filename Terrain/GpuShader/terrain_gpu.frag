#version 450 core
#extension GL_ARB_bindless_texture : require

// ============================================================
// terrain_gpu.frag — 지형 G-Buffer 프래그먼트 셰이더 (SDF 기반)
//
// [G-Buffer 레이아웃]
//   location 0 : gAlbedo    RGBA8
//   location 1 : gPosition  RGBA32F  (월드 좌표)
//   location 2 : gNormal    RGBA16F  (월드 법선)
//   location 3 : gDepth     R32F     (뷰 깊이 / 100000)
//   location 4 : gStructure RGBA32F  (뷰 Z 미분 + 압축 깊이)
//
// [SDF 피처맵 — RGBA16, 1픽셀=2m, 513×513]
//   lowtile_{gx}_{gy}.raw
//     R = 수계(river/stream + water polygon)
//     G = 고속도로(motorway/trunk)
//     B = 대로(primary/secondary/*_link)
//     A = 소로(tertiary/residential/path/track 등)
//
//   값은 선형 보간되는 연속 거리장이므로 경계 블렌딩에
//   인접 텍셀 탐색이 필요 없다. smoothstep 한 번으로 끝난다.
//   → 프래그먼트당 SDF 페치는 정확히 1회.
//
// [텍스처 블렌딩 순서]
//   1. 높이 기반 기본 색상 (ground0~4)
//   2. 경사도 기반 바위 블렌딩 (rock)
//   3. 단층 시스템 (fault)
//   4. 소로 → 대로 → 고속도로
//   5. 수계 내부
//   6. 디테일 맵 곱셈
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
layout(std140, binding = 7) uniform TerrainTexHandles { uvec2 terrainHandles[12]; };

// ── SSBO : 타일별 바인드리스 핸들 ────────────────────────────
layout(std430, binding = 5) readonly buffer NormalMapHandles { uvec2 normalHandles[]; };
layout(std430, binding = 6) readonly buffer SdfMapHandles    { uvec2 sdfHandles[];    };  // RGBA16 SDF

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
uniform float uColorTexcoordScaling   = 800.0;
uniform float uSlopeBlendEdge0        = 0.35;
uniform float uSlopeBlendEdge1        = 0.60;
uniform float uFaultMapScale          = 0.0001;
uniform float uFaultDisplacementScale = 80.0;
uniform float uFaultZoneWidth         = 0.05;
uniform float uFaultZoneIntensity     = 0.7;
uniform bool  uIsDetailMap            = true;

uniform float uTime                = 0.0;   // 애니메이션 시간 (초)
uniform float uWaterNormalStrength = 0.04;  // 물결 진폭

// 높이 구간 임계값 (m)
uniform float uHeight0 = 100.0;
uniform float uHeight1 = 300.0;
uniform float uHeight2 = 500.0;
uniform float uHeight3 = 800.0;
uniform float uHeight4 = 1200.0;

// 원거리 지형 재현
uniform uvec2 uFarHeightHandle;
uniform uvec2 uFarNormalHandle;
uniform vec2  uFarWorldOrigin;
uniform vec2  uFarWorldSize;
uniform float uFarNormalStrength = 2.0;
uniform uvec2 uMidNormalHandle;
uniform vec2  uMidWorldOrigin;
uniform vec2  uMidWorldSize;

uniform float uWaterTerrainBlend = 0.1;   // 수계 색상 지형 혼합 비율

// ── SDF 블렌딩 파라미터 ───────────────────────────────────────
uniform float uSdfRange       = 160.0; // 거리장 최대 거리 (m)
uniform float uFeatureEdge    = 0.06;  // 경계 전이 폭 (정규화 SDF 기준)
uniform float uRiverBankWidth = 0.10;  // 강변 띠 폭 — 경계 안쪽으로

uniform float uIsoWater    = 0.90;
uniform float uIsoMotorway = 0.93;
uniform float uIsoRoad     = 0.92;
uniform float uIsoPath     = 0.91;

// 수계·도로 기본 색상
const vec3 WATER_COLOR    = vec3(0.20, 0.45, 0.75);  // 수계
const vec3 MOTORWAY_COLOR = vec3(0.30, 0.30, 0.35);  // 고속도로 (짙은 아스팔트)
const vec3 ROAD_COLOR     = vec3(0.50, 0.48, 0.44);  // 대로
const vec3 PATH_COLOR     = vec3(0.58, 0.54, 0.48);  // 소로

// ── 렌더링 디버그 모드 ────────────────────────────────────────
uniform int  uDebugMode     = 7;
uniform bool uShowGridLines = false;

const int MODE_LIT    = 6;
const int MODE_NORMAL = 7;

const float DEPTH_SCALE             = 100000.0;
const float TRIPLANAR_FADE_DISTANCE = 2500.0;
const float SDF_ISO                 = 0.9;         // 거리장 경계값 (정규화)

const vec4 MISSING_TEX = vec4(1.0, 0.0, 1.0, 1.0); // 핸들 미장착 (마젠타)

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

/// 법선맵 핸들에서 법선을 샘플링한다.
vec3 SampleNormal(vec2 uv, out bool hasMap)
{
    uvec2 h = normalHandles[frag_in.tileIdx];
    hasMap  = IsValid(h);
    if (!hasMap) return vec3(0.0, 0.0, 1.0);
    return normalize(texture(sampler2D(h), uv).rgb * 2.0 - 1.0);
}

// ═════════════════════════════════════════════════════════════
// §2. SDF 피처 캐시
//     main 진입 직후 단 한 번 채운다 (균일 제어 흐름 — fwidth 안전)
// ═════════════════════════════════════════════════════════════

float gSdfWater;    // 정규화 SDF: 수계 (R)
float gSdfMotorway; // 정규화 SDF: 고속도로 (G)
float gSdfRoad;     // 정규화 SDF: 대로 (B)
float gSdfPath;     // 정규화 SDF: 소로 (A)

float gMaskWater;     // 수계 블렌딩 마스크 [0,1]
float gMaskMotorway;  // 고속도로 블렌딩 마스크 [0,1]
float gMaskRoad;      // 대로 블렌딩 마스크 [0,1]
float gMaskPath;      // 소로 블렌딩 마스크 [0,1]
float gMaskRiverBank; // 강변 띠 마스크 [0,1]

bool gHasSdf; // 타일에 SDF 텍스처가 로드됐는지 여부

// iso  : 이 채널의 경계 임계값 (채널별로 다름)
// soften : 경계 전이 폭 (uFeatureEdge 공용)
float SdfMask(float d, float iso, float soften)
{
    return 1.0 - smoothstep(iso - soften, iso + soften, d);
}

/// SDF 텍스처를 1회 페치해 채널별 마스크를 모두 계산한다.
/// RGBA16 포맷: GPU가 [0,1]로 자동 정규화 — 별도 역산 불필요.
void InitFeatureCache()
{
    uvec2 sh = sdfHandles[frag_in.tileIdx];
    gHasSdf  = IsValid(sh);

    vec4 sv = gHasSdf ? texture(sampler2D(sh), frag_in.uv) : vec4(0.0);

    // R: Signed SDF 디코딩 (미터)
    //   인코딩: raw = 0.5 + dist/(2*uSdfRange)  →  128/32768 = 경계
    //   디코딩: signedDist = (raw - 0.5) * 2.0 * uSdfRange
    //   음수=내부, 0=경계, 양수=외부
    float signedDistWater = (sv.r - 0.5) * 2.0 * uSdfRange;
    gSdfWater    = signedDistWater;   // 이제 미터 단위

    // G/B/A: UDF (변경 없음, ISO 기반 그대로)
    gSdfMotorway = sv.g;
    gSdfRoad     = sv.b;
    gSdfPath     = sv.a;

    // 수계: 내부(음수)는 mask=1, 경계에서 uFeatureEdge*uSdfRange 폭으로 페이드
    float edgeM    = uFeatureEdge * uSdfRange;   // 전이 폭 (미터)
    float biasedDist = signedDistWater + 3;    // 양쪽에서 3m줄어듬
    gMaskWater = gHasSdf ? (1.0 - smoothstep(-edgeM, edgeM, biasedDist)) : 0.0;
    

    // G/B/A는 기존 UDF ISO 방식 유지
    gMaskMotorway = gHasSdf ? SdfMask(gSdfMotorway, uIsoMotorway, uFeatureEdge) : 0.0;
    gMaskRoad     = gHasSdf ? SdfMask(gSdfRoad,     uIsoRoad,     uFeatureEdge) : 0.0;
    gMaskPath     = gHasSdf ? SdfMask(gSdfPath,     uIsoPath,     uFeatureEdge) : 0.0;

    // 강변 띠: 경계 내측 uRiverBankWidth*uSdfRange 미터 구간
    //   signedDist: -bankM(깊은 내부) ~ 0(경계)  →  inner: 1→0
    float bankM    = uRiverBankWidth * uSdfRange;
    float inner    = 1.0 - smoothstep(-bankM, 0.0, signedDistWater);
    gMaskRiverBank = gMaskWater * (1.0 - inner);
}

// ═════════════════════════════════════════════════════════════
// §3. 노이즈
// ═════════════════════════════════════════════════════════════

float hash21(vec2 p)
{
    return fract(sin(dot(p, vec2(12.9898, 78.233))) * 43758.5453123);
}

/// 2D 값 노이즈 (Hermite 보간).
float noise2d(vec2 p)
{
    vec2 i = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(mix(hash21(i),                  hash21(i + vec2(1.0, 0.0)), f.x),
               mix(hash21(i + vec2(0.0, 1.0)), hash21(i + vec2(1.0, 1.0)), f.x), f.y);
}

// ═════════════════════════════════════════════════════════════
// §4. 트라이플래너 매핑
//     거리에 따라 마이크로(×1) ↔ 매크로(×0.1) 스케일 블렌딩.
//     호출 1회 = 텍스처 페치 3회. 경사면 전용.
// ═════════════════════════════════════════════════════════════

/// 트라이플래너 샘플링.
vec4 GetTriplanarTextureAdvanced(uvec2 handle, vec3 worldPos, vec3 normal, float scale)
{
    if (!IsValid(handle)) return MISSING_TEX;

    float camDist = length(camera.cameraPos.xyz - worldPos);
    float fade    = clamp(camDist / TRIPLANAR_FADE_DISTANCE, 0.0, 1.0);
    float s       = mix(scale, scale * 0.1, fade); // 원거리일수록 스케일 축소

    vec3 blendWeights = pow(abs(normal), vec3(4.0));
    blendWeights /= (blendWeights.x + blendWeights.y + blendWeights.z);

    sampler2D tex = sampler2D(handle);

    return texture(tex, worldPos.zy * s) * blendWeights.x
         + texture(tex, worldPos.xz * s) * blendWeights.y
         + texture(tex, worldPos.xy * s) * blendWeights.z;
}

/// 평면(탑다운) 샘플링. 페치 1회.
vec4 GetFlatTexture(uvec2 handle, vec3 worldPos, float scale)
{
    if (!IsValid(handle)) return MISSING_TEX;
    return texture(sampler2D(handle), worldPos.xy * scale);
}

// ═════════════════════════════════════════════════════════════
// §5. 단층 시스템
// ═════════════════════════════════════════════════════════════

/// 단층 맵에서 변위와 단층 존 마스크를 계산한다.
vec3 ApplyFaultSystem(vec3 worldPos, out float faultZoneMask)
{
    faultZoneMask = 0.0;

    uvec2 h = terrainHandles[H_FAULT];
    if (!IsValid(h)) return worldPos;

    vec2  faultUV      = worldPos.xy * uFaultMapScale;
    vec3  faultData    = texture(sampler2D(h), faultUV).rgb;
    float displacement = (faultData.r * 2.0 - 1.0) * uFaultDisplacementScale;
    float edgeDistance = faultData.g;

    faultZoneMask = 1.0 - smoothstep(0.0, uFaultZoneWidth, edgeDistance);

    vec3 displaced  = worldPos;
    displaced.z    += displacement;
    return displaced;
}

// ═════════════════════════════════════════════════════════════
// §6. 지형 텍스처 블렌딩 메인
//     TES가 이미 변위시킨 fragPos.z = 높이 (FS 재샘플링 불필요)
// ═════════════════════════════════════════════════════════════

/// 높이·경사도·단층·SDF 마스크를 합산해 최종 알베도를 반환한다.
/// waterFade: 수계 색상 혼합 강도 (법선 기울기 기반).
vec4 BlendTerrainTexturesAdvanced(vec3 worldPos, vec3 normalWorld, float waterFade)
{
    float height        = worldPos.z;
    float worldTexScale = uColorTexcoordScaling * 0.00001;
    vec2  topDownUV     = worldPos.xy * worldTexScale;

    // ── 1. 높이 기반 기본 색상 ────────────────────────────────
    vec4 heightColor;
    if (height < uHeight0) {
        heightColor = SafeTexture(terrainHandles[H_GROUND0], topDownUV);
    } else if (height < uHeight1) {
        float f = (height - uHeight0) / (uHeight1 - uHeight0);
        heightColor = mix(SafeTexture(terrainHandles[H_GROUND0], topDownUV),
                          SafeTexture(terrainHandles[H_GROUND1], topDownUV), f);
    } else if (height < uHeight2) {
        float f = (height - uHeight1) / (uHeight2 - uHeight1);
        heightColor = mix(SafeTexture(terrainHandles[H_GROUND1], topDownUV),
                          SafeTexture(terrainHandles[H_GROUND2], topDownUV), f);
    } else if (height < uHeight3) {
        float f = (height - uHeight2) / (uHeight3 - uHeight2);
        heightColor = mix(SafeTexture(terrainHandles[H_GROUND2], topDownUV),
                          SafeTexture(terrainHandles[H_GROUND3], topDownUV), f);
    } else {
        float f = clamp((height - uHeight3) / (uHeight4 - uHeight3), 0.0, 1.0);
        heightColor = mix(SafeTexture(terrainHandles[H_GROUND3], topDownUV),
                          SafeTexture(terrainHandles[H_GROUND4], topDownUV), f);
    }

    // ── 2. 경사도 기반 바위 블렌딩 ────────────────────────────
    float slope      = 1.0 - clamp(normalWorld.z, 0.0, 1.0);
    float slopeBlend = smoothstep(uSlopeBlendEdge0, uSlopeBlendEdge1, slope);
    vec4  rockColor  = GetTriplanarTextureAdvanced(
                           terrainHandles[H_ROCK], worldPos, normalWorld, worldTexScale);

    // ── 3. 단층 시스템 (지층 무늬) ────────────────────────────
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

    vec4  finalColor = mix(heightColor, rockColor, slopeBlend);
    float slopeFade  = smoothstep(0.766, 0.966, normalWorld.z); // 경사 심할수록 0

    // ── 4. SDF 도로 마스크 적용 (소로 → 대로 → 고속도로 순) ──
    float pathW  = gMaskPath     * slopeFade; // 소로
    float roadW  = gMaskRoad     * slopeFade; // 대로
    float motorW = gMaskMotorway * slopeFade; // 고속도로

    finalColor.rgb = mix(finalColor.rgb, PATH_COLOR,     pathW);
    finalColor.rgb = mix(finalColor.rgb, ROAD_COLOR,     roadW);
    finalColor.rgb = mix(finalColor.rgb, MOTORWAY_COLOR, motorW);

    // ── 5. 수계 색 ────────────────────────────────────────────
    if (gMaskWater > 0.0)
    {
        vec3 blended   = mix(WATER_COLOR, finalColor.rgb, uWaterTerrainBlend);
        finalColor.rgb = mix(finalColor.rgb, blended, waterFade * gMaskWater);
    }

    // ── 6. 디테일 맵 곱셈 ────────────────────────────────────
    uvec2 detailHandle = terrainHandles[H_DETAIL];
    if (uIsDetailMap && IsValid(detailHandle))
        finalColor *= texture(sampler2D(detailHandle), topDownUV * 15.0);

    return finalColor;
}

// ═════════════════════════════════════════════════════════════
// §7. 디버그 알베도
// ═════════════════════════════════════════════════════════════

/// 디버그 모드별 색상을 반환한다.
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
        // SDF 채널별 마스크를 색으로 시각화
        if (!gHasSdf) return MISSING_TEX.rgb;

        vec3 c = vec3(0.15, 0.25, 0.15);                          // 일반 지형
        c = mix(c, vec3(0.55, 0.50, 0.45), gMaskPath);            // 소로
        c = mix(c, vec3(0.60, 0.48, 0.30), gMaskRoad);            // 대로
        c = mix(c, vec3(0.25, 0.25, 0.30), gMaskMotorway);        // 고속도로
        c = mix(c, vec3(0.20, 0.45, 0.75), gMaskWater);           // 수계
        c = mix(c, vec3(0.90, 0.80, 0.40), gMaskRiverBank * 0.6); // 강변 띠
        return c;
    }
    else if (uDebugMode == 5)
    {
        return IndexColor(frag_in.tileIdx);
    }
    else if (uDebugMode == 1)
    {
        float v = frag_in.debugValue;
        if (v < -2.5) return vec3(0.5);             // 회색   : 셀 컬링 OFF
        if (v < -1.5) return vec3(1.0, 0.0, 1.0);   // 마젠타 : HiZ 미바인딩
        if (v < -0.5) return vec3(1.0, 0.0, 0.0);   // 빨강   : invalid
        if (v >  1.5) return vec3(1.0, 1.0, 0.0);   // 노랑   : HiZ 플래그 OFF
        if (v >  0.5) return vec3(0.0, 1.0, 0.0);   // 초록   : HiZ 통과
        return vec3(0.0, v, 1.0 - v);               // 그 외  : 곡률 표시
    }

    // 0 = 체커보드
    vec2  checker = floor(uv * 9.0);
    float c       = mod(checker.x + checker.y, 2.0);
    return vec3(0.3 + c * 0.3);
}

// ═════════════════════════════════════════════════════════════
// §8. 원거리 지형 표면 재현
// ═════════════════════════════════════════════════════════════

/// 원거리 높이맵·법선맵으로 알베도와 법선을 계산한다.
void FarTerrainSurface(vec3 worldPos, out vec3 farAlbedo, out vec3 farNormal)
{
    vec2  farUV  = (worldPos.xy - uFarWorldOrigin) / uFarWorldSize;
    float height = texture(sampler2D(uFarHeightHandle), farUV).r;

    vec3 n = texture(sampler2D(uFarNormalHandle), farUV).rgb * 2.0 - 1.0;
    n.xy  *= uFarNormalStrength;
    farNormal = normalize(n);

    float slope = 1.0 - clamp(farNormal.z, 0.0, 1.0);
    float h     = height;

    vec2 uv = worldPos.xy * (uColorTexcoordScaling * 0.00001);
    vec4 albedo;
    if (h < uHeight0)
        albedo = SafeTexture(terrainHandles[H_GROUND0], uv);
    else if (h < uHeight1)
        albedo = mix(SafeTexture(terrainHandles[H_GROUND0], uv),
                     SafeTexture(terrainHandles[H_GROUND1], uv),
                     (h - uHeight0) / (uHeight1 - uHeight0));
    else if (h < uHeight2)
        albedo = mix(SafeTexture(terrainHandles[H_GROUND1], uv),
                     SafeTexture(terrainHandles[H_GROUND2], uv),
                     (h - uHeight1) / (uHeight2 - uHeight1));
    else if (h < uHeight3)
        albedo = mix(SafeTexture(terrainHandles[H_GROUND2], uv),
                     SafeTexture(terrainHandles[H_GROUND3], uv),
                     (h - uHeight2) / (uHeight3 - uHeight2));
    else
        albedo = mix(SafeTexture(terrainHandles[H_GROUND3], uv),
                     SafeTexture(terrainHandles[H_GROUND4], uv),
                     clamp((h - uHeight3) / (uHeight4 - uHeight3), 0.0, 1.0));

    vec4 rock = SafeTexture(terrainHandles[H_ROCK],
                            worldPos.xy * (uColorTexcoordScaling * 0.00001));
    albedo = mix(albedo, rock, smoothstep(uSlopeBlendEdge0, uSlopeBlendEdge1, slope));

    if (IsValid(terrainHandles[H_DETAIL]))
        albedo.rgb *= texture(sampler2D(terrainHandles[H_DETAIL]), uv * 15.0).rgb;

    farAlbedo = albedo.rgb;
}

// ═════════════════════════════════════════════════════════════
// §9. main
// ═════════════════════════════════════════════════════════════

void main()
{
    // SDF 마스크를 균일 제어 흐름에서 먼저 계산한다.
    InitFeatureCache();

    vec2 uv       = frag_in.uv;
    vec3 worldPos = frag_in.fragPos.xyz;

    bool hasNormalMap;
    vec3 normalWorld = SampleNormal(uv, hasNormalMap);

    // ── 중거리(Mid) 법선 적용 ─────────────────────────────────
    vec2  midUV = (worldPos.xy - uMidWorldOrigin) / uMidWorldSize;
    float midW  = 0.0;

    if (IsValid(uMidNormalHandle)
        && uMidWorldSize.x > 0.0
        && all(greaterThanEqual(midUV, vec2(0.0)))
        && all(lessThanEqual   (midUV, vec2(1.0))))
    {
        // 경계 블렌딩: 1024m × 0.04 ≈ 40m 전이
        vec2 dEdge = min(midUV, 1.0 - midUV);
        midW = smoothstep(0.0, 0.04, min(dEdge.x, dEdge.y));

        if (midW > 0.0)
        {
            vec3 midN = normalize(
                texture(sampler2D(uMidNormalHandle), midUV).rgb * 2.0 - 1.0);
            normalWorld  = normalize(mix(normalWorld, midN, midW));
            hasNormalMap = true;
        }
    }

    // ── 외곽 링 법선 블렌딩 ───────────────────────────────────
    if (frag_in.outerBlendT > 0.0 && IsValid(uFarNormalHandle))
    {
        vec2 farUV   = (worldPos.xy - uFarWorldOrigin) / uFarWorldSize;
        vec3 farNorm = normalize(
            texture(sampler2D(uFarNormalHandle), clamp(farUV, 0.0, 1.0)).rgb * 2.0 - 1.0);
        normalWorld = normalize(mix(normalWorld, farNorm, frag_in.outerBlendT));
    }

    vec3 albedo;
    vec3 outNormal;

    if (uDebugMode == MODE_NORMAL)
    {
        // 수계 위에서 법선 기울기가 클수록 waterFade 감소
        float waterFade = 1.0 - smoothstep(0.1, 0.3, 1.0 - normalWorld.z);

        albedo = BlendTerrainTexturesAdvanced(worldPos, normalWorld, waterFade).rgb;

        // 오염된 픽셀 임시 표시 (NaN/Inf → 마젠타)
        if (any(isnan(albedo)) || any(isinf(albedo)))
            albedo = vec3(1.0, 0.0, 1.0);

        // ── 수면 법선 애니메이션 ──────────────────────────────
        if (gMaskWater > 0.0)
        {
            vec2 scrollUV = frag_in.uv + vec2(uTime * 0.0015, uTime * 0.0008);

            bool hasMap;
            vec3 waterN = SampleNormal(scrollUV, hasMap);
            if (hasMap) normalWorld = mix(normalWorld, waterN, gMaskWater);

            vec2  p    = frag_in.fragPos.xy * 0.002 + uTime * 0.15;
            vec2  p2   = frag_in.fragPos.xy * 0.005 - uTime * 0.22;
            float wave = (noise2d(p)  - 0.5) * 0.7
                       + (noise2d(p2) - 0.5) * 0.3;
            wave *= uWaterNormalStrength * gMaskWater;

            normalWorld.x += wave;
            normalWorld.y += wave * 0.8;
            normalWorld    = normalize(normalWorld);
        }

        outNormal = normalWorld;

        // ── 신규 타일 페이드인 (원거리 → 근거리 표면) ────────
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
        albedo    = vec3(0.5);
        outNormal = normalWorld;
    }
    else
    {
        albedo    = DebugAlbedo(uv);
        outNormal = vec3(0.0, 0.0, 1.0);
    }

    gAlbedo    = vec4(albedo, 1.0);
    gPosition  = vec4(worldPos, 1.0);
    gNormal    = vec4(outNormal, 1.0);
    gDepth     = frag_in.viewDepth / DEPTH_SCALE;
    gStructure = CalculateStructureOutput(frag_in.viewPosOut.z);

    // 디버그 그리드 라인
    if (uShowGridLines)
    {
        if (uv.x < 0.001 || uv.x > 0.999 || uv.y < 0.001 || uv.y > 0.999)
            gAlbedo = vec4(1.0, 0.0, 1.0, 1.0);
    }
}