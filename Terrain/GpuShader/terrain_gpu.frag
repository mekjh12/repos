#version 450 core
#extension GL_ARB_bindless_texture : require

// ============================================================
// terrain_gpu.frag — 지형 G-Buffer 프래그먼트 셰이더
//
// [G-Buffer 레이아웃] — 구버전 near_terrain.frag 와 동일
//   location 0 : gAlbedo    RGBA8
//   location 1 : gPosition  RGBA32F (월드 좌표)
//   location 2 : gNormal    RGBA16F (월드 법선)
//   location 3 : gDepth     R32F    (뷰 깊이 / 100000)
//   location 4 : gStructure RGBA32F (뷰 Z 미분 + 압축 깊이)
//
// [지형 텍스처 블렌딩 순서]
//   1. 높이 기반 기본 색상 (ground0~4)
//   2. 경사도 기반 바위 텍스처 (rock)
//   3. 단층 시스템 (fault)
//   4. 도로 텍스처 블렌딩 (ROAD_BIT)
//   5. 강변/강내부 텍스처 블렌딩 (WATER_BIT + dist)
//   6. 디테일 맵 곱셈
// ============================================================

layout(location = 0) out vec4  gAlbedo;
layout(location = 1) out vec4  gPosition;
layout(location = 2) out vec4  gNormal;
layout(location = 3) out float gDepth;
layout(location = 4) out vec4  gStructure;

// ── 카메라 UBO (binding 0) ────────────────────────────────────
layout(std140, binding = 0) uniform CameraBlock { mat4 view; mat4 proj; mat4 vp; mat4 invVp; vec4 cameraPos; } camera;

// ── 타일 공통 지형 텍스처 핸들 (binding 7) ───────────────────
// std140 배열 원소는 16바이트 정렬 → C# 쪽도 16바이트 간격으로 기록
layout(std140, binding = 7) uniform TerrainTexHandles { uvec2 terrainHandles[12]; };

#define H_GROUND0     0
#define H_GROUND1     1
#define H_GROUND2     2
#define H_GROUND3     3
#define H_GROUND4     4
#define H_ROCK        5
#define H_MOSS_ROCK   6   // ← 추가 (아직 미사용이면 슬롯만 예약)
#define H_ROAD        7
#define H_RIVER       8
#define H_FAULT       9
#define H_DETAIL      10
#define H_WATER_NORMAL 11  // ← 추가 (아직 미사용이면 슬롯만 예약)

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
    vec3 debugvalue;
} frag_in;

// ── 타일별 바인드리스 핸들 ────────────────────────────────────
// binding 4 = 높이맵 (TES 전용, FS 는 참조하지 않음)
layout(std430, binding = 5) readonly buffer NormalMapHandles  { uvec2 normalHandles[];  };
layout(std430, binding = 6) readonly buffer FeatureMapHandles { uvec2 featureHandles[]; };

// ── uniform ───────────────────────────────────────────────────
uniform float gColorTexcoordScaling     = 800.0;
uniform float gSlopeBlendEdge0          = 0.35;
uniform float gSlopeBlendEdge1          = 0.60;
uniform float gFaultMapScale            = 0.0001;
uniform float gFaultDisplacementScale   = 80.0;
uniform float gFaultZoneWidth           = 0.05;
uniform float gFaultZoneIntensity       = 0.7;
uniform int   gRiverEdgeDist            = 14;
uniform bool  gIsDetailMap              = true;
uniform float gHeight0 = 100.0;
uniform float gHeight1 = 300.0;
uniform float gHeight2 = 500.0;
uniform float gHeight3 = 800.0;
uniform float gHeight4 = 1200.0;

// ── 원거리 지형 재현용 ────────────────────────────────────────
uniform uvec2 uFarHeightHandle;
uniform uvec2 uFarNormalHandle;
uniform vec2  uFarWorldOrigin;
uniform vec2  uFarWorldSize;

uniform float uFarNormalStrength = 2.0;

// ── featureMap 비트 레이아웃 ──────────────────────────────────
//   bit0    : 도로 여부
//   bit1~2  : 도로 종류 (00=흙길 01=콘크리트 10=아스팔트 11=예약)
//   bit3    : 강 여부
//   bit4~7  : 강 경계로부터의 BFS 거리 (0=경계, 15=중앙)
const uint ROAD_BIT        = 0x01u;
const uint ROAD_TYPE_MASK  = 0x06u;
const uint WATER_BIT       = 0x08u;
const uint WATER_DIST_MASK = 0xF0u;

// 렌더링 모드 (TerrainRenderShader.LoadDebugMode 로 런타임 전환)
//   0 = 체커보드        : 테셀레이션 UV 확인
//   1 = 패치 거칠기     : TCS subPatchCurvature
//   2 = 법선맵 원본 RGB : 마젠타면 핸들 미장착
//   3 = 법선맵 디코딩   : 평지가 푸르면(+Z) 정상
//   4 = 피처맵 디코딩   : 강=파랑, 도로=종류별 색
//   5 = 타일 인덱스     : 타일 경계 확인
//   6 = Lit            : 실제 법선 + 중간 회색 → 디퍼드 라이팅 검증
//   7 = Normal         : 실제 지형 렌더링 (기본값)
uniform int uDebugMode = 7;

const int MODE_LIT    = 6;
const int MODE_NORMAL = 7;

// 뷰 깊이 정규화 계수 (구버전과 동일하게 유지)
const float DEPTH_SCALE = 100000.0;

// 핸들 미장착 표시용 색상
const vec4 MISSING_TEX = vec4(1.0, 0.0, 1.0, 1.0);

const float TRIPLANAR_FADE_DISTANCE = 2500.0f;  //  2500m 이상이면 마이크로 스케일 → 매크로 스케일 블렌딩

// ── 핸들 유효성 검사 ──────────────────────────────────────────
bool IsValid(uvec2 h) { return (h.x | h.y) != 0u; }

// ── 안전한 바인드리스 샘플링 ──────────────────────────────────
// 핸들이 없으면 마젠타 반환 (sampler2D(0) 캐스팅 크래시 방지)
vec4 SafeTexture(uvec2 h, vec2 uv)
{
    if (!IsValid(h)) return MISSING_TEX;
    return texture(sampler2D(h), uv);
}

// ── 법선 샘플링 ───────────────────────────────────────────────
// 핸들이 없으면 평면 법선(0,0,1) 반환 (Z-up 월드)
vec3 SampleNormal(vec2 uv, out bool hasMap)
{
    uvec2 h = normalHandles[frag_in.tileIdx];
    hasMap  = IsValid(h);
    if (!hasMap) return vec3(0.0, 0.0, 1.0);
    return normalize(texture(sampler2D(h), uv).rgb * 2.0 - 1.0);
}

// ── 피처맵 샘플링 ─────────────────────────────────────────────
uint SampleFeature(vec2 uv)
{
    uvec2 h = featureHandles[frag_in.tileIdx];
    if (!IsValid(h)) return 0u;
    return texture(usampler2D(h), uv).r;
}

// 디버그용 — 핸들 유무를 함께 반환
uint SampleFeatureDbg(vec2 uv, out bool hasMap)
{
    uvec2 h = featureHandles[frag_in.tileIdx];
    hasMap  = IsValid(h);
    if (!hasMap) return 0u;
    return texture(usampler2D(h), uv).r;
}

bool HasFeature(vec2 uv, uint bit)
{
    return (SampleFeature(uv) & bit) != 0u;
}

// ── Structure 버퍼 ────────────────────────────────────────────
// 뷰 공간 Z의 미분값 + 상위/하위 비트로 분리한 압축 깊이
vec4 CalculateStructureOutput(float z)
{
    uint  zBits = floatBitsToUint(z);
    uint  hBits = zBits & 0xFFFFE000u;
    float h     = uintBitsToFloat(hBits);

    float dzdx = dFdxFine(z) * 64.0;
    float dzdy = dFdyFine(z) * 64.0;

    return vec4(dzdx, dzdy, h, z - h);
}

// 타일 인덱스 → 구분용 색상
vec3 IndexColor(uint i)
{
    return fract(vec3(i) * vec3(0.6180339, 0.4142135, 0.7320508));
}

// ── 디버그 알베도 산출 ────────────────────────────────────────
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

        if ((feat & WATER_BIT) != 0u)
        {
            // 강: BFS 거리를 밝기로 (경계=어두움, 중앙=밝음)
            float d = float((feat & WATER_DIST_MASK) >> 4u) / 15.0;
            return vec3(0.0, 0.3 + d * 0.5, 1.0);
        }
        if ((feat & ROAD_BIT) != 0u)
        {
            uint t = (feat & ROAD_TYPE_MASK) >> 1u;
            return t == 0u ? vec3(0.6, 0.4, 0.2)    // 흙길
                 : t == 1u ? vec3(0.8, 0.8, 0.8)    // 콘크리트
                 :           vec3(0.25, 0.25, 0.3); // 아스팔트
        }
        return vec3(0.15, 0.25, 0.15);              // 일반 지형
    }
    else if (uDebugMode == 5)
    {
        return IndexColor(frag_in.tileIdx);
    }
    else if (uDebugMode == 1)
    {
        float v = frag_in.debugValue;
        if (v < -2.5) return vec3(0.5);            // 회색   : 셀 컬링 OFF
        if (v < -1.5) return vec3(1.0, 0.0, 1.0);  // 마젠타 : HiZ 미바인딩
        if (v < -0.5) return vec3(1.0, 0.0, 0.0);  // 빨강   : invalid
        if (v >  1.5) return vec3(1.0, 1.0, 0.0);  // 노랑   : HiZ 플래그 OFF
        if (v >  0.5) return vec3(0.0, 1.0, 0.0);  // 초록   : HiZ 통과
        return vec3(0.0, v, 1.0 - v);              // 그 외  : 기존 곡률 표시
    }

    // 0 = 체커보드
    vec2  checker = floor(uv * 9.0);
    float c       = mod(checker.x + checker.y, 2.0);
    return vec3(uv, 0);
    return vec3(0.3 + c * 0.3);
}

// ── 노이즈 헬퍼 ──────────────────────────────────────────────
float hash21(vec2 p)
{
    return fract(sin(dot(p, vec2(12.9898, 78.233))) * 43758.5453123);
}

float noise2d(vec2 p)
{
    vec2 i = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(mix(hash21(i), hash21(i + vec2(1.0, 0.0)), f.x),
               mix(hash21(i + vec2(0.0, 1.0)), hash21(i + vec2(1.0, 1.0)), f.x), f.y);
}

// ── 경계 블렌딩 공용 함수 ─────────────────────────────────────

/// 인접 4방향(+X,-X,+Y,-Y) 중 지정 비트가 세팅된 방향의 마스크+개수 반환
/// mask: bit0=+X, bit1=-X, bit2=+Y, bit3=-Y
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

/// 4방향에 feature가 없을 때 대각선 방향으로 블렌드 가중치 계산
float CalcDiagonalBlendFeature(uint bit, vec2 texelSize, float fx, float fy)
{
    const vec2 diagDirs[4] = vec2[](vec2(1,1), vec2(-1,1), vec2(-1,-1), vec2(1,-1));
    for (int i = 0; i < 4; i++) {
        if (HasFeature(frag_in.uv + diagDirs[i] * texelSize, bit)) {
            if      (i == 0) return  fx + fy - 1.0;   // +X+Y
            else if (i == 1) return -fx + fy;          // -X+Y
            else if (i == 2) return -fx - fy + 1.0;   // -X-Y
            else             return  fx - fy;          // +X-Y
        }
    }
    return 0.0;
}

/// 인접 feature 개수/방향에 따른 블렌드 가중치 계산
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

// ── 트라이플래너 매핑 ─────────────────────────────────────────
/// 법선 방향에 따라 XY/XZ/ZY 3면 샘플링 후 가중합산
/// 거리에 따라 마이크로/매크로 스케일을 블렌딩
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

// ── 단층 시스템 ───────────────────────────────────────────────
/// 단층 텍스처를 기반으로 월드 좌표를 변위시키고 단층대 마스크 반환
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

    vec3 displaced = worldPos;
    displaced.z += displacement;
    return displaced;
}

// ── 도로 텍스처 블렌딩 ────────────────────────────────────────
/// 현재 픽셀이 feature면 featureColor, 아니면 인접 탐색으로 경계 블렌딩
vec4 ApplyFeatureTexturing(vec3 pos, vec3 normal, uint featureBit,
                           uvec2 texHandle, float uvScale, vec4 baseColor,
                           float slopeFade)
{
    uvec2 fh = featureHandles[frag_in.tileIdx];
    if (!IsValid(fh)) return baseColor;   // 피처맵 없으면 블렌딩 생략

    vec4 featureColor = GetTriplanarTextureAdvanced(texHandle, pos, normal, uvScale);

    if (HasFeature(frag_in.uv, featureBit))
        return featureColor;

    vec2  texelSize   = 1.0 / vec2(textureSize(usampler2D(fh), 0));
    int   count;
    uint  mask        = SampleAdjacentFeature(featureBit, texelSize, count);

    // 변경
    vec2  texelIndexF = frag_in.uv / texelSize;
    vec2  texelCenter = (floor(texelIndexF) + 0.5) * texelSize;
    vec2  worldOffset = (frag_in.uv - texelCenter) * frag_in.tileWorldSize;
    vec2  texelWorldSize = frag_in.tileWorldSize * texelSize;
    float fx = worldOffset.x / texelWorldSize.x + 0.5;
    float fy = worldOffset.y / texelWorldSize.y + 0.5;

    float blendWeight = (mask == 0u)
        ? CalcDiagonalBlendFeature(featureBit, texelSize, fx, fy)
        : CalcFeatureBlendWeight(mask, count, fx, fy);

    float smoothWeight = smoothstep(0.0, 1.0, blendWeight) * slopeFade;
    return mix(baseColor, featureColor, smoothWeight);
}

vec4 ApplySimpleRiverEdgeTexturing(vec3 pos, vec3 normal, vec4 baseColor)
{
    uvec2 fh = featureHandles[frag_in.tileIdx];
    if (!IsValid(fh)) return baseColor;

    uint feat    = SampleFeature(frag_in.uv);
    bool isWater = (feat & WATER_BIT) != 0u;
    if (!isWater) return baseColor;

    float uvScale    = gColorTexcoordScaling * 0.0002;
    vec4  riverColor = GetTriplanarTextureAdvanced(terrainHandles[H_GROUND1], pos, normal, uvScale);
    vec4  edgeColor  = GetTriplanarTextureAdvanced(terrainHandles[H_RIVER],   pos, normal, uvScale);

    int   dist       = int((feat & WATER_DIST_MASK) >> 4u);

    // 텍셀 1개의 월드 크기 계산
    vec2  texelSize      = 1.0 / vec2(textureSize(usampler2D(fh), 0));
    vec2  texelWorldSize = frag_in.tileWorldSize * texelSize;
    float texelWorldM    = max(texelWorldSize.x, texelWorldSize.y);

    // dist를 월드 미터로 환산
    float distWorld      = float(dist) * texelWorldM;
    float edgeWidth      = float(gRiverEdgeDist) * texelWorldM;

    // 강 경계(dist=0 근처): edgeColor ↔ baseColor
    // 강변 끝(dist=N 근처): edgeColor ↔ riverColor
    if (distWorld < edgeWidth)
    {
        // 경계 바깥 1텍셀: baseColor → edgeColor
        float t = smoothstep(0.0, texelWorldM * 2.0, distWorld);
        return mix(baseColor, edgeColor, t);
    }
    else
    {
        // 강변 끝: edgeColor → riverColor
        float t = smoothstep(edgeWidth, edgeWidth + texelWorldM * 2.0, distWorld);
        return mix(edgeColor, riverColor, t);
    }
}


// ── 강변/강내부 텍스처 블렌딩 ────────────────────────────────
/// dist=0       : 강 경계 — edgeColor↔baseColor 1픽셀 블렌딩
/// dist=1~N-1   : 강변(edgeColor) 고정
/// dist=N       : 강변↔강안쪽 1픽셀 블렌딩
/// dist>N       : 강안쪽(riverColor) 고정
/// (N = gRiverEdgeDist)
vec4 ApplyRiverEdgeTexturing(vec3 pos, vec3 normal, vec4 baseColor)
{
    uvec2 fh = featureHandles[frag_in.tileIdx];
    if (!IsValid(fh)) return baseColor;

    uint feat    = SampleFeature(frag_in.uv);
    bool isWater = (feat & WATER_BIT) != 0u;
    
    // 강이 아닌 픽셀은 블렌딩 생략
    if (!isWater) return baseColor;

    float uvScale   = gColorTexcoordScaling * 0.0002;
    vec4  riverColor = GetTriplanarTextureAdvanced(terrainHandles[H_GROUND1], pos, normal, uvScale);
    vec4  edgeColor  = GetTriplanarTextureAdvanced(terrainHandles[H_RIVER],   pos, normal, uvScale);

    vec2  texelSize   = 1.0 / vec2(textureSize(usampler2D(fh), 0));

    // 변경
    vec2  texelIndexF = frag_in.uv / texelSize;
    vec2  texelCenter = (floor(texelIndexF) + 0.5) * texelSize;
    vec2  worldOffset = (frag_in.uv - texelCenter) * frag_in.tileWorldSize;
    vec2  texelWorldSize = frag_in.tileWorldSize * texelSize;
    float fx = worldOffset.x / texelWorldSize.x + 0.5;
    float fy = worldOffset.y / texelWorldSize.y + 0.5;

    const vec2 dirs4[4] = vec2[](vec2(1,0), vec2(-1,0), vec2(0,1), vec2(0,-1));
    const vec2 diag4[4] = vec2[](vec2(1,1), vec2(-1,1), vec2(-1,-1), vec2(1,-1));

    int dist = int((feat & WATER_DIST_MASK) >> 4u);

    if (dist == 0) 
    {
        // ── 강 경계(dist=0): edgeColor ↔ baseColor 블렌딩 ──
        int  count = 0;
        uint mask  = 0u;
        for (int i = 0; i < 4; i++) {
            uint nb = SampleFeature(frag_in.uv + dirs4[i] * texelSize);
            if ((nb & WATER_BIT) == 0u) {
                mask |= (1u << i);
                count++;
            }
        }

        if (mask == 0u) return edgeColor;

        float blendWeight = CalcFeatureBlendWeight(mask, count, fx, fy);

        // 대각선 보완 (4방향 블렌딩이 약한 경우)
        if (blendWeight < 0.01) {
            for (int i = 0; i < 4; i++) {
                uint nb = SampleFeature(frag_in.uv + diag4[i] * texelSize);
                if ((nb & WATER_BIT) == 0u) {
                    if      (i == 0) blendWeight = max(blendWeight,  fx + fy - 1.0);
                    else if (i == 1) blendWeight = max(blendWeight, -fx + fy);
                    else if (i == 2) blendWeight = max(blendWeight, -fx - fy + 1.0);
                    else             blendWeight = max(blendWeight,  fx - fy);
                }
            }
        }

        float smoothWeight = smoothstep(0.0, 1.0, clamp(blendWeight, 0.0, 1.0));
        return mix(edgeColor, baseColor, smoothWeight);

    } else if (dist < gRiverEdgeDist) {
        // ── 강변 고정 ─────────────────────────────────────
        return edgeColor;

    } else if (dist == gRiverEdgeDist) {
        // ── 강변↔강안쪽 블렌딩 ───────────────────────────
        int  count = 0;
        uint mask  = 0u;
        for (int i = 0; i < 4; i++) {
            uint nb      = SampleFeature(frag_in.uv + dirs4[i] * texelSize);
            bool nbWater = (nb & WATER_BIT) != 0u;
            int  nbDist  = int((nb & WATER_DIST_MASK) >> 4u);
            if (nbWater && nbDist > gRiverEdgeDist) {
                mask |= (1u << i);
                count++;
            }
        }

        if (mask == 0u) return edgeColor;

        float blendWeight = CalcFeatureBlendWeight(mask, count, fx, fy);

        // 대각선 보완
        if (blendWeight < 0.01) {
            for (int i = 0; i < 4; i++) {
                uint nb      = SampleFeature(frag_in.uv + diag4[i] * texelSize);
                bool nbWater = (nb & WATER_BIT) != 0u;
                int  nbDist  = int((nb & WATER_DIST_MASK) >> 4u);
                if (nbWater && nbDist > gRiverEdgeDist) {
                    if      (i == 0) blendWeight = max(blendWeight,  fx + fy - 1.0);
                    else if (i == 1) blendWeight = max(blendWeight, -fx + fy);
                    else if (i == 2) blendWeight = max(blendWeight, -fx - fy + 1.0);
                    else             blendWeight = max(blendWeight,  fx - fy);
                }
            }
        }

        float smoothWeight = smoothstep(0.0, 1.0, clamp(blendWeight, 0.0, 1.0));
        return mix(edgeColor, riverColor, smoothWeight);

    } else {
        // ── 강 안쪽 고정(dist > gRiverEdgeDist) ──────────
        return riverColor;
    }
}

// ── 지형 텍스처 블렌딩 메인 ──────────────────────────────────
//   ※ 구버전은 heightTextureMap 을 FS 에서 재샘플링했지만,
//     신버전은 TES 가 이미 변위시킨 fragPos.z 가 곧 높이다.
//     텍스처 페치 1회가 줄고 실제 지오메트리와 값이 정확히 일치한다.
vec4 BlendTerrainTexturesAdvanced(vec3 worldPos, vec3 normalWorld)
{
    float height        = worldPos.z;
    float worldTexScale = gColorTexcoordScaling * 0.00001;
    vec2  topDownUV     = worldPos.xy * worldTexScale;

    // ── 1. 높이 기반 기본 색상 ────────────────────────────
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

    // ── 2. 경사도 계산 ────────────────────────────────────
    // slope = 1 - cos(θ): 0(평지)~1(수직 절벽)
    float slope = 1.0 - clamp(normalWorld.z, 0.0, 1.0);

    // ── 3. 경사도 기반 바위 블렌딩 ───────────────────────
    float slopeBlend = smoothstep(gSlopeBlendEdge0, gSlopeBlendEdge1, slope);
    vec4  rockColor  = GetTriplanarTextureAdvanced(terrainHandles[H_ROCK], worldPos, normalWorld, worldTexScale);

    // ── 4. 단층 시스템 ────────────────────────────────────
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

    // ── 5. 높이+바위 최종 합성 ───────────────────────────
    vec4 finalColor = mix(heightColor, rockColor, slopeBlend);

    // 경사도 계산 (normal.z 가 작을수록 급경사)
    float slopeFade = smoothstep(0.766, 0.966, normalWorld.z);

    // ── 6. 도로 텍스처 블렌딩 ────────────────────────────
    if (slopeFade > 0.0)
    {
        finalColor = ApplyFeatureTexturing(
            worldPos, normalWorld, ROAD_BIT, terrainHandles[H_ROAD],
            gColorTexcoordScaling * 0.0002, finalColor, slopeFade);
    }

    // ── 7. 강변/강내부 텍스처 블렌딩 ─────────────────────
    vec4 riverFineColor = ApplyRiverEdgeTexturing(worldPos, normalWorld, finalColor);
    vec4 riverCoarseColor = ApplySimpleRiverEdgeTexturing(worldPos, normalWorld, finalColor);
    finalColor = riverCoarseColor * (1.0f - distBlendFactor ) +  riverFineColor * distBlendFactor;
    //finalColor = ApplyRiverEdgeTexturing(worldPos, normalWorld, finalColor);

    // ── 8. 디테일 맵 곱셈 ────────────────────────────────
    uvec2 detailHandle = terrainHandles[H_DETAIL];
    if (gIsDetailMap && IsValid(detailHandle)) {
        finalColor *= texture(sampler2D(detailHandle), topDownUV * 15.0);
    }

    return finalColor;
}

// far_terrain.frag 의 색상/법선 계산을 그대로 재현 (값·순서 변경 금지)
void FarTerrainSurface(vec3 worldPos, out vec3 farAlbedo, out vec3 farNormal)
{
    vec2  farUV  = (worldPos.xy - uFarWorldOrigin) / uFarWorldSize;
    float height = texture(sampler2D(uFarHeightHandle), farUV).r;

    // 1. 법선 — 증폭 제거, 상수 배율만 사용
    vec3 n = texture(sampler2D(uFarNormalHandle), farUV).rgb * 2.0 - 1.0;
    n.xy *= uFarNormalStrength;   // height/100.0 → 상수로 교체
    farNormal = normalize(n);

    // 2. 경사도
    float slope = 1.0 - clamp(farNormal.z, 0.0, 1.0);

    // 3. 고도 보정 제거 — 실제 높이 그대로 사용
    float h = height;   // 노이즈·경사 보정 삭제

    // 4. 고도 기반 색상 — UV 스케일을 근거리와 동일하게
    vec2 uv = worldPos.xy * (gColorTexcoordScaling * 0.00001);   // 0.0001*9 → 0.00001
    vec4 albedo;
    if (h < gHeight0)
        albedo = SafeTexture(terrainHandles[H_GROUND0], uv);
    else if (h < gHeight1)
        albedo = mix(SafeTexture(terrainHandles[H_GROUND0], uv), SafeTexture(terrainHandles[H_GROUND1], uv),
                     (h - gHeight0) / (gHeight1 - gHeight0));
    else if (h < gHeight2)
        albedo = mix(SafeTexture(terrainHandles[H_GROUND1], uv), SafeTexture(terrainHandles[H_GROUND2], uv),
                     (h - gHeight1) / (gHeight2 - gHeight1));
    else if (h < gHeight3)
        albedo = mix(SafeTexture(terrainHandles[H_GROUND2], uv), SafeTexture(terrainHandles[H_GROUND3], uv),
                     (h - gHeight2) / (gHeight3 - gHeight2));
    else
        albedo = mix(SafeTexture(terrainHandles[H_GROUND3], uv), SafeTexture(terrainHandles[H_GROUND4], uv),
                     clamp((h - gHeight3) / (gHeight4 - gHeight3), 0.0, 1.0));

    // 5. 바위 — UV 스케일 근거리와 동일
    vec4 rock = SafeTexture(terrainHandles[H_ROCK], worldPos.xy * (gColorTexcoordScaling * 0.00001));
    albedo = mix(albedo, rock, smoothstep(gSlopeBlendEdge0, gSlopeBlendEdge1, slope));

    // 6. 디테일맵 — UV 스케일 근거리와 동일
    if (IsValid(terrainHandles[H_DETAIL]))
        albedo.rgb *= texture(sampler2D(terrainHandles[H_DETAIL]), uv * 15.0).rgb;   // farUV*50 → uv*15

    farAlbedo = albedo.rgb;
}

// ============================================================
void main()
{
    vec2 uv       = frag_in.uv;
    vec3 worldPos = frag_in.fragPos.xyz;

    bool hasNormalMap;
    vec3 normalWorld = SampleNormal(uv, hasNormalMap);

    // ── 외곽 링 법선 블렌딩 ──────────────────────────────────
    // TES에서 이미 높이는 블렌딩됨. FS에서는 법선만 처리.
    // FadeOut 제외는 TES에서 이미 outerBlendT=0으로 처리됨.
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
        albedo    = BlendTerrainTexturesAdvanced(worldPos, normalWorld).rgb;
        outNormal = normalWorld;

        // 타일 페이드: 원거리 표면 ↔ 근거리 표면 (1=페이드인, 2=페이드아웃)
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
        // 라이팅 검증용 — 실제 법선 + 무채색 알베도
        albedo    = vec3(0.5);
        outNormal = normalWorld;
    }
    else
    {
        // 배선 검증용 — 디버그 색을 라이팅이 왜곡하지 않도록 법선을 평탄화
        albedo    = DebugAlbedo(uv);
        outNormal = vec3(0.0, 0.0, 1.0);
    }

    gAlbedo    = vec4(albedo, 1.0);
    gPosition  = vec4(worldPos, 1.0);
    gNormal    = vec4(outNormal, 1.0);
    gDepth     = frag_in.viewDepth / DEPTH_SCALE;
    gStructure = CalculateStructureOutput(frag_in.viewPosOut.z);
	
	//gAlbedo = vec4(frag_in.debugvalue, 1.0f); 

}