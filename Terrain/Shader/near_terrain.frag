#version 450 core

// ============================================================
// terrain_gbuffer.frag — 지형 G-Buffer 프래그먼트 셰이더
//
// [렌더링 파이프라인 개요]
//   Deferred Rendering의 1st Pass — G-Buffer 채우기
//   출력: gAlbedo, gPosition, gNormal, gDepth, gStructure
//
// [지형 텍스처 블렌딩 순서]
//   1. 높이 기반 기본 색상 (gTextureHeight0~4)
//   2. 경사도 기반 바위 텍스처 (gRockTexture)
//   3. 단층 시스템 (gFaultMap)
//   4. 도로 텍스처 블렌딩 (ROAD_BIT)
//   5. 강변/강내부 텍스처 블렌딩 (WATER_BIT + dist)
//   6. 디테일 맵 곱셈
//
// [featureMap 비트 레이아웃]
//   bit0      : 도로 여부
//   bit1~2    : 도로 종류 (00=흙길 01=콘크리트 10=아스팔트 11=예약)
//   bit3      : 강 여부
//   bit4~7    : 강 경계(dist=0)로부터 안쪽으로의 BFS 거리 (0=경계, 15=중앙)
//
// [강 텍스처 블렌딩 구간]
//   dist=0               : 강 경계 — edgeColor↔baseColor 블렌딩
//   dist=1~gRiverEdgeDist-1 : 강변 고정 (edgeColor)
//   dist=gRiverEdgeDist  : 강변↔강안쪽 블렌딩 (edgeColor↔riverColor)
//   dist>gRiverEdgeDist  : 강 안쪽 고정 (riverColor)
// ============================================================

// ── G-Buffer MRT 출력 ─────────────────────────────────────
layout(location = 0) out vec4  gAlbedo;
layout(location = 1) out vec4  gPosition;
layout(location = 2) out vec4  gNormal;
layout(location = 3) out float gDepth;
layout(location = 4) out vec4  gStructure;

// 카메라 UBO
layout(std140, binding = 0) uniform CameraBlock {
    mat4 view;
    mat4 proj;
    mat4 vp;
    mat4 invVp;
    vec4 cameraPos;
} camera;

// ── 입력 (TES에서 전달) ───────────────────────────────────
in vec2  Tex3;
in vec4  fragPos;
in float viewDepth;
in vec3  viewPosOut;

// ── 텍스처 ────────────────────────────────────────────────
uniform bool       useHighRes;
uniform sampler2D  heightTextureMap;   // 타일 높이맵
uniform sampler2D  gNormalMap;         // 법선맵
uniform usampler2D gFeatureMap;        // 지형 정보 비트플래그맵 (R8ui)
uniform sampler2D  gTextureHeight0;    // 높이 텍스처 레이어 0 (저지대)
uniform sampler2D  gTextureHeight1;    // 높이 텍스처 레이어 1 (강바닥/자갈)
uniform sampler2D  gTextureHeight2;    // 높이 텍스처 레이어 2
uniform sampler2D  gTextureHeight3;    // 높이 텍스처 레이어 3
uniform sampler2D  gTextureHeight4;    // 높이 텍스처 레이어 4 (고지대)
uniform sampler2D  gDetailMap;         // 디테일 맵
uniform bool       gIsDetailMap = true;
uniform sampler2D  gRockTexture;       // 바위 텍스처
uniform sampler2D  gFaultMap;          // 단층 텍스처
uniform sampler2D  gRiverMap;          // 강변 텍스처 (강변 풀/모래)
uniform sampler2D  gRoadTexture;       // 도로 텍스처

// ── 높이 기반 텍스처 임계값 ───────────────────────────────
uniform float gHeight0 = 100;
uniform float gHeight1 = 200;
uniform float gHeight2 = 500;
uniform float gHeight3 = 800;
uniform float gHeight4 = 1200;

// ── 경사도 블렌딩 ─────────────────────────────────────────
uniform float gSlopeBlendEdge0 = 0.35;  // 평지→바위 전환 시작
uniform float gSlopeBlendEdge1 = 0.60;  // 평지→바위 전환 완료

// ── 단층 파라미터 ─────────────────────────────────────────
uniform float gFaultMapScale          = 0.0001f;
uniform float gFaultDisplacementScale = 80.0f;
uniform float gFaultZoneWidth         = 0.05f;
uniform float gFaultZoneIntensity     = 0.7f;

// ── 강변 블렌딩 파라미터 ──────────────────────────────────
// gRiverEdgeDist: 강변↔강안쪽 전환 dist 기준 (0~14, 최대 14)
uniform int gRiverEdgeDist = 14;

// ── UV 스케일 ─────────────────────────────────────────────
uniform float gColorTexcoordScaling = 800.0f;
uniform mat3  normalMatrix;
uniform float gTime;

// ── 클리핑 평면 (월드 좌표) ─────────────────────────────
uniform vec4 uClipPlane = vec4(0.0, 0.0, 1.0, 1e10);

// ── featureMap 비트 상수 ──────────────────────────────────
const uint ROAD_BIT        = 0x01u;  // bit0: 도로 여부
const uint ROAD_TYPE_MASK  = 0x06u;  // bit1~2: 도로 종류
const uint WATER_BIT       = 0x08u;  // bit3: 강 여부
const uint WATER_DIST_MASK = 0xF0u;  // bit4~7: 강 내부 BFS 거리 (0~15)

// ── 함수 선언 ─────────────────────────────────────────────
vec4 BlendTerrainTexturesAdvanced(vec3 worldPos, vec3 normalWorld, float height, float dist);
vec4 ApplyFeatureTexturing(vec3 pos, vec3 normal, uint featureBit, sampler2D featureTex, float uvScale, vec4 baseColor);
vec4 ApplyRiverEdgeTexturing(vec3 pos, vec3 normal, vec4 baseColor);
vec3 ApplyFaultSystem(vec3 worldPos, out float faultZoneMask);
vec4 CalculateStructureOutput(float z);
vec4 GetTriplanarTextureAdvanced(sampler2D tex, vec3 worldPos, vec3 normal, float scale);

// ============================================================
// 노이즈 헬퍼
// ============================================================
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

// ============================================================
// featureMap 샘플링 헬퍼
// ============================================================

/// featureMap R채널을 uint로 반환
uint SampleFeature(vec2 uv)
{
    return texture(gFeatureMap, uv).r;
}

/// 지정 비트가 세팅됐는지 확인
bool HasFeature(vec2 uv, uint bit)
{
    return (SampleFeature(uv) & bit) != 0u;
}

/// 강 내부 BFS 거리 반환 (0=경계, 15=중앙 또는 미도달)
int GetWaterDist(vec2 uv)
{
    return int((SampleFeature(uv) & WATER_DIST_MASK) >> 4u);
}

// ============================================================
// 경계 블렌딩 공용 함수
// (도로/강 모두 동일한 방식 사용)
// ============================================================

/// 인접 4방향(+X,-X,+Y,-Y) 중 지정 비트가 세팅된 방향의 마스크+개수 반환
/// mask: bit0=+X, bit1=-X, bit2=+Y, bit3=-Y
uint SampleAdjacentFeature(uint bit, vec2 texelSize, out int count)
{
    const vec2 dirs4[4] = vec2[](vec2(1,0), vec2(-1,0), vec2(0,1), vec2(0,-1));
    uint mask = 0u;
    count = 0;
    for (int i = 0; i < 4; i++) {
        if (HasFeature(Tex3 + dirs4[i] * texelSize, bit)) {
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
        if (HasFeature(Tex3 + diagDirs[i] * texelSize, bit)) {
            if      (i == 0) return  fx + fy - 1.0;   // +X+Y
            else if (i == 1) return -fx + fy;          // -X+Y
            else if (i == 2) return -fx - fy + 1.0;   // -X-Y
            else             return  fx - fy;          // +X-Y
        }
    }
    return 0.0;
}

/// 인접 feature 개수/방향에 따른 블렌드 가중치 계산
/// mask/count: SampleAdjacentFeature() 결과
/// fx/fy: 텍셀 내 정규화 좌표 (0~1)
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

// ============================================================
// 도로/강 텍스처 블렌딩
// ============================================================

/// 도로 텍스처 블렌딩 (ApplyFeatureTexturing 범용 버전)
/// 현재 픽셀이 feature면 featureColor, 아니면 인접 탐색으로 경계 블렌딩
vec4 ApplyFeatureTexturing(vec3 pos, vec3 normal, uint featureBit,
                           sampler2D featureTex, float uvScale, vec4 baseColor)
{
    vec4 featureColor = GetTriplanarTextureAdvanced(featureTex, pos, normal, uvScale);

    if (HasFeature(Tex3, featureBit))
        return featureColor;

    vec2  texelSize   = 1.0 / vec2(textureSize(gFeatureMap, 0));
    int   count;
    uint  mask        = SampleAdjacentFeature(featureBit, texelSize, count);
    vec2  withinTexel = fract(Tex3 / texelSize);
    float fx          = withinTexel.x;
    float fy          = withinTexel.y;
    float blendWeight = (mask == 0u)
        ? CalcDiagonalBlendFeature(featureBit, texelSize, fx, fy)
        : CalcFeatureBlendWeight(mask, count, fx, fy);

    float smoothWeight = smoothstep(0.0, 1.0, blendWeight);
    return mix(baseColor, featureColor, smoothWeight);
}

/// 강변/강내부 텍스처 블렌딩
/// dist=0       : 강 경계 — edgeColor↔baseColor 1픽셀 블렌딩
/// dist=1~N-1   : 강변(edgeColor) 고정
/// dist=N       : 강변↔강안쪽 1픽셀 블렌딩
/// dist>N       : 강안쪽(riverColor) 고정
/// (N = gRiverEdgeDist)
vec4 ApplyRiverEdgeTexturing(vec3 pos, vec3 normal, vec4 baseColor)
{
    uint feat    = SampleFeature(Tex3);
    bool isWater = (feat & WATER_BIT) != 0u;

    // 강 픽셀이 아니면 지형 색상 그대로
    if (!isWater) return baseColor;

    vec4 riverColor = GetTriplanarTextureAdvanced(gTextureHeight1, pos, normal, gColorTexcoordScaling * 0.0002);
    vec4 edgeColor  = GetTriplanarTextureAdvanced(gRiverMap,       pos, normal, gColorTexcoordScaling * 0.0002);

    vec2  texelSize   = 1.0 / vec2(textureSize(gFeatureMap, 0));
    vec2  withinTexel = fract(Tex3 / texelSize);
    float fx          = withinTexel.x;
    float fy          = withinTexel.y;

    const vec2 dirs4[4] = vec2[](vec2(1,0), vec2(-1,0), vec2(0,1), vec2(0,-1));
    const vec2 diag4[4] = vec2[](vec2(1,1), vec2(-1,1), vec2(-1,-1), vec2(1,-1));

    int dist = int((feat & WATER_DIST_MASK) >> 4u);

    if (dist == 0) {
        // ── 강 경계(dist=0): edgeColor↔baseColor 블렌딩 ──
        // 이웃 중 비강 픽셀이 있는 방향으로 도로와 동일한 방식 적용
        // (강 안쪽→바깥 방향이므로 SampleAdjacentFeature 반전 버전 사용)
        int  count = 0;
        uint mask  = 0u;
        for (int i = 0; i < 4; i++) {
            uint nb = SampleFeature(Tex3 + dirs4[i] * texelSize);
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
                uint nb = SampleFeature(Tex3 + diag4[i] * texelSize);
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
        // 이웃 중 dist>gRiverEdgeDist 픽셀 방향으로 edgeColor→riverColor 블렌딩
        int  count = 0;
        uint mask  = 0u;
        for (int i = 0; i < 4; i++) {
            uint nb      = SampleFeature(Tex3 + dirs4[i] * texelSize);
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
                uint nb      = SampleFeature(Tex3 + diag4[i] * texelSize);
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

// ============================================================
// 단층 시스템
// ============================================================

/// 단층 텍스처를 기반으로 월드 좌표를 변위시키고 단층대 마스크 반환
vec3 ApplyFaultSystem(vec3 worldPos, out float faultZoneMask)
{
    vec2  faultUV      = worldPos.xy * gFaultMapScale;
    vec3  faultData    = texture(gFaultMap, faultUV).rgb;
    float displacement = (faultData.r * 2.0 - 1.0) * gFaultDisplacementScale;
    float edgeDistance = faultData.g;

    faultZoneMask = 1.0 - smoothstep(0.0, gFaultZoneWidth, edgeDistance);

    vec3 displaced = worldPos;
    displaced.z += displacement;
    return displaced;
}

// ============================================================
// Structure 버퍼 출력
// ============================================================

/// 뷰 공간 Z를 기반으로 구조 버퍼(미분값 + 압축 깊이) 생성
vec4 CalculateStructureOutput(float z)
{
    uint  zBits = floatBitsToUint(z);
    uint  hBits = zBits & 0xFFFFE000u;
    float h     = uintBitsToFloat(hBits);

    float dzdx = dFdxFine(z) * 64.0;
    float dzdy = dFdyFine(z) * 64.0;

    return vec4(dzdx, dzdy, h, z - h);
}

// ============================================================
// 트라이플래너 매핑
// ============================================================

/// 법선 방향에 따라 XY/XZ/ZY 3면 샘플링 후 가중합산
/// 거리에 따라 마이크로/매크로 스케일을 블렌딩
vec4 GetTriplanarTextureAdvanced(sampler2D tex, vec3 worldPos, vec3 normal, float scale)
{
    float microScale = scale;
    float macroScale = scale * 0.1;

    vec3 blendWeights = pow(abs(normal), vec3(4.0));
    blendWeights /= (blendWeights.x + blendWeights.y + blendWeights.z);

    vec4 microColor = texture(tex, worldPos.zy * microScale) * blendWeights.x
                    + texture(tex, worldPos.xz * microScale) * blendWeights.y
                    + texture(tex, worldPos.xy * microScale) * blendWeights.z;

    vec4 macroColor = texture(tex, worldPos.zy * macroScale) * blendWeights.x
                    + texture(tex, worldPos.xz * macroScale) * blendWeights.y
                    + texture(tex, worldPos.xy * macroScale) * blendWeights.z;

    float camDist = length(camera.cameraPos.xyz - worldPos);
    float fade    = clamp(camDist / 2500.0, 0.0, 1.0);
    return mix(microColor, macroColor, fade);
}

// ============================================================
// 지형 텍스처 블렌딩 메인
// ============================================================

vec4 BlendTerrainTexturesAdvanced(vec3 worldPos, vec3 normalWorld, float height, float dist)
{
    float worldTexScale = gColorTexcoordScaling * 0.00001f;
    vec2  topDownUV     = worldPos.xy * worldTexScale;

    // ── 1. 높이 기반 기본 색상 ────────────────────────────
    vec4 heightColor;
    if (height < gHeight0) {
        heightColor = texture(gTextureHeight0, topDownUV);
    } else if (height < gHeight1) {
        float f = (height - gHeight0) / (gHeight1 - gHeight0);
        heightColor = mix(texture(gTextureHeight0, topDownUV), texture(gTextureHeight1, topDownUV), f);
    } else if (height < gHeight2) {
        float f = (height - gHeight1) / (gHeight2 - gHeight1);
        heightColor = mix(texture(gTextureHeight1, topDownUV), texture(gTextureHeight2, topDownUV), f);
    } else if (height < gHeight3) {
        float f = (height - gHeight2) / (gHeight3 - gHeight2);
        heightColor = mix(texture(gTextureHeight2, topDownUV), texture(gTextureHeight3, topDownUV), f);
    } else {
        float f = clamp((height - gHeight3) / (gHeight4 - gHeight3), 0.0, 1.0);
        heightColor = mix(texture(gTextureHeight3, topDownUV), texture(gTextureHeight4, topDownUV), f);
    }

    // ── 2. 경사도 계산 ────────────────────────────────────
    // slope = 1 - cos(θ): 0(평지)~1(수직 절벽)
    float slope = 1.0 - clamp(normalWorld.z, 0.0, 1.0);

    // ── 3. 노이즈 기반 고도 변조 ──────────────────────────
    float noiseWeight = mix(60.0, 150.0, slope);
    float noiseVal    = noise2d(fragPos.xy * 0.01);
    float slopeOffset = slope * 250.0;

    // ── 4. 경사도 기반 바위 블렌딩 ───────────────────────
    float slopeBlend = smoothstep(gSlopeBlendEdge0, gSlopeBlendEdge1, slope);
    vec4  rockColor  = GetTriplanarTextureAdvanced(gRockTexture, worldPos, normalWorld, worldTexScale);

    // ── 5. 단층 시스템 ────────────────────────────────────
    float faultZoneMask;
    vec3  displacedPos    = ApplyFaultSystem(worldPos, faultZoneMask);
    float distBlendFactor = 1.0 - smoothstep(200.0, 300.0, dist);
    float strataInput     = (displacedPos.z + displacedPos.y * 0.2) * 10.0;
    float strataPattern   = 0.9 + 0.1 * sin(strataInput) * distBlendFactor
                          + sin(displacedPos.z * 2.0 + displacedPos.x * 0.5) * 0.05;
    vec3  strataColor     = mix(vec3(0.9, 0.8, 0.7), vec3(1.0), strataPattern);
    strataColor = mix(strataColor, vec3(0.45, 0.4, 0.35), faultZoneMask * gFaultZoneIntensity);
    rockColor.rgb *= strataPattern * strataColor;

    // ── 6. 높이+바위 최종 합성 ───────────────────────────
    vec4 finalColor = mix(heightColor, rockColor, slopeBlend);

    // ── 7. 도로 텍스처 블렌딩 ────────────────────────────
    finalColor = ApplyFeatureTexturing(
        worldPos, normalWorld, ROAD_BIT, gRoadTexture,
        gColorTexcoordScaling * 0.0002, finalColor);

    // ── 8. 강변/강내부 텍스처 블렌딩 ─────────────────────
    finalColor = ApplyRiverEdgeTexturing(worldPos, normalWorld, finalColor);

    // ── 9. 디테일 맵 곱셈 ────────────────────────────────
    if (gIsDetailMap) {
        finalColor *= texture(gDetailMap, topDownUV * 15.0f);
    }

    return finalColor;
}

// ============================================================
// main
// ============================================================
void main()
{
    float height     = texture(heightTextureMap, Tex3).r;
    vec3  normalWorld = normalize(texture(gNormalMap, Tex3).rgb * 2.0 - 1.0);
    float camDist    = length(fragPos.xyz - camera.cameraPos.xyz);

    vec4 texColor = BlendTerrainTexturesAdvanced(fragPos.xyz, normalWorld, height, camDist);

    gAlbedo    = vec4(texColor.rgb, 1.0);
    gPosition  = vec4(fragPos.xyz, 1.0);
    gNormal    = vec4(normalWorld, 1.0);
    gDepth     = viewDepth / 100000.0;
    gStructure = CalculateStructureOutput(viewPosOut.z);
}
