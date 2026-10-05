// terrain_zone.frag
// 고해상도 존 렌더링 전용 프래그먼트 셰이더.
// terrain_gpu.frag 에서 아래 항목을 제거/교체:
//   - NormalMapHandles SSBO  → uNormalHandle 유니폼
//   - FeatureMapHandles SSBO → uFeatureHandle 유니폼 (없으면 0)
//   - fadeT / isNewTile 페이드 로직
//   - tileIdx flat 입력
// 나머지 텍스처 블렌딩(높이·경사·단층·도로·강·디테일)은 동일하게 유지.
#version 450 core
#extension GL_ARB_bindless_texture : require

// ── G-Buffer 출력 ─────────────────────────────────────────────
layout(location = 0) out vec4  gAlbedo;
layout(location = 1) out vec4  gPosition;
layout(location = 2) out vec4  gNormal;
layout(location = 3) out float gDepth;
layout(location = 4) out vec4  gStructure;

// ── 카메라 UBO ────────────────────────────────────────────────
layout(std140, binding = 0) uniform CameraBlock {
    mat4 view; mat4 proj; mat4 vp; mat4 invVp; vec4 cameraPos;
} camera;

// ── 공통 지형 텍스처 핸들 UBO (binding 7) ────────────────────
layout(std140, binding = 7) uniform TerrainTexHandles { uvec2 terrainHandles[12]; };

#define H_GROUND0      0
#define H_GROUND1      1
#define H_GROUND2      2
#define H_GROUND3      3
#define H_GROUND4      4
#define H_ROCK         5
#define H_MOSS_ROCK    6
#define H_ROAD         7
#define H_RIVER        8
#define H_FAULT        9
#define H_DETAIL       10
#define H_WATER_NORMAL 11

// ── TES 입력 ──────────────────────────────────────────────────
in TES_OUT {
    vec2  uv;
    vec4  fragPos;
    float viewDepth;
    vec3  viewPosOut;
} frag_in;

// ── 존별 바인드리스 핸들 유니폼 ──────────────────────────────
// GPU Driven 과 달리 SSBO 없이 드로우콜마다 C# 에서 직접 업로드
uniform uvec2 uNormalHandle;   // 법선맵 핸들 (없으면 0)
uniform uvec2 uFeatureHandle;  // 피처맵 핸들 (없으면 0)

uniform vec2  uTileWorldSize;   // 타일 월드 크기 (미터 단위)

// ── 공통 uniform ──────────────────────────────────────────────
uniform float gColorTexcoordScaling   = 800.0;
uniform float gSlopeBlendEdge0        = 0.35;
uniform float gSlopeBlendEdge1        = 0.60;
uniform float gFaultMapScale          = 0.0001;
uniform float gFaultDisplacementScale = 80.0;
uniform float gFaultZoneWidth         = 0.05;
uniform float gFaultZoneIntensity     = 0.7;
uniform int   gRiverEdgeDist          = 14;
uniform bool  gIsDetailMap            = true;
uniform float gHeight0 = 100.0;
uniform float gHeight1 = 300.0;
uniform float gHeight2 = 500.0;
uniform float gHeight3 = 800.0;
uniform float gHeight4 = 1200.0;

uniform int   uDebugMode = 7;

const int MODE_LIT    = 6;
const int MODE_NORMAL = 7;
const float DEPTH_SCALE = 100000.0;
const vec4  MISSING_TEX = vec4(1.0, 0.0, 1.0, 1.0);

// ── 피처맵 비트 레이아웃 ─────────────────────────────────────
const uint ROAD_BIT        = 0x01u;
const uint ROAD_TYPE_MASK  = 0x06u;
const uint WATER_BIT       = 0x08u;
const uint WATER_DIST_MASK = 0xF0u;

// ── 헬퍼 ─────────────────────────────────────────────────────

bool IsValid(uvec2 h) { return (h.x | h.y) != 0u; }

vec4 SafeTexture(uvec2 h, vec2 uv)
{
    if (!IsValid(h)) return MISSING_TEX;
    return texture(sampler2D(h), uv);
}

// ── 경계 블렌딩 공용 헬퍼 ────────────────────────────────────

bool HasFeature(vec2 uv, uint bit)
{
    if (!IsValid(uFeatureHandle)) return false;
    return (texture(usampler2D(uFeatureHandle), uv).r & bit) != 0u;
}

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

// ── 법선 샘플링 (유니폼 핸들 사용) ──────────────────────────
vec3 SampleNormal(vec2 uv, out bool hasMap)
{
    hasMap = IsValid(uNormalHandle);
    if (!hasMap) return vec3(0.0, 0.0, 1.0);
    return normalize(texture(sampler2D(uNormalHandle), uv).rgb * 2.0 - 1.0);
}

// ── 피처맵 샘플링 (유니폼 핸들 사용) ────────────────────────
uint SampleFeature(vec2 uv)
{
    if (!IsValid(uFeatureHandle)) return 0u;
    return texture(usampler2D(uFeatureHandle), uv).r;
}

uint SampleFeatureDbg(vec2 uv, out bool hasMap)
{
    hasMap = IsValid(uFeatureHandle);
    if (!hasMap) return 0u;
    return texture(usampler2D(uFeatureHandle), uv).r;
}

// ── Structure 버퍼 ────────────────────────────────────────────
vec4 CalculateStructureOutput(float z)
{
    uint  zBits = floatBitsToUint(z);
    uint  hBits = zBits & 0xFFFFE000u;
    float h     = uintBitsToFloat(hBits);
    float dzdx  = dFdxFine(z) * 64.0;
    float dzdy  = dFdyFine(z) * 64.0;
    return vec4(dzdx, dzdy, h, z - h);
}

// ── 트리플라나 텍스처 (마이크로/매크로 거리 블렌딩) ──────────
const float TRIPLANAR_FADE_DISTANCE = 2500.0;

vec4 GetTriplanarTextureAdvanced(uvec2 handle, vec3 worldPos, vec3 normal, float scale)
{
    if (!IsValid(handle)) return MISSING_TEX;

    float microScale = scale;
    float macroScale = scale * 0.1;

    // 법선 방향에 따른 혼합 가중치 (지수 4 → 경계 날카롭게)
    vec3 blendWeights = pow(abs(normal), vec3(4.0));
    blendWeights /= (blendWeights.x + blendWeights.y + blendWeights.z);

    sampler2D tex = sampler2D(handle);

    // 마이크로 스케일 (근거리 디테일)
    vec4 microColor = texture(tex, worldPos.zy * microScale) * blendWeights.x
                    + texture(tex, worldPos.xz * microScale) * blendWeights.y
                    + texture(tex, worldPos.xy * microScale) * blendWeights.z;

    // 매크로 스케일 (원거리 큰 패턴)
    vec4 macroColor = texture(tex, worldPos.zy * macroScale) * blendWeights.x
                    + texture(tex, worldPos.xz * macroScale) * blendWeights.y
                    + texture(tex, worldPos.xy * macroScale) * blendWeights.z;

    // 카메라 거리에 따라 마이크로 → 매크로 전환
    float camDist = length(camera.cameraPos.xyz - worldPos);
    float fade    = clamp(camDist / TRIPLANAR_FADE_DISTANCE, 0.0, 1.0);
    return mix(microColor, macroColor, fade);
}

// ── 단층 시스템 ──────────────────────────────────────────────
vec3 ApplyFaultSystem(vec3 worldPos, out float faultZoneMask)
{
    uvec2 faultH = terrainHandles[H_FAULT];
    faultZoneMask = 0.0;
    if (!IsValid(faultH)) return worldPos;

    vec2  faultUV   = worldPos.xy * gFaultMapScale;
    vec4  faultSamp = texture(sampler2D(faultH), faultUV);
    float faultVal  = faultSamp.r * 2.0 - 1.0;

    faultZoneMask = 1.0 - smoothstep(0.0, gFaultZoneWidth, abs(faultVal));

    vec3 displaced = worldPos;
    displaced.z += faultVal * gFaultDisplacementScale;
    displaced.x += faultVal * gFaultDisplacementScale * 0.3;
    return displaced;
}

// ── 피처 텍스처 블렌딩 (도로) ────────────────────────────────
// ── 도로 텍스처 블렌딩 (인접 텍셀 경계 블렌딩) ──────────────
vec4 ApplyFeatureTexturing(vec3 pos, vec3 normal, uint featureBit,
                           uvec2 texHandle, float uvScale, vec4 baseColor,
                           float slopeFade)
{
    if (!IsValid(uFeatureHandle)) return baseColor;

    vec4 featureColor = GetTriplanarTextureAdvanced(texHandle, pos, normal, uvScale);

    // 현재 픽셀이 도로면 바로 반환
    if (HasFeature(frag_in.uv, featureBit))
        return featureColor;

    // 인접 4방향 탐색
    vec2 texelSize = 1.0 / vec2(textureSize(usampler2D(uFeatureHandle), 0));
    int  count;
    uint mask = SampleAdjacentFeature(featureBit, texelSize, count);

    // 텍셀 내 서브픽셀 위치 계산 (0~1)
    vec2  texelIndexF    = frag_in.uv / texelSize;
    vec2  texelCenter    = (floor(texelIndexF) + 0.5) * texelSize;
    vec2  worldOffset    = (frag_in.uv - texelCenter) * uTileWorldSize;
    vec2  texelWorldSize = uTileWorldSize * texelSize;
    float fx = worldOffset.x / texelWorldSize.x + 0.5;
    float fy = worldOffset.y / texelWorldSize.y + 0.5;

    // 블렌드 가중치 계산
    float blendWeight = (mask == 0u)
        ? CalcDiagonalBlendFeature(featureBit, texelSize, fx, fy)
        : CalcFeatureBlendWeight(mask, count, fx, fy);

    float smoothWeight = smoothstep(0.0, 1.0, blendWeight) * slopeFade;
    return mix(baseColor, featureColor, smoothWeight);
}

// ── 강변/강내부 텍스처 ───────────────────────────────────────
// ── 강변/강내부 텍스처 블렌딩 (원거리 단순버전) ──────────────
vec4 ApplySimpleRiverEdgeTexturing(vec3 pos, vec3 normal, vec4 baseColor)
{
    if (!IsValid(uFeatureHandle)) return baseColor;

    uint feat    = SampleFeature(frag_in.uv);
    if ((feat & WATER_BIT) == 0u) return baseColor;

    float uvScale    = gColorTexcoordScaling * 0.0002;
    vec4  riverColor = GetTriplanarTextureAdvanced(terrainHandles[H_GROUND1], pos, normal, uvScale);
    vec4  edgeColor  = GetTriplanarTextureAdvanced(terrainHandles[H_RIVER],   pos, normal, uvScale);

    int  dist = int((feat & WATER_DIST_MASK) >> 4u);

    // 텍셀 1개의 월드 크기 계산
    vec2  texelSize      = 1.0 / vec2(textureSize(usampler2D(uFeatureHandle), 0));
    vec2  texelWorldSize = uTileWorldSize * texelSize;
    float texelWorldM    = max(texelWorldSize.x, texelWorldSize.y);

    // dist를 월드 미터로 환산
    float distWorld  = float(dist) * texelWorldM;
    float edgeWidth  = float(gRiverEdgeDist) * texelWorldM;

    if (distWorld < edgeWidth)
    {
        // 경계 바깥 → edgeColor 로 전환
        float t = smoothstep(0.0, texelWorldM * 2.0, distWorld);
        return mix(baseColor, edgeColor, t);
    }
    else
    {
        // 강변 끝 → riverColor 로 전환
        float t = smoothstep(edgeWidth, edgeWidth + texelWorldM * 2.0, distWorld);
        return mix(edgeColor, riverColor, t);
    }
}

// ── 강변/강내부 텍스처 블렌딩 (근거리 세밀버전) ──────────────
// dist=0       : 강 경계 — edgeColor ↔ baseColor 1픽셀 블렌딩
// dist=1~N-1   : 강변(edgeColor) 고정
// dist=N       : 강변 ↔ 강안쪽 1픽셀 블렌딩
// dist>N       : 강안쪽(riverColor) 고정
// (N = gRiverEdgeDist)
vec4 ApplyRiverEdgeTexturing(vec3 pos, vec3 normal, vec4 baseColor)
{
    if (!IsValid(uFeatureHandle)) return baseColor;

    uint feat    = SampleFeature(frag_in.uv);
    if ((feat & WATER_BIT) == 0u) return baseColor;

    float uvScale    = gColorTexcoordScaling * 0.0002;
    vec4  riverColor = GetTriplanarTextureAdvanced(terrainHandles[H_GROUND1], pos, normal, uvScale);
    vec4  edgeColor  = GetTriplanarTextureAdvanced(terrainHandles[H_RIVER],   pos, normal, uvScale);

    vec2  texelSize  = 1.0 / vec2(textureSize(usampler2D(uFeatureHandle), 0));

    // 텍셀 내 서브픽셀 위치 계산 (0~1)
    vec2  texelIndexF    = frag_in.uv / texelSize;
    vec2  texelCenter    = (floor(texelIndexF) + 0.5) * texelSize;
    vec2  worldOffset    = (frag_in.uv - texelCenter) * uTileWorldSize;
    vec2  texelWorldSize = uTileWorldSize * texelSize;
    float fx = worldOffset.x / texelWorldSize.x + 0.5;
    float fy = worldOffset.y / texelWorldSize.y + 0.5;

    const vec2 dirs4[4] = vec2[](vec2(1,0), vec2(-1,0), vec2(0,1), vec2(0,-1));
    const vec2 diag4[4] = vec2[](vec2(1,1), vec2(-1,1), vec2(-1,-1), vec2(1,-1));

    int dist = int((feat & WATER_DIST_MASK) >> 4u);

    if (dist == 0)
    {
        // ── 강 경계(dist=0): edgeColor ↔ baseColor ───────────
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

        // 대각선 보완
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
    }
    else if (dist < gRiverEdgeDist)
    {
        // ── 강변 고정 ─────────────────────────────────────────
        return edgeColor;
    }
    else if (dist == gRiverEdgeDist)
    {
        // ── 강변 ↔ 강안쪽 블렌딩 ─────────────────────────────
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
    }
    else
    {
        // ── 강 안쪽 고정(dist > gRiverEdgeDist) ──────────────
        return riverColor;
    }
}

// ── 지형 텍스처 블렌딩 메인 ──────────────────────────────────
vec4 BlendTerrainTexturesAdvanced(vec3 worldPos, vec3 normalWorld)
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

    // 2. 경사도 기반 바위 블렌딩
    float slope     = 1.0 - clamp(normalWorld.z, 0.0, 1.0);
    float slopeBlend = smoothstep(gSlopeBlendEdge0, gSlopeBlendEdge1, slope);
    vec4  rockColor = GetTriplanarTextureAdvanced(
        terrainHandles[H_ROCK], worldPos, normalWorld, worldTexScale);

    // 3. 단층 시스템
    float camDist      = length(camera.cameraPos.xyz - worldPos);
    float faultZoneMask;
    vec3  displacedPos = ApplyFaultSystem(worldPos, faultZoneMask);
    float distBlend    = 1.0 - smoothstep(200.0, 300.0, camDist);
    float strataInput  = (displacedPos.z + displacedPos.y * 0.2) * 10.0;
    float strata       = 0.9 + 0.1 * sin(strataInput) * distBlend
                       + sin(displacedPos.z * 2.0 + displacedPos.x * 0.5) * 0.05;
    vec3  strataColor  = mix(vec3(0.9, 0.8, 0.7), vec3(1.0), strata);
    strataColor = mix(strataColor, vec3(0.45, 0.4, 0.35),
                      faultZoneMask * gFaultZoneIntensity);
    rockColor.rgb *= strata * strataColor;

    // 4. 높이+바위 합성
    vec4 finalColor = mix(heightColor, rockColor, slopeBlend);

    // 5. 도로 블렌딩
    float slopeFade = smoothstep(0.766, 0.966, normalWorld.z);
    if (slopeFade > 0.0)
    {
        finalColor = ApplyFeatureTexturing(
            worldPos, normalWorld, ROAD_BIT, terrainHandles[H_ROAD],
            gColorTexcoordScaling * 0.0002, finalColor, slopeFade);
    }

    // 6. 강변/강내부 블렌딩
    vec4 riverFine   = ApplyRiverEdgeTexturing(worldPos, normalWorld, finalColor);
    vec4 riverCoarse = ApplySimpleRiverEdgeTexturing(worldPos, normalWorld, finalColor);
    finalColor = riverCoarse * (1.0 - distBlend) + riverFine * distBlend;

    // 7. 디테일 맵
    uvec2 detailH = terrainHandles[H_DETAIL];
    if (gIsDetailMap && IsValid(detailH))
        finalColor *= texture(sampler2D(detailH), topDownUV * 15.0);

    return finalColor;
}

// ── 디버그 알베도 ─────────────────────────────────────────────
vec3 DebugAlbedo(vec2 uv)
{
    if (uDebugMode == 2)
    {
        if (!IsValid(uNormalHandle)) return MISSING_TEX.rgb;
        return texture(sampler2D(uNormalHandle), uv).rgb;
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
            float d = float((feat & WATER_DIST_MASK) >> 4u) / 15.0;
            return vec3(0.0, 0.3 + d * 0.5, 1.0);
        }
        if ((feat & ROAD_BIT) != 0u)
        {
            uint t = (feat & ROAD_TYPE_MASK) >> 1u;
            return t == 0u ? vec3(0.6, 0.4, 0.2)
                 : t == 1u ? vec3(0.8, 0.8, 0.8)
                 :           vec3(0.25, 0.25, 0.3);
        }
        return vec3(0.15, 0.25, 0.15);
    }

    // 기타 디버그 모드: 체커보드
    float cx = fract(uv.x * 8.0) > 0.5 ? 1.0 : 0.0;
    float cy = fract(uv.y * 8.0) > 0.5 ? 1.0 : 0.0;
    return vec3(abs(cx - cy));
}

// ============================================================
void main()
{
    vec2 uv       = frag_in.uv;
    vec3 worldPos = frag_in.fragPos.xyz;

    bool hasNormalMap;
    vec3 normalWorld = SampleNormal(uv, hasNormalMap);

    vec3 albedo;
    vec3 outNormal;

    if (uDebugMode == MODE_NORMAL)
    {
        albedo    = BlendTerrainTexturesAdvanced(worldPos, normalWorld).rgb;
        outNormal = normalWorld;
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
}
